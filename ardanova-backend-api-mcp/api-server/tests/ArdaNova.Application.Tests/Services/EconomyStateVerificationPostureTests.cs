namespace ArdaNova.Application.Tests.Services;

using ArdaNova.Infrastructure.Azoa;
using FluentAssertions;

/// <summary>When may a test verification stand? Only when the node itself says nothing here is real value; everything unclear is not practice.</summary>
public class EconomyStateVerificationPostureTests
{
    [Theory]
    [InlineData(EconomyState.Disabled, false, null, false, false, false)]
    [InlineData(EconomyState.Disabled, true, "simulated", false, false, false)]
    [InlineData(EconomyState.Simulated, true, "simulated", false, false, true)]
    [InlineData(EconomyState.Simulated, true, "simulated", false, true, false)]
    [InlineData(EconomyState.Simulated, true, null, false, false, false)]
    [InlineData(EconomyState.Simulated, true, "live", true, false, false)]
    [InlineData(EconomyState.Simulated, true, "simulated", true, false, false)]
    [InlineData(EconomyState.Simulated, true, null, true, false, false)]
    [InlineData(EconomyState.Simulated, true, "(not a string)", false, false, false)]
    [InlineData(EconomyState.Simulated, true, "something-new", false, false, false)]
    [InlineData(EconomyState.Simulated, false, "simulated", false, false, false)]
    [InlineData(EconomyState.Testnet, true, "live", true, false, false)]
    [InlineData(EconomyState.Live, true, "live", true, true, false)]
    public void OnlyAReadNodeThatExplicitlySaysSimulated_WithNoRealValueLabel_IsPractice(
        EconomyState state, bool readable, string? blockchainMode, bool provenLive, bool azoaModeLive, bool expected)
    {
        var configured = EconomyModeResolution.Resolve(new AzoaSettings { Mode = azoaModeLive ? "Live" : "Simulated" }, "Simulated", true);
        var observed = new NodeChainObservation(readable, "devnet", true, false, provenLive, null, blockchainMode);

        EconomyStateVerificationPosture.IsPractice(new EconomyStateReport(state, null, false, "test", configured, observed))
            .Should().Be(expected);
    }
}
