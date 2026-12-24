using System;
using System.Linq;
using System.Threading.Tasks;
using Alcatraz.Context;
using Microsoft.EntityFrameworkCore;
using QNetZ;

namespace Alcatraz.GameServices.Companion
{
    public static class CompanionAuth
    {
        // "Ubi_v1 t=<ticket>" -> the player's profile id, or null.
        public static async Task<string> GetProfileIdAsync(MainDbContext dbContext, string authorization)
        {
            int start = authorization?.IndexOf("t=", StringComparison.Ordinal) ?? -1;
            if (start < 0) return null;

            var ticket = authorization[(start + 2)..].Trim();
            var guests = QConfiguration.Instance.AllowGuestAccounts;
            var id = await dbContext.SessionTokens
                .Where(x => x.Id == ticket && (guests || x.User.GuestKeyHash == null))
                .Select(x => (Guid?)x.User.Guid)
                .FirstOrDefaultAsync();
            return id?.ToString();
        }
    }
}
