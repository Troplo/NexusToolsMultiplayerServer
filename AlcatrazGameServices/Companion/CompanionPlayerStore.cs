using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Alcatraz.Context;
using Alcatraz.Context.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alcatraz.GameServices.Companion
{
    // Property names are the app's record keys.
    public class CompanionPlayer
    {
        public Dictionary<string, int> prog { get; set; } = Zeros("xp lvl skpt ptlv inlv sulv swlv cclv chlv scor votd");
        public Dictionary<string, int> achv { get; set; } = CompanionRules.AchievementGoals.Keys.ToDictionary(x => x, _ => 0);
        public List<CompanionContact> contacts { get; set; } = new();
        public int lastWinDay { get; set; }
        public int winsThatDay { get; set; }
        public int winDayStreak { get; set; }

        private static Dictionary<string, int> Zeros(string keys) => keys.Split(' ').ToDictionary(x => x, _ => 0);
    }

    public class CompanionContact
    {
        public int rmfr { get; set; }
        public int ctdl { get; set; }
        public string csid { get; set; } = ""; // profile id
    }

    // Kept as JSON in the CompanionProgress table; deleting the account deletes it too.
    public static class CompanionPlayerStore
    {
        // One change at a time, so two requests of the same player can't overwrite each other.
        private static readonly SemaphoreSlim Lock = new(1, 1);

        public static async Task<object> UpdateAsync(MainDbContext dbContext, string profileId, Func<CompanionPlayer, object> action)
        {
            var guid = Guid.Parse(profileId);
            var playerId = await dbContext.Users.Where(x => x.Guid == guid).Select(x => x.Id).FirstAsync();

            await Lock.WaitAsync();
            try
            {
                var row = await dbContext.CompanionProgress.FindAsync(playerId);
                var player = row == null ? new CompanionPlayer { prog = { ["lvl"] = 1 } } : JsonSerializer.Deserialize<CompanionPlayer>(row.DataJSON);

                var result = action(player);

                if (row == null) dbContext.CompanionProgress.Add(row = new CompanionProgress { PlayerId = playerId });
                row.DataJSON = JsonSerializer.Serialize(player);
                await dbContext.SaveChangesAsync(); // writes nothing when the JSON is the same
                return result;
            }
            finally
            {
                Lock.Release();
            }
        }
    }
}
