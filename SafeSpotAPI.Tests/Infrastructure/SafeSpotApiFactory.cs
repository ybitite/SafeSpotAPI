using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SafeSpotAPI.Data;

namespace SafeSpotAPI.Tests.Infrastructure
{
    /// <summary>
    /// Runs the real application in memory (TestServer) on a private in-memory SQLite database and a
    /// temporary uploads folder. Settings can be overridden per test class.
    /// </summary>
    public class SafeSpotApiFactory : WebApplicationFactory<Program>
    {
        public const string AdminUser = "admin";
        public const string AdminPassword = "Test-Admin-Password-2026";

        private readonly SqliteConnection _keepAlive;
        private readonly string _connectionString;
        private readonly Dictionary<string, string?> _overrides;

        public string UploadsPath { get; }

        public SafeSpotApiFactory() : this(new Dictionary<string, string?>()) { }

        protected SafeSpotApiFactory(Dictionary<string, string?> overrides)
        {
            _overrides = overrides;
            // A named shared in-memory database lives as long as one connection stays open.
            _connectionString = $"Data Source=file:safespot-{Guid.NewGuid():N}?mode=memory&cache=shared";
            _keepAlive = new SqliteConnection(_connectionString);
            _keepAlive.Open();
            UploadsPath = Path.Combine(Path.GetTempPath(), "safespot-tests", Guid.NewGuid().ToString("N"));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _connectionString,
                ["Database:Provider"] = "Sqlite",
                ["Database:SeedDemoData"] = "false",
                ["Storage:UploadsPath"] = UploadsPath,
                ["DataProtection:KeysPath"] = Path.Combine(UploadsPath, "keys"),
                ["Admin:Username"] = AdminUser,
                ["Admin:Password"] = AdminPassword,
                ["RateLimiting:SubmitPermitLimit"] = "1000",
                ["RateLimiting:LoginPermitLimit"] = "1000",
                ["RateLimiting:GlobalPermitLimitPerMinute"] = "100000",
                ["Logging:Console:FormatterName"] = "simple"
            };
            foreach (var (key, value) in _overrides)
            {
                settings[key] = value;
            }
            // UseSetting is applied before Program reads its configuration.
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        }

        /// <summary>HTTPS client that keeps cookies and does not follow redirects (to assert them).</summary>
        public HttpClient CreateBrowser() => CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        /// <summary>Runs code against the application's database.</summary>
        public async Task WithDbAsync(Func<ReportDbContext, Task> action)
        {
            using var scope = Services.CreateScope();
            await action(scope.ServiceProvider.GetRequiredService<ReportDbContext>());
        }

        public async Task<T> WithDbAsync<T>(Func<ReportDbContext, Task<T>> action)
        {
            using var scope = Services.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<ReportDbContext>());
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                _keepAlive.Dispose();
                try { Directory.Delete(UploadsPath, recursive: true); } catch (IOException) { }
            }
        }
    }

    /// <summary>Helpers to drive the moderation panel like a browser (antiforgery tokens, sign-in).</summary>
    public static partial class PanelClient
    {
        [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
        private static partial Regex TokenPattern();

        public static async Task<string> GetAntiforgeryTokenAsync(this HttpClient client, string pageUrl)
        {
            var html = await client.GetStringAsync(pageUrl);
            var match = TokenPattern().Match(html);
            Assert.True(match.Success, $"No antiforgery token on {pageUrl}");
            return WebUtility.HtmlDecode(match.Groups[1].Value);
        }

        public static async Task<HttpResponseMessage> PostFormAsync(this HttpClient client, string url, string tokenPage,
            params (string Key, string Value)[] fields)
        {
            var token = await client.GetAntiforgeryTokenAsync(tokenPage);
            var form = fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)).ToList();
            form.Add(new("__RequestVerificationToken", token));
            return await client.PostAsync(url, new FormUrlEncodedContent(form));
        }

        public static async Task<HttpResponseMessage> SignInAsync(this HttpClient client, string user, string password)
        {
            return await client.PostFormAsync("/admin/login", "/admin/login", ("UserName", user), ("Password", password));
        }

        public static async Task SignInAsAdminAsync(this HttpClient client)
        {
            var response = await client.SignInAsync(SafeSpotApiFactory.AdminUser, SafeSpotApiFactory.AdminPassword);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }
    }
}
