using System;
using System.Net;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Alcatraz.DTO.Helpers;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.Tasks;
using Alcatraz.Context;
using Alcatraz.DTO.Models;
using Alcatraz.DTO.Models.v20260526;
using Alcatraz.GameServices.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QNetZ;
using Alcatraz.GameServices.Helpers;

namespace Alcatraz.GameServices.Controllers.v20260526
{
    [ApiController]
    [Route("api/v{version}/auth")]
    public class AuthController : ControllerBase
    {
        private readonly IUserService _userService;
        private readonly MainDbContext _dbContext;
        
        public AuthController(IUserService userService, MainDbContext dbContext)
        {
            _userService = userService;
            _dbContext = dbContext;
        }
        
        private static string GuestPrefix(string displayName)
        {
            // Leave five bytes for #NNNN in the native 14-byte nickname.
            var prefix = new StringBuilder();
            int remaining = 9;
            foreach (var rune in (displayName ?? "").EnumerateRunes())
            {
                if (rune.Value == '#') break;
                if (!Rune.IsLetterOrDigit(rune) && rune.Value is not ('_' or '-' or '.')) continue;
                if (rune.Utf8SequenceLength > remaining) break;
                prefix.Append(rune.ToString());
                remaining -= rune.Utf8SequenceLength;
            }
            return prefix.Length == 0 ? "Guest" : prefix.ToString();
        }

        [HttpPost("guest")]
        [EnableRateLimiting("guest")]
        public async Task<IActionResult> Guest([FromBody] GuestRequest request = null)
        {
            if (!QConfiguration.Instance.AllowGuestAccounts)
                return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.USER_RegistrationsDisabled, "Guest accounts are disabled.", 403);
            if (!QConfiguration.Instance.AllowRegistrations)
                return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.USER_RegistrationsDisabled, "Registrations are disabled.", 403);

            // Gameplay tickets also pass through the engine. Keep the upgrade
            // credential separate and only return it on initial creation.
            string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            string prefix = GuestPrefix(request?.displayName);
            string nickname = null;
            for (int attempt = 0; attempt < 16; ++attempt)
            {
                string candidate = $"{prefix}#{RandomNumberGenerator.GetInt32(10000):D4}";
                if (await _dbContext.Users.AnyAsync(u => u.PlayerNickName == candidate)) continue;
                nickname = candidate;
                break;
            }
            if (nickname == null)
                return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.USER_UsernameAlreadyExists, "No guest tag available.", 409);

            var guest = new Alcatraz.Context.Entities.User
            {
                GuestKeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))),
                Email = $"guest-{Guid.NewGuid():N}@guest.invalid",
                Password = "",
                PlayerNickName = nickname,
                CreatedTime = DateTime.UtcNow
            };
            _userService.PrepareNewUser(guest);
            var ticket = new Alcatraz.Context.Entities.SessionToken
            {
                Id = Guid.NewGuid().ToString(), User = guest, CreatedAt = DateTime.UtcNow
            };
            _dbContext.SessionTokens.Add(ticket);
            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();
            return Ok(new { token = ticket.Id, guestKey = key });
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.email) || string.IsNullOrWhiteSpace(request.password))
                return BadRequest("Invalid request.");

            var res = _userService.Authenticate(
                new AuthenticateRequest
                {
                    Email = request.email,
                    Password = request.password
                });

            if (res == null)
            {
                return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.USER_InvalidCredentials, "Invalid email or password.", (int)HttpStatusCode.Unauthorized);
            }

            if (request.fromGuest != null)
                return await TransferGuest(request.fromGuest, destinationId: res.Id);

            return await IssueSession(res.Id);
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.email) ||
                string.IsNullOrWhiteSpace(request.password) || string.IsNullOrWhiteSpace(request.username))
                return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.GenericValidationError, "Ensure all fields are populated.", (int)HttpStatusCode.Unauthorized);
            
            if (request.fromGuest != null)
            {
                if (!QConfiguration.Instance.AllowRegistrations)
                    return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.USER_RegistrationsDisabled, "Registrations are disabled.", 403);
                return await TransferGuest(request.fromGuest, request);
            }

            var result = _userService.Register(new UserRegisterModel
            {
                Email = request.email,
                Password = request.password,
                PlayerNickName = request.username
            });

            if (!result.Success)
            {
                return ApiErrorHelper.CreateErrorResult(HttpContext, result.Code, result.ErrorMessage, (int)HttpStatusCode.Unauthorized);
            }
            return await IssueSession(result.PlayerId);
        }

        private async Task<IActionResult> TransferGuest(string key, RegisterRequest registration = null, uint? destinationId = null)
        {
            if (!QConfiguration.Instance.AllowGuestAccounts ||
                HttpContext.Items["User"] is not UserModel { IsGuest: true } account || key.Length != 64)
                return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.SERVER_Unauthorized, "Guest sign-in required.", 401);

            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            var owner = _dbContext.Users.Where(u => u.Id == account.Id && u.Guid == account.Guid && u.GuestKeyHash == hash);
            if (!await owner.AnyAsync())
                return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.SERVER_Unauthorized, "Invalid guest credential.", 401);

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            int changed;
            if (registration != null)
            {
                var conflict = _userService.CheckRegistration(registration.email, registration.username);
                if (conflict != null)
                    return ApiErrorHelper.CreateErrorResult(HttpContext, conflict.Code, conflict.ErrorMessage, 409);
                string password = SecurePasswordHasher.Hash($"{account.Id}-{registration.password}");
                changed = await owner.ExecuteUpdateAsync(set => set
                    .SetProperty(u => u.GuestKeyHash, (string)null)
                    .SetProperty(u => u.Email, registration.email)
                    .SetProperty(u => u.PlayerNickName, registration.username)
                    .SetProperty(u => u.Password, password)
                    .SetProperty(u => u.LastUpdateTime, DateTime.UtcNow));
            }
            else
            {
                // Keep the archived history private and consume the guest key exactly once.
                var marker = $"merged:{destinationId.Value}";
                changed = await owner.ExecuteUpdateAsync(set => set.SetProperty(u => u.GuestKeyHash, marker));
            }
            if (changed != 1)
                return ApiErrorHelper.CreateErrorResult(HttpContext, TNTMPErrorCode.SERVER_Unauthorized, "Guest already upgraded.", 409);

            if (destinationId.HasValue)
                await GuestProgress.MergeAsync(_dbContext, account.Id, destinationId.Value);
            await _dbContext.SessionTokens.Where(t => t.UserId == account.Id).ExecuteDeleteAsync();
            var response = await IssueSession(destinationId ?? account.Id, guestTransferred: true);
            await transaction.CommitAsync();
            return response;
        }

        private async Task<IActionResult> IssueSession(uint userId, bool guestTransferred = false)
        {
            var token = new Alcatraz.Context.Entities.SessionToken
            {
                Id = Guid.NewGuid().ToString(), UserId = userId, CreatedAt = DateTime.UtcNow
            };
            _dbContext.SessionTokens.Add(token);
            await _dbContext.SaveChangesAsync();
            if (guestTransferred) return Ok(new { token = token.Id, guestTransferred });
            return Ok(new SessionTokenResponse { token = token.Id });
        }
    }
}
