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
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using ArdaNova.Infrastructure.UnitOfWork;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;

namespace ArdaNova.API.Tests.Flows;

/// <summary>
/// POST api/azoa/custodial-account/link/confirm through the production pipeline (actor assertion, rate limiter, controller) with real
/// Postgres members and services; only the node's HTTP edge is faked. The member is the signed actor and nothing in the body can change that.
/// </summary>
[Trait("Category", "Database")]
public sealed class AccountLinkRouteFlowTests : IAsyncLifetime
{
    private const string Route = "/api/azoa/custodial-account/link/confirm";
    private readonly FakeAzoaTenantNode _node = new();
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;
    private WebApplication? _app;
    private HttpClient _client = null!;
    private string _serviceKey = null!;
    private string _actorKey = null!;

    public async Task InitializeAsync()
    {
        if (PostgresTestServer.ConnectionString is not { } server) return;
        var connection = new NpgsqlConnectionStringBuilder(server)
            { Database = "ardanova_sot_route_" + Guid.NewGuid().ToString("N")[..10] };
        var enums = typeof(ArdaNova.Domain.Models.Enums.PayoutStatus).Assembly.GetTypes()
            .Where(t => t.IsEnum && t.Namespace == "ArdaNova.Domain.Models.Enums").ToList();
        var translator = new NpgsqlNullNameTranslator();
        var dataSource = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var type in enums) dataSource.MapEnum(type, type.Name, translator);
        _source = dataSource.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_source, pg =>
        {
            foreach (var type in enums) pg.MapEnum(type, type.Name, "public", translator);
        }).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options;
        await using (var db = new ArdaNovaDbContext(_options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Users.Add(Member("member-a", true));
            db.Users.Add(Member("member-b", true));
            db.Users.Add(Member("unverified", false));
            await db.SaveChangesAsync();
        }

        _node.Add("member-a");
        _node.Add("member-b");
        _node.Add("unverified");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ApiKey:Key"] = "guard-service-key-01234567890123456789012",
            ["AdminApiKey:Key"] = "guard-admin-key-012345678901234567890123",
            ["ActorAssertion:HmacKey"] = "guard-actor-key-012345678901234567890123",
            ["Azoa:TenantId"] = FakeAzoaTenantNode.TenantId,
            ["Azoa:ClaimInvites:Enabled"] = "true",
            ["Azoa:ClaimInvites:Delivery"] = "email",
            ["NEXTJS_URL"] = "https://app.example",
        });
        builder.Services.AddSingleton<ConcurrentDictionary<string, byte>>();
        builder.Services.AddScoped<IActorAssertionReplayLedger, InMemoryReplayLedger>();
        builder.Services.AddScoped(_ => new ArdaNovaDbContext(_options));
        builder.Services.AddScoped<IRepository<User>, Repository<User>>();
        builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
        builder.Services.AddSingleton<IAzoaCustodialAccountGateway>(new AzoaCustodialAccountGateway(
            new AzoaCustodialNodeClient(new HttpClient(_node) { BaseAddress = new Uri("https://node.example") },
                Microsoft.Extensions.Logging.Abstractions.NullLogger<AzoaCustodialNodeClient>.Instance),
            new FakeNodeHttpClientFactory(_node)));
        builder.Services.AddScoped<IAzoaCustodialAccountService, AzoaCustodialAccountService>();
        builder.Services.AddScoped<IAzoaAccountHandoffService, AzoaAccountHandoffService>();
        builder.Services.AddScoped<IAzoaAccountLinkService, AzoaAccountLinkService>();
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
        if (_options is null) return;
        _client.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        await using (var db = new ArdaNovaDbContext(_options)) await db.Database.EnsureDeletedAsync();
        if (_source is not null) await _source.DisposeAsync();
    }

    [PostgresFact]
    public async Task WithoutASignedInMember_TheRouteAnswers401_AndTheNodeIsNeverCalled()
    {
        var response = await Post(actor: null, """{"code":"LINKCODE-abcdef0123456789"}""");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _node.Calls.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task AMemberWhoHasNotVerifiedTheirEmail_IsRefusedWithSetupRequired()
    {
        var response = await Post("unverified", """{"code":"LINKCODE-abcdef0123456789"}""");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Body(response)).GetProperty("code").GetString().Should().Be("setup_required");
        _node.Confirms.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task ASubjectInTheBodyIsIgnored_TheSignedInMembersOwnIdIsWhatTheNodeSees()
    {
        var codeForA = _node.PersonApproves("member-a", Guid.NewGuid().ToString());

        // Member B is signed in and tries to name member A in every way the body could.
        var attack = await Post("member-b",
            $$"""{"code":"{{codeForA}}","subject":"member-a","externalSubject":"member-a","userId":"member-a","memberId":"member-a"}""");

        attack.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var body = await Body(attack);
        body.GetProperty("code").GetString().Should().Be("link_code_invalid");
        body.GetProperty("message").GetString().Should().Be(AccountLinkCodes.SentenceFor(AccountLinkCodes.CodeInvalid));
        _node.Confirms.Should().ContainSingle().Which.Subject.Should().Be("member-b");
        (await ReadUser("member-a")).azoaAvatarId.Should().BeNull();
        (await ReadUser("member-b")).azoaAvatarId.Should().BeNull();
    }

    [PostgresFact]
    public async Task TheMembersOwnReturn_LinksAndAnswersWithTheClaimedStatus()
    {
        var person = Guid.NewGuid().ToString();
        var code = _node.PersonApproves("member-a", person);

        var response = await Post("member-a", $$"""{"code":"{{code}}"}""");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await Body(response);
        body.GetProperty("linked").GetBoolean().Should().BeTrue();
        body.GetProperty("alreadyLinked").GetBoolean().Should().BeFalse();
        body.GetProperty("status").GetProperty("ownership").GetString().Should().Be("claimed");
        body.GetProperty("status").GetProperty("avatarId").GetString().Should().Be(person);
        (await ReadUser("member-a")).azoaAvatarId.Should().Be(person);
    }

    [PostgresFact]
    public async Task TheRouteIsRateLimitedPerMember_LikeTheOtherHandoffRoutes()
    {
        for (var i = 0; i < ActorRateLimiting.AccountLinkConfirmPermitsPerMinute; i++)
            (await Post("member-b", "{}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await Post("member-b", "{}")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Post("member-a", "{}")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "another member's budget is untouched");
    }

    [PostgresFact]
    public async Task ResendsHaveTheirOwnBudget_SoTheyCannotStarveTheConfirm()
    {
        var resend = "/api/azoa/custodial-account/handoff/" + Guid.NewGuid() + "/resend";
        for (var i = 0; i < ActorRateLimiting.AccountHandoffPermitsPerMinute + 2; i++)
            await Post("member-a", "{}", resend);

        (await Post("member-a", "{}")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the confirm bucket is untouched by resends");
    }

    private async Task<HttpResponseMessage> Post(string? actor, string json, string? route = null)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var request = new HttpRequestMessage(HttpMethod.Post, route ?? Route) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("X-Api-Key", _serviceKey);
        if (actor is not null)
            request.Headers.Add(ActorAssertionMiddleware.HeaderName, Sign(actor, bytes, route ?? Route));
        return await _client.SendAsync(request);
    }

    private static async Task<JsonElement> Body(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<User> ReadUser(string id)
    {
        await using var db = new ArdaNovaDbContext(_options!);
        return await db.Users.AsNoTracking().SingleAsync(u => u.id == id);
    }

    private static User Member(string id, bool emailVerified) => new()
    {
        id = id, email = id + "@example.test", emailVerified = emailVerified ? DateTime.UtcNow : null,
        createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
    };

    private string Sign(string subject, byte[] body, string target)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 2, issuer = "ardanova-next-bff", audience = "ardanova-api", subject, role = "INDIVIDUAL",
            method = "POST", requestTarget = target, contentType = "application/json",
            bodySha256 = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant(),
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
}
