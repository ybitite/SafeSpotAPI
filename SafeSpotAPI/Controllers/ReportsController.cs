using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SafeSpotAPI.Contracts;
using SafeSpotAPI.Services;

namespace SafeSpotAPI.Controllers
{
    /// <summary>
    /// Public API used by the SafeSpot Android app: list validated reports, submit a new report.
    /// No cookie authentication is involved, hence no antiforgery token.
    /// </summary>
    [ApiController]
    [Route("api/reports")]
    [IgnoreAntiforgeryToken]
    public class ReportsController : ControllerBase
    {
        /// <summary>Whole multipart request: two files of 10 MB plus the text fields.</summary>
        private const long MaxRequestBytes = 21 * 1024 * 1024;

        private readonly ReportService _reports;

        public ReportsController(ReportService reports)
        {
            _reports = reports;
        }

        /// <summary>
        /// Lists validated reports, newest first. The body stays a JSON array (as in 2025); paging
        /// information is in the X-Total-Count, X-Page and X-Page-Size headers.
        /// </summary>
        [HttpGet]
        [ProducesResponseType(typeof(IEnumerable<ValidatedReportDto>), StatusCodes.Status200OK)]
        public async Task<ActionResult<IEnumerable<ValidatedReportDto>>> GetReports([FromQuery] PageQuery query, CancellationToken ct)
        {
            var (items, total) = await _reports.GetValidatedPageAsync(query, ct);
            Response.Headers["X-Total-Count"] = total.ToString();
            Response.Headers["X-Page"] = query.Page.ToString();
            Response.Headers["X-Page-Size"] = query.PageSize.ToString();
            return Ok(items);
        }

        /// <summary>Gets one validated report.</summary>
        [HttpGet("{id:int}")]
        [ProducesResponseType(typeof(ValidatedReportDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<ValidatedReportDto>> GetReport(int id, CancellationToken ct)
        {
            var report = await _reports.GetValidatedAsync(id, ct);
            return report is null ? NotFound() : Ok(report);
        }

        /// <summary>
        /// Submits a report (multipart/form-data). It stays pending until a moderator validates it.
        /// Limited per IP address (see RateLimiting settings).
        /// </summary>
        [HttpPost]
        [Consumes("multipart/form-data")]
        [EnableRateLimiting(RateLimitPolicies.Submit)]
        [RequestSizeLimit(MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
        [ProducesResponseType(typeof(CreatedReportDto), StatusCodes.Status201Created)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
        public async Task<IActionResult> AddReport([FromForm] CreateReportRequest request, CancellationToken ct)
        {
            var result = await _reports.CreateAsync(request, ct);
            if (!result.Succeeded)
            {
                ModelState.AddModelError("file", result.Error!);
                return ValidationProblem(ModelState);
            }
            var created = new CreatedReportDto(result.Id!.Value, "pending", DateTime.UtcNow);
            // Pending reports are not public: no Location header pointing to GET /api/reports/{id}.
            return StatusCode(StatusCodes.Status201Created, created);
        }
    }
}
