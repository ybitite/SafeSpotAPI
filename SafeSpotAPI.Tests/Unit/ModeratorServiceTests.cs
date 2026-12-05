using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SafeSpotAPI.Data;
using SafeSpotAPI.Models;
using SafeSpotAPI.Services;

namespace SafeSpotAPI.Tests.Unit
{
    /// <summary>Account rules, on a real (in-memory SQLite) database.</summary>
    public sealed class ModeratorServiceTests : IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly ReportDbContext _db;
        private readonly ModeratorService _service;

        public ModeratorServiceTests()
        {
            _connection.Open();
            _db = new ReportDbContext(new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(_connection).Options);
            _db.Database.EnsureCreated();
            _service = new ModeratorService(_db, new PasswordHasher<Moderator>(), NullLogger<ModeratorService>.Instance, TimeProvider.System);
        }

        public void Dispose()
        {
            _db.Dispose();
            _connection.Dispose();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("short")]
        [InlineData("elevenchars")]
        public void Password_policy_requires_twelve_characters(string? password)
        {
            Assert.NotNull(ModeratorService.CheckPasswordPolicy(password));
        }

        [Fact]
        public async Task Created_account_can_sign_in_and_password_is_hashed()
        {
            Assert.Null(await _service.CreateAsync("Alice", "correct horse battery", ModeratorRoles.Moderator, "test", default));

            var stored = await _db.Moderators.SingleAsync();
            Assert.Equal("alice", stored.UserName); // normalized
            Assert.DoesNotContain("correct horse", stored.PasswordHash);

            var (outcome, moderator) = await _service.LoginAsync(" ALICE ", "correct horse battery", default);
            Assert.Equal(LoginOutcome.Success, outcome);
            Assert.NotNull(moderator!.LastLoginAt);
        }

        [Fact]
        public async Task Duplicate_or_invalid_user_names_are_refused()
        {
            Assert.Null(await _service.CreateAsync("bob", "correct horse battery", ModeratorRoles.Moderator, "test", default));
            Assert.NotNull(await _service.CreateAsync("BOB", "correct horse battery", ModeratorRoles.Moderator, "test", default));
            Assert.NotNull(await _service.CreateAsync("b<script>", "correct horse battery", ModeratorRoles.Moderator, "test", default));
            Assert.NotNull(await _service.CreateAsync("carol", "correct horse battery", "Root", "test", default));
        }

        [Fact]
        public async Task Five_failures_lock_the_account()
        {
            await _service.CreateAsync("dave", "correct horse battery", ModeratorRoles.Moderator, "test", default);
            for (var i = 0; i < ModeratorService.MaxFailedLogins; i++)
            {
                Assert.Equal(LoginOutcome.InvalidCredentials, (await _service.LoginAsync("dave", "wrong password!", default)).Outcome);
            }
            // Even the right password is refused while locked.
            Assert.Equal(LoginOutcome.LockedOut, (await _service.LoginAsync("dave", "correct horse battery", default)).Outcome);
        }

        [Fact]
        public async Task Disabled_or_unknown_accounts_cannot_sign_in()
        {
            await _service.CreateAsync("erin", "correct horse battery", ModeratorRoles.Moderator, "test", default);
            var erin = await _db.Moderators.SingleAsync(m => m.UserName == "erin");
            await _service.CreateAsync("root", "correct horse battery", ModeratorRoles.Admin, "test", default);
            var root = await _db.Moderators.SingleAsync(m => m.UserName == "root");

            Assert.Null(await _service.UpdateAsync(erin.Id, ModeratorRoles.Moderator, isActive: false, root.Id, "root", default));
            Assert.Equal(LoginOutcome.InvalidCredentials, (await _service.LoginAsync("erin", "correct horse battery", default)).Outcome);
            Assert.Equal(LoginOutcome.InvalidCredentials, (await _service.LoginAsync("nobody", "correct horse battery", default)).Outcome);
        }

        [Fact]
        public async Task An_administrator_cannot_disable_or_demote_himself()
        {
            await _service.CreateAsync("root", "correct horse battery", ModeratorRoles.Admin, "test", default);
            var root = await _db.Moderators.SingleAsync();
            Assert.NotNull(await _service.UpdateAsync(root.Id, ModeratorRoles.Moderator, true, root.Id, "root", default));
            Assert.NotNull(await _service.UpdateAsync(root.Id, ModeratorRoles.Admin, false, root.Id, "root", default));
        }

        [Fact]
        public async Task Changing_the_password_requires_the_current_one_and_changes_the_stamp()
        {
            await _service.CreateAsync("frank", "correct horse battery", ModeratorRoles.Moderator, "test", default);
            var frank = await _db.Moderators.SingleAsync();
            var stamp = frank.SecurityStamp;

            Assert.NotNull(await _service.SetPasswordAsync(frank.Id, "wrong current pw", "a brand new password", true, "frank", default));
            Assert.Null(await _service.SetPasswordAsync(frank.Id, "correct horse battery", "a brand new password", true, "frank", default));

            Assert.NotEqual(stamp, (await _db.Moderators.SingleAsync()).SecurityStamp);
            Assert.Equal(LoginOutcome.Success, (await _service.LoginAsync("frank", "a brand new password", default)).Outcome);
            Assert.True(await _db.ModerationLog.AnyAsync(e => e.Action == ModerationActions.PasswordChanged));
        }
    }
}
