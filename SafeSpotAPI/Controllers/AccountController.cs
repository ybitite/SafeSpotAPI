using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SafeSpotAPI.Models;
using SafeSpotAPI.Security;
using SafeSpotAPI.Services;

namespace SafeSpotAPI.Controllers
{
    /// <summary>Sign-in, sign-out and password change of the moderation panel.</summary>
    [ApiExplorerSettings(IgnoreApi = true)]
    [Route("admin")]
    public class AccountController : Controller
    {
        private readonly ModeratorService _moderators;

        public AccountController(ModeratorService moderators)
        {
            _moderators = moderators;
        }

        [AllowAnonymous]
        [HttpGet("login")]
        public IActionResult Login(string? returnUrl = null) => View(new LoginViewModel { ReturnUrl = returnUrl });

        [AllowAnonymous]
        [HttpPost("login")]
        [EnableRateLimiting(RateLimitPolicies.Login)]
        public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var (outcome, moderator) = await _moderators.LoginAsync(model.UserName, model.Password, ct);
            if (outcome != LoginOutcome.Success || moderator is null)
            {
                ModelState.AddModelError(string.Empty, outcome == LoginOutcome.LockedOut
                    ? "Too many failed attempts: this account is locked for 15 minutes."
                    : "Wrong user name or password.");
                model.Password = string.Empty;
                return View(model);
            }

            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, ModeratorClaims.CreatePrincipal(moderator));
            // Only local return URLs: no open redirect.
            return Url.IsLocalUrl(model.ReturnUrl) ? LocalRedirect(model.ReturnUrl!) : RedirectToAction("Index", "Admin");
        }

        [Authorize]
        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction(nameof(Login));
        }

        [Authorize(Policy = Policies.Moderation)]
        [HttpGet("password")]
        public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

        [Authorize(Policy = Policies.Moderation)]
        [HttpPost("password")]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model, CancellationToken ct)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }
            var id = ModeratorClaims.GetId(User)!.Value;
            var error = await _moderators.SetPasswordAsync(id, model.CurrentPassword, model.NewPassword, requireCurrent: true, User.Identity!.Name!, ct);
            if (error is not null)
            {
                ModelState.AddModelError(string.Empty, error);
                return View(new ChangePasswordViewModel());
            }

            // The security stamp changed (other sessions are signed out): renew this session's cookie.
            var moderator = await _moderators.FindAsync(id, ct);
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, ModeratorClaims.CreatePrincipal(moderator!));
            TempData["Success"] = "Password changed.";
            return RedirectToAction("Index", "Admin");
        }
    }
}
