namespace ArdaNova.Application.Tests.E2E;

using System.Net.Http;
using System.Net.Http.Headers;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Infrastructure.Azoa;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Live golden path against a REAL AZOA node with the REAL ArdaNova transports: tenant-custodial
/// provisioning (custody key), then an exactly-once IssueUnits allocation (value key).
/// Reports Skipped unless AZOA_E2E=1; once opted in, any missing prerequisite FAILS. See tests/E2E/README.md.
/// </summary>
[Trait("Category", "E2E")]
public sealed class AzoaGoldenPathE2ETests
{
    private const string OptInEnv = "AZOA_E2E";
    private const string ValueKeyEnv = "AZOA_E2E_API_KEY";
    private const string CustodyKeyEnv = "AZOA_E2E_CUSTODY_API_KEY";
    private const string AssetIdEnv = "AZOA_E2E_ASSET_ID";
    private const string PartitionEnv = "AZOA_E2E_PARTITION";
    private const string BaseUrlEnv = "AZOA_E2E_BASE_URL";

    private readonly ITestOutputHelper _output;

    public AzoaGoldenPathE2ETests(ITestOutputHelper output) => _output = output;

    [E2EFact]
    public async Task GoldenPath_CustodialProvisioning_Then_ExactlyOnce_IssueUnits()
    {
        var baseUrl = Environment.GetEnvironmentVariable(BaseUrlEnv) is { Length: > 0 } custom
            ? custom : "http://localhost:5000";
        var valueKey = Required(ValueKeyEnv);
        var custodyKey = Required(CustodyKeyEnv);
        var assetId = Required(AssetIdEnv);
        var partition = Environment.GetEnvironmentVariable(PartitionEnv) is { Length: > 0 } p ? p : "rewards";
        NodeMustBeReachable(baseUrl);

        using var custodyHttp = NodeHttp(baseUrl, custodyKey);
        using var valueHttp = NodeHttp(baseUrl, valueKey);
        var custody = new AzoaCustodialAccountGateway(
            new AzoaCustodialNodeClient(custodyHttp, NullLogger<AzoaCustodialNodeClient>.Instance));
        var values = new AzoaNodeClient(valueHttp, NullLogger<AzoaNodeClient>.Instance);

        // (a) Provision through the product path: PUT /api/tenant/custodial-accounts/{subject}.
        var unique = Guid.NewGuid().ToString("N")[..12];
        var subject = $"e2e-{unique}";
        var binding = new AzoaCustodialAccountBinding(
            "e2e-tenant", subject, $"ardanova-e2e-account-{unique}", $"ardanova-e2e-kyc-{unique}");
        var account = await custody.EnsureAsync(binding);
        account.IsSuccess.Should().BeTrue($"custodial provisioning must succeed, got: {account.Error}");
        Guid.TryParse(account.Value!.AvatarId, out var avatarId).Should().BeTrue("the node must return the account's user id");
        avatarId.Should().NotBe(Guid.Empty);
        _output.WriteLine($"[E2E] Provisioned custodial account {avatarId} for subject {subject}.");

        // (b) First allocation draws existing units from a reserve partition (Mint is refused for tenants).
        var idempotencyKey = $"e2e-reward:{Guid.NewGuid()}";
        var request = new AzoaAllocationRequest
        {
            Kind = AzoaAllocationKind.IssueUnits,
            ChainType = "Algorand",
            Amount = "1",
            Name = $"E2E Reward {unique}",
            AssetId = assetId,
            Partition = partition,
            Purpose = "ArdaNova golden-path e2e",
            Metadata = new Dictionary<string, string> { ["source"] = "ardanova-e2e" },
        };
        var first = await values.AllocateAsync(avatarId, request, idempotencyKey);
        first.IsSuccess.Should().BeTrue($"the first allocation must succeed, got: {first.Error}");
        first.Value!.Replayed.Should().BeFalse("a fresh Idempotency-Key is not a replay");
        first.Value.OperationId.Should().NotBe(Guid.Empty);

        // (c) Redelivery with the SAME key replays the SAME operation: the units moved exactly once.
        var replay = await values.AllocateAsync(avatarId, request, idempotencyKey);
        replay.IsSuccess.Should().BeTrue($"a redelivered allocation must still succeed, got: {replay.Error}");
        replay.Value!.Replayed.Should().BeTrue("the same key must replay - the exactly-once guarantee");
        replay.Value.OperationId.Should().Be(first.Value.OperationId, "no second value move occurred");
        _output.WriteLine($"[E2E] Exactly-once proven: operationId={first.Value.OperationId}.");
    }

    private static string Required(string name)
        => Environment.GetEnvironmentVariable(name) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : throw new InvalidOperationException(
                $"{OptInEnv}=1 but {name} is not set. See tests/E2E/README.md; run via tests/run-azoa-e2e.ps1.");

    private static void NodeMustBeReachable(string baseUrl)
    {
        try
        {
            using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var head = new HttpRequestMessage(HttpMethod.Head, baseUrl + "/");
            _ = probe.Send(head); // any HTTP answer proves the socket is up
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            throw new InvalidOperationException($"{OptInEnv}=1 but the AZOA node at {baseUrl} is not reachable.", ex);
        }
    }

    private static HttpClient NodeHttp(string baseUrl, string apiKey)
    {
        var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return http;
    }
}

/// <summary>[Fact] that xUnit reports as Skipped (not Passed) unless AZOA_E2E=1.</summary>
public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("AZOA_E2E"), "1", StringComparison.Ordinal))
            Skip = "AZOA_E2E is not 1; run tests/run-azoa-e2e.ps1 against a local AZOA node (tests/E2E/README.md).";
    }
}
