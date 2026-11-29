using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;

namespace SafeSpotAPI.Models
{
    public class Report
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }

        [Range(-180, 180)]
        public double Longitude { get; set; }
        [Range(-90, 90)]
        public double Latitude { get; set; }
        public DateTime Date_Time { get; set; }
        public string? Description { get; set; } // Nullable: a report can be a voice memo only
        public string? Image { get; set; } // Make Image nullable
        public string? Audio { get; set; } // Make Audio nullable
    }
}