using Microsoft.EntityFrameworkCore;
using SafeSpotAPI.Models;

namespace SafeSpotAPI.Data
{
    public class ReportDbContext : DbContext
    {
        public ReportDbContext(DbContextOptions<ReportDbContext> options) : base(options) { }

        /// <summary>Reports waiting for moderation.</summary>
        public DbSet<Report> Reports => Set<Report>();

        /// <summary>Reports accepted by a moderator (public).</summary>
        public DbSet<ReportValidated> ValidatedReports => Set<ReportValidated>();

        public DbSet<Moderator> Moderators => Set<Moderator>();

        public DbSet<ModerationLogEntry> ModerationLog => Set<ModerationLogEntry>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ReportValidated>().ToTable("ValidatedReports");

            // Used to decide whether an uploaded file belongs to a public report.
            modelBuilder.Entity<ReportValidated>().HasIndex(r => r.Image);
            modelBuilder.Entity<ReportValidated>().HasIndex(r => r.Audio);
            modelBuilder.Entity<Report>().HasIndex(r => r.CreatedAt);

            modelBuilder.Entity<Moderator>().HasIndex(m => m.UserName).IsUnique();

            modelBuilder.Entity<ModerationLogEntry>().ToTable("ModerationLog");
            modelBuilder.Entity<ModerationLogEntry>().HasIndex(e => e.At);
        }
    }
}
