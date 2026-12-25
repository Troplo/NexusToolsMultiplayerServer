using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using QNetZ;

namespace Alcatraz.GameServices.Companion
{
    public class CompanionConnection
    {
        public string Id { get; init; }
        public string ProfileId { get; init; }
        public string ApplicationId { get; init; }
        public WebSocket Socket { get; init; } // null for a PC game, which is reached over RendezVous
        public DateTime Created { get; } = DateTime.UtcNow;
        public DateTime Modified { get; set; } = DateTime.UtcNow;
        public JsonNode Obj { get; set; } = new JsonObject();
        public SemaphoreSlim SendLock { get; } = new(1, 1);

        public bool IsPc => Socket == null;
        public bool IsOnline => IsPc ? PcGame.FindClient(ProfileId) != null : Socket.State == WebSocketState.Open;

        public object ToJson() => new
        {
            connectionId = Id,
            profileId = ProfileId,
            applicationId = ApplicationId,
            contactUrl = $"{QConfiguration.Instance.CompanionHttpBase}/v1/companion/inbox/{Id}",
            contactProtocol = "HTTP Post",
            createdDate = Created.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            lastModifiedDate = Modified.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            obj = Obj,
            // The app looks for these exact names and ignores an opponent without them.
            messageTypes = new[] { "CBLink", "RQLink", "CompanionPayload" },
        };
    }

    // Who is connected, and how to send them a message. Phones keep a WebSocket open. PC players show up here
    // while they are in the game, so a phone can see its contacts online and challenge them.
    public static class CompanionConnections
    {
        public const string AndroidAppId = "c6de8e9b-9b75-4e8a-b9dd-325e8c5a721e";
        public const string IosAppId = "0179db0a-7c69-4cf1-9473-9463a376f620";
        private const string PcAppId = "3dd17d3d-aa58-417e-a23c-6c527b8239e4"; // anything but the app's own ids

        private static readonly ConcurrentDictionary<string, CompanionConnection> Connections = new();

        public static bool IsCompanionApp(string applicationId) =>
            string.Equals(applicationId, AndroidAppId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(applicationId, IosAppId, StringComparison.OrdinalIgnoreCase);

        public static CompanionConnection AddPhone(string profileId, string applicationId, WebSocket socket)
        {
            if (string.IsNullOrEmpty(applicationId)) applicationId = AndroidAppId;
            var connection = new CompanionConnection
            {
                Id = ConnectionId(profileId, applicationId),
                ProfileId = profileId,
                ApplicationId = applicationId,
                Socket = socket,
            };
            Connections[connection.Id] = connection;
            QLog.WriteLine(1, $"[Companion] {profileId} connected");
            return connection;
        }

        public static void Remove(CompanionConnection connection)
        {
            // After a reconnect the id already belongs to the new socket, so only remove this exact one.
            if (Connections.TryRemove(new KeyValuePair<string, CompanionConnection>(connection.Id, connection)))
                QLog.WriteLine(1, $"[Companion] {connection.ProfileId} disconnected");
        }

        public static CompanionConnection Get(string id) => Connections.GetValueOrDefault(id);

        public static CompanionConnection GetPhone(string profileId) =>
            Connections.Values.FirstOrDefault(c => !c.IsPc && c.ProfileId == profileId && c.IsOnline);

        public static List<CompanionConnection> Find(IEnumerable<string> profileIds, ICollection<string> applicationIds = null)
        {
            var ids = profileIds.Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids)
            {
                if (PcGame.FindClient(id) == null) continue;
                var connectionId = ConnectionId(id, PcAppId);
                Connections.TryAdd(connectionId, new CompanionConnection { Id = connectionId, ProfileId = id, ApplicationId = PcAppId });
            }

            return Connections.Values
                .Where(c => ids.Contains(c.ProfileId) && c.IsOnline)
                .Where(c => applicationIds == null || applicationIds.Count == 0 || applicationIds.Contains(c.ApplicationId))
                .ToList();
        }

        // The PC game remembers a phone's address, so the id has to survive reconnects and server restarts.
        private static string ConnectionId(string profileId, string applicationId)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{profileId}|{applicationId}".ToLowerInvariant()));
            return new Guid(hash.AsSpan(0, 16)).ToString();
        }

        public static async Task<bool> SendAsync(CompanionConnection target, string fromProfileId, string fromApplicationId, string messageType, string message)
        {
            QLog.WriteLine(5, $"[Companion] {fromProfileId} -> {target.ProfileId}: {messageType} {message}");
            if (target.IsPc) return PcGame.Relay(target.ProfileId, fromProfileId, messageType, message);

            var frame = JsonSerializer.SerializeToUtf8Bytes(new
            {
                sourceProfileId = fromProfileId,
                sourceApplicationId = fromApplicationId,
                datePosted = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                responseUrl = "",
                responseProtocol = "",
                messageType,
                message,
            });

            await target.SendLock.WaitAsync();
            try
            {
                if (!target.IsOnline) return false;
                await target.Socket.SendAsync(frame, WebSocketMessageType.Text, true, CancellationToken.None);
                return true;
            }
            catch (WebSocketException)
            {
                return false;
            }
            finally
            {
                target.SendLock.Release();
            }
        }

        public static Task<bool> SendReadyToPlayAsync(CompanionConnection phone, string pcProfileId, int ticketId) =>
            SendAsync(phone, pcProfileId, PcAppId, "CBReadyToPlay", JsonSerializer.Serialize(new { id = ticketId }));
    }
}
