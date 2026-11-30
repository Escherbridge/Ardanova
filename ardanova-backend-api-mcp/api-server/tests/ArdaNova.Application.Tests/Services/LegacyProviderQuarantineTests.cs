namespace ArdaNova.Application.Tests.Services;

using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Infrastructure;
using ArdaNova.Infrastructure.Algorand;
using ArdaNova.Infrastructure.Azoa;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>Flows for the quarantined Legacy provider; see Infrastructure/Algorand/AGENTS.md.</summary>
public sealed class LegacyProviderQuarantineTests
{
    [Fact]
    public async Task LegacyProvider_RefusesEveryValueOperationAndSendsNothingToTheChain()
    {
        var outboundRequests = new List<string>();
        await using var provider = BuildLegacyContainer(outboundRequests);
        await using var scope = provider.CreateAsyncScope();
        var algorand = scope.ServiceProvider.GetRequiredService<IAlgorandService>();
        var metadata = new CredentialMetadataInput
        {
            CredentialId = "c1", Scope = "PROJECT", ScopeId = "p1", ScopeName = "P", UserId = "u1",
            GrantedVia = "FOUNDER", GrantedAt = DateTime.UtcNow,
        };

        var results = new[]
        {
            (await algorand.MintSoulboundASAAsync("ADDR", metadata)).Error,
            (await algorand.BurnASAAsync("1")).Error,
            (await algorand.CreateFungibleASAAsync("Token", "TKN", 1_000, "idem-1")).Error,
            (await algorand.TransferASAAsync("1", "ADDR", 5)).Error,
            (await algorand.ClawbackASAAsync("1", "ADDR", 5)).Error,
        };

        results.Should().AllBe(AlgorandService.DirectSignerNotImplementedMessage);
        results.Should().OnlyContain(error => error!.Contains("AZOA node"));
        outboundRequests.Should().BeEmpty("a refused operation must not reach algod or the indexer");
    }

    [Fact]
    public void ProductionStartup_RefusesLegacyEvenWithTheOldBreakGlassFlag()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=ardanova_test;Username=postgres;Password=test",
            ["Algorand:Provider"] = "Legacy",
            ["Algorand:AllowLegacyCustodialSignerInProduction"] = "true",
            ["Algorand:PlatformAddress"] = "PLATFORM",
            ["Azoa:TimeoutSeconds"] = "30",
        }).Build();

        var act = () => new ServiceCollection().AddInfrastructure(configuration, "Production");

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Algorand:Provider=Legacy is refused in Production*not implemented*AZOA node*");
    }

    [Theory]
    [InlineData("Legacy")]
    [InlineData("Simulated")]
    public void EconomyMode_NeverResolvesToLiveForLegacyOrSimulated(string providerName)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Algorand:Provider"] = providerName,
            ["Azoa:Mode"] = "Live",
        }).Build();

        var report = EconomyModeResolution.ResolveFromConfiguration(configuration);

        report.Mode.Should().NotBe(EconomyMode.Live);
        report.ChainValueMovesAreReal.Should().BeFalse();
    }

    [Fact]
    public void EconomyMode_AzoaProviderWithLiveNodeIsStillLive()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Algorand:Provider"] = "Azoa",
            ["Azoa:Mode"] = "Live",
        }).Build();

        EconomyModeResolution.ResolveFromConfiguration(configuration).Mode.Should().Be(EconomyMode.Live);
    }

    private static ServiceProvider BuildLegacyContainer(List<string> outboundRequests)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=ardanova_test;Username=postgres;Password=test",
            ["Algorand:Provider"] = "Legacy",
            ["Azoa:TimeoutSeconds"] = "30",
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration, "Development");
        services.AddHttpClient<IAlgorandService, AlgorandService>()
            .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(outboundRequests));
        return services.BuildServiceProvider();
    }

    private sealed class RecordingHandler(List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            requests.Add($"{request.Method} {request.RequestUri}");
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError));
        }
    }
}
