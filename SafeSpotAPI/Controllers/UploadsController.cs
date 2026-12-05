using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using SafeSpotAPI.Security;
using SafeSpotAPI.Services;

namespace SafeSpotAPI.Controllers
{
    /// <summary>
    /// Serves uploaded photos and voice memos at /uploads/{fileName} (the path used by the app).
    /// Files of validated reports are public; files of pending reports only for moderators.
    /// </summary>
    [ApiExplorerSettings(IgnoreApi = true)]
    [Route("uploads")]
    public class UploadsController : Controller
    {
        private static readonly FileExtensionContentTypeProvider ContentTypes = CreateContentTypes();

        private readonly IFileStorage _storage;
        private readonly ReportService _reports;
        private readonly IAuthorizationService _authorization;

        public UploadsController(IFileStorage storage, ReportService reports, IAuthorizationService authorization)
        {
            _storage = storage;
            _reports = reports;
            _authorization = authorization;
        }

        [HttpGet("{fileName}")]
        public async Task<IActionResult> Get(string fileName, CancellationToken ct)
        {
            var path = _storage.GetPath(fileName);
            if (path is null)
            {
                return NotFound();
            }

            var isPublic = await _reports.IsPublicFileAsync(fileName, ct);
            if (!isPublic && !(await _authorization.AuthorizeAsync(User, Policies.Moderation)).Succeeded)
            {
                // Same answer as a missing file: do not reveal that a pending report exists.
                return NotFound();
            }

            if (!ContentTypes.TryGetContentType(fileName, out var contentType))
            {
                contentType = "application/octet-stream";
            }
            Response.Headers.CacheControl = isPublic ? "public, max-age=86400" : "private, no-store";
            return PhysicalFile(path, contentType, enableRangeProcessing: true);
        }

        private static FileExtensionContentTypeProvider CreateContentTypes()
        {
            var provider = new FileExtensionContentTypeProvider();
            provider.Mappings[".m4a"] = "audio/mp4";
            provider.Mappings[".3gp"] = "audio/3gpp";
            provider.Mappings[".heic"] = "image/heic";
            provider.Mappings[".aac"] = "audio/aac";
            return provider;
        }
    }
}
