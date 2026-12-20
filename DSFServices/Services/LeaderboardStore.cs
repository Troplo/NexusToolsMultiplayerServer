using Alcatraz.Context;
using Alcatraz.Context.Entities;
using DSFServices.DDL.Models.Leaderboard;
using DSFServices.DDL.Models;
using Microsoft.EntityFrameworkCore;
using QNetZ.DDL;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace DSFServices.Services;

public static class LeaderboardStore
{
    public const string Notoriety = "Stat_Player_Notoriety";

    public static Guid SwapProfileWords(Guid id)
    {
        var bytes = id.ToByteArray();
        for (int i = 8; i < 16; i += 2)
            (bytes[i], bytes[i + 1]) = (bytes[i + 1], bytes[i]);
        return new Guid(bytes);
    }

    private const string Hacking = "Stat_Player_Notoriety_Hacking";
    private const string Tailing = "Stat_Player_Notoriety_Tailing";

    private const string Racing = "Stat_Player_Notoriety_Races";
    private const string Decryption = "Stat_Player_Notoriety_Decryption";
    private const string Companion = "Stat_CompanionVersus_Notoriety";
    private const uint TowerDefense = 0xC449701A;

    public static int SyncNotoriety(MainDbContext db, Guid profile, int points, int clientDelta,
        uint sessionId, GameMode mode, uint missionId, Guid requestId)
    {
        var account = db.Users.Where(u => u.Guid == profile);
        var player = account.Select(u => new { u.Id, u.NotorietyPoints }).Single();
        // Older clients send the absolute difference, including for losses.
        long delta = (long)points - player.NotorietyPoints;
        if (points < 0 || delta == 0 || Math.Abs(delta) > 800 || Math.Abs(delta) != clientDelta)
            return player.NotorietyPoints;

        var board = mode switch
        {
            GameMode.MPRace => Racing,
            GameMode.MPDecryption => Decryption,
            GameMode.SinglePlayer or GameMode.Console when missionId == TowerDefense => Companion,
            _ => null
        };
        using var transaction = db.Database.BeginTransaction();
        if (board != null)
        {
            var key = (requestId == Guid.Empty ? Guid.NewGuid() : requestId).ToString("N");
            if (db.LeaderboardSamples.Any(s => s.PlayerId == player.Id && s.EventKey == key))
                return player.NotorietyPoints;
            db.LeaderboardSamples.Add(new LeaderboardSample
            {
                PlayerId = player.Id, EventKey = key, Board = board,
                RecordedAt = DateTime.UtcNow, Value = (int)delta
            });
        }
        if (account.Where(u => u.NotorietyPoints == player.NotorietyPoints)
            .ExecuteUpdate(update => update.SetProperty(u => u.NotorietyPoints, points)) == 0)
            return account.Select(u => u.NotorietyPoints).Single();
        db.SaveChanges();
        transaction.Commit();
        if (board != null)
            QNetZ.QLog.WriteLine(1, $"[Leaderboards] {board} PID={player.Id} session={sessionId} delta={delta}");
        return points;
    }

    public static void RecordScore(MainDbContext db, uint playerId, Guid profile, PlayerSessionInformation session,
        PlayerSessionScore score)
    {
        var board = session.MissionType switch
        {
            3 => Hacking,
            4 => Tailing,
            _ => null
        };
        using var transaction = db.Database.BeginTransaction();
        var account = db.Users.Where(u => u.Id == playerId && u.Guid == profile);
        if (!account.Any()) return;
        if (board != null)
        {
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"scoring|{session.SessionId}")));
            if (db.LeaderboardSamples.Any(s => s.PlayerId == playerId && s.EventKey == key)) return;
            db.LeaderboardSamples.Add(new LeaderboardSample
            {
                PlayerId = playerId, EventKey = key, Board = board,
                RecordedAt = DateTime.UtcNow, Value = score.NotorietyDelta
            });
            db.SaveChanges();
        }

        // The separate notoriety sync may have already applied this result.
        int points = (int)Math.Clamp((long)score.InitialNotoriety + score.NotorietyDelta, 0, int.MaxValue);
        account.Where(u => u.NotorietyPoints == score.InitialNotoriety)
            .ExecuteUpdate(update => update.SetProperty(u => u.NotorietyPoints, points));
        transaction.Commit();
    }

    private enum Policy
    {
        Total,
        Highest,
        Lowest
    }

    private record Stat(string Operand, Policy Policy, string Context = null);
    private static readonly Dictionary<string, Stat> Stats = new(StringComparer.Ordinal)
    {
        [Decryption] = new("Player_Notoriety_Decryption", Policy.Total),
        [Hacking] = new("Player_Notoriety_Hacking", Policy.Total),
        [Tailing] = new("Player_Notoriety_Tailing", Policy.Total),
        [Racing] = new("Player_Notoriety_Races", Policy.Total),
        [Companion] = new("CompanionVersus_Notoriety", Policy.Total),
        ["Stat_Combat_Kill_Enemies"] = new("Combat_Kill_Enemies", Policy.Total),
        ["Stat_Combat_Kill_EnemyAI"] = new("Combat_Kill_EnemyAI", Policy.Total),
        ["Stat_Combat_Kill_EnemyPlayer"] = new("Combat_Kill_EnemyPlayer", Policy.Total),
        ["Stat_Driving_Job_CountDown"] = new("Driving_Job_Time_CountDown", Policy.Highest, "Driving_Job_Context"),
        ["Stat_Driving_Job_Damage"] = new("Driving_Job_Damage", Policy.Lowest, "Driving_Job_Context"),
        ["Stat_Driving_Job_Time"] = new("Driving_Job_Time", Policy.Lowest, "Driving_Job_Context"),
        ["Stat_Player_Grid_Race_Time"] = new("Player_Grid_Race_Time", Policy.Lowest, "Grid_Race_Context"),
        ["Stat_Minigame_CashRun_Time"] = new("Minigame_CashRun_Time", Policy.Lowest, "Minigame_CashRun_Context"),
        ["Stat_Player_UGC_Time"] = new("Player_UGC_Time", Policy.Lowest, "UGC_Context"),
        ["Stat_Player_UGC_TotalIncome"] = new("Player_UGC_TotalIncome", Policy.Total),
        ["Stat_Player_UGC_Earnings"] = new("Player_UGC_Earnings", Policy.Total),
        ["Stat_Player_UGC_Winnings"] = new("Player_UGC_Winnings", Policy.Total),
        ["Stat_Minigame_NVZN_Highscore"] = new("Minigame_NVZN_Highscore", Policy.Highest),
        ["Stat_Minigame_NVZN_TotalScore"] = new("Minigame_NVZN_TotalScore", Policy.Total),
        ["Stat_Minigame_NVZN_WaveReached"] = new("Minigame_NVZN_WaveReached", Policy.Highest),
        ["Stat_Minigame_Poker_TotalBenefits"] = new("Minigame_Poker_CashDelta", Policy.Total),
        ["Stat_Pills_Alone_HighScore"] = new("Pills_Alone_HighScore", Policy.Highest),
        ["Stat_Pills_Bouncing_HighScore"] = new("Pills_Bouncing_Track_HighScore", Policy.Highest, "Pills_Bouncing_Track_MissionID"),
        ["Stat_Pills_Madness_HighScore"] = new("Pills_Madness_HighScore", Policy.Highest),
        ["Stat_Pills_People_HighScore"] = new("Pills_People_HighScore", Policy.Highest),
        ["Stat_Pills_Spider_HighScore"] = new("Pills_Spider_HighScore", Policy.Highest)
    };

    private static string Field(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var value))
            return null;
        return value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString() : null;
    }

    public static async Task RecordEvents(MainDbContext db, uint playerId, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("events", out var events) ||
            events.ValueKind != JsonValueKind.Array) return;

        body.TryGetProperty("info", out var info);
        var session = Field(info, "sessionId");
        var samples = new Dictionary<string, LeaderboardSample>();
        var now = DateTime.UtcNow;
        foreach (var item in events.EnumerateArray())
        {
            string name = Field(item, "type");
            if (name == null) continue;
            if (name.StartsWith("custom.", StringComparison.Ordinal)) name = name[7..];
            if (name is Hacking or Tailing or Racing or Decryption or Companion) continue;
            if (!Stats.TryGetValue(name, out var stat) || !item.TryGetProperty("obj", out var obj)) continue;
            var raw = Field(obj, stat.Operand) ?? Field(obj, "value") ?? Field(obj, "Value");
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) continue;
            if (stat.Policy != Policy.Total && value < 0) continue;
            if (stat.Policy == Policy.Lowest && value == 0 && stat.Operand != "Driving_Job_Damage") continue;
            if (stat.Context != null)
            {
                var context = Field(obj, stat.Context) ?? Field(obj, "context");
                if (!ulong.TryParse(context, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)) continue;
                name += ":" + id.ToString(CultureInfo.InvariantCulture);
            }

            var created = Field(item, "createdDate");
            var sequence = Field(item, "seqId");
            var recorded = now;
            if (DateTimeOffset.TryParse(created, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
                && date.UtcDateTime <= now && date.Year >= 2012)
                recorded = date.UtcDateTime;
            var identity = sequence == null && created == null ? item.GetRawText() : $"{session}|{sequence}|{created}|{name}";
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
            samples.TryAdd(key, new LeaderboardSample
            {
                PlayerId = playerId, EventKey = key, Board = name, Value = value, RecordedAt = recorded
            });
        }

        if (samples.Count == 0) return;
        for (int attempt = 0; ; ++attempt)
        {
            var keys = samples.Keys.ToArray();
            var existing = await db.LeaderboardSamples.Where(s => s.PlayerId == playerId && keys.Contains(s.EventKey))
                .Select(s => s.EventKey).ToListAsync();
            foreach (var key in existing) samples.Remove(key);
            if (samples.Count == 0) return;
            db.LeaderboardSamples.AddRange(samples.Values);
            try
            {
                await db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException) when (attempt == 0)
            {
                foreach (var sample in samples.Values) db.Entry(sample).State = EntityState.Detached;
            }
        }
    }

    private static LeaderboardEntry Entry(Guid profile, uint rank = uint.MaxValue, int score = 0) =>
        new() { PID = new qUUID(profile.ToByteArray()), Rank = rank, Score = score };

    public static LeaderboardOverviewResult Overview(MainDbContext db, uint playerId, string board,
        uint scope, int? estimate, IEnumerable<qUUID> profiles)
    {
        var result = new LeaderboardOverviewResult
        {
            TopEntries = new(), UserPositions = new(), EstimatedUserPosition = Entry(Guid.Empty)
        };
        var player = db.Users.Where(u => u.Id == playerId).Select(u => (Guid?)u.Guid).SingleOrDefault();
        if (!player.HasValue) return result;
        var ids = profiles.Select(p => new Guid(p.Bytes)).Distinct().ToArray();
        var selected = ids.ToHashSet();
        var positions = new Dictionary<Guid, LeaderboardEntry>();
        var descending = true;
        var ranked = db.Users.Where(u => u.GuestKeyHash == null);
        var scores = ranked.Select(u => new { PlayerId = u.Id, u.Guid, Score = (long)u.NotorietyPoints });
        if (board != Notoriety || scope != 0)
        {
            if (string.IsNullOrEmpty(board) || !Stats.TryGetValue(board.Split(':', 2)[0], out var stat) || scope > 3)
                return result;
            var today = DateTime.UtcNow.Date;
            var start = scope switch
            {
                1 => today,
                2 => today.AddDays(-((int)today.DayOfWeek + 6) % 7),
                3 => new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc),
                _ => DateTime.UnixEpoch
            };
            var groups = db.LeaderboardSamples.Where(x => x.Board == board && x.RecordedAt >= start)
                .GroupBy(x => x.PlayerId);
            descending = stat.Policy != Policy.Lowest;
            var totals = stat.Policy switch
            {
                Policy.Lowest => groups.Select(g => new { PlayerId = g.Key, Score = g.Min(x => (long)x.Value) }),
                Policy.Highest => groups.Select(g => new { PlayerId = g.Key, Score = g.Max(x => (long)x.Value) }),
                _ => groups.Select(g => new { PlayerId = g.Key, Score = g.Sum(x => (long)x.Value) })
            };
            scores = from t in totals join user in ranked on t.PlayerId equals user.Id
                     select new { t.PlayerId, user.Guid, t.Score };
        }

        var ordered = descending ? scores.OrderByDescending(s => s.Score) : scores.OrderBy(s => s.Score);
        long? previous = null;
        uint rank = 0, ahead = 0;
        foreach (var row in ordered.ThenBy(s => s.PlayerId))
        {
            if (previous != row.Score) rank = result.TotalPlayers;
            previous = row.Score;
            if (result.TotalPlayers < 5 || selected.Contains(row.Guid) || row.Guid == player)
            {
                var entry = Entry(row.Guid, rank, (int)Math.Clamp(row.Score, int.MinValue, int.MaxValue));
                if (result.TotalPlayers < 5) result.TopEntries.Add(entry);
                if (selected.Contains(row.Guid)) positions[row.Guid] = entry;
                if (row.Guid == player) result.EstimatedUserPosition = entry;
            }
            if (estimate.HasValue && row.Guid != player &&
                (descending ? row.Score > estimate.Value : row.Score < estimate.Value)) ++ahead;
            ++result.TotalPlayers;
        }
        if (estimate.HasValue && estimate.Value != -1 && ranked.Any(u => u.Id == playerId))
            result.EstimatedUserPosition = Entry(player.Value, ahead, estimate.Value);
        else if (result.EstimatedUserPosition.Rank == uint.MaxValue)
            result.EstimatedUserPosition = Entry(player.Value);
        foreach (var id in ids)
            result.UserPositions.Add(positions.TryGetValue(id, out var entry) ? entry : Entry(id));
        return result;
    }
}
