using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafeSpotAPI.Models;
using SafeSpotAPI.Security;
using SafeSpotAPI.Services;

namespace SafeSpotAPI.Controllers
{
    /// <summary>Account management, for administrators only.</summary>
    [ApiExplorerSettings(IgnoreApi = true)]
    [Authorize(Policy = Policies.Administration)]
    [Route("admin/moderators")]
    public class ModeratorsController : Controller
    {
        private readonly ModeratorService _moderators;

        public ModeratorsController(ModeratorService moderators)
        {
            _moderators = moderators;
        }

        private int CurrentId => ModeratorClaims.GetId(User)!.Value;
        private string CurrentUser => User.Identity!.Name!;

        [HttpGet("")]
        public async Task<IActionResult> Index(CancellationToken ct) =>
            View(new ModeratorsViewModel { Moderators = await _moderators.ListAsync(ct), CurrentModeratorId = CurrentId });

        [HttpPost("")]
        public async Task<IActionResult> Create(string? userName, string? password, string role, CancellationToken ct)
        {
            var error = await _moderators.CreateAsync(userName, password, role, CurrentUser, ct);
            Flash(error, $"Account '{ModeratorService.NormalizeUserName(userName)}' created.");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost("{id:int}")]
        public async Task<IActionResult> Update(int id, string role, bool isActive, CancellationToken ct)
        {
            var error = await _moderators.UpdateAsync(id, role, isActive, CurrentId, CurrentUser, ct);
            Flash(error, "Account updated.");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost("{id:int}/password")]
        public async Task<IActionResult> ResetPassword(int id, string? newPassword, CancellationToken ct)
        {
            var error = await _moderators.SetPasswordAsync(id, null, newPassword, requireCurrent: false, CurrentUser, ct);
            Flash(error, "Password reset. The account is signed out everywhere.");
            return RedirectToAction(nameof(Index));
        }

        private void Flash(string? error, string success)
        {
            if (error is null)
                TempData["Success"] = success;
            else
                TempData["Error"] = error;
        }
    }
}
