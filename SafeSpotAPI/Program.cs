using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using SafeSpotAPI.Data;

var builder = WebApplication.CreateBuilder(args);

// Database: the connection string comes from configuration (appsettings, user-secrets or the
// environment variable ConnectionStrings__DefaultConnection). Never commit a password here.
builder.Services.AddDbContext<ReportDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddControllersWithViews();

// OpenAPI description of the endpoints, exposed in Development only (/swagger).
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

// MIME types of the uploaded voice memos (.m4a = MPEG-4/AAC recorded by the Android app,
// .3gp = older recordings). Unknown extensions are not served by the static file middleware.
var provider = new FileExtensionContentTypeProvider();
provider.Mappings[".m4a"] = "audio/mp4";
provider.Mappings[".3gp"] = "audio/3gpp";

// Enable static file serving
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = provider
});

// Uploaded images and audio files, served under /uploads
var uploadsPath = Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "uploads");
Directory.CreateDirectory(uploadsPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadsPath),
    RequestPath = "/uploads",
    ContentTypeProvider = provider,
    // Uploaded files are user content: forbid MIME sniffing.
    OnPrepareResponse = ctx => ctx.Context.Response.Headers["X-Content-Type-Options"] = "nosniff"
});

app.UseRouting();

app.UseAuthorization();

// /admin -> moderation panel (protected by [AdminBasicAuth], see Security/AdminBasicAuthAttribute.cs)
app.MapControllerRoute(
    name: "admin",
    pattern: "admin",
    defaults: new { controller = "Reports", action = "AdminPanel" });

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Reports}/{action=Index}/{id?}");

app.MapControllers();

// Check the database connection at startup (logged only, the application still starts).
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
    try
    {
        // The EF migrations in Migrations/ are out of date (they describe an older single-table schema).
        // In Development, create the database from the current model when it does not exist yet.
        if (app.Environment.IsDevelopment() && dbContext.Database.EnsureCreated())
        {
            app.Logger.LogInformation("Development database created from the current model.");
        }
        if (!dbContext.Database.CanConnect())
        {
            app.Logger.LogWarning("Database not reachable: check ConnectionStrings:DefaultConnection.");
        }
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Database connection check failed.");
    }
}

app.Run();
