using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SafeSpotAPI.Models;
using SafeSpotAPI.Options;
using SafeSpotAPI.Services;

namespace SafeSpotAPI.Data
{
    /// <summary>
    /// Startup tasks: create or migrate the database, create the first administrator, insert demo data.
    /// </summary>
    public static class DbInitializer
    {
        public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
        {
            using var scope = services.CreateScope();
            var provider = scope.ServiceProvider;
            var db = provider.GetRequiredService<ReportDbContext>();
            var options = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            var environment = provider.GetRequiredService<IHostEnvironment>();
            var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("SafeSpotAPI.Startup");

            if (options.IsSqlite)
            {
                // SQLite is for local development and tests: schema built from the model.
                EnsureSqliteFolder(db.Database.GetConnectionString(), environment);
                await db.Database.EnsureCreatedAsync(ct);
            }
            else if (options.MigrateOnStartup)
            {
                await db.Database.MigrateAsync(ct);
                logger.LogInformation("Database migrations applied.");
            }

            await EnsureFirstAdministratorAsync(provider, db, environment, logger, ct);

            if (options.SeedDemoData && !await db.Reports.AnyAsync(ct) && !await db.ValidatedReports.AnyAsync(ct))
            {
                DemoData.Add(db, provider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Demo reports inserted.");
            }
        }

        private static void EnsureSqliteFolder(string? connectionString, IHostEnvironment environment)
        {
            var dataSource = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).DataSource;
            if (string.IsNullOrEmpty(dataSource) || dataSource == ":memory:" || dataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            var folder = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(environment.ContentRootPath, dataSource)));
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
        }

        private static async Task EnsureFirstAdministratorAsync(IServiceProvider provider, ReportDbContext db,
            IHostEnvironment environment, ILogger logger, CancellationToken ct)
        {
            if (await db.Moderators.AnyAsync(ct))
            {
                return;
            }

            var admin = provider.GetRequiredService<IOptions<AdminBootstrapOptions>>().Value;
            var password = admin.Password;
            var generated = false;
            if (string.IsNullOrEmpty(password))
            {
                if (!environment.IsDevelopment())
                {
                    logger.LogWarning("No moderator account exists. Set Admin__Username and Admin__Password to create the first administrator.");
                    return;
                }
                // Development only: a random password, printed once in the console.
                password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
                generated = true;
            }

            var policyError = ModeratorService.CheckPasswordPolicy(password);
            if (policyError is not null)
            {
                logger.LogError("First administrator not created: {Error}", policyError);
                return;
            }

            var hasher = provider.GetRequiredService<IPasswordHasher<Moderator>>();
            var moderator = new Moderator
            {
                UserName = ModeratorService.NormalizeUserName(admin.Username),
                Role = ModeratorRoles.Admin,
                CreatedAt = provider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime
            };
            moderator.PasswordHash = hasher.HashPassword(moderator, password);
            db.Moderators.Add(moderator);
            await db.SaveChangesAsync(ct);

            if (generated)
            {
                logger.LogWarning("Development administrator created: user '{UserName}', password '{Password}'. Change it in the panel.",
                    moderator.UserName, password);
            }
            else
            {
                logger.LogInformation("First administrator '{UserName}' created from configuration.", moderator.UserName);
            }
        }
    }

    /// <summary>A few realistic reports around Bern, used for local development and screenshots.</summary>
    public static class DemoData
    {
        public static void Add(ReportDbContext db, DateTime now)
        {
            // Whole seconds, like the dates sent by the app.
            now = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
            var validated = new (double Lat, double Lon, int DaysAgo, string Description, string Comment)[]
            {
                (46.94809, 7.44744, 2, "Street light out on the corner, the crossing is completely dark at night.", "Reported to the city lighting service."),
                (46.95112, 7.43862, 3, "Broken glass on the cycle lane near the station.", "Cleaning team informed."),
                (46.94660, 7.45120, 5, "Pothole in the middle of the road, cars swerve to avoid it.", "Signposted, repair planned."),
                (46.94420, 7.44010, 6, "Fallen tree branch blocking half of the footpath.", "Removed the next morning."),
                (46.95350, 7.45410, 8, "Traffic light for pedestrians stuck on red.", "Fixed by the maintenance team."),
                (46.94190, 7.45780, 10, "Flooding under the railway bridge after heavy rain.", "Drain cleared."),
                (46.95020, 7.42950, 12, "Damaged railing along the river path.", "Area secured with barriers."),
                (46.94870, 7.46200, 14, "Abandoned scooter lying across the pavement.", "Operator contacted.")
            };
            foreach (var r in validated)
            {
                db.ValidatedReports.Add(new ReportValidated
                {
                    Latitude = r.Lat,
                    Longitude = r.Lon,
                    Date_Time = now.AddDays(-r.DaysAgo),
                    Description = r.Description,
                    Comment = r.Comment,
                    Date_Time_Validation = now.AddDays(-r.DaysAgo).AddHours(5),
                    ValidatedBy = "demo"
                });
            }

            var pending = new (double Lat, double Lon, int HoursAgo, string Description)[]
            {
                (46.94720, 7.44390, 3, "Car parked on the zebra crossing every evening."),
                (46.95210, 7.44870, 6, "Loose paving stones in front of the school entrance."),
                (46.94530, 7.43650, 20, "Graffiti with insults on the bus shelter.")
            };
            foreach (var r in pending)
            {
                db.Reports.Add(new Report
                {
                    Latitude = r.Lat,
                    Longitude = r.Lon,
                    Date_Time = now.AddHours(-r.HoursAgo),
                    Description = r.Description,
                    CreatedAt = now.AddHours(-r.HoursAgo).AddMinutes(10)
                });
            }
        }
    }
}
