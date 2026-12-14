namespace WarehouseManagement.Services;

public static class SecurityResponseHeaders
{
    public static IApplicationBuilder UseSecurityResponseHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.TryAdd("X-Content-Type-Options", "nosniff");
                headers.TryAdd("X-Frame-Options", "DENY");
                headers.TryAdd("Referrer-Policy", "same-origin");

                if (context.User.Identity?.IsAuthenticated == true &&
                    !headers.CacheControl.ToString().Contains("no-store", StringComparison.OrdinalIgnoreCase))
                {
                    headers.CacheControl = "no-store, no-cache";
                    headers.Pragma = "no-cache";
                }

                return Task.CompletedTask;
            });

            await next();
        });
}
