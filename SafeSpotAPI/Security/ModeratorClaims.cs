using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using SafeSpotAPI.Models;
using SafeSpotAPI.Services;

namespace SafeSpotAPI.Security
{
    /// <summary>Authorization policy names.</summary>
    public static class Policies
    {
        /// <summary>Moderators and administrators.</summary>
        public const string Moderation = "Moderation";

        /// <summary>Administrators only (account management).</summary>
        public const string Administration = "Administration";
    }

    /// <summary>Claims of the moderation cookie and their validation on each request.</summary>
    public static class ModeratorClaims
    {
        public const string SecurityStamp = "safespot:stamp";

        public static ClaimsPrincipal CreatePrincipal(Moderator moderator)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, moderator.Id.ToString()),
                new(ClaimTypes.Name, moderator.UserName),
                new(ClaimTypes.Role, moderator.Role),
                new(SecurityStamp, moderator.SecurityStamp)
            };
            return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        }

        public static int? GetId(ClaimsPrincipal user) =>
            int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        /// <summary>
        /// Rejects the cookie when the account was disabled, its role changed or its password changed
        /// (the security stamp is then different), so such changes take effect immediately.
        /// </summary>
        public static async Task ValidateAsync(CookieValidatePrincipalContext context)
        {
            var principal = context.Principal;
            var id = principal is null ? null : GetId(principal);
            if (id is null)
            {
                context.RejectPrincipal();
                return;
            }
            var service = context.HttpContext.RequestServices.GetRequiredService<ModeratorService>();
            var moderator = await service.FindAsync(id.Value, context.HttpContext.RequestAborted);
            if (moderator is null || !moderator.IsActive
                || moderator.SecurityStamp != principal!.FindFirstValue(SecurityStamp)
                || moderator.Role != principal!.FindFirstValue(ClaimTypes.Role))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        }
    }
}
