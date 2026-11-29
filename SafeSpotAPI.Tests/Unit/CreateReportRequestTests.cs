using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using SafeSpotAPI.Contracts;

namespace SafeSpotAPI.Tests.Unit
{
    public class CreateReportRequestTests
    {
        private static List<ValidationResult> Validate(CreateReportRequest request)
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);
            return results;
        }

        private static CreateReportRequest Valid() => new()
        {
            Description = "Broken street light",
            Longitude = 7.44744,
            Latitude = 46.94809,
            Date_Time = DateTimeOffset.UtcNow.AddHours(-2)
        };

        [Fact]
        public void A_complete_report_is_valid()
        {
            Assert.Empty(Validate(Valid()));
        }

        [Fact]
        public void A_voice_memo_can_replace_the_description()
        {
            var request = Valid();
            request.Description = null;
            request.Audio = new FormFile(new MemoryStream(new byte[10]), 0, 10, "audio", "memo.m4a");
            Assert.Empty(Validate(request));
        }

        [Fact]
        public void Description_or_audio_is_required()
        {
            var request = Valid();
            request.Description = "   ";
            Assert.Contains(Validate(request), r => r.MemberNames.Contains(nameof(CreateReportRequest.Description)));
        }

        [Theory]
        [InlineData(0, 0)]       // phone without location
        [InlineData(181, 46)]
        [InlineData(7, -91)]
        public void Invalid_positions_are_refused(double longitude, double latitude)
        {
            var request = Valid();
            request.Longitude = longitude;
            request.Latitude = latitude;
            Assert.NotEmpty(Validate(request));
        }

        [Fact]
        public void Dates_in_the_future_or_too_old_are_refused()
        {
            var future = Valid();
            future.Date_Time = DateTimeOffset.UtcNow.AddDays(3);
            Assert.NotEmpty(Validate(future));

            var old = Valid();
            old.Date_Time = DateTimeOffset.UtcNow.AddYears(-2);
            Assert.NotEmpty(Validate(old));

            var missing = Valid();
            missing.Date_Time = null;
            Assert.NotEmpty(Validate(missing));
        }

        [Fact]
        public void Description_length_is_limited()
        {
            var request = Valid();
            request.Description = new string('a', CreateReportRequest.MaxDescriptionLength + 1);
            Assert.NotEmpty(Validate(request));
        }
    }
}
