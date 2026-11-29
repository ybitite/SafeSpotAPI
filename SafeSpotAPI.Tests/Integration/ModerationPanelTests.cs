using System.Net;
using Microsoft.EntityFrameworkCore;
using SafeSpotAPI.Models;
using SafeSpotAPI.Tests.Infrastructure;

namespace SafeSpotAPI.Tests.Integration
{
    /// <summary>Moderation panel: authentication, roles, antiforgery and the report life cycle.</summary>
    public class ModerationPanelTests : IClassFixture<SafeSpotApiFactory>
    {
        private readonly SafeSpotApiFactory _factory;

        public ModerationPanelTests(SafeSpotApiFactory factory)
        {
            _factory = factory;
        }

        private async Task<int> AddPendingAsync(string description, string? image = null)
        {
            return await _factory.WithDbAsync(async db =>
            {
                var report = new Report { Longitude = 7.44, Latitude = 46.95, Date_Time = DateTime.UtcNow.AddHours(-1), Description = description, Image = image, CreatedAt = DateTime.UtcNow };
                db.Reports.Add(report);
                await db.SaveChangesAsync();
                return report.Id;
            });
        }

        [Theory]
        [InlineData("/admin")]
        [InlineData("/admin/journal")]
        [InlineData("/admin/moderators")]
        [InlineData("/admin/password")]
        public async Task Panel_pages_require_sign_in(string url)
        {
            var response = await _factory.CreateBrowser().GetAsync(url);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/admin/login", response.Headers.Location!.PathAndQuery);
        }

        [Fact]
        public async Task Wrong_password_is_refused_with_a_generic_message()
        {
            var response = await _factory.CreateBrowser().SignInAsync(SafeSpotApiFactory.AdminUser, "not-the-password");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Wrong user name or password", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Sign_in_sets_a_secure_http_only_cookie_and_opens_the_panel()
        {
            var client = _factory.CreateBrowser();
            var response = await client.SignInAsync(SafeSpotApiFactory.AdminUser, SafeSpotApiFactory.AdminPassword);

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("SafeSpot.Admin="));
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

            var panel = await client.GetAsync("/admin");
            Assert.Equal(HttpStatusCode.OK, panel.StatusCode);
            Assert.Contains("Pending reports", await panel.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Open_redirects_after_sign_in_are_ignored()
        {
            var client = _factory.CreateBrowser();
            var response = await client.PostFormAsync("/admin/login", "/admin/login",
                ("UserName", SafeSpotApiFactory.AdminUser), ("Password", SafeSpotApiFactory.AdminPassword), ("ReturnUrl", "https://evil.example/"));
            Assert.Equal("/admin", response.Headers.Location!.OriginalString);
        }

        [Fact]
        public async Task Posting_without_antiforgery_token_is_refused()
        {
            var client = _factory.CreateBrowser();
            await client.SignInAsAdminAsync();
            var id = await AddPendingAsync("csrf-check");

            var response = await client.PostAsync($"/admin/pending/{id}/reject", new FormUrlEncodedContent(new Dictionary<string, string>()));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True(await _factory.WithDbAsync(db => db.Reports.AnyAsync(r => r.Id == id)));
        }

        [Fact]
        public async Task Validating_publishes_the_report_with_the_corrected_description_and_journals_it()
        {
            var client = _factory.CreateBrowser();
            await client.SignInAsAdminAsync();
            var id = await AddPendingAsync("raw text with typo");

            var response = await client.PostFormAsync($"/admin/pending/{id}/validate", "/admin",
                ("description", "Corrected text"), ("comment", "Checked on site"));

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            await _factory.WithDbAsync(async db =>
            {
                Assert.False(await db.Reports.AnyAsync(r => r.Id == id));
                var validated = await db.ValidatedReports.SingleAsync(r => r.Description == "Corrected text");
                Assert.Equal("Checked on site", validated.Comment);
                Assert.Equal(SafeSpotApiFactory.AdminUser, validated.ValidatedBy);
                Assert.True(await db.ModerationLog.AnyAsync(e => e.Action == ModerationActions.Validated && e.ReportId == validated.Id));
            });

            var publicList = await client.GetStringAsync("/api/reports?pageSize=500");
            Assert.Contains("Corrected text", publicList);
        }

        [Fact]
        public async Task Validation_requires_a_comment()
        {
            var client = _factory.CreateBrowser();
            await client.SignInAsAdminAsync();
            var id = await AddPendingAsync("no comment given");

            await client.PostFormAsync($"/admin/pending/{id}/validate", "/admin", ("description", "x"), ("comment", " "));

            Assert.True(await _factory.WithDbAsync(db => db.Reports.AnyAsync(r => r.Id == id)));
        }

        [Fact]
        public async Task Rejecting_deletes_the_report_and_its_files()
        {
            var fileName = Guid.NewGuid().ToString("N") + ".jpg";
            Directory.CreateDirectory(_factory.UploadsPath);
            var path = Path.Combine(_factory.UploadsPath, fileName);
            await File.WriteAllBytesAsync(path, TestFiles.Jpeg);
            var client = _factory.CreateBrowser();
            await client.SignInAsAdminAsync();
            var id = await AddPendingAsync("spam", fileName);

            var response = await client.PostFormAsync($"/admin/pending/{id}/reject", "/admin", ("reason", "spam"));

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.False(await _factory.WithDbAsync(db => db.Reports.AnyAsync(r => r.Id == id)));
            Assert.False(File.Exists(path));
            Assert.True(await _factory.WithDbAsync(db => db.ModerationLog.AnyAsync(e => e.Action == ModerationActions.Rejected && e.ReportId == id && e.Details == "spam")));
        }

        [Fact]
        public async Task Validated_reports_can_be_edited_and_deleted()
        {
            var id = await _factory.WithDbAsync(async db =>
            {
                var r = new ReportValidated { Longitude = 7, Latitude = 46, Date_Time = DateTime.UtcNow, Description = "old", Comment = "old", Date_Time_Validation = DateTime.UtcNow };
                db.ValidatedReports.Add(r);
                await db.SaveChangesAsync();
                return r.Id;
            });
            var client = _factory.CreateBrowser();
            await client.SignInAsAdminAsync();

            await client.PostFormAsync($"/admin/validated/{id}", "/admin", ("description", "new description"), ("comment", "new comment"));
            var edited = await _factory.WithDbAsync(db => db.ValidatedReports.AsNoTracking().SingleAsync(r => r.Id == id));
            Assert.Equal("new description", edited.Description);

            await client.PostFormAsync($"/admin/validated/{id}/delete", "/admin");
            Assert.False(await _factory.WithDbAsync(db => db.ValidatedReports.AnyAsync(r => r.Id == id)));
        }

        [Fact]
        public async Task Moderators_cannot_manage_accounts_but_administrators_can()
        {
            var admin = _factory.CreateBrowser();
            await admin.SignInAsAdminAsync();
            var created = await admin.PostFormAsync("/admin/moderators", "/admin/moderators",
                ("userName", "moderator1"), ("password", "moderator password 1"), ("role", ModeratorRoles.Moderator));
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

            var moderator = _factory.CreateBrowser();
            Assert.Equal(HttpStatusCode.Redirect, (await moderator.SignInAsync("moderator1", "moderator password 1")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await moderator.GetAsync("/admin")).StatusCode);

            var denied = await moderator.GetAsync("/admin/moderators");
            Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
            Assert.StartsWith("/admin/denied", denied.Headers.Location!.PathAndQuery);
        }

        [Fact]
        public async Task Disabling_an_account_signs_it_out_immediately()
        {
            var admin = _factory.CreateBrowser();
            await admin.SignInAsAdminAsync();
            await admin.PostFormAsync("/admin/moderators", "/admin/moderators",
                ("userName", "temporary"), ("password", "temporary password 1"), ("role", ModeratorRoles.Moderator));
            var temporary = _factory.CreateBrowser();
            await temporary.SignInAsync("temporary", "temporary password 1");
            Assert.Equal(HttpStatusCode.OK, (await temporary.GetAsync("/admin")).StatusCode);

            var id = await _factory.WithDbAsync(db => db.Moderators.Where(m => m.UserName == "temporary").Select(m => m.Id).SingleAsync());
            await admin.PostFormAsync($"/admin/moderators/{id}", "/admin/moderators", ("role", ModeratorRoles.Moderator), ("isActive", "false"));

            var after = await temporary.GetAsync("/admin");
            Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        }

        [Fact]
        public async Task Journal_lists_moderation_actions()
        {
            var client = _factory.CreateBrowser();
            await client.SignInAsAdminAsync();
            var id = await AddPendingAsync("journal-check");
            await client.PostFormAsync($"/admin/pending/{id}/reject", "/admin", ("reason", "duplicate-for-journal"));

            var journal = await client.GetStringAsync("/admin/journal");
            Assert.Contains("duplicate-for-journal", journal);
        }
    }
}
