using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ArdaNova.API.Middleware;

/// <summary>Adopts the caller's X-Correlation-Id (or mints one), echoes it on every response and scopes logs with it. See AGENTS.md §Observability.</summary>
public sealed partial class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";
    private const string ItemKey = "ArdaNova.CorrelationId";
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers.TryGetValue(HeaderName, out var supplied)
            && IsAcceptable(supplied.ToString())
                ? supplied.ToString()
                : Guid.NewGuid().ToString("N");
        context.Items[ItemKey] = correlationId;

        // OnStarting, not a direct set: the exception handler clears response headers before writing its envelope.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (_logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
            await _next(context);
    }

    /// <summary>The correlation id of this request; empty when the middleware did not run.</summary>
    public static string Current(HttpContext? context)
        => context?.Items.TryGetValue(ItemKey, out var value) == true && value is string id ? id : string.Empty;

    /// <summary>Only short URL-safe tokens are adopted, so a caller cannot forge log lines through the header.</summary>
    internal static bool IsAcceptable(string candidate) => AllowedShape().IsMatch(candidate);

    [GeneratedRegex("^[A-Za-z0-9._-]{8,64}$")]
    private static partial Regex AllowedShape();
}

public static class CorrelationIdMiddlewareExtensions
{
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app)
        => app.UseMiddleware<CorrelationIdMiddleware>();
}
