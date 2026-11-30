using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArdaNova.Application.Services.Implementations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArdaNova.API.Middleware;

/// <summary>One line per request: method, route template, status, duration, correlation id. Never headers, query, bodies or raw paths. See AGENTS.md §Observability.</summary>
public sealed class RequestLoggingMiddleware
{
    private const string UnmatchedRoute = "unmatched";
    private readonly RequestDelegate _next;
    private readonly ILogger<RequestLoggingMiddleware> _logger;

    public RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await _next(context);
        }
        finally
        {
            stopwatch.Stop();
            var statusCode = context.Response.StatusCode;
            var level = IsProbe(context) ? LogLevel.Debug
                : statusCode >= StatusCodes.Status500InternalServerError ? LogLevel.Error
                : LogLevel.Information;
            _logger.Log(
                level,
                "HTTP {Method} {Route} responded {StatusCode} in {DurationMs} ms correlation {CorrelationId}",
                NormalizeMethod(context.Request.Method),
                RouteTemplate(context),
                statusCode,
                stopwatch.ElapsedMilliseconds,
                CorrelationIdMiddleware.Current(context));
        }
    }

    /// <summary>The matched endpoint's template (ids stay as placeholders); unmatched requests never echo their raw path.</summary>
    internal static string RouteTemplate(HttpContext context)
        => (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? UnmatchedRoute;

    private static readonly HashSet<string> KnownMethods =
        new(["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"], StringComparer.Ordinal);

    /// <summary>Callers choose the method token; anything outside the standard set collapses to OTHER before it can reach a log, key or alert.</summary>
    internal static string NormalizeMethod(string method)
        => KnownMethods.Contains(method) ? method : "OTHER";

    private static bool IsProbe(HttpContext context)
        => context.Request.Path.StartsWithSegments("/health") || context.Request.Path.StartsWithSegments("/ready");
}

/// <summary>What a reporter may know about an unhandled fault: no message, stack, path values or identities.</summary>
public sealed record UnhandledExceptionReport(string Method, string Route, string CorrelationId, string ExceptionType);

/// <summary>The one place unhandled server faults are reported (Q15: structured log plus the operator webhook, no vendor).</summary>
public interface IUnhandledExceptionReporter
{
    /// <summary>Must not throw; a failing channel never changes the response.</summary>
    Task ReportAsync(UnhandledExceptionReport report, CancellationToken cancellationToken);
}

/// <summary>Writes a structured error line and, when switched on, posts a throttled alert to the existing operator webhook.</summary>
public sealed class LogAndWebhookExceptionReporter : IUnhandledExceptionReporter
{
    public const string AlertCode = "API_UNHANDLED_EXCEPTION";
    public const string AlertSwitchKey = "Observability:AlertOnUnhandledExceptions";
    public const string HttpClientName = "operator-alert-webhook";
    private static readonly TimeSpan ThrottleWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DeliveryTimeout = TimeSpan.FromSeconds(5);
    private readonly ILogger<LogAndWebhookExceptionReporter> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _clock;
    private readonly bool _alertEnabled;
    private readonly Uri? _endpoint;
    private readonly string? _authorizationHeader;
    private readonly object _throttleGate = new();
    private readonly Dictionary<string, DateTimeOffset> _lastSent = new();
    private DateTimeOffset _globalWindowStart;
    private int _globalSent;
    private int _suppressed;

    /// <summary>Most throttle keys held at once; keys are route template plus exception type, so this is far above real use.</summary>
    public const int MaxTrackedKeys = 256;

    /// <summary>Alerts per minute across all routes, so no input shape can flood the operator channel.</summary>
    public const int MaxAlertsPerMinute = 10;

    internal int TrackedKeyCount { get { lock (_throttleGate) return _lastSent.Count; } }

    public LogAndWebhookExceptionReporter(
        IConfiguration configuration,
        ILogger<LogAndWebhookExceptionReporter> logger,
        IHttpClientFactory httpClientFactory,
        TimeProvider clock)
    {
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _clock = clock;
        _alertEnabled = bool.TryParse(configuration[AlertSwitchKey], out var enabled) && enabled;
        var endpointText = configuration[WebhookOperatorAlertService.WebhookUrlKey];
        if (Uri.TryCreate(endpointText, UriKind.Absolute, out var endpoint)
            && (endpoint.Scheme == Uri.UriSchemeHttp || endpoint.Scheme == Uri.UriSchemeHttps))
            _endpoint = endpoint;
        _authorizationHeader = configuration[WebhookOperatorAlertService.AuthorizationHeaderKey];
    }

    public async Task ReportAsync(UnhandledExceptionReport report, CancellationToken cancellationToken)
    {
        _logger.LogError(
            "Unhandled {ExceptionType} on {Method} {Route} correlation {CorrelationId}",
            report.ExceptionType, report.Method, report.Route, report.CorrelationId);

        if (!_alertEnabled || _endpoint is null || !ShouldSend(report))
            return;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DeliveryTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new
                    {
                        alertCode = AlertCode,
                        severity = "Warning",
                        method = report.Method,
                        route = report.Route,
                        correlationId = report.CorrelationId,
                        exceptionType = report.ExceptionType,
                        summary = "The API returned a 500 for an unhandled exception.",
                        requiredAction = "Search the API logs for the correlation id.",
                    }),
                    Encoding.UTF8,
                    "application/json"),
            };
            if (!string.IsNullOrWhiteSpace(_authorizationHeader))
                request.Headers.TryAddWithoutValidation("Authorization", _authorizationHeader);
            using var response = await _httpClientFactory.CreateClient(HttpClientName).SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
                _logger.LogWarning("Unhandled-exception alert webhook answered {StatusCode}", (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning("Unhandled-exception alert webhook failed: {ExceptionType}", ex.GetType().Name);
        }
    }

    /// <summary>One alert per route template and exception type per minute, under a global per-minute cap; bounded memory.</summary>
    private bool ShouldSend(UnhandledExceptionReport report)
    {
        var now = _clock.GetUtcNow();
        var key = $"{report.Route} {report.ExceptionType}";
        int? suppressedToReport = null;
        bool allowed;
        lock (_throttleGate)
        {
            if (now - _globalWindowStart >= ThrottleWindow)
            {
                if (_suppressed > 0)
                    suppressedToReport = _suppressed;
                _globalWindowStart = now;
                _globalSent = 0;
                _suppressed = 0;
            }

            foreach (var stale in _lastSent.Where(entry => now - entry.Value >= ThrottleWindow).Select(entry => entry.Key).ToList())
                _lastSent.Remove(stale);

            if (_lastSent.ContainsKey(key))
                allowed = false;
            else if (_globalSent >= MaxAlertsPerMinute || _lastSent.Count >= MaxTrackedKeys)
            {
                _suppressed++;
                allowed = false;
            }
            else
            {
                _lastSent[key] = now;
                _globalSent++;
                allowed = true;
            }
        }

        if (suppressedToReport is { } count)
            _logger.LogWarning("Unhandled-exception alerts suppressed: {SuppressedCount} in the last window", count);
        return allowed;
    }
}

/// <summary>Sits inside the exception handler: reports any fault that will become a 5xx, then rethrows for the handler.</summary>
public sealed class UnhandledExceptionReportingMiddleware
{
    private readonly RequestDelegate _next;

    public UnhandledExceptionReportingMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, IUnhandledExceptionReporter reporter)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex) when (ShouldReport(context, ex))
        {
            await ReportSafelyAsync(context, reporter, ex);
            throw;
        }
    }

    private static bool ShouldReport(HttpContext context, Exception ex)
        => !(ex is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
            && ExceptionHandlingMiddleware.Classify(ex).StatusCode >= StatusCodes.Status500InternalServerError;

    private static async Task ReportSafelyAsync(HttpContext context, IUnhandledExceptionReporter reporter, Exception ex)
    {
        try
        {
            await reporter.ReportAsync(
                new UnhandledExceptionReport(
                    RequestLoggingMiddleware.NormalizeMethod(context.Request.Method),
                    RequestLoggingMiddleware.RouteTemplate(context),
                    CorrelationIdMiddleware.Current(context),
                    ex.GetType().Name),
                CancellationToken.None);
        }
        catch (Exception)
        {
            // Reporting is best effort; the original fault still reaches the handler.
        }
    }
}

/// <summary>Forwards the request's correlation id on outbound calls and logs upstream status and code, never the body.</summary>
public sealed partial class CorrelationPropagationHandler : DelegatingHandler
{
    private const int MaximumBufferedBytes = 64 * 1024;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<CorrelationPropagationHandler> _logger;

    public CorrelationPropagationHandler(
        IHttpContextAccessor httpContextAccessor,
        ILogger<CorrelationPropagationHandler> logger)
    {
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var correlationId = CorrelationIdMiddleware.Current(_httpContextAccessor.HttpContext);
        if (correlationId.Length > 0 && !request.Headers.Contains(CorrelationIdMiddleware.HeaderName))
            request.Headers.TryAddWithoutValidation(CorrelationIdMiddleware.HeaderName, correlationId);

        var host = request.RequestUri?.Host ?? "unknown";
        var stopwatch = Stopwatch.StartNew();
        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(
                "Upstream {Method} {Host} failed {ExceptionType} in {DurationMs} ms correlation {CorrelationId}",
                request.Method.Method, host, ex.GetType().Name, stopwatch.ElapsedMilliseconds, correlationId);
            throw;
        }

        if (!response.IsSuccessStatusCode)
            _logger.LogWarning(
                "Upstream {Method} {Host} responded {StatusCode} code {UpstreamCode} in {DurationMs} ms correlation {CorrelationId}",
                request.Method.Method, host, (int)response.StatusCode,
                await ReadUpstreamCodeAsync(response.Content), stopwatch.ElapsedMilliseconds, correlationId);
        return response;
    }

    /// <summary>Only a machine-style `code` field survives; the rest of the body, which may hold identifiers, is dropped.</summary>
    private static async Task<string> ReadUpstreamCodeAsync(HttpContent content)
    {
        try
        {
            await content.LoadIntoBufferAsync(MaximumBufferedBytes);
            using var document = JsonDocument.Parse(await content.ReadAsStringAsync());
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
                && CodeShape().IsMatch(code.GetString() ?? string.Empty))
                return code.GetString()!;
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or InvalidOperationException)
        {
            // An unreadable or oversized body simply has no code.
        }
        return "none";
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex CodeShape();
}

public static class RequestLoggingMiddlewareExtensions
{
    public static IApplicationBuilder UseRequestLogging(this IApplicationBuilder app)
        => app.UseMiddleware<RequestLoggingMiddleware>();

    public static IApplicationBuilder UseUnhandledExceptionReporting(this IApplicationBuilder app)
        => app.UseMiddleware<UnhandledExceptionReportingMiddleware>();

    /// <summary>Registers the reporter and the outbound correlation handler for every HttpClient the container makes.</summary>
    public static IServiceCollection AddArdaNovaObservability(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddSingleton(TimeProvider.System);
        services.AddTransient<CorrelationPropagationHandler>();
        services.ConfigureHttpClientDefaults(builder => builder.AddHttpMessageHandler<CorrelationPropagationHandler>());
        services.AddHttpClient(LogAndWebhookExceptionReporter.HttpClientName);
        services.AddSingleton<IUnhandledExceptionReporter, LogAndWebhookExceptionReporter>();
        return services;
    }
}
