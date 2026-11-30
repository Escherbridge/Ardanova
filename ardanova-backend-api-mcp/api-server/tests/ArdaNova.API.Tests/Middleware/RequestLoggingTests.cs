using System.Collections.Concurrent;
using System.Net;
using System.Text;
using ArdaNova.API.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace ArdaNova.API.Tests.Middleware;

/// <summary>Real pipeline order (correlation, logging, exception handler, reporter, API key) with a capturing log provider.</summary>
public sealed class RequestLoggingTests : IAsyncLifetime
{
    private const string ServiceKey = "logging-service-key-0123456789012345678901";
    private const string SentinelSecret = "SENTINEL-body-secret-7c1d";
    private const string SentinelActor = "SENTINEL-actor-assertion-9f2e";
    private readonly CapturedLogs _logs = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning); // same as appsettings.json
        builder.Logging.AddProvider(_logs);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ApiKey:Key"] = ServiceKey });
        builder.Services.AddArdaNovaObservability();

        _app = builder.Build();
        _app.UseCorrelationId();
        _app.UseRequestLogging();
        _app.UseExceptionHandling();
        _app.UseUnhandledExceptionReporting();
        _app.UseApiKeyAuthentication();
        _app.MapPost("/api/funding-intents/{intentId}/checkout", (string intentId) => Results.Ok(new { intentId }));
        _app.MapGet("/boom", () => { throw new InvalidOperationException("secret detail " + SentinelSecret); });
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task CallerCorrelationId_IsLoggedAndEchoed_AndAMissingOneIsGenerated()
    {
        var supplied = await SendAsync(HttpMethod.Post, "/api/funding-intents/abc-123/checkout", correlationId: "bff-corr-0001");
        var generated = await SendAsync(HttpMethod.Post, "/api/funding-intents/abc-123/checkout");

        supplied.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Should().Equal("bff-corr-0001");
        var line = _logs.Lines.Single(entry => entry.Contains("correlation bff-corr-0001"));
        line.Should().Contain("HTTP POST /api/funding-intents/{intentId}/checkout responded 200");

        var generatedId = generated.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single();
        generatedId.Should().NotBeNullOrWhiteSpace().And.NotBe("bff-corr-0001");
        _logs.Lines.Should().Contain(entry => entry.Contains("correlation " + generatedId));
    }

    [Fact]
    public async Task ForgedCorrelationHeader_IsReplacedNotLogged()
    {
        var response = await SendAsync(HttpMethod.Get, "/boom-not-found", correlationId: "FORGED line");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single().Should().NotContain("FORGED");
        _logs.Lines.Should().NotContain(entry => entry.Contains("FORGED"));
        _logs.Lines.Should().Contain(entry => entry.Contains("HTTP GET unmatched responded 404"));
    }

    [Fact]
    public async Task MoneyPost_LogsNoKeyActorAssertionBodyOrRawPath()
    {
        await SendAsync(
            HttpMethod.Post,
            "/api/funding-intents/abc-123/checkout",
            body: $$"""{"cardNumber":"4111","note":"{{SentinelSecret}}"}""",
            actorAssertion: SentinelActor);

        var everything = string.Join("\n", _logs.Lines);
        everything.Should().NotContain(ServiceKey);
        everything.Should().NotContain(SentinelActor);
        everything.Should().NotContain(SentinelSecret);
        everything.Should().NotContain("4111");
        everything.Should().NotContain("abc-123");
        everything.Should().Contain("/api/funding-intents/{intentId}/checkout");
    }

    [Fact]
    public async Task UnhandledFault_ReturnsCorrelatedEnvelopeAndReportsTypeOnly()
    {
        var response = await SendAsync(HttpMethod.Get, "/boom", correlationId: "boom-corr-0001");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Should().Equal("boom-corr-0001");
        var reported = _logs.Lines.Single(entry => entry.StartsWith("Unhandled InvalidOperationException on GET /boom"));
        reported.Should().Contain("correlation boom-corr-0001");
        _logs.Lines.Should().Contain(entry => entry.Contains("HTTP GET /boom responded 500") && entry.Contains("boom-corr-0001"));
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string target,
        string? correlationId = null,
        string? body = null,
        string? actorAssertion = null)
    {
        var request = new HttpRequestMessage(method, target);
        request.Headers.Add("X-Api-Key", ServiceKey);
        if (correlationId is not null)
            request.Headers.TryAddWithoutValidation(CorrelationIdMiddleware.HeaderName, correlationId);
        if (actorAssertion is not null)
            request.Headers.Add(ActorAssertionMiddleware.HeaderName, actorAssertion);
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await _client.SendAsync(request);
    }

    /// <summary>Captures every rendered message (plus scope values and exception text) so a leak anywhere fails the test.</summary>
    private sealed class CapturedLogs : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _lines = new();
        public IReadOnlyCollection<string> Lines => _lines.ToArray();
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_lines);
        public void Dispose() { }

        private sealed class CapturingLogger(ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => sink.Enqueue(formatter(state, exception) + (exception is null ? string.Empty : " | " + exception));
        }
    }
}
