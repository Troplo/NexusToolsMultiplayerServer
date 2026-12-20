using Alcatraz.Context;
using Alcatraz.Context.Entities;
using DSFServices.DDL.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Alcatraz.GameServices.Services;

internal static class GuestProgress
{
    // Runs inside the same transaction that consumes the guest credential.
    public static async Task MergeAsync(MainDbContext db, uint source, uint destination)
    {
        var guest = await db.Users.AsNoTracking().SingleAsync(u => u.Id == source);
        var target = await db.Users.SingleAsync(u => u.Id == destination && u.GuestKeyHash == null);
        await db.Entry(target).ReloadAsync();
        target.NotorietyPoints = (int)Math.Min(int.MaxValue, (long)target.NotorietyPoints + guest.NotorietyPoints);
        target.RewardFlags |= guest.RewardFlags;
        target.LastUpdateTime = DateTime.UtcNow;
        if (guest.LastPlayTime > target.LastPlayTime) target.LastPlayTime = guest.LastPlayTime;

        // Keep timestamps, contexts and individual samples so each leaderboard
        // still calculates its own totals, best times and date windows.
        var samples = await db.LeaderboardSamples.AsNoTracking().Where(s => s.PlayerId == source).ToListAsync();
        var keys = samples.Select(s => s.EventKey).ToArray();
        var collisions = await db.LeaderboardSamples.AsNoTracking()
            .Where(s => s.PlayerId == destination && keys.Contains(s.EventKey))
            .ToDictionaryAsync(s => s.EventKey);
        foreach (var sample in samples)
        {
            if (collisions.TryGetValue(sample.EventKey, out var existing))
            {
                if (existing.Board == sample.Board && existing.Value == sample.Value &&
                    existing.RecordedAt == sample.RecordedAt) continue;
                sample.EventKey = Guid.NewGuid().ToString("N");
            }
            sample.PlayerId = destination;
            db.LeaderboardSamples.Add(sample);
        }

        var boards = await db.PlayerStatisticBoards.AsNoTracking().Include(b => b.Values)
            .Where(b => b.PlayerId == source).ToListAsync();
        if (boards.Count == 0) return;
        // SQLite cannot auto-increment the original MySQL int/unsigned keys.
        // The guest claim already holds the SQLite write lock.
        var sqlite = db.Database.IsSqlite();
        uint lastBoard = sqlite ? await db.PlayerStatisticBoards.MaxAsync(b => (uint?)b.Id) ?? 0 : 0;
        int lastValue = sqlite ? await db.PlayerStatisticBoardValues.MaxAsync(v => (int?)v.Id) ?? 0 : 0;
        var targets = await db.PlayerStatisticBoards.Include(b => b.Values)
            .Where(b => b.PlayerId == destination).ToListAsync();
        foreach (var board in boards)
        {
            var merged = targets.FirstOrDefault(b => b.BoardId == board.BoardId);
            if (merged == null)
            {
                merged = new PlayerStatisticsBoard
                {
                    Id = sqlite ? checked(++lastBoard) : 0,
                    PlayerId = destination, BoardId = board.BoardId, Values = new List<PlayerStatisticsBoardValue>()
                };
                targets.Add(merged);
                db.PlayerStatisticBoards.Add(merged);
            }
            foreach (var value in board.Values)
            {
                var current = merged.Values.FirstOrDefault(v => v.PropertyId == value.PropertyId);
                if (current == null)
                {
                    merged.Values.Add(new PlayerStatisticsBoardValue
                    {
                        Id = sqlite ? checked(++lastValue) : 0,
                        PropertyId = value.PropertyId, RankingCriterionIndex = value.RankingCriterionIndex,
                        ValueJSON = value.ValueJSON, SliceScoreJSON = value.SliceScoreJSON,
                        ScoreLostForNextSliceJSON = value.ScoreLostForNextSliceJSON
                    });
                    continue;
                }
                var stat = SeedStatistics.AllStatisticDescriptions.FirstOrDefault(s =>
                    s.statBoard == board.BoardId && s.statInBoardId == value.PropertyId);
                var combined = JsonSerializer.Deserialize<StatisticValueVariant>(current.ValueJSON);
                var incoming = JsonSerializer.Deserialize<StatisticValueVariant>(value.ValueJSON);
                Combine(combined, incoming, stat);
                current.ValueJSON = JsonSerializer.Serialize(combined);
            }
            merged.Score += board.Score;
            merged.LastUpdate = DateTime.UtcNow;
        }
    }

    private static void Combine(StatisticValueVariant current, StatisticValueVariant incoming, StatisticDesc stat)
    {
        if (current.typeValue != incoming.typeValue) throw new InvalidOperationException("Incompatible statistic types.");
        if (stat?.statWritePolicy == StatisticPolicy.ReplaceIfMin)
        {
            if (current.GetAsFloat() == 0) current.Assign(incoming);
            else if (incoming.GetAsFloat() != 0) current.ReplaceIfMin(incoming);
            return;
        }
        if (stat?.statWritePolicy == StatisticPolicy.ReplaceIfMax)
        {
            current.ReplaceIfMax(incoming);
            return;
        }
        // The legacy write policy Overwrite stores absolute counters.
        var name = stat?.statName ?? "";
        if (name == "Icon" || name.EndsWith(" Rank") || name.Contains("Average") || name.Contains("MostPlayed"))
        {
            if (current.GetAsFloat() == 0) current.Assign(incoming);
            return;
        }
        if (name == "MP_LEVEL" || name.Contains("Percentage"))
        {
            current.ReplaceIfMax(incoming);
            return;
        }
        switch ((VariantType)current.typeValue)
        {
            case VariantType.int32:
                current.valueInt32 = name.EndsWith("Flags") ? current.valueInt32 | incoming.valueInt32 :
                    (int)Math.Clamp((long)current.valueInt32 + incoming.valueInt32, int.MinValue, int.MaxValue);
                break;
            case VariantType.int64:
                current.valueInt64 = (long)Math.Clamp((decimal)current.valueInt64 + incoming.valueInt64, long.MinValue, long.MaxValue);
                break;
            case VariantType.String:
                if (string.IsNullOrEmpty(current.valueString)) current.Assign(incoming);
                break;
            default:
                current.Add(incoming);
                break;
        }
    }
}
