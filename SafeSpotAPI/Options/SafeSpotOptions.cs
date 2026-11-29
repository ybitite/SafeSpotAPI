namespace SafeSpotAPI.Options
{
    /// <summary>Database settings (section "Database").</summary>
    public class DatabaseOptions
    {
        public const string Section = "Database";

        /// <summary>"SqlServer" (default, production) or "Sqlite" (local development, tests).</summary>
        public string Provider { get; set; } = "SqlServer";

        /// <summary>Apply EF Core migrations at startup (SQL Server). Off by default in production.</summary>
        public bool MigrateOnStartup { get; set; }

        /// <summary>Insert a few demo reports when the database is empty.</summary>
        public bool SeedDemoData { get; set; }

        public bool IsSqlite => string.Equals(Provider, "Sqlite", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Uploaded files (section "Storage").</summary>
    public class StorageOptions
    {
        public const string Section = "Storage";

        /// <summary>Folder of uploaded photos and voice memos, absolute or relative to the content root.
        /// Not under wwwroot: files are served by UploadsController, which checks access.</summary>
        public string UploadsPath { get; set; } = "App_Data/uploads";

        /// <summary>Maximum size of one uploaded file, in bytes (default 10 MB).</summary>
        public long MaxFileBytes { get; set; } = 10 * 1024 * 1024;
    }

    /// <summary>Request limits per client IP address (section "RateLimiting").</summary>
    public class RateLimitingOptions
    {
        public const string Section = "RateLimiting";

        /// <summary>Reports a single IP can submit per window.</summary>
        public int SubmitPermitLimit { get; set; } = 10;
        public int SubmitWindowSeconds { get; set; } = 900;

        /// <summary>Login attempts per IP per window (accounts are also locked after 5 failures).</summary>
        public int LoginPermitLimit { get; set; } = 10;
        public int LoginWindowSeconds { get; set; } = 300;

        /// <summary>All other requests per IP per minute.</summary>
        public int GlobalPermitLimitPerMinute { get; set; } = 300;
    }

    /// <summary>First administrator account, created only when there is no moderator yet (section "Admin").</summary>
    public class AdminBootstrapOptions
    {
        public const string Section = "Admin";

        public string Username { get; set; } = "admin";

        /// <summary>Never commit it: use dotnet user-secrets or the Admin__Password environment variable.</summary>
        public string? Password { get; set; }
    }
}
