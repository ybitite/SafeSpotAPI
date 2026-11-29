using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SafeSpotAPI.Data
{
    /// <summary>
    /// Used by the dotnet-ef tools only. Migrations are written for SQL Server (production), whatever
    /// the local environment: without this, a Development run (SQLite) would generate SQLite migrations.
    /// No database connection is opened to add a migration or produce a script.
    /// </summary>
    public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ReportDbContext>
    {
        public ReportDbContext CreateDbContext(string[] args)
        {
            var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
                ?? @"Server=(localdb)\mssqllocaldb;Database=SafeSpotDb;Trusted_Connection=True;TrustServerCertificate=True";
            var options = new DbContextOptionsBuilder<ReportDbContext>()
                .UseSqlServer(connectionString)
                .Options;
            return new ReportDbContext(options);
        }
    }
}
