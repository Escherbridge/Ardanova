using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArdaNova.API.Controllers;
using ArdaNova.API.Filters;
using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace ArdaNova.API.Tests.Flows;

/// <summary>Account handoff begin/resend through the production pipeline: the per-member budget answers 429 before the service is reached.</summary>
public sealed class HandoffRateLimitFlowTests : IAsyncLifetime
{
    private const string Requested = "6f1c1f4e-3d0b-4d57-9c1e-0d0f5f0a1111";
    private readonly CountingHandoff _handoff = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _serviceKey = null!;
    private string _actorKey = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ApiKey:Key"] = "guard-service-key-01234567890123456789012",
            ["AdminApiKey:Key"] = "guard-admin-key-012345678901234567890123",
            ["ActorAssertion:HmacKey"] = "guard-actor-key-012345678901234567890123",
        });
        builder.Services.AddSingleton<ConcurrentDictionary<string, byte>>();
        builder.Services.AddScoped<IActorAssertionReplayLedger, InMemoryReplayLedger>();
        builder.Services.AddSingleton<IAzoaAccountHandoffService>(_handoff);
        builder.Services.AddSingleton(Mock.Of<IAzoaCustodialAccountService>());
        builder.Services.AddSingleton(Mock.Of<IAzoaCustodialAccountGateway>());
        builder.Services.AddControllers(options => options.AddArdaNovaEndpointPolicies())
            .ConfigureApplicationPartManager(manager =>
            {
                manager.ApplicationParts.Add(new AssemblyPart(typeof(AzoaCustodialAccountController).Assembly));
                manager.FeatureProviders.Add(new OnlyController());
            })
            .AddArdaNovaErrorEnvelope();
        builder.Services.AddArdaNovaActorRateLimiting(builder.Configuration);
        builder.Services.AddArdaNovaAuthentication();
        builder.Services.AddArdaNovaAuthorization();
        _app = builder.Build();
        _app.UseExceptionHandling();
        _app.UseArdaNovaStatusEnvelope();
        _app.UseApiKeyAuthentication();
        _app.UseActorAssertions();
        _app.UseArdaNovaActorRateLimiting();
        _app.UseAuthorization();
        _app.MapControllers();
        await _app.StartAsync();
        _serviceKey = ApiKeyMiddleware.GetApiKey(_app.Configuration)!;
        _actorKey = ActorAssertionMiddleware.GetSigningKey(_app.Configuration)!;
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task BareBeginsHaveATightHourlyBudget_AndRefusedOnesNeverReachTheService()
    {
        for (var i = 0; i < ActorRateLimiting.AccountHandoffBeginPermitsPerHour; i++)
            (await Send(HttpMethod.Post, "/api/azoa/custodial-account/handoff", "busy-member-00001")).StatusCode
                .Should().Be(HttpStatusCode.OK);
        var fourth = await Send(HttpMethod.Post, "/api/azoa/custodial-account/handoff", "busy-member-00001");

        fourth.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        fourth.Headers.RetryAfter.Should().NotBeNull();
        _handoff.Begins.Should().Be(ActorRateLimiting.AccountHandoffBeginPermitsPerHour);
    }

    [Fact]
    public async Task ResendsKeepTheirOwnPerMinuteBudget_UnaffectedByAnExhaustedBeginBudget()
    {
        for (var i = 0; i < ActorRateLimiting.AccountHandoffBeginPermitsPerHour + 1; i++)
            await Send(HttpMethod.Post, "/api/azoa/custodial-account/handoff", "busy-member-00003");
        for (var i = 0; i < ActorRateLimiting.AccountHandoffPermitsPerMinute; i++)
            (await Send(HttpMethod.Post, $"/api/azoa/custodial-account/handoff/{Requested}/resend", "busy-member-00003"))
                .StatusCode.Should().Be(HttpStatusCode.OK);
        var seventh = await Send(HttpMethod.Post, $"/api/azoa/custodial-account/handoff/{Requested}/resend", "busy-member-00003");

        seventh.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        _handoff.Begins.Should().Be(
            ActorRateLimiting.AccountHandoffBeginPermitsPerHour + ActorRateLimiting.AccountHandoffPermitsPerMinute);
    }

    [Fact]
    public async Task AnotherMemberIsUnaffected_AndReadsAreNotLimitedByTheHandoffBudgets()
    {
        for (var i = 0; i < ActorRateLimiting.AccountHandoffBeginPermitsPerHour + 1; i++)
            await Send(HttpMethod.Post, "/api/azoa/custodial-account/handoff", "busy-member-00002");

        (await Send(HttpMethod.Post, "/api/azoa/custodial-account/handoff", "calm-member-00002")).StatusCode
            .Should().Be(HttpStatusCode.OK);
        for (var i = 0; i < 10; i++)
            (await Send(HttpMethod.Get, $"/api/azoa/custodial-account/handoff/{Requested}", "busy-member-00002")).StatusCode
                .Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CallersWithoutAnActorShareNoBucketAndCannotSpendAMembersAllowance()
    {
        for (var i = 0; i < ActorRateLimiting.AccountHandoffBeginPermitsPerHour * 3; i++)
            (await Send(HttpMethod.Post, "/api/azoa/custodial-account/handoff", actor: null)).StatusCode
                .Should().NotBe(HttpStatusCode.TooManyRequests);

        (await Send(HttpMethod.Post, "/api/azoa/custodial-account/handoff", "member-after-anon-1")).StatusCode
            .Should().Be(HttpStatusCode.OK);
        _handoff.Begins.Should().Be(1);
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string target, string? actor)
    {
        var request = new HttpRequestMessage(method, target);
        if (method == HttpMethod.Post)
        {
            request.Content = new ByteArrayContent([]);
        }
        request.Headers.Add("X-Api-Key", _serviceKey);
        if (actor is not null)
            request.Headers.Add(ActorAssertionMiddleware.HeaderName, Sign(actor, method.Method, target));
        return await _client.SendAsync(request);
    }

    private string Sign(string subject, string method, string requestTarget)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 2, issuer = "ardanova-next-bff", audience = "ardanova-api", subject, role = "INDIVIDUAL",
            method, requestTarget, contentType = "",
            bodySha256 = Convert.ToHexString(SHA256.HashData([])).ToLowerInvariant(),
            idempotencyKey = (string?)null, jti = Guid.NewGuid().ToString("D"), issuedAt = now, expiresAt = now + 60,
        });
        var encoded = Base64Url(payload);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_actorKey));
        return $"{encoded}.{Base64Url(hmac.ComputeHash(Encoding.ASCII.GetBytes(encoded)))}";
    }

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class OnlyController : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            feature.Controllers.Add(typeof(AzoaCustodialAccountController).GetTypeInfo());
        }
    }

    private sealed class InMemoryReplayLedger(ConcurrentDictionary<string, byte> consumed) : IActorAssertionReplayLedger
    {
        public Task<ActorAssertionReplayClaim> TryConsumeAsync(ActorAssertionReplayEntry entry, CancellationToken ct = default)
            => Task.FromResult(consumed.TryAdd(entry.Jti, 0) ? ActorAssertionReplayClaim.Consumed : ActorAssertionReplayClaim.Replay);
    }

    /// <summary>The service seam under the controller; every call that reaches it would reach AZOA.</summary>
    private sealed class CountingHandoff : IAzoaAccountHandoffService
    {
        private int _begins;
        public int Begins => _begins;

        public Task<Result<AccountHandoff>> BeginAsync(string userId, string? requestId, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _begins);
            return Task.FromResult(Handoff());
        }

        public Task<Result<AccountHandoffEligibility>> GetEligibilityAsync(string userId, CancellationToken ct = default)
            => Task.FromResult(Result<AccountHandoffEligibility>.Success(new(true, null)));

        public Task<Result<AccountHandoff>> ReadAsync(string userId, string requestId, CancellationToken ct = default)
            => Task.FromResult(Handoff());

        private static Result<AccountHandoff> Handoff()
            => Result<AccountHandoff>.Success(new(Requested, Requested, "custodial", "pending", DateTimeOffset.UtcNow.AddHours(1), "operator_stub"));
    }
}
