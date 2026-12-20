using ECommerce_WebSite.Payments;
using ECommerce_WebSite.Extensions;
using Entities.Data;
using Entities.Models;
using Entities.Repos;
using Entities.UnitOfWork;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

namespace ECommerce_WebSite
{
    public class Program
    {
        public static short DEFAULT_LOCKOUT_TIME_SPAN = 5;
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Hide Kestrel Server header for security
            builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

            #region Add services to the DI container.

            // Add global anti-forgery token validation for all state-changing requests (POST, PUT, DELETE)
            builder.Services.AddControllersWithViews(options =>
            {
                options.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute());
            });

            builder.Services.AddDbContext<ECommContext>(s =>
            {
                s.UseSqlServer(builder.Configuration.GetConnectionString("con1"));
            });
            // Hardened Identity Policy & Account Lockout
            builder.Services.AddIdentity<App_User, IdentityRole>(s =>
            {
                s.SignIn.RequireConfirmedEmail = false; // Keep false until email service is implemented
                s.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(DEFAULT_LOCKOUT_TIME_SPAN);
                s.Lockout.MaxFailedAccessAttempts = 5;
                s.Lockout.AllowedForNewUsers = true;

                s.Password.RequiredLength = 8;
                s.Password.RequireDigit = true;
                s.Password.RequireUppercase = true;
                s.Password.RequireLowercase = true;
                s.Password.RequireNonAlphanumeric = true;
            }).AddEntityFrameworkStores<ECommContext>();

            // Register the repositories & unit of work
            builder.Services.AddScoped(typeof(IEntityRepo<>), typeof(EntityRepo<>));
            builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

            builder.Services.AddScoped<IPaymentGatewayService, StripeGateway>();
            builder.Services.AddScoped<IWebhookEventStore, WebhookEventStore>();
            builder.Services.AddScoped<IOrderPaymentService, OrderPaymentService>();
            builder.Services.AddHostedService<ReservationCleanup>();
            builder.Services.AddHealthChecks();

            // Hardened Session Cookie Settings
            builder.Services.AddSession(options =>
            {
                options.IdleTimeout = TimeSpan.FromMinutes(30);
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.Name = ".HalemStore.Session";
            });

            // Extend HSTS duration to 1 year for production
            builder.Services.AddHsts(options =>
            {
                options.MaxAge = TimeSpan.FromDays(365);
            });

            // Rate Limiting Policies
            builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                // Safety net for every endpoint (120 requests/min sliding window)
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                    RateLimitPartition.GetSlidingWindowLimiter(Ip(ctx), _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 6,
                        QueueLimit = 0
                    }));

                // Login / register: credential stuffing and account spam protection
                options.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(Ip(ctx),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));

                // Cart modifications protection
                options.AddPolicy("cart", ctx => RateLimitPartition.GetFixedWindowLimiter(Ip(ctx),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));

                // Checkout: per authenticated user, falling back to IP
                options.AddPolicy("checkout", ctx => RateLimitPartition.GetFixedWindowLimiter(
                    ctx.User.Identity?.Name ?? Ip(ctx),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));

                options.OnRejected = async (ctx, ct) =>
                {
                    if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                    {
                        ctx.HttpContext.Response.Headers.RetryAfter = ((int)retry.TotalSeconds).ToString();
                    }
                    await ctx.HttpContext.Response.WriteAsync("Too many requests. Please wait a minute and try again.", ct);
                };
            });

            // Cloudinary Services
            builder.Services.Configure<ECommerce_WebSite.Services.CloudinarySettings>(
                builder.Configuration.GetSection("CloudinarySettings"));
            builder.Services.AddScoped<ECommerce_WebSite.Services.IImageStorageService, ECommerce_WebSite.Services.CloudinaryImageStorageService>();
            #endregion

            var app = builder.Build();

            #region SEED ROLES AND ADMIN USER
            // We must create a scope to resolve scoped services like UserManager
            using (var scope = app.Services.CreateScope())
            {
                var services = scope.ServiceProvider;
                var logger = services.GetRequiredService<ILogger<Program>>();
                try
                {
                    await DbSeeder.SeedRolesAndAdminAsync(services);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "An error occurred while seeding the database.");
                }
            }
            #endregion

            #region Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }
            app.UseStatusCodePagesWithReExecute("/Home/Error", "?statusCode={0}");
            #endregion

            #region Security Headers Middleware
            app.Use(async (context, next) =>
            {
                var headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                // Allow Visual Studio Hot Reload / BrowserLink WebSockets only in Development
                var connectSrc = app.Environment.IsDevelopment()
                    ? "'self' ws: wss: http://localhost:*"
                    : "'self'";

                headers["Content-Security-Policy"] =
                    "default-src 'self'; " +
                    "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net; " +
                    "script-src 'self'; " +
                    "font-src 'self' https://cdn.jsdelivr.net; " +
                    "img-src 'self' data: https://res.cloudinary.com; " +
                    "frame-ancestors 'none'; base-uri 'self'; form-action 'self' https://checkout.stripe.com";
                await next();
            });
            #endregion

            #region Localization
            // Set the default culture of the application to Egypt (ar-EG)
            // This will automatically make .ToString("C") output Egyptian Pounds
            var supportedCultures = new[] { "ar-EG" };
            var localizationOptions = new RequestLocalizationOptions()
                .SetDefaultCulture(supportedCultures[0])
                .AddSupportedCultures(supportedCultures)
                .AddSupportedUICultures(supportedCultures);

            app.UseRequestLocalization(localizationOptions);
            #endregion

            #region Middlewares
            app.UseHttpsRedirection();
            app.UseStaticFiles();

            app.UseRouting();
            app.UseRateLimiter(); // Must be after UseRouting() to evaluate [EnableRateLimiting] attributes
            app.UseSession();   // Enable Session cookies
            app.UseAuthentication();
            app.UseAuthorization();
            #endregion

            app.MapHealthChecks("/health");
            // 1. Map the Area route FIRST
            app.MapControllerRoute(
                name: "areas",
                pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");

            // 2. Default route
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Catalog}/{action=Index}/{id?}");

            await app.RunAsync();
        }
    }
}
