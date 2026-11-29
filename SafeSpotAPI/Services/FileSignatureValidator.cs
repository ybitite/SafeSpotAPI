using System.Text;

namespace SafeSpotAPI.Services
{
    /// <summary>Kind of upload accepted by POST /api/reports.</summary>
    public enum UploadKind
    {
        Image,
        Audio
    }

    /// <summary>
    /// Checks an uploaded file by its extension AND its first bytes ("magic numbers"), so a renamed
    /// HTML page or executable is refused even with a .jpg extension.
    /// </summary>
    public static class FileSignatureValidator
    {
        private static readonly Dictionary<string, UploadKind> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = UploadKind.Image,
            [".jpeg"] = UploadKind.Image,
            [".png"] = UploadKind.Image,
            [".gif"] = UploadKind.Image,
            [".webp"] = UploadKind.Image,
            [".heic"] = UploadKind.Image,
            [".m4a"] = UploadKind.Audio,
            [".mp4"] = UploadKind.Audio,
            [".aac"] = UploadKind.Audio,
            [".3gp"] = UploadKind.Audio,
            [".mp3"] = UploadKind.Audio,
            [".ogg"] = UploadKind.Audio,
            [".wav"] = UploadKind.Audio,
        };

        private static readonly string[] HeicBrands = { "heic", "heix", "hevc", "hevx", "mif1", "msf1" };

        /// <summary>Number of leading bytes needed by <see cref="MatchesSignature"/>.</summary>
        public const int HeaderLength = 16;

        /// <summary>Extensions accepted for a kind, for error messages and documentation.</summary>
        public static IEnumerable<string> ExtensionsFor(UploadKind kind) =>
            AllowedExtensions.Where(e => e.Value == kind).Select(e => e.Key);

        /// <summary>Lower-case extension used to store the file (.jpeg becomes .jpg), or null if not allowed for this kind.</summary>
        public static string? NormalizeExtension(string? fileName, UploadKind kind)
        {
            var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
            if (!AllowedExtensions.TryGetValue(extension, out var allowedKind) || allowedKind != kind)
            {
                return null;
            }
            return extension == ".jpeg" ? ".jpg" : extension;
        }

        /// <summary>True when the first bytes of the file are consistent with its (normalized) extension.</summary>
        public static bool MatchesSignature(ReadOnlySpan<byte> header, string normalizedExtension)
        {
            switch (normalizedExtension)
            {
                case ".jpg":
                    return StartsWith(header, 0xFF, 0xD8, 0xFF);
                case ".png":
                    return StartsWith(header, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A);
                case ".gif":
                    return Ascii(header, 0, 6) is "GIF87a" or "GIF89a";
                case ".webp":
                    return Ascii(header, 0, 4) == "RIFF" && Ascii(header, 8, 4) == "WEBP";
                case ".heic":
                    return Ascii(header, 4, 4) == "ftyp" && HeicBrands.Contains(Ascii(header, 8, 4));
                case ".m4a":
                case ".mp4":
                case ".3gp":
                    // ISO base media file (MPEG-4 / 3GPP container): "ftyp" box at offset 4.
                    return Ascii(header, 4, 4) == "ftyp";
                case ".aac":
                    // ADTS frame sync (12 bits set) or ADIF header.
                    return (header.Length >= 2 && header[0] == 0xFF && (header[1] & 0xF0) == 0xF0)
                        || Ascii(header, 0, 4) == "ADIF";
                case ".mp3":
                    return Ascii(header, 0, 3) == "ID3"
                        || (header.Length >= 2 && header[0] == 0xFF && (header[1] & 0xE0) == 0xE0);
                case ".ogg":
                    return Ascii(header, 0, 4) == "OggS";
                case ".wav":
                    return Ascii(header, 0, 4) == "RIFF" && Ascii(header, 8, 4) == "WAVE";
                default:
                    return false;
            }
        }

        private static bool StartsWith(ReadOnlySpan<byte> header, params byte[] signature) =>
            header.Length >= signature.Length && header[..signature.Length].SequenceEqual(signature);

        private static string Ascii(ReadOnlySpan<byte> header, int offset, int length) =>
            header.Length >= offset + length ? Encoding.ASCII.GetString(header.Slice(offset, length)) : string.Empty;
    }
}
