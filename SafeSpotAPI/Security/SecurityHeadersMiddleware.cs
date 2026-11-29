namespace SafeSpotAPI.Security
{
    /// <summary>
    /// Adds defensive HTTP headers to every response. The Content-Security-Policy only allows
    /// scripts and styles from this site and the Bootstrap CDN (with Subresource Integrity).
    /// </summary>
    public class SecurityHeadersMiddleware
    {
        public const string ContentSecurityPolicy =
            "default-src 'self'; " +
            "script-src 'self' https://cdn.jsdelivr.net; " +
            "style-src 'self' https://cdn.jsdelivr.net; " +
            "img-src 'self' data:; " +
            "media-src 'self'; " +
            "font-src 'self' https://cdn.jsdelivr.net; " +
            "connect-src 'self'; " +
            "object-src 'none'; " +
            "base-uri 'self'; " +
            "form-action 'self'; " +
            "frame-ancestors 'none'";

        private readonly RequestDelegate _next;

        public SecurityHeadersMiddleware(RequestDelegate next) => _next = next;

        public Task InvokeAsync(HttpContext context)
        {
            var path = context.Request.Path;
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";

                if (path.StartsWithSegments("/uploads"))
                {
                    // User content: never executed or rendered as a page.
                    headers["Content-Security-Policy"] = "default-src 'none'; media-src 'self'; img-src 'self'; sandbox";
                }
                else if (!path.StartsWithSegments("/swagger"))
                {
                    // Swagger UI (Development only) needs inline scripts; everything else gets the strict policy.
                    headers["Content-Security-Policy"] = ContentSecurityPolicy;
                }
                return Task.CompletedTask;
            });
            return _next(context);
        }
    }
}
