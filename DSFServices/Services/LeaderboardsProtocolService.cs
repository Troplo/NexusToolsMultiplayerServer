using System;
using Microsoft.EntityFrameworkCore;
using RDVServices;
using DSFServices.DDL.Models;
using Newtonsoft.Json;
using System.Linq;
using DSFServices.DDL.Models.Leaderboard;
using System.Collections.Generic;
using QNetZ;
using QNetZ.Attributes;
using QNetZ.Interfaces;
using QNetZ.DDL;

namespace DSFServices.Services
{
    [RMCService(RMCProtocolId.NexusOnly, Name = "LeaderboardsProtocol")]
    public class LeaderboardsService : RMCServiceBase
    {
        private RMCResult GetOverview(string statName, uint scope, int? estimate, List<qUUID> userIds)
        {
            using var db = DBHelper.GetDbContext();
            var overview = LeaderboardStore.Overview(db, Context.Client.PlayerInfo.PID, statName, scope, estimate, userIds);
            QLog.WriteLine(1, $"[Leaderboards] {statName} scope={scope}, players={overview.TotalPlayers}, requested={userIds.Count}");
            return Result(overview);
        }

        [RMCMethod(0, Name = "GetLeaderboardOverviewWithEstimatedUserPositionAndDefaultSorting_V2")]
        public RMCResult GetLeaderboardOverviewWithEstimatedUserPositionAndDefaultSorting_V2(
            string statName, uint scope, int estimate, List<qUUID> userIds) =>
            GetOverview(statName, scope, estimate, userIds);

        [RMCMethod(3, Name = "GetLeaderboardOverviewWithDefaultSorting_V2")]
        public RMCResult GetLeaderboardOverviewWithDefaultSorting_V2(string statName, uint scope, List<qUUID> userIds) =>
            GetOverview(statName, scope, null, userIds);

        [RMCMethod(4, Name = "GetLeaderboardOverviewWithEstimatedUserPositionAndDefaultSorting_V1")]
        public RMCResult GetLeaderboardOverviewWithEstimatedUserPositionAndDefaultSorting_V1(
            string statName, uint scope, int estimate, List<qUUID> userIds) =>
            GetOverview(statName, scope, estimate, userIds);

        [RMCMethod(5, Name = "GetLeaderboardOverviewWithDefaultSorting_V1")]
        public RMCResult GetLeaderboardOverviewWithDefaultSorting_V1(string statName, uint scope, List<qUUID> userIds) =>
            GetOverview(statName, scope, null, userIds);

        [RMCMethod(6, Name = "GetNotorietyForPlayer_V1")]
        public RMCResult GetNotorietyForPlayer_V1(qUUID profileId)
        {
            using var db = DBHelper.GetDbContext();
            var guid = new Guid(profileId.Bytes);
            var profile = db.Users.Where(u => u.Guid == guid).Select(u => new { u.NotorietyPoints, Guest = u.GuestKeyHash != null }).SingleOrDefault();
            return Result(new LeaderboardEntry
            {
                Rank = profile != null && !profile.Guest ? (uint)db.Users.Count(u => u.GuestKeyHash == null && u.NotorietyPoints > profile.NotorietyPoints) : uint.MaxValue,
                PID = profileId,
                Score = profile?.NotorietyPoints ?? 0
            });
        }

        [RMCMethod(1, Name = "ScoringSessionStart_V1")]
        public RMCResult ScoringSessionStart_V1(string sessionId, List<qUUID> participants)
        {
            var player = Context.Client.PlayerInfo;
            if (player != null && !string.IsNullOrEmpty(sessionId))
                player.GameData().ScoringSession = (sessionId, participants.Select(p => new Guid(p.Bytes)).ToHashSet());
            QLog.WriteLine(1, $"[Leaderboards] ScoringSessionStart_V1 called for session '{sessionId}' with {participants.Count} participants.");
            return Error(0);
        }

        [RMCMethod(2, Name = "ScoringSessionFinish_V1")]
        public RMCResult ScoringSessionFinish_V1(PlayerSessionInformation sessionInformation)
        {
            if (sessionInformation == null)
                return Error(0);

            var scores = sessionInformation.Scores ?? new List<PlayerSessionScore>();
            QLog.WriteLine(1, $"[Leaderboards] Session '{sessionInformation.SessionId}' missionType={sessionInformation.MissionType} finished with {scores.Count} scores.");

            var player = Context.Client.PlayerInfo;
            if (player != null && player.GameData().ScoringSession is { } start && start.Id == sessionInformation.SessionId &&
                Guid.TryParse(player.AccountId, out var profileId) && start.Participants.Contains(profileId))
            {
                var own = scores.FirstOrDefault(s => new Guid(s.PlayerId.Bytes) == profileId);
                if (own != null && own.NotorietyDelta is >= -800 and <= 800 && own.InitialNotoriety >= 0)
                {
                    try
                    {
                        using var db = DBHelper.GetDbContext();
                        LeaderboardStore.RecordScore(db, player.PID, profileId, sessionInformation, own);
                        player.GameData().ScoringSession = null;
                    }
                    catch (Exception ex)
                    {
                        // The game waits for the result notification even if persistence fails.
                        QLog.WriteLine(1, $"[Leaderboards] Could not save session '{start.Id}' for PID {player.PID}: {ex.Message}");
                    }
                }
                else QLog.WriteLine(1, $"[Leaderboards] Missing or invalid local score for PID {player.PID}.");
            }
            else QLog.WriteLine(1, $"[Leaderboards] No matching scoring start or participant for PID {player?.PID}.");

            var results = scores.Select(score => new
            {
                profileId = LeaderboardStore.SwapProfileWords(new Guid(score.PlayerId.Bytes)).ToString(),
                notoriety_delta = score.NotorietyDelta
            });
            NotificationQueue.AddNotification(new NotificationEvent
            {
                m_strParam = JsonConvert.SerializeObject(new
                {
                    code = 0,
                    @params = new { json_result = JsonConvert.SerializeObject(results) },
                    facility = "Leaderboards"
                })
            }, Context.Client, 0);

            return Error(0);
        }
    }
}