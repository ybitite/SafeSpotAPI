using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SafeSpotAPI.Models
{
    /// <summary>
    /// A report accepted by a moderator and returned to the app (table ValidatedReports).
    /// </summary>
    public class ReportValidated
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        public double Longitude { get; set; }
        public double Latitude { get; set; }
        public DateTime Date_Time { get; set; }
        public string? Description { get; set; }

        [MaxLength(64)]
        public string? Image { get; set; }

        [MaxLength(64)]
        public string? Audio { get; set; }

        /// <summary>Public comment written by the moderator.</summary>
        public string? Comment { get; set; }

        public DateTime Date_Time_Validation { get; set; }

        /// <summary>User name of the moderator who validated the report (never exposed publicly).</summary>
        [MaxLength(64)]
        public string? ValidatedBy { get; set; }
    }
}
