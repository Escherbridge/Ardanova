namespace ArdaNova.Application.Tests.Services;

using ArdaNova.Infrastructure.Azoa;
using FluentAssertions;

/// <summary>When may a test verification stand? Only when the node itself says nothing here is real value; everything unclear is not practice.</summary>
public class EconomyStateVerificationPostureTests
{
    [Theory]
    [InlineData(EconomyState.Disabled, false, null, false, true)]
    [InlineData(EconomyState.Simulated, true, "simulated", false, true)]
    [InlineData(EconomyState.Simulated, true, null, false, true)]
    [InlineData(EconomyState.Simulated, true, "live", true, false)]
    [InlineData(EconomyState.Simulated, true, null, true, false)]
    [InlineData(EconomyState.Simulated, true, "(not a string)", false, false)]
    [InlineData(EconomyState.Simulated, true, "something-new", false, false)]
    [InlineData(EconomyState.Simulated, false, null, false, false)]
    [InlineData(EconomyState.Testnet, true, "live", true, false)]
    [InlineData(EconomyState.Live, true, "live", true, false)]
    public void OnlyANodeThatSaysItsChainIsSimulated_IsPractice(
        EconomyState state, bool readable, string? blockchainMode, bool provenLive, bool expected)
    {
        var configured = EconomyModeResolution.Resolve(new AzoaSettings(), "Simulated", true);
        var observed = new NodeChainObservation(readable, "devnet", true, false, provenLive, null, blockchainMode);

        EconomyStateVerificationPosture.IsPractice(new EconomyStateReport(state, null, false, "test", configured, observed))
            .Should().Be(expected);
    }
}
