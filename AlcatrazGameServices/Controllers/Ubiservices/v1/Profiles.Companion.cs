using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Alcatraz.Context.Entities;
using Alcatraz.DTO.Models;
using Alcatraz.GameServices.Companion;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Alcatraz.GameServices.Controllers.Ubiservices.V1
{
    // The parts of the profile service only ctOS Mobile uses.
    public partial class ProfilesController
    {
        // The app signs in with "Basic <email:password>". Gives back the Authorization of a new ticket, or null, and a
        // token to remember the login by when the app asked for one.
        private async Task<(string Authorization, string RememberToken)> SignInWithPassword(string authorization)
        {
            var decoded = new byte[authorization.Length];
            if (!Convert.TryFromBase64String(authorization["Basic ".Length..].Trim(), decoded, out int length)) return default;
            var parts = Encoding.UTF8.GetString(decoded, 0, length).Split(':', 2);
            if (parts.Length != 2) return default;

            var user = userService.Authenticate(new AuthenticateRequest { Email = parts[0].Trim(), Password = parts[1] });
            if (user == null) return default;

            var rememberToken = Request.Headers.ContainsKey(RememberedLogins.Header) ? await RememberedLogins.CreateAsync(dbContext, user.Id) : null;
            return (await CreateTicket(user.Id), rememberToken);
        }

        private async Task<(string Authorization, string RememberToken)> SignInRemembered(string authorization)
        {
            var token = authorization[RememberedLogins.Scheme.Length..].Trim();
            var login = await RememberedLogins.FindAsync(dbContext, token);
            if (login == null) return default;

            login.LastUsedAt = DateTime.UtcNow;
            return (await CreateTicket(login.UserId), token);
        }

        private async Task<string> CreateTicket(uint userId)
        {
            var ticket = new SessionToken { Id = Guid.NewGuid().ToString(), UserId = userId, CreatedAt = DateTime.UtcNow };
            dbContext.SessionTokens.Add(ticket);
            await dbContext.SaveChangesAsync();
            return $"Ubi_v1 t={ticket.Id}";
        }

        // The app only says "Invalid email or password." for error 3; anything else looks like an outage to it.
        private IActionResult InvalidCredentials() => Unauthorized(new
        {
            errorCode = 3,
            httpCode = 401,
            errorContext = "Shipyard.Profiles.Services",
            message = "Invalid credentials.",
            environment = "prod",
            transactionTime = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            transactionId = Guid.NewGuid()
        });

        [HttpDelete("sessions")]
        public IActionResult DeleteSession() => Ok();

        private async Task<IActionResult> GetProfilesByName(string nameOnPlatform)
        {
            var names = Split(nameOnPlatform);
            var profiles = await dbContext.Users.Where(x => names.Contains(x.PlayerNickName))
                .Select(x => new { profileId = x.Guid, userId = x.Guid, platformType = "uplay", idOnPlatform = x.Guid, nameOnPlatform = x.PlayerNickName })
                .ToListAsync();
            return profiles.Count > 0 ? Ok(new { profiles }) : NotFound();
        }

        [HttpGet("connections")]
        public async Task<IActionResult> GetConnections([FromQuery] string profileIds, [FromQuery] string applications)
        {
            if (await GetPlayerId() == null) return Unauthorized();
            var connections = CompanionConnections.Find(Split(profileIds).Take(100), Split(applications));
            return Ok(new { connections = connections.Select(x => x.ToJson()) });
        }

        [HttpGet("{profileId:guid}/connections")]
        public async Task<IActionResult> GetOwnConnections(Guid profileId)
        {
            if (await GetPlayerId(profileId) == null) return Unauthorized();
            return Ok(new { connections = CompanionConnections.Find([profileId.ToString()]).Select(x => x.ToJson()) });
        }

        [HttpPut("{profileId:guid}/connections/{connectionId}")]
        public async Task<IActionResult> UpdateConnection(Guid profileId, string connectionId, [FromBody] JsonObject body)
        {
            if (await GetPlayerId(profileId) == null) return Unauthorized();
            var connection = CompanionConnections.Get(connectionId);
            if (connection == null || connection.ProfileId != profileId.ToString()) return NotFound();

            connection.Obj = body["obj"]?.DeepClone() ?? new JsonObject();
            connection.Modified = DateTime.UtcNow;
            return Ok(connection.ToJson());
        }

        private static string[] Split(string values) =>
            (values ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
