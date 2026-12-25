using Alcatraz.Context;
using Alcatraz.GameServices.Helpers;
using Alcatraz.GameServices.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QNetZ;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Alcatraz.GameServices
{
	public class Startup
	{
		public Startup(IConfiguration configuration)
		{
			Configuration = configuration;
		}

		public IConfiguration Configuration { get; }

		// This method gets called by the runtime. Use this method to add services to the container.
		public void ConfigureServices(IServiceCollection services)
		{
			// configure strongly typed settings object
			services.Configure<AppSettings>(Configuration.GetSection("AppSettings"));
			services.Configure<QConfiguration>(Configuration.GetSection("Services"));

			var secOpts = Configuration.GetSection("Services").Get<QConfiguration>();
			services.AddControllers(options =>
			{
				options.Filters.Add<ApiResponseWrapperFilter>();
			});
			services.AddScoped<UbiservicesTokenFilter>();

			services.AddCors();
			services.AddRateLimiter(options =>
			{
				options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
				// ctOS Mobile signs in with the password itself; the PC game's ticket sign-ins are not limited.
				options.AddPolicy("ubi-session", context =>
					context.Request.Headers.Authorization.ToString().StartsWith("Basic ")
						? RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
							_ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = System.TimeSpan.FromMinutes(5) })
						: RateLimitPartition.GetNoLimiter("ticket"));
				options.AddPolicy("guest", context => RateLimitPartition.GetFixedWindowLimiter(
					context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
					_ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = System.TimeSpan.FromMinutes(10) }));
			});

			services.AddOptions<Microsoft.AspNetCore.Mvc.JsonOptions>()
				.Configure<System.IServiceProvider>((options, sp) =>
				{
					options.JsonSerializerOptions.TypeInfoResolver = new VersionedModelTypeInfoResolver(sp);
				});

			services.AddSession();
			services.AddHttpContextAccessor();
			services.AddRazorPages(options =>
			{
				options.Conventions.AuthorizePage("/Account/Manage");
				options.Conventions.AuthorizeFolder("/Admin", "admin");
				options.Conventions.AllowAnonymousToPage("/Account/SignUp");
				options.Conventions.AllowAnonymousToPage("/Account/SignIn");
				options.Conventions.AllowAnonymousToPage("/Statistics");
				options.Conventions.AllowAnonymousToPage("/PortUsage");
			});

			services.AddAuthorization(options => options.AddPolicy("admin", policy => policy.RequireRole("admin")));
			services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
				.AddCookie(options =>
				{
					options.LoginPath = "/Account/SignIn";
					options.AccessDeniedPath = "/Account/SignIn";
					options.ExpireTimeSpan = new System.TimeSpan(0, 15, 0);
					options.SlidingExpiration = true;

					options.Cookie = new CookieBuilder
					{
						SameSite = SameSiteMode.Strict,
						SecurePolicy = CookieSecurePolicy.Always,
						IsEssential = true,
						HttpOnly = true
					};
					options.Cookie.Name = "AuthToken";
				});
#if DEBUG
            services.AddSwaggerGen();
#endif
			// register user service
			services.AddScoped<IUserService, UserService>();

			// add servers
			services.AddSingleton<IHostedService, BackendServicesServer>();
			services.AddSingleton<IHostedService, RendezVousServer>();
			services.AddHttpClient();
			services.AddSingleton<RelayService>();
			services.AddSingleton<IRelayService>(sp => sp.GetRequiredService<RelayService>());
			services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<RelayService>());

            services.AddDbContext<MainDbContext>(opt =>
			{
				MainDbContext.OnContextBuilding(opt, (DBType)secOpts.DbType, secOpts.DbConnectionString);
			});
		}

		// This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
		public void Configure(IApplicationBuilder app, IWebHostEnvironment env, MainDbContext dbContext)
		{
			// update database if haven't
			dbContext.Database.Migrate();

			// if db context was used during migrations, send changes after all migrations done
			dbContext.SaveChanges();

			// global cors policy
			app.UseCors(x => x
				.AllowAnyOrigin()
				.AllowAnyMethod()
				.AllowAnyHeader());

			if (env.IsDevelopment())
			{
				app.UseDeveloperExceptionPage();
			}

			app.UseMiddleware<ApiExceptionMiddleware>();
			app.UseRouting();
			app.UseRateLimiter();
			app.UseMiddleware<ApiVersionMiddleware>();

			// ctOS Mobile presence
			app.UseWebSockets();
			app.UseMiddleware<Companion.CompanionSocketMiddleware>();

			app.UseAuthentication();
			app.UseAuthorization();
			app.UseSession();

			// custom jwt auth middleware
			app.UseMiddleware<JwtMiddleware>();
			if(QConfiguration.Instance.Environment == Environment.Dev && QConfiguration.Instance.LogLevel == 4) app.UseMiddleware<LogHttpMiddleware>();
			
			app.UseEndpoints(endpoints =>
			{
				endpoints.MapControllers();
				endpoints.MapRazorPages();
			});
		}
	}
}
