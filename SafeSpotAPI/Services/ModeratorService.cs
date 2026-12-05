using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SafeSpotAPI.Data;
using SafeSpotAPI.Models;

namespace SafeSpotAPI.Services
{
    public enum LoginOutcome
    {
        Success,
        InvalidCredentials,
        LockedOut
    }

    /// <summary>
    /// Moderator accounts: password checks with lockout, creation and administration.
    /// </summary>
    public class ModeratorService
    {
        public const int MinPasswordLength = 12;
        public const int MaxPasswordLength = 128;
        public const int MaxFailedLogins = 5;
        public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

        private readonly ReportDbContext _db;
        private readonly IPasswordHasher<Moderator> _hasher;
        private readonly ILogger<ModeratorService> _logger;
        private readonly TimeProvider _clock;

        // Hash compared when the user name does not exist, so the response time does not reveal valid names.
        private static readonly Lazy<string> DummyHash = new(() =>
            new PasswordHasher<Moderator>().HashPassword(new Moderator(), Guid.NewGuid().ToString()));

        public ModeratorService(ReportDbContext db, IPasswordHasher<Moderator> hasher, ILogger<ModeratorService> logger, TimeProvider clock)
        {
            _db = db;
            _hasher = hasher;
            _logger = logger;
            _clock = clock;
        }

        private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

        /// <summary>Password rule: 12 to 128 characters. Returns an error message or null.</summary>
        public static string? CheckPasswordPolicy(string? password)
        {
            if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
                return $"The password must contain at least {MinPasswordLength} characters.";
            if (password.Length > MaxPasswordLength)
                return $"The password is limited to {MaxPasswordLength} characters.";
            return null;
        }

        public static string NormalizeUserName(string? userName) => (userName ?? string.Empty).Trim().ToLowerInvariant();

        public Task<Moderator?> FindAsync(int id, CancellationToken ct) => _db.Moderators.FirstOrDefaultAsync(m => m.Id == id, ct);

        public Task<List<Moderator>> ListAsync(CancellationToken ct) =>
            _db.Moderators.AsNoTracking().OrderBy(m => m.UserName).ToListAsync(ct);

        public Task<bool> AnyAsync(CancellationToken ct) => _db.Moderators.AnyAsync(ct);

        /// <summary>Checks the credentials. Five failures lock the account for 15 minutes.</summary>
        public async Task<(LoginOutcome Outcome, Moderator? Moderator)> LoginAsync(string? userName, string? password, CancellationToken ct)
        {
            var name = NormalizeUserName(userName);
            var moderator = await _db.Moderators.FirstOrDefaultAsync(m => m.UserName == name, ct);
            if (moderator is null || !moderator.IsActive || string.IsNullOrEmpty(password))
            {
                _hasher.VerifyHashedPassword(new Moderator(), DummyHash.Value, password ?? string.Empty);
                _logger.LogWarning("Failed login for {UserName}", name);
                return (LoginOutcome.InvalidCredentials, null);
            }

            if (moderator.LockoutEndUtc is { } end && end > UtcNow)
            {
                _logger.LogWarning("Login refused for locked account {UserName}", name);
                return (LoginOutcome.LockedOut, null);
            }

            var result = _hasher.VerifyHashedPassword(moderator, moderator.PasswordHash, password);
            if (result == PasswordVerificationResult.Failed)
            {
                moderator.FailedLoginCount++;
                if (moderator.FailedLoginCount >= MaxFailedLogins)
                {
                    moderator.LockoutEndUtc = UtcNow.Add(LockoutDuration);
                    moderator.FailedLoginCount = 0;
                    _logger.LogWarning("Account {UserName} locked after {Count} failed logins", name, MaxFailedLogins);
                }
                await _db.SaveChangesAsync(ct);
                _logger.LogWarning("Failed login for {UserName}", name);
                return (LoginOutcome.InvalidCredentials, null);
            }

            if (result == PasswordVerificationResult.SuccessRehashNeeded)
            {
                moderator.PasswordHash = _hasher.HashPassword(moderator, password);
            }
            moderator.FailedLoginCount = 0;
            moderator.LockoutEndUtc = null;
            moderator.LastLoginAt = UtcNow;
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Moderator {UserName} signed in", name);
            return (LoginOutcome.Success, moderator);
        }

        /// <summary>Creates an account. Returns an error message, or null on success.</summary>
        public async Task<string?> CreateAsync(string? userName, string? password, string role, string actor, CancellationToken ct)
        {
            var name = NormalizeUserName(userName);
            if (name.Length is < 3 or > 64 || !name.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_'))
                return "The user name must have 3 to 64 letters, digits, '.', '-' or '_'.";
            if (!ModeratorRoles.All.Contains(role))
                return "Unknown role.";
            var passwordError = CheckPasswordPolicy(password);
            if (passwordError is not null)
                return passwordError;
            if (await _db.Moderators.AnyAsync(m => m.UserName == name, ct))
                return "This user name is already taken.";

            var moderator = new Moderator { UserName = name, Role = role, CreatedAt = UtcNow };
            moderator.PasswordHash = _hasher.HashPassword(moderator, password!);
            _db.Moderators.Add(moderator);
            AddJournal(actor, ModerationActions.ModeratorCreated, $"{name} ({role})");
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Moderator {UserName} ({Role}) created by {Actor}", name, role, actor);
            return null;
        }

        /// <summary>Changes role and/or active state. An administrator cannot demote or disable himself.</summary>
        public async Task<string?> UpdateAsync(int id, string role, bool isActive, int actorId, string actor, CancellationToken ct)
        {
            if (!ModeratorRoles.All.Contains(role))
                return "Unknown role.";
            var moderator = await FindAsync(id, ct);
            if (moderator is null)
                return "Unknown account.";
            if (moderator.Id == actorId && (!isActive || role != ModeratorRoles.Admin))
                return "You cannot disable your own account or remove your own administrator role.";

            moderator.Role = role;
            moderator.IsActive = isActive;
            moderator.SecurityStamp = Guid.NewGuid().ToString("N"); // signs the account out everywhere
            AddJournal(actor, ModerationActions.ModeratorUpdated, $"{moderator.UserName}: role {role}, active {isActive}");
            await _db.SaveChangesAsync(ct);
            return null;
        }

        /// <summary>Sets a new password (administrator reset, or the user's own change after checking the current one).</summary>
        public async Task<string?> SetPasswordAsync(int id, string? currentPassword, string? newPassword, bool requireCurrent, string actor, CancellationToken ct)
        {
            var moderator = await FindAsync(id, ct);
            if (moderator is null)
                return "Unknown account.";
            if (requireCurrent && (string.IsNullOrEmpty(currentPassword)
                || _hasher.VerifyHashedPassword(moderator, moderator.PasswordHash, currentPassword) == PasswordVerificationResult.Failed))
                return "The current password is wrong.";
            var passwordError = CheckPasswordPolicy(newPassword);
            if (passwordError is not null)
                return passwordError;

            moderator.PasswordHash = _hasher.HashPassword(moderator, newPassword!);
            moderator.SecurityStamp = Guid.NewGuid().ToString("N");
            moderator.FailedLoginCount = 0;
            moderator.LockoutEndUtc = null;
            AddJournal(actor, ModerationActions.PasswordChanged, moderator.UserName);
            await _db.SaveChangesAsync(ct);
            return null;
        }

        private void AddJournal(string actor, string action, string details) =>
            _db.ModerationLog.Add(new ModerationLogEntry { At = UtcNow, ModeratorUserName = actor, Action = action, Details = details });
    }
}
