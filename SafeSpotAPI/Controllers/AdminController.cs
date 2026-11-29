using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SafeSpotAPI.Data;
using SafeSpotAPI.Models;
using SafeSpotAPI.Security;
using SafeSpotAPI.Services;

namespace SafeSpotAPI.Controllers
{
    /// <summary>
    /// Moderation panel: pending reports to validate or reject, validated reports to edit or delete,
    /// and the moderation journal. Forms post back here (antiforgery checked globally) and redirect.
    /// </summary>
    [ApiExplorerSettings(IgnoreApi = true)]
    [Authorize(Policy = Policies.Moderation)]
    [Route("admin")]
    public class AdminController : Controller
    {
        public const int PageSize = 20;

        private readonly ReportDbContext _db;
        private readonly ReportService _reports;

        public AdminController(ReportDbContext db, ReportService reports)
        {
            _db = db;
            _reports = reports;
        }

        private string CurrentUser => User.Identity?.Name ?? "unknown";

        [HttpGet("")]
        public async Task<IActionResult> Index(int pendingPage = 1, int validatedPage = 1, string? search = null, CancellationToken ct = default)
        {
            pendingPage = Math.Max(1, pendingPage);
            validatedPage = Math.Max(1, validatedPage);

            var pendingQuery = _db.Reports.AsNoTracking().OrderBy(r => r.CreatedAt).ThenBy(r => r.Id);
            var validatedQuery = _db.ValidatedReports.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                validatedQuery = validatedQuery.Where(r =>
                    (r.Description != null && r.Description.Contains(term)) || (r.Comment != null && r.Comment.Contains(term)));
            }

            var model = new AdminIndexViewModel
            {
                Search = search,
                Pending = new PagedList<Report>
                {
                    Page = pendingPage,
                    PageSize = PageSize,
                    Total = await pendingQuery.CountAsync(ct),
                    Items = await pendingQuery.Skip((pendingPage - 1) * PageSize).Take(PageSize).ToListAsync(ct)
                },
                Validated = new PagedList<ReportValidated>
                {
                    Page = validatedPage,
                    PageSize = PageSize,
                    Total = await validatedQuery.CountAsync(ct),
                    Items = await validatedQuery.OrderByDescending(r => r.Id)
                        .Skip((validatedPage - 1) * PageSize).Take(PageSize).ToListAsync(ct)
                }
            };
            return View(model);
        }

        [HttpPost("pending/{id:int}/validate")]
        public async Task<IActionResult> Validate(int id, string? comment, string? description, CancellationToken ct)
        {
            var result = await _reports.ValidateAsync(id, comment, description, CurrentUser, ct);
            Flash(result, $"Report validated and published (#{result.Id}).");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost("pending/{id:int}/reject")]
        public async Task<IActionResult> Reject(int id, string? reason, CancellationToken ct)
        {
            var result = await _reports.RejectAsync(id, reason, CurrentUser, ct);
            Flash(result, "Report rejected and deleted.");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost("validated/{id:int}")]
        public async Task<IActionResult> UpdateValidated(int id, string? description, string? comment, int validatedPage = 1, CancellationToken ct = default)
        {
            var result = await _reports.UpdateValidatedAsync(id, description, comment, CurrentUser, ct);
            Flash(result, $"Validated report #{id} updated.");
            return RedirectToAction(nameof(Index), new { validatedPage });
        }

        [HttpPost("validated/{id:int}/delete")]
        public async Task<IActionResult> DeleteValidated(int id, int validatedPage = 1, CancellationToken ct = default)
        {
            var result = await _reports.DeleteValidatedAsync(id, CurrentUser, ct);
            Flash(result, $"Validated report #{id} removed from the map.");
            return RedirectToAction(nameof(Index), new { validatedPage });
        }

        [HttpGet("journal")]
        public async Task<IActionResult> Journal(int page = 1, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            var query = _db.ModerationLog.AsNoTracking().OrderByDescending(e => e.Id);
            var model = new JournalViewModel
            {
                Entries = new PagedList<ModerationLogEntry>
                {
                    Page = page,
                    PageSize = 50,
                    Total = await query.CountAsync(ct),
                    Items = await query.Skip((page - 1) * 50).Take(50).ToListAsync(ct)
                }
            };
            return View(model);
        }

        [AllowAnonymous]
        [HttpGet("error")]
        public IActionResult Error() => View();

        [AllowAnonymous]
        [HttpGet("denied")]
        public IActionResult Denied() => View();

        private void Flash(OperationResult result, string success)
        {
            if (result.Succeeded)
                TempData["Success"] = success;
            else
                TempData["Error"] = result.Error;
        }
    }
}
