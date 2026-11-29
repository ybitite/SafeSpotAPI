using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SafeSpotAPI.Data;
using SafeSpotAPI.Models;
using SafeSpotAPI.Options;
using SafeSpotAPI.Security;
using SafeSpotAPI.Services;

// Form values ("46.94809") and dates must be parsed the same way whatever the server language:
// with a French or German system culture, model binding expected "46,94809" and refused the app's reports.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

// ---------- Options ----------
builder.Services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.Section));
builder.Services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.Section));
builder.Services.Configure<RateLimitingOptions>(configuration.GetSection(RateLimitingOptions.Section));
builder.Services.Configure<AdminBootstrapOptions>(configuration.GetSection(AdminBootstrapOptions.Section));
var databaseOptions = configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
var rateLimits = configuration.GetSection(RateLimitingOptions.Section).Get<RateLimitingOptions>() ?? new RateLimitingOptions();

// ---------- Database ----------
// Connection string from configuration only (user-secrets, environment variables, App Service settings).
// Azure SQL is used with Microsoft Entra authentication only ("Authentication=Active Directory Default"):
// no password ever appears in the connection string.
var connectionString = configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
builder.Services.AddDbContext<ReportDbContext>(options =>
{
    if (databaseOptions.IsSqlite)
        options.UseSqlite(connectionString);
    else
        options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure());
});

// ---------- Application services ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<ModeratorService>();
builder.Services.AddSingleton<IPasswordHasher<Moderator>, PasswordHasher<Moderator>>();

// Keys protecting the authentication and antiforgery cookies survive restarts.
builder.Services.AddDataProtection()
    .SetApplicationName("SafeSpotAPI")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath,
        configuration["DataProtection:KeysPath"] ?? "App_Data/keys")));

// ---------- Moderation panel authentication ----------
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "SafeSpot.Admin";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        // HTTPS-only cookies, except in Development where the API also runs on plain http://localhost.
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.LoginPath = "/admin/login";
        options.LogoutPath = "/admin/logout";
        options.AccessDeniedPath = "/admin/denied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events.OnValidatePrincipal = ModeratorClaims.ValidateAsync;
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Moderation, p => p.RequireRole(ModeratorRoles.Moderator, ModeratorRoles.Admin))
    .AddPolicy(Policies.Administration, p => p.RequireRole(ModeratorRoles.Admin));

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "SafeSpot.Antiforgery";
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

// Every form post of the panel must carry an antiforgery token (the public API opts out explicitly).
builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

// ---------- Errors, logging, health ----------
builder.Services.AddProblemDetails();
builder.Services.AddHttpLogging(options =>
{
    // Method, path, status and duration only: no headers, bodies or query strings (privacy).
    options.LoggingFields = HttpLoggingFields.RequestMethod | HttpLoggingFields.RequestPath
        | HttpLoggingFields.ResponseStatusCode | HttpLoggingFields.Duration;
});
builder.Services.AddHealthChecks().AddDbContextCheck<ReportDbContext>("database");

// ---------- Rate limiting (per client IP) ----------
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
        }
        var problems = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context.HttpContext,
            ProblemDetails = { Status = 429, Title = "Too many requests", Detail = "Please try again later." }
        });
    };
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimits.GlobalPermitLimitPerMinute,
            Window = TimeSpan.FromMinutes(1)
        }));
    options.AddPolicy(RateLimitPolicies.Submit, context =>
        RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimits.SubmitPermitLimit,
            Window = TimeSpan.FromSeconds(rateLimits.SubmitWindowSeconds)
        }));
    options.AddPolicy(RateLimitPolicies.Login, context =>
        RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rateLimits.LoginPermitLimit,
            Window = TimeSpan.FromSeconds(rateLimits.LoginWindowSeconds)
        }));
});

// Behind a reverse proxy (App Service, container ingress): trust X-Forwarded-For/Proto so the
// rate limiter sees the real client address. Enable only when the app is not directly exposed.
var behindProxy = configuration.GetValue<bool>("ReverseProxy:Enabled");
if (behindProxy)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// ---------- Pipeline ----------
if (behindProxy)
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    // Panel pages get a friendly error page, the API gets RFC 7807 problem details.
    app.UseWhen(c => c.Request.Path.StartsWithSegments("/admin"), a => a.UseExceptionHandler("/admin/error"));
    app.UseWhen(c => !c.Request.Path.StartsWithSegments("/admin"), a => a.UseExceptionHandler());
    app.UseHsts();
}
app.UseWhen(c => c.Request.Path.StartsWithSegments("/api"), a => a.UseStatusCodePages());

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseHttpsRedirection();
app.UseHttpLogging();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// wwwroot: panel CSS/JS only. Uploaded files are served by UploadsController, which checks access.
app.UseWhen(c => !c.Request.Path.StartsWithSegments("/uploads"), a => a.UseStaticFiles());

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").DisableRateLimiting();
app.MapGet("/", () => Results.Redirect("/admin")).ExcludeFromDescription();

await DbInitializer.InitializeAsync(app.Services);

app.Run();

// Rate limiting partition key: the client IP address.
static string ClientKey(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

/// <summary>Names of the rate limiting policies.</summary>
public static class RateLimitPolicies
{
    public const string Submit = "submit";
    public const string Login = "login";
}

/// <summary>Entry point, public for WebApplicationFactory in the integration tests.</summary>
public partial class Program;
