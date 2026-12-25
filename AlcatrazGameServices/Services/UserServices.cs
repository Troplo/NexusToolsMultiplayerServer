using Alcatraz.Context;
using Alcatraz.Context.Entities;
using Alcatraz.DTO.Helpers;
using Alcatraz.DTO.Models;
using Alcatraz.GameServices.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Text;
using Alcatraz.DTO.Models.v20260526;
using QNetZ;

namespace Alcatraz.GameServices.Services
{
	public interface IUserService
	{
		AuthenticateResponse Authenticate(AuthenticateRequest model);
		ResultModel Register(UserRegisterModel model);
		void PrepareNewUser(User account);
		ResultModel CheckRegistration(string email, string nickname);
		ResultModel Update(UserModel model);
		ResultModel ChangePassword(Guid userId, string newPassword);
		ResultModel ResetPassword(Guid userId);
		ResultModel Delete(Guid userId);

		IEnumerable<UserModel> GetAll();
		UserModel GetById(uint id);
		UserModel GetByIdGuid(Guid id);

		public IEnumerable<Claim> GetUserClaims(UserModel user);
		string GenerateJwtToken(UserModel userModel);
		public int UpdateNotoriety(Guid userId, int points, int clientDelta, uint gameSessionId, int gamemode, uint missionId = 0, Guid requestId = default);
		public MarketplaceTokenResponse CreateMarketplaceJwt(Guid userId);
	}

	public class UserService : IUserService
	{
		// users hardcoded for simplicity, store in a db with hashed passwords in production applications
		private readonly AppSettings _appSettings;
		private readonly MainDbContext _dbContext;

		public UserService(IOptions<AppSettings> appSettings, MainDbContext dbContext)
		{
			_appSettings = appSettings.Value;
			_dbContext = dbContext;
		}

		public AuthenticateResponse Authenticate(AuthenticateRequest model)
		{
			var user = _dbContext.Users
				.AsNoTracking()
				.SingleOrDefault(x => x.Email == model.Email);

			// return null if user not found
			if (user == null || user.GuestKeyHash != null)
				return null;

			if(!SecurePasswordHasher.Verify($"{user.Id}-{model.Password}", user.Password))
			{
				return null;
			}

			var userModel = new UserModel
			{
				Id = user.Id,
				Guid = user.Guid,
				PlayerNickName = user.PlayerNickName,
				Email = user.Email,
				RewardFlags = user.RewardFlags,
				NotorietyPoints = user.NotorietyPoints
			};

			// authentication successful so generate jwt token
			var token = GenerateJwtToken(userModel);

			return new AuthenticateResponse(userModel, token);
		}

		public IEnumerable<UserModel> GetAll()
		{
			return _dbContext.Users
				.AsNoTracking()
				.Select(x => new UserModel
				{
					Id = x.Id,
					Guid = x.Guid,
					PlayerNickName = x.PlayerNickName,
					Email = x.Email,
					RewardFlags = x.RewardFlags,
					IsGuest = x.GuestKeyHash != null,
					NotorietyPoints = x.NotorietyPoints,
					CreatedTime = x.CreatedTime,
					LastUpdateTime = x.LastUpdateTime,
					LastPlayTime = x.LastPlayTime,
					IsAdmin = x.IsAdmin
				}).ToArray();
		}
		
		public UserModel GetById(uint id)
		{
			return _dbContext.Users
				.AsNoTracking()
				.Select(x => new UserModel
				{
					Id = x.Id,
					Guid = x.Guid,
					PlayerNickName = x.PlayerNickName,
					Email = x.Email,
					RewardFlags = x.RewardFlags,
					IsGuest = x.GuestKeyHash != null,
					NotorietyPoints = x.NotorietyPoints,
					CreatedTime = x.CreatedTime,
					LastUpdateTime = x.LastUpdateTime,
					LastPlayTime = x.LastPlayTime,
					IsAdmin = x.IsAdmin
				})
				.FirstOrDefault(x => x.Id == id);
		}

		public UserModel GetByIdGuid(Guid id)
		{
			return _dbContext.Users
				.AsNoTracking()
				.Select(x => new UserModel
				{
					Id = x.Id,
					Guid = x.Guid,
					PlayerNickName = x.PlayerNickName,
					Email = x.Email,
					RewardFlags = x.RewardFlags,
					IsGuest = x.GuestKeyHash != null,
					NotorietyPoints = x.NotorietyPoints,
					IsAdmin = x.IsAdmin
				})
				.FirstOrDefault(x => x.Guid == id);
		}

		private User GetByIdInternal(Guid id)
		{
			return _dbContext.Users.FirstOrDefault(x => x.Guid == id);
		}

		public void PrepareNewUser(User account)
		{
			if(!_dbContext.Users.Any())
			{
				// Add ADMIN user with starting ID == 1000
				_dbContext.Users.Add(new User()
				{
					Id = 1000,
					Email = "dummy",
					PlayerNickName = "dummy",
					Password = "dummy",
					RewardFlags = 0,
					NotorietyPoints = 0
				});
				_dbContext.SaveChanges();
			}
			// The original SQLite migration declares an unsigned int PK, which
			// SQLite cannot auto-increment. Allocate under the write transaction.
			if (_dbContext.Database.IsSqlite())
				account.Id = checked(_dbContext.Users.Max(u => u.Id) + 1);
		}

		private static bool IsGuestName(string nickname)
		{
			string name = nickname?.Trim() ?? "";
			return name.StartsWith("Guest#", StringComparison.OrdinalIgnoreCase) ||
				(name.Length >= 5 && name[^5] == '#' && name.AsSpan()[^4..].IndexOfAnyExceptInRange('0', '9') < 0);
		}

		public ResultModel CheckRegistration(string email, string nickname)
		{
			if (IsGuestName(nickname))
				return new ResultModel(TNTMPErrorCode.USER_UsernameAlreadyExists, "Reserved guest name");
			if (_dbContext.Users.Any(x => x.Email == email))
				return new ResultModel(TNTMPErrorCode.USER_EmailAlreadyExists, "User with same email is already present");

			if (_dbContext.Users.Any(x => x.PlayerNickName == nickname))
				return new ResultModel(TNTMPErrorCode.USER_UsernameAlreadyExists, "User with same username is already present");

			return null;
		}

		public ResultModel Register(UserRegisterModel model)
		{
			if(!QConfiguration.Instance.AllowRegistrations)
				return new ResultModel(TNTMPErrorCode.USER_RegistrationsDisabled, "Registrations are disabled");
			
			if (string.IsNullOrWhiteSpace(model.Email))
				return new ResultModel(TNTMPErrorCode.GenericValidationError, "Email is incorrect or empty");

			if (string.IsNullOrWhiteSpace(model.PlayerNickName))
				return new ResultModel(TNTMPErrorCode.GenericValidationError, "PlayerNickName is incorrect or empty");

			if (string.IsNullOrWhiteSpace(model.Password))
				return new ResultModel(TNTMPErrorCode.GenericValidationError, "Password is incorrect or empty");

			var newUser = new User()
			{
				Email = model.Email,
				PlayerNickName = model.PlayerNickName,
				Password = "tmp",
				CreatedTime = DateTime.Now,
				LastUpdateTime = DateTime.MinValue,
				LastPlayTime = DateTime.MinValue
			};

			using var transaction = _dbContext.Database.BeginTransaction(System.Data.IsolationLevel.Serializable);
			PrepareNewUser(newUser);
			var conflict = CheckRegistration(model.Email, model.PlayerNickName);
			if (conflict != null) return conflict;

			try
			{
				_dbContext.Users.Add(newUser);
				_dbContext.SaveChanges();
			}
			catch(Exception ex)
			{
				QLog.WriteLine(1, ex.Message);
				return new ResultModel(TNTMPErrorCode.SERVER_InternalServerError, "Unable to add user (internal error)");
			}

			// update password as user Id is acquired
			{
				newUser.Password = 
					SecurePasswordHasher.Hash($"{newUser.Id}-{model.Password}");
				_dbContext.SaveChanges();
			}

			transaction.Commit();
			return new ResultModel(newUser.Guid, newUser.Id);
		}

		public ResultModel Update(UserModel model)
		{
			var user = GetByIdInternal(model.Guid);

			if (user == null)
				return new ResultModel(TNTMPErrorCode.USER_UserNotFound, "User with that Id was not found");

			if (string.IsNullOrWhiteSpace(model.Email) || string.IsNullOrWhiteSpace(model.PlayerNickName))
				return new ResultModel(TNTMPErrorCode.GenericValidationError, "Login and nickname can't be empty");

			if (user.GuestKeyHash != null)
				return new ResultModel(TNTMPErrorCode.SERVER_Unauthorized, "Upgrade the guest account before editing it");
			if (IsGuestName(model.PlayerNickName))
				return new ResultModel(TNTMPErrorCode.USER_UsernameAlreadyExists, "Reserved guest name");

			if(user.Email == model.Email && user.PlayerNickName == model.PlayerNickName)
			{
				// User name and nickname remains unchanged
				return new ResultModel();
			}

			if (user.Email != model.Email && _dbContext.Users.Any(x => x.Email == model.Email))
			{
				return new ResultModel(TNTMPErrorCode.USER_EmailAlreadyExists, "User with same email is already present");
			}

			if (user.PlayerNickName != model.PlayerNickName && _dbContext.Users.Any(x => x.PlayerNickName == model.PlayerNickName))
			{
				return new ResultModel(TNTMPErrorCode.USER_UsernameAlreadyExists, "User with same nickname is already present");
			}

			try
			{
				user.Email = model.Email;
				user.LastUpdateTime = DateTime.Now;
				user.PlayerNickName = model.PlayerNickName;

				_dbContext.SaveChanges();
			}
			catch
			{
				return new ResultModel(TNTMPErrorCode.SERVER_InternalServerError, "Unable to update user (internal error)");
			}

			return new ResultModel();
		}

		public ResultModel Delete(Guid userId)
		{
			var user = GetByIdInternal(userId);
			if (user == null)
				return new ResultModel(TNTMPErrorCode.USER_UserNotFound, "Invalid user");
			if(user.IsAdmin)
			{
				if(_dbContext.Users.Count(x => x.IsAdmin) <= 1)
					return new ResultModel(TNTMPErrorCode.GenericValidationError, "Cannot delete last user with Admin rights");
			}

			// delete player statistics entirely
			foreach(var board in _dbContext.PlayerStatisticBoards.Where(x => x.PlayerId == user.Id))
			{
				uint boardId = board.Id;

				_dbContext.Entry(board).State = EntityState.Deleted;
				foreach (var boardValue in _dbContext.PlayerStatisticBoardValues.Where(x => x.PlayerBoardId == boardId))
					_dbContext.Entry(boardValue).State = EntityState.Deleted;
			}

			_dbContext.Entry(user).State = EntityState.Deleted;
			_dbContext.SaveChanges();

			return new ResultModel();
		}

		public ResultModel ChangePassword(Guid userId, string newPassword)
		{
			var user = GetByIdInternal(userId);

			if (user == null)
				return new ResultModel(TNTMPErrorCode.USER_UserNotFound, "User with that Id was not found");

			try
			{
				user.LastUpdateTime = DateTime.Now;
				user.Password = SecurePasswordHasher.Hash($"{user.Id}-{newPassword}");
				_dbContext.RememberedLogins.RemoveRange(_dbContext.RememberedLogins.Where(x => x.UserId == user.Id));
				_dbContext.SaveChanges();
			}
			catch
			{
				return new ResultModel(TNTMPErrorCode.SERVER_InternalServerError, "Unable to update user (internal error)");
			}

			return new ResultModel();
		}

		public ResultModel ResetPassword(Guid userId)
		{
			var user = GetByIdInternal(userId);

			if (user == null)
				return new ResultModel(TNTMPErrorCode.USER_UserNotFound, "User with that Id was not found");

			try
			{
				user.LastUpdateTime = DateTime.Now;
				user.Password = SecurePasswordHasher.Hash($"{user.Id}-{_appSettings.DefaultResetPassword}");
				_dbContext.RememberedLogins.RemoveRange(_dbContext.RememberedLogins.Where(x => x.UserId == user.Id));
				_dbContext.SaveChanges();
			}
			catch
			{
				return new ResultModel(TNTMPErrorCode.SERVER_InternalServerError, "Unable to update user (internal error)");
			}

			return new ResultModel();
		}

		// helper methods

		public string GenerateJwtToken(UserModel user)
		{
			var claims = GetUserClaims(user);

			// generate token that is valid for 7 days
			var tokenHandler = new JwtSecurityTokenHandler();
			var key = Encoding.ASCII.GetBytes(_appSettings.Secret);
			var tokenDescriptor = new SecurityTokenDescriptor
			{
				Subject = new ClaimsIdentity(claims),
				Expires = DateTime.UtcNow.AddDays(1),
				SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
			};
			var token = tokenHandler.CreateToken(tokenDescriptor);
			return tokenHandler.WriteToken(token);
		}

		public IEnumerable<Claim> GetUserClaims(UserModel user)
		{
			return new[] {
				new Claim("uid", user.Id.ToString()),
				new Claim(ClaimTypes.Name, user.Email),
				new Claim(ClaimTypes.Role, user.IsAdmin ? "admin" : "user"),
				new Claim(ClaimTypes.Name, user.PlayerNickName),
			};
		}

		public int UpdateNotoriety(Guid userId, int points, int clientDelta, uint gameSessionId, int gamemode, uint missionId = 0, Guid requestId = default)
		{
			return DSFServices.Services.LeaderboardStore.SyncNotoriety(_dbContext, userId, points,
				clientDelta, gameSessionId, (DSFServices.DDL.Models.GameMode)gamemode, missionId, requestId);
		}

		public MarketplaceTokenResponse CreateMarketplaceJwt(Guid userId)
		{
			QLog.WriteLine(1, $"Marketplace enabled {QConfiguration.Instance.MarketplaceConfig.Enabled}");
			if (!QConfiguration.Instance.MarketplaceConfig.Enabled)
			{
				return new MarketplaceTokenResponse
				{
					enabled = false
				};
			}
			var user = GetByIdInternal(userId);
			var tokenHandler = new JwtSecurityTokenHandler();
			var key = Encoding.ASCII.GetBytes(QConfiguration.Instance.MarketplaceConfig.Secret);
			var tokenDescriptor = new SecurityTokenDescriptor
			{
				Subject = new ClaimsIdentity(new[] {
					new Claim("tntmpUserGuid", userId.ToString()),
					new Claim("tntmpUserId", user.Id.ToString()),
					new Claim("tntmpUserEmail", user.Email),
					new Claim("tntmpUsername", user.PlayerNickName),
					new Claim("tntmpServer", QConfiguration.Instance.ServerBaseUrl),
				}),
				Expires = DateTime.UtcNow.AddDays(1),
				SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
			};
			var token = tokenHandler.CreateToken(tokenDescriptor);
			string jwtString = tokenHandler.WriteToken(token);
			return new MarketplaceTokenResponse
			{
				token = jwtString,
				enabled = true,
				baseUrl = QConfiguration.Instance.MarketplaceConfig.BaseUrl,
				expiresIn = (int)(tokenDescriptor.Expires.Value - DateTime.UtcNow).TotalSeconds
			};
		}
	}
}
