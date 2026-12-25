using Alcatraz.Context.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Migrations;
using System;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;

namespace Alcatraz.Context
{
	public enum DBType
	{
		SQLite = 0,
		MySQL = 1,
	}

	// TO run migrations:
	// Add-Migration NAME -Project AlcatrazDbContext -StartupProject AlcatrazGameServices -Context MainDbContext

	public class MainDbContext : DbContext
	{
		public static DbContextOptionsBuilder OnContextBuilding(DbContextOptionsBuilder opt, DBType type, string connectionString)
		{
			opt.ReplaceService<IMigrationsAssembly, ContextAwareMigrationsAssembly>();

			if (type == DBType.SQLite)
			{
				return opt.UseSqlite(connectionString);
			}

			if (type == DBType.MySQL)
			{
				var serverVersion = new MySqlServerVersion(new Version(8, 0, 25));
				return opt.UseMySql(connectionString, serverVersion, conf => conf.CommandTimeout(60));
			}
			return opt;
		}
		public MainDbContext()
			: base()
		{
		}

		public MainDbContext(DbContextOptions options)
			: base(options)
		{
		}

		public async Task EnsureSeedData()
		{
		
		}

		//------------------------------------------------------------------------------------------
		// Model relations comes here

		protected override void OnModelCreating(ModelBuilder builder)
		{
			builder.Entity<User>()
				.Property(x => x.Id)
				.ValueGeneratedOnAdd();
			
			builder.Entity<UserRelationship>()
				.HasKey(t => new { t.User1Id, t.User2Id });

			builder.Entity<PlayerStatisticsBoardValue>()
				.HasOne(rp => rp.PlayerBoard)
				.WithMany(r => r.Values)
				.HasForeignKey(rp => rp.PlayerBoardId);

			var samples = builder.Entity<LeaderboardSample>();
			samples.HasKey(s => new { s.PlayerId, s.EventKey });
			samples.Property(s => s.EventKey).HasMaxLength(64);
			samples.Property(s => s.Board).IsRequired().HasMaxLength(96);
			samples.HasIndex(s => new { s.Board, s.RecordedAt, s.PlayerId });
			samples.HasOne<User>().WithMany().HasForeignKey(s => s.PlayerId);

			var progress = builder.Entity<CompanionProgress>();
			progress.HasKey(p => p.PlayerId);
			progress.Property(p => p.DataJSON).IsRequired();
			progress.HasOne<User>().WithOne().HasForeignKey<CompanionProgress>(p => p.PlayerId);

			base.OnModelCreating(builder);
		}

		//------------------------------------------------------------------------------------------
		// Database tables itself

		// USERS
		public DbSet<LeaderboardSample> LeaderboardSamples { get; set; }
		public DbSet<User> Users { get; set; }
		public DbSet<CompanionProgress> CompanionProgress { get; set; }
		public DbSet<UserRelationship> UserRelationships { get; set; }

		public DbSet<PlayerStatisticsBoard> PlayerStatisticBoards { get; set; }
		public DbSet<PlayerStatisticsBoardValue> PlayerStatisticBoardValues { get; set; }

		public DbSet<SessionToken> SessionTokens { get; set; }
		public DbSet<LoginPin> LoginPins { get; set; }
		public DbSet<RememberedLogin> RememberedLogins { get; set; }
	}

	public class ContextAwareMigrationsAssembly : MigrationsAssembly
	{
		private readonly MainDbContext context;

		public ContextAwareMigrationsAssembly(
			ICurrentDbContext currentContext,
			IDbContextOptions options,
			IMigrationsIdGenerator idGenerator,
			IDiagnosticsLogger<DbLoggerCategory.Migrations> logger)
			: base(currentContext, options, idGenerator, logger)
		{
			context = (MainDbContext)currentContext.Context;
		}

		/// <summary>
		/// Modified from http://weblogs.thinktecture.com/pawel/2018/06/entity-framework-core-changing-db-migration-schema-at-runtime.html
		/// </summary>
		/// <param name="migrationClass"></param>
		/// <param name="activeProvider"></param>
		/// <returns></returns>
		public override Migration CreateMigration(TypeInfo migrationClass, string activeProvider)
		{
			var hasCtorWithDbContext = migrationClass
					.GetConstructor(new[] { typeof(MainDbContext) }) != null;

			if (hasCtorWithDbContext)
			{
				var instance = (Migration)Activator.CreateInstance(migrationClass.AsType(), context);
				instance.ActiveProvider = activeProvider;
				return instance;
			}

			return base.CreateMigration(migrationClass, activeProvider);
		}
	}

}
