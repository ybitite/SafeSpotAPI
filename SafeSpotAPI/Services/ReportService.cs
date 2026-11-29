using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SafeSpotAPI.Contracts;
using SafeSpotAPI.Data;
using SafeSpotAPI.Models;
using SafeSpotAPI.Options;

namespace SafeSpotAPI.Services
{
    /// <summary>Outcome of an operation that can fail for a reason shown to the user.</summary>
    public record OperationResult(bool Succeeded, string? Error = null, int? Id = null)
    {
        public static OperationResult Ok(int? id = null) => new(true, null, id);
        public static OperationResult Fail(string error) => new(false, error);
    }

    /// <summary>
    /// Report life cycle: submission by the app, then validation, rejection, edition and deletion
    /// by moderators. Every moderation action is written to the moderation journal.
    /// </summary>
    public class ReportService
    {
        public const int MaxCommentLength = 1000;

        private readonly ReportDbContext _db;
        private readonly IFileStorage _storage;
        private readonly StorageOptions _storageOptions;
        private readonly ILogger<ReportService> _logger;
        private readonly TimeProvider _clock;

        public ReportService(ReportDbContext db, IFileStorage storage, IOptions<StorageOptions> storageOptions,
            ILogger<ReportService> logger, TimeProvider clock)
        {
            _db = db;
            _storage = storage;
            _storageOptions = storageOptions.Value;
            _logger = logger;
            _clock = clock;
        }

        private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

        /// <summary>Validated reports, most recent validation first, one page at a time.</summary>
        public async Task<(IReadOnlyList<ValidatedReportDto> Items, int Total)> GetValidatedPageAsync(PageQuery query, CancellationToken ct)
        {
            var total = await _db.ValidatedReports.CountAsync(ct);
            var items = await _db.ValidatedReports.AsNoTracking()
                .OrderByDescending(r => r.Id)
                .Skip(query.Skip).Take(query.PageSize)
                .Select(r => new ValidatedReportDto(r.Id, r.Longitude, r.Latitude, r.Date_Time, r.Description,
                    r.Image, r.Audio, r.Comment, r.Date_Time_Validation))
                .ToListAsync(ct);
            return (items, total);
        }

        public Task<ValidatedReportDto?> GetValidatedAsync(int id, CancellationToken ct) =>
            _db.ValidatedReports.AsNoTracking().Where(r => r.Id == id)
                .Select(r => new ValidatedReportDto(r.Id, r.Longitude, r.Latitude, r.Date_Time, r.Description,
                    r.Image, r.Audio, r.Comment, r.Date_Time_Validation))
                .FirstOrDefaultAsync(ct);

        /// <summary>Stores a new pending report and its files. Files are checked by extension, size and content.</summary>
        public async Task<OperationResult> CreateAsync(CreateReportRequest request, CancellationToken ct)
        {
            var savedFiles = new List<string>();
            try
            {
                string? image = null;
                string? audio = null;
                if (request.Image is { Length: > 0 })
                {
                    var (name, error) = await SaveUploadAsync(request.Image, UploadKind.Image, ct);
                    if (error is not null) return OperationResult.Fail(error);
                    image = name;
                    savedFiles.Add(name!);
                }
                if (request.Audio is { Length: > 0 })
                {
                    var (name, error) = await SaveUploadAsync(request.Audio, UploadKind.Audio, ct);
                    if (error is not null)
                    {
                        CleanUp(savedFiles);
                        return OperationResult.Fail(error);
                    }
                    audio = name;
                    savedFiles.Add(name!);
                }

                var report = new Report
                {
                    Longitude = request.Longitude,
                    Latitude = request.Latitude,
                    Date_Time = request.Date_Time!.Value.UtcDateTime,
                    Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
                    Image = image,
                    Audio = audio,
                    CreatedAt = UtcNow
                };
                _db.Reports.Add(report);
                await _db.SaveChangesAsync(ct);
                _logger.LogInformation("Report {ReportId} received (image: {HasImage}, audio: {HasAudio})",
                    report.Id, image is not null, audio is not null);
                return OperationResult.Ok(report.Id);
            }
            catch
            {
                // Never leave orphan files when the database write fails.
                CleanUp(savedFiles);
                throw;
            }
        }

        private async Task<(string? Name, string? Error)> SaveUploadAsync(IFormFile file, UploadKind kind, CancellationToken ct)
        {
            var label = kind == UploadKind.Image ? "image" : "audio";
            var extension = FileSignatureValidator.NormalizeExtension(file.FileName, kind);
            if (extension is null)
            {
                return (null, $"The {label} type is not allowed. Accepted: {string.Join(", ", FileSignatureValidator.ExtensionsFor(kind))}.");
            }
            if (file.Length > _storageOptions.MaxFileBytes)
            {
                return (null, $"The {label} is too large ({_storageOptions.MaxFileBytes / (1024 * 1024)} MB maximum).");
            }

            await using var stream = file.OpenReadStream();
            var header = new byte[FileSignatureValidator.HeaderLength];
            var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
            if (!FileSignatureValidator.MatchesSignature(header.AsSpan(0, read), extension))
            {
                _logger.LogWarning("Upload refused: content of {Label} does not match its extension {Extension}", label, extension);
                return (null, $"The {label} content does not match its file type.");
            }

            stream.Position = 0;
            var name = await _storage.SaveAsync(stream, extension, ct);
            return (name, null);
        }

        private void CleanUp(IEnumerable<string> files)
        {
            foreach (var file in files)
            {
                _storage.Delete(file);
            }
        }

        /// <summary>Moves a pending report to the validated (public) reports.</summary>
        public async Task<OperationResult> ValidateAsync(int pendingId, string? comment, string? description, string moderator, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(comment))
                return OperationResult.Fail("A comment is required to validate a report.");
            if (comment.Length > MaxCommentLength)
                return OperationResult.Fail($"The comment is limited to {MaxCommentLength} characters.");
            if (description is { Length: > CreateReportRequest.MaxDescriptionLength })
                return OperationResult.Fail($"The description is limited to {CreateReportRequest.MaxDescriptionLength} characters.");

            var report = await _db.Reports.FindAsync(new object[] { pendingId }, ct);
            if (report is null)
                return OperationResult.Fail("This report no longer exists (already moderated?).");

            var validated = new ReportValidated
            {
                Longitude = report.Longitude,
                Latitude = report.Latitude,
                Date_Time = report.Date_Time,
                // The moderator may correct the description before publishing it.
                Description = string.IsNullOrWhiteSpace(description) ? report.Description : description.Trim(),
                Image = report.Image,
                Audio = report.Audio,
                Comment = comment.Trim(),
                Date_Time_Validation = UtcNow,
                ValidatedBy = moderator
            };
            _db.ValidatedReports.Add(validated);
            _db.Reports.Remove(report);
            await _db.SaveChangesAsync(ct);
            // Journal entry written once the validated report has its id.
            Journal(moderator, ModerationActions.Validated, validated.Id, $"From pending report #{pendingId}.");
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Report {PendingId} validated as {ValidatedId} by {Moderator}", pendingId, validated.Id, moderator);
            return OperationResult.Ok(validated.Id);
        }

        /// <summary>Rejects a pending report: it is deleted with its files.</summary>
        public async Task<OperationResult> RejectAsync(int pendingId, string? reason, string moderator, CancellationToken ct)
        {
            var report = await _db.Reports.FindAsync(new object[] { pendingId }, ct);
            if (report is null)
                return OperationResult.Fail("This report no longer exists (already moderated?).");

            _db.Reports.Remove(report);
            Journal(moderator, ModerationActions.Rejected, pendingId, Truncate(reason));
            await _db.SaveChangesAsync(ct);
            CleanUp(new[] { report.Image, report.Audio }.OfType<string>());
            _logger.LogInformation("Report {PendingId} rejected by {Moderator}", pendingId, moderator);
            return OperationResult.Ok(pendingId);
        }

        /// <summary>Edits the public text of a validated report.</summary>
        public async Task<OperationResult> UpdateValidatedAsync(int id, string? description, string? comment, string moderator, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(comment))
                return OperationResult.Fail("The comment cannot be empty.");
            if (comment.Length > MaxCommentLength || description is { Length: > CreateReportRequest.MaxDescriptionLength })
                return OperationResult.Fail("Text too long.");

            var report = await _db.ValidatedReports.FindAsync(new object[] { id }, ct);
            if (report is null)
                return OperationResult.Fail("This report no longer exists.");

            report.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            report.Comment = comment.Trim();
            Journal(moderator, ModerationActions.EditedValidated, id, null);
            await _db.SaveChangesAsync(ct);
            return OperationResult.Ok(id);
        }

        /// <summary>Removes a validated report from the map, with its files.</summary>
        public async Task<OperationResult> DeleteValidatedAsync(int id, string moderator, CancellationToken ct)
        {
            var report = await _db.ValidatedReports.FindAsync(new object[] { id }, ct);
            if (report is null)
                return OperationResult.Fail("This report no longer exists.");

            _db.ValidatedReports.Remove(report);
            Journal(moderator, ModerationActions.DeletedValidated, id, Truncate(report.Description));
            await _db.SaveChangesAsync(ct);
            CleanUp(new[] { report.Image, report.Audio }.OfType<string>());
            _logger.LogInformation("Validated report {Id} deleted by {Moderator}", id, moderator);
            return OperationResult.Ok(id);
        }

        /// <summary>True when the file belongs to a validated report, i.e. may be served to anyone.</summary>
        public Task<bool> IsPublicFileAsync(string fileName, CancellationToken ct) =>
            _db.ValidatedReports.AnyAsync(r => r.Image == fileName || r.Audio == fileName, ct);

        private void Journal(string moderator, string action, int? reportId, string? details)
        {
            _db.ModerationLog.Add(new ModerationLogEntry
            {
                At = UtcNow,
                ModeratorUserName = moderator,
                Action = action,
                ReportId = reportId,
                Details = details
            });
        }

        private static string? Truncate(string? text) =>
            text is null ? null : text.Length <= 1000 ? text : text[..1000];
    }
}
