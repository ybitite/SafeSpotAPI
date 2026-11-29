using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SafeSpotAPI.Security
{
    /// <summary>
    /// Protects the moderation endpoints (admin panel, validate, delete) with HTTP Basic authentication.
    /// Credentials come from configuration: Admin:Username (default "admin") and Admin:Password,
    /// e.g. environment variables Admin__Username / Admin__Password, or dotnet user-secrets.
    /// If no password is configured, moderation is disabled (503) instead of being open to everyone.
    /// Use it over HTTPS only: Basic credentials are just base64-encoded.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class AdminBasicAuthAttribute : Attribute, IAuthorizationFilter
    {
        private const string Realm = "SafeSpot admin";

        public void OnAuthorization(AuthorizationFilterContext context)
        {
            var configuration = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            var expectedUser = configuration["Admin:Username"] ?? "admin";
            var expectedPassword = configuration["Admin:Password"];

            if (string.IsNullOrEmpty(expectedPassword))
            {
                context.Result = new ObjectResult("Moderation is disabled: set Admin__Password to enable it.")
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                };
                return;
            }

            if (TryReadCredentials(context.HttpContext.Request, out var user, out var password)
                && FixedTimeEquals(user, expectedUser)
                && FixedTimeEquals(password, expectedPassword))
            {
                return;
            }

            context.HttpContext.Response.Headers["WWW-Authenticate"] = $"Basic realm=\"{Realm}\", charset=\"UTF-8\"";
            context.Result = new UnauthorizedResult();
        }

        private static bool TryReadCredentials(HttpRequest request, out string user, out string password)
        {
            user = string.Empty;
            password = string.Empty;
            var header = request.Headers.Authorization.ToString();
            if (!header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header["Basic ".Length..].Trim()));
                var separator = decoded.IndexOf(':');
                if (separator < 0)
                {
                    return false;
                }
                user = decoded[..separator];
                password = decoded[(separator + 1)..];
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        // Constant-time comparison so the password cannot be guessed from response times.
        private static bool FixedTimeEquals(string a, string b) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    }
}
