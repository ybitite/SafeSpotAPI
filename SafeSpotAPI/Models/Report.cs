using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SafeSpotAPI.Models
{
    /// <summary>
    /// A report sent by the app and waiting for moderation (table Reports).
    /// </summary>
    public class Report
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        public double Longitude { get; set; }
        public double Latitude { get; set; }

        /// <summary>When the incident happened (UTC), as given by the reporter.</summary>
        public DateTime Date_Time { get; set; }

        /// <summary>Nullable: a report can be a voice memo only.</summary>
        public string? Description { get; set; }

        /// <summary>Stored file name of the photo (random GUID + extension), if any.</summary>
        [MaxLength(64)]
        public string? Image { get; set; }

        /// <summary>Stored file name of the voice memo, if any.</summary>
        [MaxLength(64)]
        public string? Audio { get; set; }

        /// <summary>When the server received the report (UTC).</summary>
        public DateTime CreatedAt { get; set; }
    }
}
