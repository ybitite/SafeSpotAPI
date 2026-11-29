using System.ComponentModel.DataAnnotations;

namespace SafeSpotAPI.Models
{
    /// <summary>Actions recorded in the moderation journal.</summary>
    public static class ModerationActions
    {
        public const string Validated = "Validated";
        public const string Rejected = "Rejected";
        public const string EditedValidated = "EditedValidated";
        public const string DeletedValidated = "DeletedValidated";
        public const string ModeratorCreated = "ModeratorCreated";
        public const string ModeratorUpdated = "ModeratorUpdated";
        public const string PasswordChanged = "PasswordChanged";
    }

    /// <summary>
    /// Audit trail of the moderation panel: who did what, when, on which report.
    /// </summary>
    public class ModerationLogEntry
    {
        public long Id { get; set; }

        public DateTime At { get; set; }

        [MaxLength(64)]
        public string ModeratorUserName { get; set; } = string.Empty;

        [MaxLength(32)]
        public string Action { get; set; } = string.Empty;

        /// <summary>Report concerned (pending id for Validated/Rejected, validated id otherwise).</summary>
        public int? ReportId { get; set; }

        [MaxLength(1000)]
        public string? Details { get; set; }
    }
}
