using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SafeSpotAPI.Models;
using SafeSpotAPI.Tests.Infrastructure;

namespace SafeSpotAPI.Tests.Integration
{
    /// <summary>The API used by the Android app: list and submit reports.</summary>
    public class PublicApiTests : IClassFixture<SafeSpotApiFactory>
    {
        private readonly SafeSpotApiFactory _factory;

        public PublicApiTests(SafeSpotApiFactory factory)
        {
            _factory = factory;
        }

        [Fact]
        public async Task List_returns_only_validated_reports_with_the_2025_json_names()
        {
            await _factory.WithDbAsync(async db =>
            {
                db.ValidatedReports.Add(new ReportValidated
                {
                    Longitude = 7.4, Latitude = 46.9, Date_Time = DateTime.UtcNow.AddDays(-1),
                    Description = "public-list-check", Comment = "ok", Date_Time_Validation = DateTime.UtcNow, ValidatedBy = "secret-moderator"
                });
                db.Reports.Add(new Report { Longitude = 7.4, Latitude = 46.9, Date_Time = DateTime.UtcNow, Description = "pending-must-not-leak", CreatedAt = DateTime.UtcNow });
                await db.SaveChangesAsync();
            });

            var client = _factory.CreateBrowser();
            var json = await client.GetStringAsync("/api/reports?pageSize=500");

            Assert.Contains("public-list-check", json);
            Assert.DoesNotContain("pending-must-not-leak", json);
            Assert.DoesNotContain("secret-moderator", json); // moderator names stay private
            using var doc = JsonDocument.Parse(json);
            var first = doc.RootElement.EnumerateArray().First();
            foreach (var name in new[] { "id", "longitude", "latitude", "date_Time", "description", "image", "audio", "comment", "date_Time_Validation" })
            {
                Assert.True(first.TryGetProperty(name, out _), $"missing JSON field {name}");
            }
        }

        [Fact]
        public async Task List_is_paginated_with_headers()
        {
            await _factory.WithDbAsync(async db =>
            {
                for (var i = 0; i < 5; i++)
                {
                    db.ValidatedReports.Add(new ReportValidated { Longitude = 7, Latitude = 46, Date_Time = DateTime.UtcNow, Description = $"page-{i}", Comment = "c", Date_Time_Validation = DateTime.UtcNow });
                }
                await db.SaveChangesAsync();
            });
            var client = _factory.CreateBrowser();

            var response = await client.GetAsync("/api/reports?page=2&pageSize=2");
            var items = await response.Content.ReadFromJsonAsync<JsonElement[]>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(2, items!.Length);
            Assert.Equal("2", response.Headers.GetValues("X-Page").Single());
            Assert.True(int.Parse(response.Headers.GetValues("X-Total-Count").Single()) >= 5);
        }

        [Theory]
        [InlineData("/api/reports?pageSize=0")]
        [InlineData("/api/reports?pageSize=501")]
        [InlineData("/api/reports?page=0")]
        public async Task Invalid_paging_returns_problem_details(string url)
        {
            var response = await _factory.CreateBrowser().GetAsync(url);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        [Fact]
        public async Task Unknown_report_returns_404()
        {
            var response = await _factory.CreateBrowser().GetAsync("/api/reports/999999");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task A_report_with_photo_and_voice_memo_is_stored_as_pending()
        {
            var client = _factory.CreateBrowser();
            var form = TestFiles.ReportForm("Flooded underpass",
                image: ("image", "IMG_0001.JPEG", TestFiles.Jpeg),
                audio: ("audio", "audio_20261130.m4a", TestFiles.M4a));

            var response = await client.PostAsync("/api/reports", form);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var created = await response.Content.ReadFromJsonAsync<JsonElement>();
            var id = created.GetProperty("id").GetInt32();
            Assert.Equal("pending", created.GetProperty("status").GetString());

            var stored = await _factory.WithDbAsync(db => db.Reports.SingleAsync(r => r.Id == id));
            Assert.Equal("Flooded underpass", stored.Description);
            Assert.EndsWith(".jpg", stored.Image);          // .JPEG normalized
            Assert.EndsWith(".m4a", stored.Audio);
            Assert.DoesNotContain("IMG_0001", stored.Image); // random name, never the client's
            Assert.True(File.Exists(Path.Combine(_factory.UploadsPath, stored.Image!)));
            Assert.Equal(DateTimeKind.Utc, DateTime.SpecifyKind(stored.Date_Time, DateTimeKind.Utc).Kind);
        }

        [Fact]
        public async Task A_voice_memo_alone_is_accepted()
        {
            var form = TestFiles.ReportForm(description: null, audio: ("audio", "memo.m4a", TestFiles.M4a));
            var response = await _factory.CreateBrowser().PostAsync("/api/reports", form);
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Missing_description_and_audio_is_refused()
        {
            var response = await _factory.CreateBrowser().PostAsync("/api/reports", TestFiles.ReportForm(description: null));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("description", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(200, 46)]
        public async Task Invalid_positions_are_refused(double longitude, double latitude)
        {
            var response = await _factory.CreateBrowser().PostAsync("/api/reports", TestFiles.ReportForm(longitude: longitude, latitude: latitude));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task Future_dates_are_refused()
        {
            var form = TestFiles.ReportForm(dateTime: DateTime.UtcNow.AddDays(5).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
            var response = await _factory.CreateBrowser().PostAsync("/api/reports", form);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Theory]
        [InlineData("evil.html")]   // forbidden extension
        [InlineData("evil.svg")]
        [InlineData("fake.jpg")]    // allowed extension, HTML content
        public async Task Dangerous_or_disguised_files_are_refused_and_not_stored(string fileName)
        {
            var before = Directory.Exists(_factory.UploadsPath) ? Directory.GetFiles(_factory.UploadsPath).Length : 0;
            var form = TestFiles.ReportForm(image: ("image", fileName, TestFiles.Html));

            var response = await _factory.CreateBrowser().PostAsync("/api/reports", form);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(before, Directory.GetFiles(_factory.UploadsPath).Length);
        }

        [Fact]
        public async Task Health_endpoint_reports_the_database()
        {
            var response = await _factory.CreateBrowser().GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
        }
    }
}
