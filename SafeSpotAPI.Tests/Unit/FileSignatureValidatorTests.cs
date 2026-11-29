using SafeSpotAPI.Services;
using SafeSpotAPI.Tests.Infrastructure;

namespace SafeSpotAPI.Tests.Unit
{
    public class FileSignatureValidatorTests
    {
        [Theory]
        [InlineData("photo.jpg", UploadKind.Image, ".jpg")]
        [InlineData("photo.JPEG", UploadKind.Image, ".jpg")]
        [InlineData("memo.m4a", UploadKind.Audio, ".m4a")]
        [InlineData("memo.3gp", UploadKind.Audio, ".3gp")]
        public void NormalizeExtension_accepts_known_types(string fileName, UploadKind kind, string expected)
        {
            Assert.Equal(expected, FileSignatureValidator.NormalizeExtension(fileName, kind));
        }

        [Theory]
        [InlineData("page.html", UploadKind.Image)]
        [InlineData("image.svg", UploadKind.Image)]
        [InlineData("tool.exe", UploadKind.Audio)]
        [InlineData("memo.m4a", UploadKind.Image)]   // audio extension sent as an image
        [InlineData("photo.jpg", UploadKind.Audio)]  // image extension sent as audio
        [InlineData("noextension", UploadKind.Image)]
        [InlineData(null, UploadKind.Image)]
        public void NormalizeExtension_refuses_other_types(string? fileName, UploadKind kind)
        {
            Assert.Null(FileSignatureValidator.NormalizeExtension(fileName, kind));
        }

        [Fact]
        public void MatchesSignature_accepts_real_headers()
        {
            Assert.True(FileSignatureValidator.MatchesSignature(TestFiles.Jpeg, ".jpg"));
            Assert.True(FileSignatureValidator.MatchesSignature(TestFiles.Png, ".png"));
            Assert.True(FileSignatureValidator.MatchesSignature(TestFiles.M4a, ".m4a"));
            Assert.True(FileSignatureValidator.MatchesSignature("GIF89a\0\0"u8, ".gif"));
            Assert.True(FileSignatureValidator.MatchesSignature("OggS\0\0\0\0"u8, ".ogg"));
            Assert.True(FileSignatureValidator.MatchesSignature("RIFF\0\0\0\0WAVEfmt "u8, ".wav"));
            Assert.True(FileSignatureValidator.MatchesSignature("RIFF\0\0\0\0WEBPVP8 "u8, ".webp"));
            Assert.True(FileSignatureValidator.MatchesSignature("ID3\u0004\0\0"u8, ".mp3"));
        }

        [Fact]
        public void MatchesSignature_refuses_disguised_or_truncated_files()
        {
            Assert.False(FileSignatureValidator.MatchesSignature(TestFiles.Html, ".jpg"));
            Assert.False(FileSignatureValidator.MatchesSignature(TestFiles.Png, ".jpg"));
            Assert.False(FileSignatureValidator.MatchesSignature(TestFiles.Jpeg, ".m4a"));
            Assert.False(FileSignatureValidator.MatchesSignature(new byte[] { 0xFF }, ".jpg"));
            Assert.False(FileSignatureValidator.MatchesSignature(ReadOnlySpan<byte>.Empty, ".png"));
            Assert.False(FileSignatureValidator.MatchesSignature(TestFiles.Jpeg, ".exe"));
        }

        [Theory]
        [InlineData("0123456789abcdef0123456789abcdef.jpg", true)]
        [InlineData("01234567-89ab-cdef-0123-456789abcdef.JPG", true)] // 2025 uploads
        [InlineData("../appsettings.json", false)]
        [InlineData("0123456789abcdef0123456789abcdef.jpg/../x", false)]
        [InlineData("notaguid.jpg", false)]
        [InlineData("", false)]
        public void Stored_names_are_strictly_checked(string name, bool expected)
        {
            Assert.Equal(expected, LocalFileStorage.IsValidStoredName(name));
        }
    }
}
