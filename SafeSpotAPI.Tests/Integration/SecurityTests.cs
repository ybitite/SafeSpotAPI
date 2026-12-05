using System.Net;
using SafeSpotAPI.Models;
using SafeSpotAPI.Tests.Infrastructure;

namespace SafeSpotAPI.Tests.Integration
{
    /// <summary>Security headers and access to uploaded files.</summary>
    public class SecurityTests : IClassFixture<SafeSpotApiFactory>
    {
        private readonly SafeSpotApiFactory _factory;

        public SecurityTests(SafeSpotApiFactory factory)
        {
            _factory = factory;
        }

        [Theory]
        [InlineData("/admin/login")]
        [InlineData("/api/reports")]
        public async Task Responses_carry_security_headers(string url)
        {
            var response = await _factory.CreateBrowser().GetAsync(url);
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
            var csp = response.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Contains("frame-ancestors 'none'", csp);
            Assert.DoesNotContain("unsafe-inline", csp);
        }

        private async Task<string> StoreFileAsync()
        {
            var name = Guid.NewGuid().ToString("N") + ".jpg";
            Directory.CreateDirectory(_factory.UploadsPath);
            await File.WriteAllBytesAsync(Path.Combine(_factory.UploadsPath, name), TestFiles.Jpeg);
            return name;
        }

        [Fact]
        public async Task Files_of_validated_reports_are_public_and_sandboxed()
        {
            var name = await StoreFileAsync();
            await _factory.WithDbAsync(async db =>
            {
                db.ValidatedReports.Add(new ReportValidated { Longitude = 7, Latitude = 46, Date_Time = DateTime.UtcNow, Description = "with photo", Comment = "c", Date_Time_Validation = DateTime.UtcNow, Image = name });
                await db.SaveChangesAsync();
            });

            var response = await _factory.CreateBrowser().GetAsync($"/uploads/{name}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("image/jpeg", response.Content.Headers.ContentType!.MediaType);
            Assert.Contains("sandbox", response.Headers.GetValues("Content-Security-Policy").Single());
        }

        [Fact]
        public async Task Files_of_pending_reports_are_hidden_from_the_public_but_visible_to_moderators()
        {
            var name = await StoreFileAsync();
            await _factory.WithDbAsync(async db =>
            {
                db.Reports.Add(new Report { Longitude = 7, Latitude = 46, Date_Time = DateTime.UtcNow, Description = "pending photo", Image = name, CreatedAt = DateTime.UtcNow });
                await db.SaveChangesAsync();
            });

            Assert.Equal(HttpStatusCode.NotFound, (await _factory.CreateBrowser().GetAsync($"/uploads/{name}")).StatusCode);

            var moderator = _factory.CreateBrowser();
            await moderator.SignInAsAdminAsync();
            var response = await moderator.GetAsync($"/uploads/{name}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        }

        [Theory]
        [InlineData("/uploads/..%2Fappsettings.json")]
        [InlineData("/uploads/appsettings.json")]
        [InlineData("/uploads/0123456789abcdef0123456789abcdef.jpg")]
        public async Task Unknown_or_malicious_file_names_return_404(string url)
        {
            var response = await _factory.CreateBrowser().GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    /// <summary>Application started with very low limits, to check rate limiting and size limits.</summary>
    public class LimitedApiFactory : SafeSpotApiFactory
    {
        public LimitedApiFactory() : base(new Dictionary<string, string?>
        {
            ["RateLimiting:SubmitPermitLimit"] = "2",
            ["RateLimiting:LoginPermitLimit"] = "3"
        })
        {
        }
    }

    public class LimitsTests : IClassFixture<LimitedApiFactory>
    {
        private readonly LimitedApiFactory _factory;

        public LimitsTests(LimitedApiFactory factory)
        {
            _factory = factory;
        }

        [Fact]
        public async Task Submissions_are_rate_limited_per_client()
        {
            var client = _factory.CreateBrowser();
            var statuses = new List<HttpStatusCode>();
            for (var i = 0; i < 4; i++)
            {
                statuses.Add((await client.PostAsync("/api/reports", TestFiles.ReportForm($"report {i}"))).StatusCode);
            }

            Assert.Equal(HttpStatusCode.Created, statuses[0]);
            Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
        }

        [Fact]
        public async Task Login_attempts_are_rate_limited()
        {
            var client = _factory.CreateBrowser();
            HttpResponseMessage? last = null;
            for (var i = 0; i < 5; i++)
            {
                last = await client.SignInAsync("someone", "wrong password " + i);
            }
            Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        }

    }

    /// <summary>Application started with a 64-byte file limit.</summary>
    public class SmallFilesApiFactory : SafeSpotApiFactory
    {
        public SmallFilesApiFactory() : base(new Dictionary<string, string?> { ["Storage:MaxFileBytes"] = "64" })
        {
        }
    }

    public class FileSizeTests : IClassFixture<SmallFilesApiFactory>
    {
        private readonly SmallFilesApiFactory _factory;

        public FileSizeTests(SmallFilesApiFactory factory)
        {
            _factory = factory;
        }

        [Fact]
        public async Task Oversized_files_are_refused()
        {
            var big = TestFiles.Jpeg.Concat(new byte[200]).ToArray();
            var response = await _factory.CreateBrowser().PostAsync("/api/reports", TestFiles.ReportForm(image: ("image", "big.jpg", big)));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("too large", await response.Content.ReadAsStringAsync());
        }
    }
}
