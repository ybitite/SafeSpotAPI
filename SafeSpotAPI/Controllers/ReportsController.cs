using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafeSpotAPI.Data;
using SafeSpotAPI.Models;
using SafeSpotAPI.Security;

namespace SafeSpotAPI.Controllers
{
    /// <summary>
    /// Public API used by the SafeSpot Android app (list validated reports, submit a report)
    /// and moderation endpoints used by the admin panel (validate, reject, delete).
    /// </summary>
    [Route("api/reports")]
    [ApiController]
    public class ReportsController : Controller
    {
        /// <summary>Maximum size of one uploaded file (image or audio).</summary>
        private const long MaxFileSize = 10 * 1024 * 1024;

        // Only these extensions are stored. Anything else (.html, .svg, .js, .exe...) is refused,
        // because uploads are served back from /uploads on the same origin as the admin panel.
        private static readonly HashSet<string> AllowedImageExtensions =
            new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".heic" };

        private static readonly HashSet<string> AllowedAudioExtensions =
            new(StringComparer.OrdinalIgnoreCase) { ".m4a", ".mp4", ".aac", ".3gp", ".mp3", ".ogg", ".wav" };

        private readonly ReportDbContext _db;
        private readonly ILogger<ReportsController> _logger;
        private readonly IWebHostEnvironment _webHostEnvironment;

        public ReportsController(ReportDbContext contextDb, ILogger<ReportsController> logger, IWebHostEnvironment webHostEnvironment)
        {
            _db = contextDb;
            _logger = logger;
            _webHostEnvironment = webHostEnvironment;
        }

        /// <summary>Lists the validated reports (shown on the map of the app).</summary>
        [HttpGet]
        public async Task<ActionResult<IEnumerable<ReportValidated>>> GetReports()
        {
            return await _db.ValidatedReports.AsNoTracking().ToListAsync();
        }

        /// <summary>Gets one validated report.</summary>
        [HttpGet("{id:int}")]
        public async Task<ActionResult<ReportValidated>> GetReport(int id)
        {
            var reportValidated = await _db.ValidatedReports.FindAsync(id);
            if (reportValidated == null)
                return NotFound();
            return reportValidated;
        }

        /// <summary>
        /// Submits a new report (multipart/form-data): description, longitude, latitude, date_Time,
        /// and optional "image" and "audio" files. The report waits for moderation.
        /// </summary>
        [HttpPost]
        [RequestSizeLimit(2 * MaxFileSize + 64 * 1024)]
        public async Task<ActionResult<Report>> AddReport([FromForm] Report report, IFormFile? image, IFormFile? audio)
        {
            if (report == null)
            {
                return BadRequest("Report data is missing.");
            }

            // Fields set by the server only.
            report.Id = 0;
            report.Image = null;
            report.Audio = null;

            _logger.LogInformation("AddReport: Longitude {Longitude}, Latitude {Latitude}, Date_Time {DateTime}",
                report.Longitude, report.Latitude, report.Date_Time);

            if (image != null && image.Length > 0)
            {
                var (fileName, error) = await SaveUploadAsync(image, AllowedImageExtensions);
                if (error != null)
                    return error;
                report.Image = fileName;
            }

            if (audio != null && audio.Length > 0)
            {
                var (fileName, error) = await SaveUploadAsync(audio, AllowedAudioExtensions);
                if (error != null)
                    return error;
                report.Audio = fileName;
            }

            _db.Reports.Add(report);
            await _db.SaveChangesAsync();
            _logger.LogInformation("AddReport: Report added successfully - ID: {Id}", report.Id);

            return CreatedAtAction(nameof(GetReport), new { id = report.Id }, report);
        }

        /// <summary>
        /// Saves an uploaded file under wwwroot/uploads with a random name (GUID) and a whitelisted extension.
        /// </summary>
        private async Task<(string? FileName, ActionResult? Error)> SaveUploadAsync(IFormFile file, HashSet<string> allowedExtensions)
        {
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(extension))
            {
                _logger.LogWarning("Upload refused: extension {Extension} not allowed.", extension);
                return (null, BadRequest($"File type '{extension}' is not allowed."));
            }
            if (file.Length > MaxFileSize)
            {
                return (null, BadRequest("File is too large (10 MB maximum)."));
            }

            var fileName = Guid.NewGuid().ToString() + extension;
            var uploadsDirectory = Path.Combine(_webHostEnvironment.ContentRootPath, "wwwroot", "uploads");
            Directory.CreateDirectory(uploadsDirectory);
            var filePath = Path.Combine(uploadsDirectory, fileName);

            try
            {
                await using var fileStream = new FileStream(filePath, FileMode.Create);
                await file.CopyToAsync(fileStream);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving upload to disk.");
                return (null, StatusCode(500, "Error saving file."));
            }

            return (fileName, null);
        }

        public class ValidateRequest
        {
            public string? Comment { get; set; }

            /// <summary>Description possibly corrected by the moderator (optional).</summary>
            public string? Description { get; set; }
        }

        /// <summary>Validates a pending report: it is moved to ValidatedReports and becomes public.</summary>
        [HttpPost("validate/{id:int}")]
        [AdminBasicAuth]
        public async Task<IActionResult> ValidateReport(int id, [FromForm] ValidateRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Comment))
                return BadRequest("Le commentaire est requis pour la validation.");

            var report = await _db.Reports.FindAsync(id);
            if (report == null)
                return NotFound();

            var validatedReport = new ReportValidated
            {
                Longitude = report.Longitude,
                Latitude = report.Latitude,
                Date_Time = report.Date_Time,
                // The admin panel lets the moderator correct the description before publishing it.
                Description = string.IsNullOrWhiteSpace(request.Description) ? report.Description : request.Description.Trim(),
                Image = report.Image,
                Audio = report.Audio,
                Comment = request.Comment.Trim(),
                Date_Time_Validation = DateTime.UtcNow
            };

            _db.ValidatedReports.Add(validatedReport);
            _db.Reports.Remove(report);
            await _db.SaveChangesAsync();

            // Back to the admin panel (relative URL: works locally and on any host).
            return Redirect("/admin");
        }

        /// <summary>Rejects (deletes) a pending report.</summary>
        [HttpDelete("{id:int}")]
        [AdminBasicAuth]
        public async Task<IActionResult> DeleteReport(int id)
        {
            var report = await _db.Reports.FindAsync(id);
            if (report == null)
                return NotFound();

            _db.Reports.Remove(report);
            await _db.SaveChangesAsync();
            return NoContent();
        }

        /// <summary>Deletes a validated report (removes it from the map).</summary>
        [HttpDelete("DeleteValidated/{id:int}")]
        [AdminBasicAuth]
        public async Task<IActionResult> DeleteReportValidated(int id)
        {
            var reportValidated = await _db.ValidatedReports.FindAsync(id);
            if (reportValidated == null)
                return NotFound();

            _db.ValidatedReports.Remove(reportValidated);
            await _db.SaveChangesAsync();
            return NoContent();
        }

        /// <summary>Moderation panel (also reachable at /admin).</summary>
        [HttpGet("admin")]
        [AdminBasicAuth]
        public async Task<IActionResult> AdminPanel()
        {
            var viewModel = new AdminViewModel
            {
                PendingReports = await _db.Reports.AsNoTracking().ToListAsync(),
                ValidatedReports = await _db.ValidatedReports.AsNoTracking().ToListAsync()
            };
            return View("~/Views/Admin/AdminPanel.cshtml", viewModel);
        }
    }
}
