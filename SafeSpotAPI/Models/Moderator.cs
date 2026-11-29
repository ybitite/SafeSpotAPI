using System.ComponentModel.DataAnnotations;

namespace SafeSpotAPI.Models
{
    /// <summary>Roles of the moderation panel.</summary>
    public static class ModeratorRoles
    {
        /// <summary>Validates, rejects and edits reports.</summary>
        public const string Moderator = "Moderator";

        /// <summary>Everything a moderator does, plus managing moderator accounts.</summary>
        public const string Admin = "Admin";

        public static readonly string[] All = { Moderator, Admin };
    }

    /// <summary>
    /// An account of the moderation panel. Passwords are stored as ASP.NET Core Identity hashes
    /// (PBKDF2, salted); the security stamp changes whenever the account changes, which signs out
    /// existing sessions.
    /// </summary>
    public class Moderator
    {
        public int Id { get; set; }

        [MaxLength(64)]
        public string UserName { get; set; } = string.Empty;

        [MaxLength(512)]
        public string PasswordHash { get; set; } = string.Empty;

        [MaxLength(16)]
        public string Role { get; set; } = ModeratorRoles.Moderator;

        public bool IsActive { get; set; } = true;

        [MaxLength(64)]
        public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

        public int FailedLoginCount { get; set; }

        public DateTime? LockoutEndUtc { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime? LastLoginAt { get; set; }
    }
}
