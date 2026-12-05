using System.ComponentModel.DataAnnotations;

namespace SafeSpotAPI.Models
{
    /// <summary>One page of a list, with what the pager needs.</summary>
    public class PagedList<T>
    {
        public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
        public int Page { get; init; } = 1;
        public int PageSize { get; init; } = 20;
        public int Total { get; init; }
        public int TotalPages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    }

    /// <summary>Moderation panel home: pending and validated reports.</summary>
    public class AdminIndexViewModel
    {
        public PagedList<Report> Pending { get; init; } = new();
        public PagedList<ReportValidated> Validated { get; init; } = new();

        /// <summary>Search text applied to validated reports (description or comment).</summary>
        public string? Search { get; init; }
    }

    public class JournalViewModel
    {
        public PagedList<ModerationLogEntry> Entries { get; init; } = new();
    }

    public class LoginViewModel
    {
        [Required, MaxLength(64)]
        public string UserName { get; set; } = string.Empty;

        [Required, DataType(DataType.Password), MaxLength(128)]
        public string Password { get; set; } = string.Empty;

        public string? ReturnUrl { get; set; }
    }

    public class ChangePasswordViewModel
    {
        [Required, DataType(DataType.Password)]
        public string CurrentPassword { get; set; } = string.Empty;

        [Required, DataType(DataType.Password)]
        public string NewPassword { get; set; } = string.Empty;

        [Required, DataType(DataType.Password), Compare(nameof(NewPassword), ErrorMessage = "The two passwords differ.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class ModeratorsViewModel
    {
        public IReadOnlyList<Moderator> Moderators { get; init; } = Array.Empty<Moderator>();
        public int CurrentModeratorId { get; init; }
    }
}
