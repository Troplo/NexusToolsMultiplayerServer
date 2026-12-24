using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using QNetZ;

namespace Alcatraz.GameServices.Companion
{
    // Quick Match. The app renews its ticket every 30 seconds while it searches, which is too slow to catch a PC
    // player who only waits for a moment, so the queue is checked in between as well.
    public static class CompanionMatchmaking
    {
        private static readonly TimeSpan TicketLifetime = TimeSpan.FromSeconds(75);
        private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan LateTicket = TimeSpan.FromSeconds(20);

        private class Search
        {
            public int TicketId;
            public DateTime Renewed = DateTime.UtcNow;
        }

        private static readonly ConcurrentDictionary<string, Search> Searches = new();
        private static readonly ConcurrentDictionary<string, DateTime> LastMatches = new();

        public static void Start(string profileId, int ticketId, bool isNew)
        {
            if (!isNew)
            {
                // The app may still renew the ticket once after it was matched.
                if (LastMatches.TryGetValue(profileId, out var matched) && DateTime.UtcNow - matched < LateTicket) return;
                if (Searches.TryGetValue(profileId, out var running))
                {
                    running.TicketId = ticketId;
                    running.Renewed = DateTime.UtcNow;
                    return;
                }
            }

            var search = new Search { TicketId = ticketId };
            Searches[profileId] = search;
            _ = RunAsync(profileId, search);
        }

        public static void Cancel(string profileId) => Searches.TryRemove(profileId, out _);

        private static async Task RunAsync(string profileId, Search search)
        {
            try
            {
                while (Searches.TryGetValue(profileId, out var current) && current == search && DateTime.UtcNow - search.Renewed < TicketLifetime)
                {
                    if (await TryMatchAsync(profileId, search)) return;
                    await Task.Delay(CheckInterval);
                }
            }
            catch (Exception ex)
            {
                QLog.WriteLine(1, $"[Companion] Search of {profileId} failed: {ex.Message}");
            }
            finally
            {
                Searches.TryRemove(new(profileId, search));
            }
        }

        private static async Task<bool> TryMatchAsync(string profileId, Search search)
        {
            var phone = CompanionConnections.GetPhone(profileId);
            if (phone == null) return false; // may be reconnecting

            var opponent = PcGame.TakeChallenger(profileId);
            if (opponent == null) return false;

            LastMatches[profileId] = DateTime.UtcNow;
            QLog.WriteLine(1, $"[Companion] Matched {profileId} with {opponent.PlayerNickName}");

            // The game sends a CBReadyToPlay of its own, but with its own request id, which the app does not accept.
            await Task.Delay(500);
            await CompanionConnections.SendReadyToPlayAsync(phone, opponent.Guid.ToString(), search.TicketId);
            return true;
        }
    }
}
