using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Alcatraz.Context;
using Alcatraz.Context.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alcatraz.GameServices.Companion
{
    // "Remember password" without keeping the password on the device. An app that sends the header with its password
    // sign-in gets a rememberToken back, and signs in with "Ctos_Remember <token>" from then on. Changing the
    // password forgets every device.
    public static class RememberedLogins
    {
        public const string Scheme = "Ctos_Remember ";
        public const string Header = "X-Ctos-Remember";
        private const int MaxPerUser = 10;
        private static readonly TimeSpan Lifetime = TimeSpan.FromDays(60); // since it was last used

        // The caller saves.
        public static async Task<string> CreateAsync(MainDbContext dbContext, uint userId)
        {
            var logins = await dbContext.RememberedLogins.Where(x => x.UserId == userId).OrderByDescending(x => x.LastUsedAt).ToListAsync();
            dbContext.RememberedLogins.RemoveRange(logins.Skip(MaxPerUser - 1));

            var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var login = new RememberedLogin { Id = Guid.NewGuid().ToString(), UserId = userId, SecretHash = Hash(secret), LastUsedAt = DateTime.UtcNow };
            dbContext.RememberedLogins.Add(login);
            return $"{login.Id}.{secret}";
        }

        public static async Task<RememberedLogin> FindAsync(MainDbContext dbContext, string token)
        {
            var parts = token.Split('.', 2);
            if (parts.Length != 2) return null;

            var login = await dbContext.RememberedLogins.FindAsync(parts[0]);
            if (login == null || DateTime.UtcNow - login.LastUsedAt > Lifetime) return null;
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(parts[1])), Encoding.ASCII.GetBytes(login.SecretHash)) ? login : null;
        }

        private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    }
}
