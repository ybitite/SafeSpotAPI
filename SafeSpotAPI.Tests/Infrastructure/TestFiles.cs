using System.Net.Http.Headers;

namespace SafeSpotAPI.Tests.Infrastructure
{
    /// <summary>Minimal valid file headers and multipart helpers.</summary>
    public static class TestFiles
    {
        public static byte[] Jpeg => new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01 };

        public static byte[] Png => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52 };

        /// <summary>MPEG-4 audio as recorded by the Android app (ftyp box, brand "M4A ").</summary>
        public static byte[] M4a => new byte[] { 0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70, 0x4D, 0x34, 0x41, 0x20, 0x00, 0x00, 0x00, 0x00 };

        public static byte[] Html => "<html><script>alert(1)</script></html>"u8.ToArray();

        public static MultipartFormDataContent ReportForm(string? description = "Broken street light",
            double longitude = 7.44744, double latitude = 46.94809, string? dateTime = null,
            (string Name, string FileName, byte[] Content)? image = null,
            (string Name, string FileName, byte[] Content)? audio = null)
        {
            var form = new MultipartFormDataContent();
            if (description is not null)
                form.Add(new StringContent(description), "description");
            form.Add(new StringContent(longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)), "longitude");
            form.Add(new StringContent(latitude.ToString(System.Globalization.CultureInfo.InvariantCulture)), "latitude");
            form.Add(new StringContent(dateTime ?? DateTime.UtcNow.AddHours(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")), "date_Time");
            foreach (var file in new[] { image, audio })
            {
                if (file is { } f)
                {
                    var content = new ByteArrayContent(f.Content);
                    content.Headers.ContentType = new MediaTypeHeaderValue("multipart/form-data");
                    form.Add(content, f.Name, f.FileName);
                }
            }
            return form;
        }
    }
}
