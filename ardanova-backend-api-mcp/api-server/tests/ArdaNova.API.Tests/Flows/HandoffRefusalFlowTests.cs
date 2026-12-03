namespace ArdaNova.API.Tests.Flows;

using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ArdaNova.API.Controllers;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>
/// "Continue secure setup" for members who are not ready: the controller answers a typed, plain refusal, the
/// eligibility read agrees with it, and AZOA is never called. Real controller, service, gateway and Postgres users;
/// only the AZOA HTTP edge is faked.
/// </summary>
[Trait("Category", "Database")]
public sealed class HandoffRefusalFlowTests : IAsyncLifetime
{
    private readonly string _avatar = Guid.NewGuid().ToString();
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;

    public async Task InitializeAsync()
    {
        if (PostgresTestServer.ConnectionString is not { } server) return;
        var connection = new NpgsqlConnectionStringBuilder(server)
            { Database = "ardanova_w2_handoff_refusals_" + Guid.NewGuid().ToString("N")[..8] };
        var enums = typeof(ArdaNova.Domain.Models.Enums.PayoutStatus).Assembly.GetTypes()
            .Where(t => t.IsEnum && t.Namespace == "ArdaNova.Domain.Models.Enums").ToList();
        var translator = new NpgsqlNullNameTranslator();
        var builder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var type in enums) builder.MapEnum(type, type.Name, translator);
        _source = builder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_source, pg =>
        {
            foreach (var type in enums) pg.MapEnum(type, type.Name, "public", translator);
        }).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options;
        await using var db = new ArdaNovaDbContext(_options);
        await db.Database.EnsureCreatedAsync();
        db.Users.Add(Member("ready", DateTime.UtcNow, _avatar));
        db.Users.Add(Member("unverified", null, Guid.NewGuid().ToString()));
        db.Users.Add(Member("unbound", DateTime.UtcNow, null));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null) return;
        await using (var db = new ArdaNovaDbContext(_options)) await db.Database.EnsureDeletedAsync();
        if (_source is not null) await _source.DisposeAsync();
    }

    [PostgresTheory]
    [InlineData("unverified", "email", "Your email address isn't verified, and this site can't send a verification email yet.")]
    public async Task MemberNotYetSetUp_GetsAPlainTypedRefusal_AndAzoaIsNeverCalled(string member, string step, string sentence)
    {
        var rig = Rig(member);

        var begin = await rig.Controller.BeginHandoff(default);
        var eligibility = await rig.Controller.HandoffEligibility(default);

        var refusal = begin.Should().BeOfType<ObjectResult>().Subject;
        refusal.StatusCode.Should().Be(403);
        var body = Json(refusal.Value);
        body.GetProperty("code").GetString().Should().Be("setup_required");
        body.GetProperty("message").GetString().Should().Be(sentence);
        body.GetProperty("error").GetString().Should().Be(sentence);
        var eligible = Json(eligibility.Should().BeOfType<OkObjectResult>().Subject.Value);
        eligible.GetProperty("eligible").GetBoolean().Should().BeFalse();
        eligible.GetProperty("setupStep").GetString().Should().Be(step);
        rig.Azoa.Calls.Should().Be(0);
    }

    [PostgresFact]
    public async Task MemberWithNoAzoaAccountYet_IsEligible_BecauseBeginProvisionsOrConnectsOne()
    {
        var rig = Rig("unbound");

        var eligibility = await rig.Controller.HandoffEligibility(default);

        var eligible = Json(eligibility.Should().BeOfType<OkObjectResult>().Subject.Value);
        eligible.GetProperty("eligible").GetBoolean().Should().BeTrue();
        eligible.GetProperty("setupStep").ValueKind.Should().Be(JsonValueKind.Null);
        rig.Azoa.Calls.Should().Be(0);
    }

    [PostgresFact]
    public async Task ReadyMember_IsReportedEligible_AndBeginReachesAzoa()
    {
        var rig = Rig("ready");

        var eligibility = await rig.Controller.HandoffEligibility(default);
        var begin = await rig.Controller.BeginHandoff(default);

        var eligible = Json(eligibility.Should().BeOfType<OkObjectResult>().Subject.Value);
        eligible.GetProperty("eligible").GetBoolean().Should().BeTrue();
        begin.Should().BeOfType<OkObjectResult>();
        rig.Azoa.Calls.Should().BePositive();
    }

    [PostgresFact]
    public async Task NodeRefusingTheReturnDestination_IsADeploymentFault_NotARejectedRequest()
    {
        var rig = Rig("ready", rejectReturnDestination: true);

        var begin = await rig.Controller.BeginHandoff(default);

        // Live: azoa-api's Tenant:ClaimInvites:AllowedReturnOrigins lacked the client origin, so every begin was a 400 "definite".
        var refusal = begin.Should().BeAssignableTo<ObjectResult>().Subject;
        refusal.StatusCode.Should().Be(409);
        var body = Json(refusal.Value);
        body.GetProperty("code").GetString().Should().Be("payments_not_configured");
        body.GetProperty("message").GetString().Should().Be("Account setup is not available yet. Try again later.");
    }

    private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value,
        new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static User Member(string id, DateTime? emailVerified, string? avatar) => new()
    {
        id = id, email = id + "@example.test", emailVerified = emailVerified, azoaAvatarId = avatar,
        createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
    };

    private Rigging Rig(string member, bool rejectReturnDestination = false)
    {
        var azoa = new FakeAzoa(_avatar) { RejectReturnDestination = rejectReturnDestination };
        var gateway = new AzoaCustodialAccountGateway(new AzoaCustodialNodeClient(
            new HttpClient(azoa) { BaseAddress = new Uri("https://node.example") },
            NullLogger<AzoaCustodialNodeClient>.Instance));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Azoa:ClaimInvites:Enabled"] = "true", ["Azoa:ClaimInvites:Delivery"] = "email", ["NEXTJS_URL"] = "https://app.example" }).Build();
        var service = new AzoaAccountHandoffService(new Repository<User>(new ArdaNovaDbContext(_options!)), gateway, config);
        var controller = new AzoaCustodialAccountController(Mock.Of<IAzoaCustodialAccountService>(), gateway, service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, member)], "test")),
                },
            },
        };
        return new(controller, azoa);
    }

    private sealed record Rigging(AzoaCustodialAccountController Controller, FakeAzoa Azoa);

    /// <summary>AZOA's handoff create: answers one pending handoff (create and read) for the ready member's avatar and counts every call.</summary>
    private sealed class FakeAzoa(string avatar) : HttpMessageHandler
    {
        private readonly string _requestId = Guid.NewGuid().ToString();
        public int Calls { get; private set; }
        public bool RejectReturnDestination { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (RejectReturnDestination && request.Method == HttpMethod.Post)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(
                        "{\"isError\":true,\"code\":\"INVALID_REQUEST\",\"message\":\"A valid delivery address and configured return destination are required.\"}",
                        Encoding.UTF8, "application/json"),
                });
            var snapshot = JsonSerializer.Serialize(new
            {
                requestId = _requestId, targetUserId = avatar, ownership = "custodial", status = "pending",
                expiresAt = DateTimeOffset.UtcNow.AddHours(1), delivery = "operator_stub",
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"isError\":false,\"result\":" + snapshot + "}", Encoding.UTF8, "application/json"),
            });
        }
    }
}
