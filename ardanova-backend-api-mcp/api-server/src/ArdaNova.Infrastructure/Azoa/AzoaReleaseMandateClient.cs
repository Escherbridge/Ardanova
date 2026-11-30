namespace ArdaNova.Infrastructure.Azoa;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// AZOA's <c>api/hold-release-mandates</c> door (contract A16): offer, accept and read one release
/// mandate per worker window, keyed by a request id derived from (window hold id, window instant).
/// </summary>
public sealed class AzoaReleaseMandateClient : IReleaseMandateNode
{
    private const string MandatesPath = "/api/hold-release-mandates";
    private const string OffersPath = MandatesPath + "/offers";
    private const string AcceptPath = MandatesPath + "/accept";
    private const string ReserveAssetsPath = "/api/hold-commands/reserve-assets";
    private const string LiabilitiesPrefix = "/api/hold-commands/liabilities/";
    private const string MandateDomain = "hold-release-mandate-v1";
    private const string RequestDomain = "ardanova-release-mandate-v1";

    /// <summary>Raised when AZOA's liability read lacks the hold version and definition hash an offer must quote.</summary>
    public const string LiabilityTermsUnavailable =
        "AZOA_LIABILITY_TERMS_UNAVAILABLE: the node's liability read does not expose the hold version and definition hash a mandate offer must quote.";

    private static readonly JsonSerializerOptions Wire = new() { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    private readonly HttpClient _http;
    private readonly ILogger<AzoaReleaseMandateClient> _logger;
    private readonly AzoaSettings _settings;
    private readonly ReleaseMandateTerms _terms;

    public AzoaReleaseMandateClient(
        HttpClient http,
        ILogger<AzoaReleaseMandateClient> logger,
        IOptions<AzoaSettings> settings,
        ReleaseMandateTerms terms)
    {
        _http = http;
        _logger = logger;
        _settings = settings.Value;
        _terms = terms;
    }

    /// <summary>The stable request id for one (window hold, window instant). Same window, same id, forever.</summary>
    public static Guid RequestIdFor(string chainType, string workerHoldId, DateTimeOffset notBefore)
    {
        var seed = $"{RequestDomain}|{chainType}|{workerHoldId}|{notBefore.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(seed))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>AZOA's mandate id for a request (node <c>HoldReleaseMandateIdentity.Id</c>); a plain tenant key carries no tenant.</summary>
    public static string MandateIdFor(Guid actorUserId, Guid requestId)
        => CanonicalHash(JsonSerializer.SerializeToElement(new { Domain = MandateDomain, Actor = actorUserId, Tenant = (Guid?)null, Request = requestId }));

    /// <inheritdoc />
    public async Task<ReleaseMandateOutcome> EnsureMandateAsync(ReleaseMandateOrder order, CancellationToken ct = default)
    {
        if (Prepare(order) is not { } prepared)
            return ReleaseMandateOutcome.NotReady(DescribeUnready(order));
        var (actor, requestId, mandateId) = prepared;

        // Adopt first: a lost accept response must not produce a second offer.
        var existing = await SendAsync<MandateViewWire>(HttpMethod.Get, MandatesPath + "/" + mandateId, null, ct);
        if (existing.IsSuccess)
            return FromView(existing.Value!, mandateId);
        if (!IsDefinite(existing))
            return ReleaseMandateOutcome.Ambiguous(mandateId, existing.Error ?? "Mandate read failed.");

        var liability = await ReadLiabilityAsync(order, actor, ct);
        if (liability.Outcome is { } stop)
            return stop;
        var (recordId, hold) = (liability.RecordId!, liability.Hold!);
        if (hold.Version is null || string.IsNullOrWhiteSpace(hold.DefinitionHash))
            return ReleaseMandateOutcome.NotReady(LiabilityTermsUnavailable);
        if (hold.State != AzoaHoldStates.Held || hold.Asset is null
            || !string.Equals(hold.BeneficiaryUserId?.ToString(), order.RecipientAvatarId, StringComparison.OrdinalIgnoreCase))
            return ReleaseMandateOutcome.NotReady($"AZOA reports window {order.WorkerHoldId} as {hold.State} for another beneficiary or asset; not offering.");

        var offerBody = JsonSerializer.Serialize(new OfferRequestWire
        {
            RequestId = requestId,
            HoldVersion = hold.Version.Value,
            Terms = new TermsWire
            {
                HoldRecordId = recordId,
                DefinitionHash = hold.DefinitionHash!,
                Asset = hold.Asset,
                QuantityBaseUnits = hold.QuantityBaseUnits ?? string.Empty,
                Recipient = new WalletWire
                {
                    Id = Guid.Parse(order.RecipientWalletId!),
                    OwnerUserId = hold.BeneficiaryUserId!.Value,
                    Address = order.RecipientWalletAddress!,
                    ChainType = hold.Asset.ChainType,
                },
                NotBefore = order.NotBefore,
                ExpiresAt = order.NotBefore.AddDays(_terms.ExpiryDays),
                NativeCurrency = _terms.NativeCurrency!,
                NativeDecimals = _terms.NativeDecimals!.Value,
                MaximumCosts = new CostsWire
                {
                    PayerAddress = hold.Asset.HoldingAddress,
                    RefundRecipientAddress = hold.Asset.HoldingAddress,
                    NetworkFeeBaseUnits = _terms.MaximumNetworkFeeBaseUnits,
                    LockedBalanceBaseUnits = _terms.MaximumLockedBalanceBaseUnits,
                    NonrefundableProtocolCostBaseUnits = _terms.MaximumNonrefundableProtocolCostBaseUnits,
                },
            },
        }, Wire);

        var offer = await SendAsync<OfferViewWire>(HttpMethod.Post, OffersPath, offerBody, ct);
        if (offer.IsFailure)
            return IsDefinite(offer)
                ? ReleaseMandateOutcome.Refused(mandateId, offer.Error ?? "AZOA refused the mandate offer.")
                : ReleaseMandateOutcome.Ambiguous(mandateId, offer.Error ?? "Mandate offer outcome unknown.");
        if (!string.Equals(offer.Value!.Id, mandateId, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(offer.Value.RequestHash))
            return ReleaseMandateOutcome.Ambiguous(mandateId, "AZOA answered the offer for a different mandate id.");

        var acceptBody = JsonSerializer.Serialize(new AcceptWire { OfferId = offer.Value.Id!, RequestHash = offer.Value.RequestHash! }, Wire);
        var accepted = await SendAsync<MandateViewWire>(HttpMethod.Post, AcceptPath, acceptBody, ct);
        if (accepted.IsFailure)
            return IsDefinite(accepted)
                ? ReleaseMandateOutcome.Refused(mandateId, accepted.Error ?? "AZOA refused the mandate acceptance.")
                : ReleaseMandateOutcome.Ambiguous(mandateId, accepted.Error ?? "Mandate acceptance outcome unknown.");
        return FromView(accepted.Value!, mandateId);
    }

    /// <inheritdoc />
    public async Task<ReleaseMandateOutcome> ReadAsync(ReleaseMandateOrder order, CancellationToken ct = default)
    {
        if (Prepare(order) is not { } prepared)
            return ReleaseMandateOutcome.NotReady(DescribeUnready(order));
        var read = await SendAsync<MandateViewWire>(HttpMethod.Get, MandatesPath + "/" + prepared.MandateId, null, ct);
        // A failed status read never settles anything: the Active row simply waits for the next poll.
        return read.IsSuccess
            ? FromView(read.Value!, prepared.MandateId)
            : ReleaseMandateOutcome.Ambiguous(prepared.MandateId, read.Error ?? "Mandate read failed.");
    }

    private (Guid Actor, Guid RequestId, string MandateId)? Prepare(ReleaseMandateOrder order)
    {
        if (!Guid.TryParse(_settings.TenantId, out var actor) || actor == Guid.Empty
            || !_terms.IsComplete
            || !Guid.TryParse(order.RecipientWalletId, out _) || string.IsNullOrWhiteSpace(order.RecipientWalletAddress)
            || !Guid.TryParse(order.RecipientAvatarId, out _))
            return null;
        var requestId = RequestIdFor(order.ChainType, order.WorkerHoldId, order.NotBefore);
        return (actor, requestId, MandateIdFor(actor, requestId));
    }

    private string DescribeUnready(ReleaseMandateOrder order)
        => !Guid.TryParse(_settings.TenantId, out var actor) || actor == Guid.Empty ? "Azoa:TenantId is not configured."
            : !_terms.IsComplete ? $"{ReleaseMandateTerms.Section}:NativeCurrency and NativeDecimals are not configured."
            : $"Worker for allocation {order.AllocationId} has no bound AZOA wallet and account.";

    /// <summary>The window's liability on the node, found the same way the hold client finds it.</summary>
    private async Task<(string? RecordId, LiabilityWire? Hold, ReleaseMandateOutcome? Outcome)> ReadLiabilityAsync(
        ReleaseMandateOrder order, Guid actor, CancellationToken ct)
    {
        var assets = await SendAsync<List<ReserveAssetWire>>(HttpMethod.Get, ReserveAssetsPath, null, ct);
        if (assets.IsFailure)
            return (null, null, ReleaseMandateOutcome.NotReady(assets.Error ?? "Reserve assets unreadable."));

        foreach (var asset in assets.Value!.Select(item => item.Asset).Where(item => item is not null
                     && string.Equals(item.ChainType, order.ChainType, StringComparison.Ordinal)))
        {
            var recordId = AzoaHoldRecordIdentity.For(order.ChainType, asset!.Network, asset.ProtocolIdentity, null, actor, order.WorkerHoldId);
            if (recordId is null)
                continue;
            var read = await SendAsync<LiabilityWire>(HttpMethod.Get, LiabilitiesPrefix + recordId, null, ct);
            if (read.IsSuccess && read.Value!.Asset is not null)
                return (recordId, read.Value, null);
            if (read.IsFailure && read.Type != ResultType.NotFound)
                return (null, null, ReleaseMandateOutcome.NotReady(read.Error ?? "Liability unreadable."));
        }

        return (null, null, ReleaseMandateOutcome.NotReady($"AZOA holds no liability for window {order.WorkerHoldId}."));
    }

    /// <summary>Only AZOA's own receipt (Completed with an operation id) means released.</summary>
    private static ReleaseMandateOutcome FromView(MandateViewWire view, string mandateId)
        => view.Status switch
        {
            "Completed" when !string.IsNullOrWhiteSpace(view.OperationId)
                => new(ReleaseMandateOutcomeKind.Released, mandateId, view.OperationId, null),
            "Active" => new(ReleaseMandateOutcomeKind.Active, mandateId, view.OperationId, null),
            "Cancelled" or "Revoked" or "Expired"
                => ReleaseMandateOutcome.Refused(mandateId, $"AZOA mandate is {view.Status}: {view.Detail}"),
            _ => ReleaseMandateOutcome.Ambiguous(mandateId, $"AZOA mandate status {view.Status ?? "missing"} is not a receipt."),
        };

    /// <summary>A 400 from the node is a definite no-effect answer; everything else (timeout, 5xx, 429, auth) is not.</summary>
    private static bool IsDefinite<T>(Result<T> result)
        => result.Type is ResultType.BadRequest or ResultType.ValidationError;

    private async Task<Result<T>> SendAsync<T>(HttpMethod method, string path, string? body, CancellationToken ct)
    {
        if (!IsAllowedPath(method, path))
            return Result<T>.Forbidden("The release-mandate client is restricted to its own routes.");
        var message = new HttpRequestMessage(method, path);
        if (body is not null)
            message.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await AzoaNodeClient.SendAsync<T>(_http, _logger, message, ct);
    }

    /// <summary>Exact route allow-list: offers, accept, one mandate read, reserve assets, one liability read.</summary>
    private static bool IsAllowedPath(HttpMethod method, string path)
    {
        if (!AzoaNodePathPolicy.IsSafeApiPath(path))
            return false;
        if (method == HttpMethod.Post)
            return path is OffersPath or AcceptPath;
        return path == ReserveAssetsPath
            || (path.StartsWith(MandatesPath + "/", StringComparison.Ordinal) && IsHex64(path[(MandatesPath.Length + 1)..]))
            || (path.StartsWith(LiabilitiesPrefix, StringComparison.Ordinal) && IsHex64(path[LiabilitiesPrefix.Length..]));
    }

    private static bool IsHex64(string value)
        => value.Length == 64 && value.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f');

    // Canonical JSON (ordinal key sort) + SHA-256, as node CanonicalJson.Hash.
    private static string CanonicalHash(JsonElement value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteCanonical(writer, value);
        return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                    WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(value.GetRawText());
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(value.GetString());
                break;
            case JsonValueKind.True or JsonValueKind.False:
                writer.WriteBooleanValue(value.GetBoolean());
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    internal sealed class ReserveAssetWire
    {
        [JsonPropertyName("asset")] public AzoaHoldAssetWire? Asset { get; set; }
    }

    /// <summary>Node <c>HoldLiabilityView</c> plus the two fields an offer needs that the node does not yet expose.</summary>
    internal sealed class LiabilityWire
    {
        [JsonPropertyName("holdId")] public string? HoldId { get; set; }
        [JsonPropertyName("asset")] public AzoaHoldAssetWire? Asset { get; set; }
        [JsonPropertyName("quantityBaseUnits")] public string? QuantityBaseUnits { get; set; }
        [JsonPropertyName("state")] public string? State { get; set; }
        [JsonPropertyName("beneficiaryUserId")] public Guid? BeneficiaryUserId { get; set; }
        [JsonPropertyName("activeReleaseMandateId")] public string? ActiveReleaseMandateId { get; set; }
        [JsonPropertyName("version")] public long? Version { get; set; }
        [JsonPropertyName("definitionHash")] public string? DefinitionHash { get; set; }
    }

    internal sealed class OfferRequestWire
    {
        [JsonPropertyName("requestId")] public Guid RequestId { get; set; }
        [JsonPropertyName("holdVersion")] public long HoldVersion { get; set; }
        [JsonPropertyName("terms")] public TermsWire Terms { get; set; } = new();
    }

    /// <summary>Node <c>HoldReleaseMandateTerms</c>.</summary>
    internal sealed class TermsWire
    {
        [JsonPropertyName("version")] public int Version { get; set; } = 1;
        [JsonPropertyName("holdRecordId")] public string HoldRecordId { get; set; } = string.Empty;
        [JsonPropertyName("definitionHash")] public string DefinitionHash { get; set; } = string.Empty;
        [JsonPropertyName("asset")] public AzoaHoldAssetWire? Asset { get; set; }
        [JsonPropertyName("quantityBaseUnits")] public string QuantityBaseUnits { get; set; } = string.Empty;
        [JsonPropertyName("recipient")] public WalletWire Recipient { get; set; } = new();
        [JsonPropertyName("notBefore")] public DateTimeOffset NotBefore { get; set; }
        [JsonPropertyName("expiresAt")] public DateTimeOffset ExpiresAt { get; set; }
        [JsonPropertyName("nativeCurrency")] public string NativeCurrency { get; set; } = string.Empty;
        [JsonPropertyName("nativeDecimals")] public int NativeDecimals { get; set; }
        [JsonPropertyName("maximumCosts")] public CostsWire MaximumCosts { get; set; } = new();
    }

    /// <summary>Node <c>SigningWalletWitness</c>.</summary>
    internal sealed class WalletWire
    {
        [JsonPropertyName("id")] public Guid Id { get; set; }
        [JsonPropertyName("ownerUserId")] public Guid OwnerUserId { get; set; }
        [JsonPropertyName("address")] public string Address { get; set; } = string.Empty;
        [JsonPropertyName("chainType")] public string ChainType { get; set; } = string.Empty;
    }

    /// <summary>Node <c>ValueCustodyCostBreakdown</c>.</summary>
    internal sealed class CostsWire
    {
        [JsonPropertyName("payerAddress")] public string PayerAddress { get; set; } = string.Empty;
        [JsonPropertyName("refundRecipientAddress")] public string RefundRecipientAddress { get; set; } = string.Empty;
        [JsonPropertyName("networkFeeBaseUnits")] public string NetworkFeeBaseUnits { get; set; } = "0";
        [JsonPropertyName("lockedBalanceBaseUnits")] public string LockedBalanceBaseUnits { get; set; } = "0";
        [JsonPropertyName("nonrefundableProtocolCostBaseUnits")] public string NonrefundableProtocolCostBaseUnits { get; set; } = "0";
    }

    /// <summary>Node <c>HoldReleaseMandateAcceptance</c>.</summary>
    internal sealed class AcceptWire
    {
        [JsonPropertyName("offerId")] public string OfferId { get; set; } = string.Empty;
        [JsonPropertyName("requestHash")] public string RequestHash { get; set; } = string.Empty;
    }

    /// <summary>Node <c>HoldReleaseMandateOfferView</c> (request echo not needed).</summary>
    internal sealed class OfferViewWire
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("requestHash")] public string? RequestHash { get; set; }
    }

    /// <summary>Node <c>HoldReleaseMandateView</c>.</summary>
    internal sealed class MandateViewWire
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("status")] public string? Status { get; set; }
        [JsonPropertyName("operationId")] public string? OperationId { get; set; }
        [JsonPropertyName("detail")] public string? Detail { get; set; }
    }
}

/// <summary>Mandate cost bounds and native currency, from <c>Azoa:ReleaseMandates</c>. Caps default to zero (refuse any fee).</summary>
public sealed record ReleaseMandateTerms(
    string? NativeCurrency,
    int? NativeDecimals,
    string MaximumNetworkFeeBaseUnits,
    string MaximumLockedBalanceBaseUnits,
    string MaximumNonrefundableProtocolCostBaseUnits,
    int ExpiryDays)
{
    public const string Section = "Azoa:ReleaseMandates";

    public bool IsComplete => !string.IsNullOrWhiteSpace(NativeCurrency) && NativeDecimals is >= 0;

    public static ReleaseMandateTerms FromConfiguration(IConfiguration configuration)
    {
        string Units(string key) => configuration[$"{Section}:{key}"] is { } value && value.Length > 0 && value.All(char.IsAsciiDigit) ? value : "0";
        return new(
            configuration[$"{Section}:NativeCurrency"],
            int.TryParse(configuration[$"{Section}:NativeDecimals"], out var decimals) ? decimals : null,
            Units("MaximumNetworkFeeBaseUnits"),
            Units("MaximumLockedBalanceBaseUnits"),
            Units("MaximumNonrefundableProtocolCostBaseUnits"),
            int.TryParse(configuration[$"{Section}:ExpiryDays"], out var days) && days > 0 ? days : 30);
    }
}

/// <summary>Row-locked worker-window claims over <c>TokenAllocation</c>. No new columns: state lives in <c>workerHoldState</c>, the lease in <c>updatedAt</c>.</summary>
public sealed class EfReleaseMandateStore(ArdaNovaDbContext context, IOptions<AzoaSettings> settings) : IReleaseMandateStore
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseMandateCandidate>> ListCandidatesAsync(DateTimeOffset now, TimeSpan lease,
        ReleaseMandateCandidate? after, int limit, CancellationToken ct = default)
    {
        var at = now.UtcDateTime;
        var backedOffBefore = at - lease;
        var query =
            from row in context.TokenAllocations.AsNoTracking()
            join config in context.ProjectTokenConfigs.AsNoTracking() on row.projectTokenConfigId equals config.id
            where row.workerHoldId != null && row.status == AllocationStatus.DISTRIBUTED
                && row.workerHoldReleasesAt != null && row.workerHoldReleasesAt <= at
                // TokenLiquidityPolicy.IsLiquid as SQL; the claim re-checks the C# rule under the lock.
                && (config.gateStatus == ProjectGateStatus.SUCCEEDED
                    || (config.gateStatus == ProjectGateStatus.ACTIVE && row.holderClass == TokenHolderClass.CONTRIBUTOR))
                && (row.workerHoldState == null || row.workerHoldState == AzoaHoldStates.Held
                    || row.workerHoldState == ReleaseMandateStates.Pending || row.workerHoldState == ReleaseMandateStates.Active)
                // Lease and backoff: every claim and every hand-back stamps updatedAt.
                && row.updatedAt <= backedOffBefore
            select new { row.id, ReleasesAt = row.workerHoldReleasesAt!.Value };
        if (after is not null)
            query = query.Where(item => item.ReleasesAt > after.ReleasesAt
                || (item.ReleasesAt == after.ReleasesAt && string.Compare(item.id, after.AllocationId) > 0));
        var page = await query.OrderBy(item => item.ReleasesAt).ThenBy(item => item.id).Take(limit).ToListAsync(ct);
        return page.Select(item => new ReleaseMandateCandidate(item.ReleasesAt, item.id)).ToList();
    }

    /// <inheritdoc />
    public async Task<ReleaseMandateClaim?> TryClaimAsync(string allocationId, DateTimeOffset now, TimeSpan lease, CancellationToken ct = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"TokenAllocation\" WHERE \"id\" = {allocationId} FOR UPDATE", ct);
        var row = await context.TokenAllocations.AsNoTracking().SingleOrDefaultAsync(item => item.id == allocationId, ct);
        if (row is null)
            return null;
        var gate = await context.ProjectTokenConfigs.AsNoTracking()
            .Where(config => config.id == row.projectTokenConfigId).Select(config => (ProjectGateStatus?)config.gateStatus).SingleOrDefaultAsync(ct);

        var at = now.UtcDateTime;
        var leaseExpired = DateTime.SpecifyKind(row.updatedAt, DateTimeKind.Utc) <= at - lease;
        string? claimed = row.workerHoldState switch
        {
            null or AzoaHoldStates.Held when leaseExpired => ReleaseMandateStates.Pending,
            ReleaseMandateStates.Pending when leaseExpired => ReleaseMandateStates.Pending,
            ReleaseMandateStates.Active when leaseExpired => ReleaseMandateStates.Active,
            _ => null,
        };
        // Maturity re-checked under the lock: the window's own date AND the project gate (UnitWindow, the one rule).
        if (claimed is null || row.status != AllocationStatus.DISTRIBUTED || gate is null
            || !UnitWindow.IsAwardLiquid(row, gate.Value, now))
            return null;

        await context.TokenAllocations.Where(item => item.id == allocationId).ExecuteUpdateAsync(set => set
            .SetProperty(item => item.workerHoldState, claimed)
            .SetProperty(item => item.updatedAt, at), ct);
        await transaction.CommitAsync(ct);

        var wallet = await context.Users.AsNoTracking().Where(user => user.id == row.recipientUserId)
            .Select(user => new { user.azoaAvatarId, user.azoaWalletId, user.azoaWalletAddress }).SingleOrDefaultAsync(ct);
        var chain = string.IsNullOrWhiteSpace(row.holdChain) ? settings.Value.ChainType : row.holdChain!;
        return new ReleaseMandateClaim(row.workerHoldState, claimed, new ReleaseMandateOrder(
            row.id, chain, row.workerHoldId!, new DateTimeOffset(DateTime.SpecifyKind(row.workerHoldReleasesAt!.Value, DateTimeKind.Utc)),
            wallet?.azoaAvatarId, wallet?.azoaWalletId, wallet?.azoaWalletAddress));
    }

    /// <inheritdoc />
    public async Task<bool> TransitionAsync(string allocationId, string expectedState, string? nextState, DateTimeOffset now, bool synced, CancellationToken ct = default)
    {
        var at = now.UtcDateTime;
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"TokenAllocation\" WHERE \"id\" = {allocationId} FOR UPDATE", ct);
        var changed = synced
            ? await context.TokenAllocations.Where(item => item.id == allocationId && item.workerHoldState == expectedState)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.workerHoldState, nextState)
                    .SetProperty(item => item.holdSyncedAt, at).SetProperty(item => item.updatedAt, at), ct)
            : await context.TokenAllocations.Where(item => item.id == allocationId && item.workerHoldState == expectedState)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.workerHoldState, nextState)
                    .SetProperty(item => item.updatedAt, at), ct);
        await transaction.CommitAsync(ct);
        return changed == 1;
    }
}

/// <summary>Runs the release-mandate sweep every few minutes. Registered only when the switch is on.</summary>
public sealed class ReleaseMandateHostedService(IServiceScopeFactory scopes, ILogger<ReleaseMandateHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sweep = await scope.ServiceProvider.GetRequiredService<IReleaseMandateService>().SweepAsync(DateTimeOffset.UtcNow, stoppingToken);
                if (sweep.Claimed > 0)
                    logger.LogInformation("Release mandate sweep: {Sweep}", sweep);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Release mandate sweep failed."); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>One-call wiring for <c>Infrastructure.DependencyInjection</c>.</summary>
public static class AzoaReleaseMandateRegistration
{
    /// <summary>
    /// Always registers the switch and the store (so the service resolves and refuses by name);
    /// the node transport only when base URL and value key resolve; the worker only when switched on.
    /// </summary>
    public static IServiceCollection AddAzoaReleaseMandates(this IServiceCollection services, IConfiguration configuration, string? environmentName = null)
    {
        var releaseSwitch = ReleaseMandateSwitch.FromConfiguration(configuration);
        services.AddSingleton(releaseSwitch);
        services.AddSingleton(ReleaseMandateTerms.FromConfiguration(configuration));
        services.AddScoped<IReleaseMandateStore, EfReleaseMandateStore>();

        var settings = configuration.GetSection(AzoaSettings.SectionName).Get<AzoaSettings>() ?? new AzoaSettings();
        var valueApiKey = AzoaCredentialSelection.ResolveValueKey(settings, string.Equals(environmentName, "Production", StringComparison.OrdinalIgnoreCase));
        if (Uri.TryCreate(settings.BaseUrl, UriKind.Absolute, out var baseUri) && !string.IsNullOrWhiteSpace(valueApiKey))
        {
            services.AddHttpClient<AzoaReleaseMandateClient>(client =>
            {
                client.BaseAddress = baseUri;
                client.DefaultRequestHeaders.Add("X-Api-Key", valueApiKey);
                client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : 30);
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            services.AddScoped<IReleaseMandateNode>(provider => provider.GetRequiredService<AzoaReleaseMandateClient>());
        }

        if (releaseSwitch.Enabled)
            services.AddHostedService<ReleaseMandateHostedService>();
        return services;
    }
}
