namespace ArdaNova.Application.Tests.Support;

using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Outbox;

/// <summary>The value key every flow test runs under, and the real per-row guard over a test's own context.</summary>
public static class ValueKeyFixture
{
    public const string ValueApiKey = "test-value-key-aaaaaaaaaaaaaaaaaaaaaaaa";

    public static readonly IAzoaValueKeyIdentity Identity = new AzoaValueKeyIdentity(ValueApiKey);

    public static ISettlementValueKeyGuard GuardFor(ArdaNovaDbContext context, IAzoaValueKeyIdentity? identity = null)
        => new SettlementValueKeyGuard(context, identity ?? Identity);
}
