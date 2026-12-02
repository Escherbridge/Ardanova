namespace ArdaNova.Application.Tests.Support;

using ArdaNova.Application.Services.Interfaces;

/// <summary>A posture a test fixes: practice (simulated economy) or not.</summary>
public sealed class FixedVerificationPosture(bool practice) : IAzoaVerificationPosture
{
    public int Reads { get; private set; }

    public Task<bool> IsPracticeEconomyAsync(CancellationToken ct = default)
    {
        Reads++;
        return Task.FromResult(practice);
    }
}
