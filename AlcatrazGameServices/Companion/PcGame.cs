using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Alcatraz.Context.Entities;
using DSFServices;
using DSFServices.DDL.Models;
using DSFServices.Services;
using QNetZ;
using RDVServices;

namespace Alcatraz.GameServices.Companion
{
    // The Watch_Dogs PC side of a ctOS Mobile match. The game sends to the phone over HTTP but only listens on
    // RendezVous, so everything for it goes out as notifications.
    public static class PcGame
    {
        private static readonly ConcurrentDictionary<Guid, uint> Pids = new();
        private static readonly Dictionary<uint, uint> HostSessions = new(); // PID -> session of its last mobile match

        public static QClient FindClient(string profileId)
        {
            if (!Guid.TryParse(profileId, out var guid)) return null;
            if (!Pids.TryGetValue(guid, out var pid))
            {
                using var db = DBHelper.GetDbContext();
                pid = db.Users.Where(x => x.Guid == guid).Select(x => x.Id).FirstOrDefault();
                if (pid == 0) return null;
                Pids[guid] = pid;
            }

            var client = NetworkPlayers.GetPlayerInfoByPID(pid)?.Client;
            if (client == null || client.State == QClient.StateType.Dropped) return null;
            return client.TimeSinceLastPacket < Constants.ClientTimeoutSeconds ? client : null;
        }

        public static bool Relay(string profileId, string fromProfileId, string messageType, string message)
        {
            var client = FindClient(profileId);
            if (client == null || !Guid.TryParse(fromProfileId, out var from)) return false;

            // The game reads the sender's id from the first four fields of the event, with the last eight bytes
            // as little-endian pairs.
            var id = from.ToByteArray();
            for (int i = 8; i < 16; i += 2) (id[i], id[i + 1]) = (id[i + 1], id[i]);

            NotificationQueue.AddNotification(new NotificationEvent
            {
                m_pidSource = BitConverter.ToUInt32(id, 0),
                m_uiType = BitConverter.ToUInt32(id, 4),
                m_uiParam1 = BitConverter.ToUInt32(id, 8),
                m_uiParam2 = BitConverter.ToUInt32(id, 12),
                m_strParam = JsonSerializer.Serialize(new
                {
                    facility = "Messaging",
                    code = 0,
                    @params = new { messageType, message },
                }),
            }, client, 0);
            return true;
        }

        // Takes the first PC player who is offering a ctOS Mobile challenge out of the matchmaking queue.
        // Someone's own phone is never matched with their own game.
        public static User TakeChallenger(string phoneProfileId)
        {
            foreach (var request in MatchMakingManager.QueueSnapshot().Where(x => x.Data?.companion_high_priority == true))
            {
                var user = DBHelper.GetUserByPID(request.PID);
                if (user == null || string.Equals(user.Guid.ToString(), phoneProfileId, StringComparison.OrdinalIgnoreCase)) continue;
                if (!MatchMakingManager.RemoveRequest(request)) continue;

                SendMatch(request, phoneProfileId);
                return user;
            }
            return null;
        }

        // To the game this is an ordinary invasion with itself as the host.
        private static void SendMatch(MatchMakingRequest request, string phoneProfileId)
        {
            var session = new GameSessionData();
            lock (MatchMakingManager.SessionLock)
            {
                session.Id = session.GenerateId();
                session.HostPID = request.PID;
                session.TypeID = 1;
                session.GameMode = (GameMode)request.Data.game_mode;
                session.Attributes[(uint)GameSessionAttributeType.PublicSlots] = 8;
                session.Attributes[(uint)GameSessionAttributeType.PrivateSlots] = 8;
                session.Attributes[(uint)GameSessionAttributeType.FilledPublicSlots] = 1;
                session.Attributes[(uint)GameSessionAttributeType.FilledPrivateSlots] = 0;
                session.Attributes[(uint)GameSessionAttributeType.GameMode] = (uint)session.GameMode;
                session.PublicParticipants.Add(request.PID);

                if (HostSessions.TryGetValue(request.PID, out var previous))
                    GameSessions.SessionList.RemoveAll(x => x.Id == previous);
                HostSessions[request.PID] = session.Id;
                GameSessions.SessionList.Add(session);
            }

            var result = new MatchResultData
            {
                mission_id = request.Data.mission_id,
                bounty_level = request.Data.bounty_level,
                xp = request.Data.xp,
                host_request_id = (uint)request.RequestId,
                assignation_id = (uint)request.RequestId,
                sub_mission_id = request.Data.sub_mission_id,
                session_id = session.Id.ToString(),
                host_profile_id = phoneProfileId,
                notoriety = request.Data.notoriety,
                role = 0,
                request_id = (uint)request.RequestId,
                group_id = 250231,
                hack_defense = request.Data.hack_defense
            };
            NotificationQueue.AddNotification(new NotificationEvent
            {
                m_strParam = JsonSerializer.Serialize(new
                {
                    code = 0,
                    @params = new { json_result = JsonSerializer.Serialize(result) },
                    facility = "ServerMatchMaking"
                })
            }, request.Client, 500);
        }
    }
}
