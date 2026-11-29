using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using SafeSpotAPI.Options;

namespace SafeSpotAPI.Services
{
    /// <summary>Where uploaded photos and voice memos are kept.</summary>
    public interface IFileStorage
    {
        /// <summary>Saves the content under a new random name and returns that name.</summary>
        Task<string> SaveAsync(Stream content, string normalizedExtension, CancellationToken cancellationToken);

        /// <summary>Full path of a stored file, or null if the name is invalid or the file does not exist.</summary>
        string? GetPath(string fileName);

        /// <summary>Deletes a stored file if it exists (invalid names are ignored).</summary>
        void Delete(string? fileName);
    }

    /// <summary>Stores files in a local folder (Storage:UploadsPath). Mount it on persistent storage in production.</summary>
    public partial class LocalFileStorage : IFileStorage
    {
        private readonly string _root;
        private readonly ILogger<LocalFileStorage> _logger;

        public LocalFileStorage(IOptions<StorageOptions> options, IWebHostEnvironment environment, ILogger<LocalFileStorage> logger)
        {
            var configured = options.Value.UploadsPath;
            _root = Path.GetFullPath(Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(environment.ContentRootPath, configured));
            Directory.CreateDirectory(_root);
            _logger = logger;
        }

        // GUID ("N" format for new files, "D" format for files uploaded in 2025) + short extension.
        [GeneratedRegex("^[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}\\.[A-Za-z0-9]{1,5}$")]
        private static partial Regex StoredNamePattern();

        public static bool IsValidStoredName(string? fileName) =>
            !string.IsNullOrEmpty(fileName) && StoredNamePattern().IsMatch(fileName);

        public async Task<string> SaveAsync(Stream content, string normalizedExtension, CancellationToken cancellationToken)
        {
            var fileName = Guid.NewGuid().ToString("N") + normalizedExtension;
            var path = Path.Combine(_root, fileName);
            await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await content.CopyToAsync(target, cancellationToken);
            return fileName;
        }

        public string? GetPath(string fileName)
        {
            if (!IsValidStoredName(fileName))
            {
                return null;
            }
            var path = Path.GetFullPath(Path.Combine(_root, fileName));
            // The pattern already forbids separators; this is a second guard against path traversal.
            if (!path.StartsWith(_root, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            {
                return null;
            }
            return path;
        }

        public void Delete(string? fileName)
        {
            if (fileName is null)
            {
                return;
            }
            var path = GetPath(fileName);
            if (path is null)
            {
                return;
            }
            try
            {
                File.Delete(path);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Could not delete upload {FileName}", fileName);
            }
        }
    }
}
