using System.ComponentModel.DataAnnotations;

namespace SafeSpotAPI.Contracts
{
    /// <summary>
    /// Body of POST /api/reports (multipart/form-data), as sent by the Android app:
    /// description, longitude, latitude, date_Time, and optional "image" and "audio" files.
    /// </summary>
    public class CreateReportRequest : IValidatableObject
    {
        public const int MaxDescriptionLength = 2000;

        [MaxLength(MaxDescriptionLength)]
        public string? Description { get; set; }

        [Range(-180, 180)]
        public double Longitude { get; set; }

        [Range(-90, 90)]
        public double Latitude { get; set; }

        /// <summary>When the incident happened, ISO 8601 with offset (the app sends UTC, "...Z").</summary>
        [Required]
        public DateTimeOffset? Date_Time { get; set; }

        public IFormFile? Image { get; set; }

        public IFormFile? Audio { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            var hasAudio = Audio is { Length: > 0 };
            if (string.IsNullOrWhiteSpace(Description) && !hasAudio)
            {
                yield return new ValidationResult(
                    "A description or a voice memo is required.", new[] { nameof(Description), nameof(Audio) });
            }

            // (0, 0) is what a phone without location sends: never a real incident position.
            if (Longitude == 0 && Latitude == 0)
            {
                yield return new ValidationResult(
                    "The position (0, 0) is not a valid incident location.", new[] { nameof(Longitude), nameof(Latitude) });
            }

            if (Date_Time is { } date)
            {
                var now = DateTimeOffset.UtcNow;
                if (date > now.AddDays(1))
                {
                    yield return new ValidationResult("The incident date is in the future.", new[] { nameof(Date_Time) });
                }
                else if (date < now.AddYears(-1))
                {
                    yield return new ValidationResult("The incident date is more than one year old.", new[] { nameof(Date_Time) });
                }
            }
        }
    }

    /// <summary>Validated report as returned to the app (JSON names unchanged since 2025).</summary>
    public record ValidatedReportDto(
        int Id,
        double Longitude,
        double Latitude,
        DateTime Date_Time,
        string? Description,
        string? Image,
        string? Audio,
        string? Comment,
        DateTime Date_Time_Validation);

    /// <summary>Response of POST /api/reports.</summary>
    public record CreatedReportDto(int Id, string Status, DateTime CreatedAt);

    /// <summary>Paging parameters shared by lists (page starts at 1).</summary>
    public class PageQuery
    {
        public const int DefaultPageSize = 100;
        public const int MaxPageSize = 500;

        [Range(1, int.MaxValue)]
        public int Page { get; set; } = 1;

        [Range(1, MaxPageSize)]
        public int PageSize { get; set; } = DefaultPageSize;

        public int Skip => (Page - 1) * PageSize;
    }
}
