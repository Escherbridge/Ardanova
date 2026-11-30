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
/// AZOA's <c>api/hold-release-mandates</c> door (contract A16): find, offer, accept and read one release
/// mandate per worker window. See Application/Services/Implementations/AGENTS.md §Release mandates.
/// </summary>
public sealed class AzoaReleaseMandateClient : IReleaseMandateNode
{
    private const string MandatesPath = "/api/hold-release-mandates";
    private const string OffersPath = MandatesPath + "/offers";
    private const string AcceptPath = MandatesPath + "/accept";
    private const string ReserveAssetsPath = "/api/hold-commands/reserve-assets";
    private const string LiabilitiesPrefix = "/api/hold-commands/liabilities/";
    private const string RequestDomain = "ardanova-release-mandate-v2";
    private const int MandatePageSize = 100;
    private const int MaximumMandatePages = 10;

    /// <summary>A mandate is never offered with less than this much life left.</summary>
    public static readonly TimeSpan MinimumMandateLife = TimeSpan.FromDays(1);

    /// <summary>Raised when AZOA's liability read lacks the hold version and definition hash an offer must quote.</summary>
    public const string LiabilityTermsUnavailable =
        "AZOA_LIABILITY_TERMS_UNAVAILABLE: the node's liability read does not expose the hold version and definition hash a mandate offer must quote.";

    /// <summary>Node failure codes that mean "nothing was created; retrying later can succeed".</summary>
    public static readonly IReadOnlySet<string> RetryableCodes =
        new HashSet<string>(StringComparer.Ordinal) { "TERMS_CHANGED", "HOLD_BUSY", "QUOTE_UNAVAILABLE", "AUTHORITY_MISSING" };

    /// <summary>Same request id, different bytes: retrying cannot fix it inside this period.</summary>
    public const string ImmutableConflictCode = "IMMUTABLE_CONFLICT";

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

    /// <summary>
    /// The expiry period an attempt at <paramref name="now"/> falls in: periods of <c>ExpiryDays</c> counted from
    /// the window instant, skipping one that has less than <see cref="MinimumMandateLife"/> left.
    /// Pure in (notBefore, now, period), so every retry in the same period computes the same answer.
    /// </summary>
    public static (long Period, DateTimeOffset ExpiresAt) ExpiryFor(DateTimeOffset notBefore, DateTimeOffset now, int expiryDays)
    {
        var length = TimeSpan.FromDays(expiryDays);
        var elapsed = now + MinimumMandateLife - notBefore;
        var period = elapsed <= TimeSpan.Zero ? 0 : elapsed.Ticks / length.Ticks;
        return (period, notBefore + TimeSpan.FromTicks(length.Ticks * (period + 1)));
    }

    /// <summary>The stable request id for one (window hold, window instant, expiry period).</summary>
    public static Guid RequestIdFor(string chainType, string workerHoldId, DateTimeOffset notBefore, long period)
    {
        var seed = $"{RequestDomain}|{chainType}|{workerHoldId}|{notBefore.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}|{period}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(seed))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    /// <inheritdoc />
    public async Task<ReleaseMandateOutcome> EnsureMandateAsync(ReleaseMandateOrder order, DateTimeOffset now, CancellationToken ct = default)
    {
        if (DescribeUnready(order) is { } unready)
            return ReleaseMandateOutcome.NotReady(unready);
        var actor = Guid.Parse(_settings.TenantId);
        var (period, expiresAt) = ExpiryFor(order.NotBefore, now, _terms.ExpiryDays);

        var records = await RecordCandidatesAsync(order, actor, ct);
        if (records.Outcome is { } noRecords)
            return noRecords;

        // Adopt first, using AZOA's own owner list: a lost accept response must not produce a second offer.
        var found = await FindMandatesAsync(records.Ids!, ct);
        if (found.Outcome is { } unreadable)
            return unreadable;
        if (Classify(found.Views!, now) is { } adopted)
            return adopted;

        var liability = await ReadLiabilityAsync(records.Ids!, ct);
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
            RequestId = RequestIdFor(order.ChainType, order.WorkerHoldId, order.NotBefore, period),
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
                ExpiresAt = expiresAt,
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

        var offer = await SendAsync<OfferViewWire>(HttpMethod.Post, OffersPath, null, offerBody, ct);
        if (offer.IsFailure)
            return Failed(offer, null, order, "offer");
        // The mandate id is AZOA's answer, never a local prediction.
        if (string.IsNullOrWhiteSpace(offer.Value!.Id) || string.IsNullOrWhiteSpace(offer.Value.RequestHash))
            return ReleaseMandateOutcome.Ambiguous(null, "AZOA answered the offer without an id or request hash.");

        var acceptBody = JsonSerializer.Serialize(new AcceptWire { OfferId = offer.Value.Id!, RequestHash = offer.Value.RequestHash! }, Wire);
        var accepted = await SendAsync<MandateViewWire>(HttpMethod.Post, AcceptPath, null, acceptBody, ct);
        if (accepted.IsFailure)
            return Failed(accepted, offer.Value.Id, order, "accept");
        return Classify([accepted.Value!], now)
            ?? ReleaseMandateOutcome.Ambiguous(offer.Value.Id, $"AZOA accepted with status {accepted.Value!.Status ?? "missing"}.");
    }

    /// <inheritdoc />
    public async Task<ReleaseMandateOutcome> ReadAsync(ReleaseMandateOrder order, DateTimeOffset now, CancellationToken ct = default)
    {
        if (!Guid.TryParse(_settings.TenantId, out var actor) || actor == Guid.Empty)
            return ReleaseMandateOutcome.Ambiguous(null, "Azoa:TenantId is not configured.");
        var records = await RecordCandidatesAsync(order, actor, ct);
        if (records.Outcome is not null)
            return ReleaseMandateOutcome.Ambiguous(null, records.Outcome.Reason ?? "Reserve assets unreadable.");
        var found = await FindMandatesAsync(records.Ids!, ct);
        // A failed or empty status read never settles anything: the Active row waits for the next poll.
        if (found.Outcome is not null)
            return ReleaseMandateOutcome.Ambiguous(null, found.Outcome.Reason ?? "Mandate list unreadable.");
        if (Classify(found.Views!, now) is { } outcome)
            return outcome;
        // Only a node-reported time-out (Expired) lets the window ask again, as a new period's request.
        return found.Views!.Count > 0 && found.Views.All(view => view.Status == "Expired")
            ? await EnsureMandateAsync(order, now, ct)
            : ReleaseMandateOutcome.Ambiguous(null, "AZOA lists no mandate for this window.");
    }

    /// <summary>
    /// The node's answer for a window, from every mandate it lists for the window's hold:
    /// a receipt wins, then a live mandate. A Revoked/Cancelled one from ANY period is a decision, never
    /// re-offered past; an expired-but-Active one still blocks the hold. Only a node-reported Expired status
    /// (a time-out) lets a later period offer again. Null means nothing to adopt: offer.
    /// </summary>
    private static ReleaseMandateOutcome? Classify(IReadOnlyList<MandateViewWire> views, DateTimeOffset now)
    {
        if (views.FirstOrDefault(view => view.Status == "Completed" && !string.IsNullOrWhiteSpace(view.OperationId)) is { } receipt)
            return new(ReleaseMandateOutcomeKind.Released, receipt.Id, receipt.OperationId, null);
        if (views.FirstOrDefault(view => view.Status == "Active" && view.Terms?.ExpiresAt > now) is { } live)
            return new(ReleaseMandateOutcomeKind.Active, live.Id, live.OperationId, null);
        if (views.FirstOrDefault(view => view.Status is "Revoked" or "Cancelled") is { } ended)
            return ReleaseMandateOutcome.NeedsReview(ended.Id, $"AZOA mandate {ended.Id} is {ended.Status}; a release is never re-requested past a revocation: {Truncate(ended.Detail)}");
        if (views.FirstOrDefault(view => view.Status == "Active") is { } expired)
            return ReleaseMandateOutcome.NeedsReview(expired.Id, "AZOA mandate expired while still Active and blocks the hold; it must be resolved on AZOA.");
        return views.FirstOrDefault(view => view.Status == "Completed") is { } bare
            ? ReleaseMandateOutcome.Ambiguous(bare.Id, "AZOA mandate Completed without an operation id is not a receipt.")
            : null;
    }

    /// <summary>
    /// A 400 is not a refusal: AZOA answers 400 for transient causes too. Only IMMUTABLE_CONFLICT stops the row;
    /// recognised retryable codes and an absent code retry after backoff. Anything else is unknown.
    /// </summary>
    private ReleaseMandateOutcome Failed<T>(Result<T> result, string? mandateId, ReleaseMandateOrder order, string step)
    {
        var reason = $"{step} {result.Code ?? "no code"}: {Truncate(result.Error)}";
        _logger.LogWarning("AZOA mandate {Step} for allocation {AllocationId} window {HoldId} failed ({Type}, code {Code})",
            step, order.AllocationId, order.WorkerHoldId, result.Type, result.Code ?? "none");
        if (result.Type is not (ResultType.BadRequest or ResultType.ValidationError))
            return ReleaseMandateOutcome.Ambiguous(mandateId, reason);
        return result.Code == ImmutableConflictCode
            ? ReleaseMandateOutcome.NeedsReview(mandateId, reason)
            : ReleaseMandateOutcome.NotReady(reason);
    }

    private string? DescribeUnready(ReleaseMandateOrder order)
        => !Guid.TryParse(_settings.TenantId, out var actor) || actor == Guid.Empty ? "Azoa:TenantId is not configured."
            : !_terms.IsComplete ? $"{ReleaseMandateTerms.Section}:NativeCurrency and NativeDecimals are not configured."
            : !Guid.TryParse(order.RecipientWalletId, out _) || string.IsNullOrWhiteSpace(order.RecipientWalletAddress)
                || !Guid.TryParse(order.RecipientAvatarId, out _)
                ? $"Worker for allocation {order.AllocationId} has no bound AZOA wallet and account."
            : null;

    /// <summary>The hold-record ids the window can have: one per network this tenant's reserve exposes on its rail.</summary>
    private async Task<(IReadOnlyList<string>? Ids, ReleaseMandateOutcome? Outcome)> RecordCandidatesAsync(
        ReleaseMandateOrder order, Guid actor, CancellationToken ct)
    {
        var assets = await SendAsync<List<ReserveAssetWire>>(HttpMethod.Get, ReserveAssetsPath, null, null, ct);
        if (assets.IsFailure)
            return (null, ReleaseMandateOutcome.NotReady("Reserve assets unreadable: " + Truncate(assets.Error)));
        var ids = assets.Value!.Select(item => item.Asset)
            .Where(asset => asset is not null && string.Equals(asset.ChainType, order.ChainType, StringComparison.Ordinal))
            .Select(asset => AzoaHoldRecordIdentity.For(order.ChainType, asset!.Network, asset.ProtocolIdentity, null, actor, order.WorkerHoldId))
            .OfType<string>().Distinct().ToList();
        return ids.Count == 0
            ? (null, ReleaseMandateOutcome.NotReady($"AZOA exposes no reserve on {order.ChainType} for window {order.WorkerHoldId}."))
            : (ids, null);
    }

    /// <summary>Every mandate AZOA lists for this owner whose terms name one of the window's records (bounded paging).</summary>
    private async Task<(IReadOnlyList<MandateViewWire>? Views, ReleaseMandateOutcome? Outcome)> FindMandatesAsync(
        IReadOnlyList<string> recordIds, CancellationToken ct)
    {
        var matches = new List<MandateViewWire>();
        int? offset = 0;
        for (var page = 0; page < MaximumMandatePages && offset is { } at; page++)
        {
            var read = await SendAsync<MandatePageWire>(HttpMethod.Get, MandatesPath, $"?offset={at}&limit={MandatePageSize}", null, ct);
            if (read.IsFailure)
                return (null, ReleaseMandateOutcome.NotReady("Mandate list unreadable: " + Truncate(read.Error)));
            matches.AddRange((read.Value!.Items ?? []).Where(view => view.Terms?.HoldRecordId is { } record && recordIds.Contains(record)));
            offset = read.Value.NextOffset;
        }

        return offset is null
            ? (matches, null)
            : (null, ReleaseMandateOutcome.NotReady($"AZOA lists more than {MaximumMandatePages * MandatePageSize} mandates; cannot prove none exists for this window."));
    }

    private async Task<(string? RecordId, LiabilityWire? Hold, ReleaseMandateOutcome? Outcome)> ReadLiabilityAsync(
        IReadOnlyList<string> recordIds, CancellationToken ct)
    {
        foreach (var recordId in recordIds)
        {
            var read = await SendAsync<LiabilityWire>(HttpMethod.Get, LiabilitiesPrefix + recordId, null, null, ct);
            if (read.IsSuccess && read.Value!.Asset is not null)
                return (recordId, read.Value, null);
            if (read.IsFailure && read.Type != ResultType.NotFound)
                return (null, null, ReleaseMandateOutcome.NotReady("Liability unreadable: " + Truncate(read.Error)));
        }

        return (null, null, ReleaseMandateOutcome.NotReady("AZOA holds no liability for this window."));
    }

    private static string Truncate(string? text) => text is null ? string.Empty : text.Length <= 200 ? text : text[..200];

    private async Task<Result<T>> SendAsync<T>(HttpMethod method, string path, string? query, string? body, CancellationToken ct)
    {
        // The guard runs on the bare path; the only query is two integers this class builds.
        if (!IsAllowedPath(method, path, query))
            return Result<T>.Forbidden("The release-mandate client is restricted to its own routes.");
        var message = new HttpRequestMessage(method, path + query);
        if (body is not null)
            message.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await AzoaNodeClient.SendAsync<T>(_http, _logger, message, ct);
    }

    /// <summary>Exact route allow-list: offers, accept, the owner mandate list, reserve assets, one liability read.</summary>
    private static bool IsAllowedPath(HttpMethod method, string path, string? query)
    {
        if (!AzoaNodePathPolicy.IsSafeApiPath(path))
            return false;
        if (method == HttpMethod.Post)
            return query is null && path is OffersPath or AcceptPath;
        if (path == MandatesPath)
            return query is not null;
        return query is null && (path == ReserveAssetsPath
            || (path.StartsWith(LiabilitiesPrefix, StringComparison.Ordinal) && IsHex64(path[LiabilitiesPrefix.Length..])));
    }

    private static bool IsHex64(string value)
        => value.Length == 64 && value.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f');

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
        [JsonPropertyName("terms")] public MandateTermsReadWire? Terms { get; set; }
        [JsonPropertyName("operationId")] public string? OperationId { get; set; }
        [JsonPropertyName("detail")] public string? Detail { get; set; }
    }

    /// <summary>The parts of node <c>HoldReleaseMandateTerms</c> this client matches on.</summary>
    internal sealed class MandateTermsReadWire
    {
        [JsonPropertyName("holdRecordId")] public string? HoldRecordId { get; set; }
        [JsonPropertyName("notBefore")] public DateTimeOffset? NotBefore { get; set; }
        [JsonPropertyName("expiresAt")] public DateTimeOffset? ExpiresAt { get; set; }
    }

    /// <summary>Node <c>HoldReleaseMandatePage</c>.</summary>
    internal sealed class MandatePageWire
    {
        [JsonPropertyName("items")] public List<MandateViewWire>? Items { get; set; }
        [JsonPropertyName("nextOffset")] public int? NextOffset { get; set; }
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
            int.TryParse(configuration[$"{Section}:ExpiryDays"], out var days) && days > 1 ? days : 30);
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
