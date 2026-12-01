namespace ArdaNova.Infrastructure.Azoa;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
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
    private const int MandatePageSize = 100;
    private const int MaximumMandatePages = 10;

    /// <summary>A mandate is never offered with less than this much life left.</summary>
    public static readonly TimeSpan MinimumMandateLife = TimeSpan.FromDays(1);

    /// <summary>Refusal text when AZOA's liability read lacks the hold version and definition hash an offer must quote.</summary>
    public const string LiabilityTermsUnavailable =
        "AZOA_LIABILITY_TERMS_UNAVAILABLE: the node's liability read does not expose the hold version and definition hash a mandate offer must quote.";

    public const string TermsChanged = "TERMS_CHANGED";
    public const string HoldBusy = "HOLD_BUSY";
    public const string HoldNotReleasable = "HOLD_NOT_RELEASABLE";
    public const string QuoteUnavailable = "QUOTE_UNAVAILABLE";
    public const string QuoteExpired = "QUOTE_EXPIRED";
    public const string AuthorityMissing = "AUTHORITY_MISSING";
    public const string ImmutableConflict = "IMMUTABLE_CONFLICT";
    public const string WindowNotOpen = "WINDOW_NOT_OPEN";
    public const string MandateExpired = "MANDATE_EXPIRED";
    public const string CostsExceedMaximum = "COSTS_EXCEED_MAXIMUM";
    public const string RecipientMismatch = "RECIPIENT_MISMATCH";

    /// <summary>Written by an operator re-arm: the old request is spent, so the next attempt uses a new request id.</summary>
    public const string Rearmed = "REARMED";

    /// <summary>Codes AZOA sends with 400/409 that mean nothing was created and the same request may be retried later.</summary>
    public static readonly IReadOnlySet<string> RetryLaterCodes =
        new HashSet<string>(StringComparer.Ordinal) { HoldBusy, AuthorityMissing, CostsExceedMaximum };

    /// <summary>Codes that mean nothing was created but the next offer must be rebuilt from a fresh read under a NEW request id.</summary>
    public static readonly IReadOnlySet<string> RebuildCodes =
        new HashSet<string>(StringComparer.Ordinal) { TermsChanged, QuoteExpired, MandateExpired, WindowNotOpen, ImmutableConflict, Rearmed };

    /// <summary>Codes AZOA says never to retry; an operator looks.</summary>
    public static readonly IReadOnlySet<string> StopCodes =
        new HashSet<string>(StringComparer.Ordinal) { HoldNotReleasable, RecipientMismatch };

    private static readonly JsonSerializerOptions Wire = new() { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    private readonly HttpClient _http;
    private readonly ILogger<AzoaReleaseMandateClient> _logger;
    private readonly AzoaSettings _settings;
    private readonly ReleaseMandateTerms _terms;
    private readonly ReleaseMandateLimits _limits;

    /// <summary>The sweep's node-call budget for the call chain in flight; flows with the async context.</summary>
    private readonly AsyncLocal<ReleaseMandateCallBudget?> _budget = new();

    public AzoaReleaseMandateClient(
        HttpClient http,
        ILogger<AzoaReleaseMandateClient> logger,
        IOptions<AzoaSettings> settings,
        ReleaseMandateTerms terms,
        ReleaseMandateLimits limits)
    {
        _http = http;
        _logger = logger;
        _settings = settings.Value;
        _terms = terms;
        _limits = limits;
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

    /// <inheritdoc />
    public async Task<ReleaseMandateOutcome> EnsureMandateAsync(ReleaseMandateOrder order, DateTimeOffset now,
        Func<ReleaseMandateIntent, CancellationToken, Task> recordIntent, ReleaseMandateCallBudget budget, CancellationToken ct = default)
    {
        _budget.Value = budget;
        if (DescribeUnready(order) is { } unready)
            return ReleaseMandateOutcome.NotReady(unready, "LOCAL_NOT_READY");
        var actor = Guid.Parse(_settings.TenantId);

        var records = await RecordCandidatesAsync(order, actor, ct);
        if (records.Outcome is { } noRecords)
            return noRecords;

        // Adopt first, using AZOA's own owner list: a lost accept response must not produce a second offer.
        var found = await FindMandatesAsync(records.Ids!, ct);
        if (found.Outcome is { } unreadable)
            return unreadable;
        if (Classify(found.Views!, now, order) is { } adopted)
            return adopted;

        var liability = await ReadLiabilityAsync(records.Ids!, ct);
        if (liability.Outcome is { } stop)
            return stop;
        var (recordId, hold) = (liability.RecordId!, liability.Hold!);
        if (hold.Version is null || string.IsNullOrWhiteSpace(hold.DefinitionHash))
            return ReleaseMandateOutcome.NeedsReview(null, LiabilityTermsUnavailable, "LIABILITY_TERMS_UNAVAILABLE");
        if (hold.State != AzoaHoldStates.Held || hold.Asset is null
            || !string.Equals(hold.BeneficiaryUserId?.ToString(), order.RecipientAvatarId, StringComparison.OrdinalIgnoreCase))
            return ReleaseMandateOutcome.NeedsReview(null, $"AZOA reports window {order.WorkerHoldId} as {hold.State} for another beneficiary or asset; not offering.", "HOLD_MISMATCH");
        // Numeric, in the units the hold was opened with (ProjectTokenService.BaseUnitsOf), not string against whole units.
        if (!System.Numerics.BigInteger.TryParse(hold.QuantityBaseUnits, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var heldUnits) || heldUnits != order.ExpectedQuantityBaseUnits)
            return ReleaseMandateOutcome.NeedsReview(null,
                $"AZOA holds {hold.QuantityBaseUnits ?? "no quantity"} base units for window {order.WorkerHoldId} but the allocation is {order.ExpectedQuantityBaseUnits}; not offering.", "QUANTITY_MISMATCH");

        var (requestKey, expiresAt) = DecideRequest(order.Attempt, now, order.NotBefore, _terms.ExpiryDays, hold, recordId, order, out var payloadHash);
        var offerBody = JsonSerializer.Serialize(BuildOffer(order, hold, recordId, Guid.Parse(requestKey), expiresAt), Wire);

        // Intent first: the exact request is committed before it can reach AZOA, so a crash replays the same request id.
        await recordIntent(new ReleaseMandateIntent(requestKey, expiresAt, payloadHash), ct);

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
        return Classify([accepted.Value!], now, order)
            ?? ReleaseMandateOutcome.Ambiguous(offer.Value.Id, $"AZOA accepted with status {accepted.Value!.Status ?? "missing"}.");
    }

    /// <summary>
    /// Which request id and expiry this attempt sends. An attempt that never sent anything keeps its key. A sent one
    /// resends the same key only when the rebuilt terms hash equals the stored one (so AZOA replays the original),
    /// its expiry still has <see cref="MinimumMandateLife"/> left, and the last refusal did not demand a rebuild.
    /// Anything else gets a new key: AZOA never accepts one request id with two sets of terms.
    /// </summary>
    private (string RequestKey, DateTimeOffset ExpiresAt) DecideRequest(ReleaseMandateAttemptSnapshot attempt, DateTimeOffset now,
        DateTimeOffset notBefore, int expiryDays, LiabilityWire hold, string recordId, ReleaseMandateOrder order, out string payloadHash)
    {
        var sent = attempt.PayloadHash is not null && attempt.ExpiresAt is not null;
        var reusable = sent && attempt.ExpiresAt!.Value - now >= MinimumMandateLife
            && !(attempt.FailureCode is { } code && RebuildCodes.Contains(code));
        var expiresAt = reusable ? attempt.ExpiresAt!.Value : ExpiryFor(notBefore, now, expiryDays).ExpiresAt;
        payloadHash = HashTerms(BuildOffer(order, hold, recordId, Guid.Empty, expiresAt));
        if (!sent)
            return (attempt.RequestKey, expiresAt);
        return reusable && payloadHash == attempt.PayloadHash
            ? (attempt.RequestKey, expiresAt)
            : (Guid.NewGuid().ToString("N"), expiresAt);
    }

    private static string HashTerms(OfferRequestWire offer)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(offer, Wire)))).ToLowerInvariant();

    /// <summary>The offer built from the node's liability read alone, plus the worker's own wallet and the configured cost bounds.</summary>
    private OfferRequestWire BuildOffer(ReleaseMandateOrder order, LiabilityWire hold, string recordId, Guid requestId, DateTimeOffset expiresAt)
        => new()
        {
            RequestId = requestId,
            HoldVersion = hold.Version!.Value,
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
                    ChainType = hold.Asset!.ChainType,
                },
                // AZOA refuses a start before the hold's own window (WINDOW_NOT_OPEN), so the read's value wins.
                NotBefore = hold.ReleaseNotBefore is { } cutoff && cutoff > order.NotBefore ? cutoff : order.NotBefore,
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
        };

    /// <inheritdoc />
    public async Task<ReleaseMandateOutcome> ReadAsync(ReleaseMandateOrder order, DateTimeOffset now,
        Func<ReleaseMandateIntent, CancellationToken, Task> recordIntent, ReleaseMandateCallBudget budget, CancellationToken ct = default)
    {
        _budget.Value = budget;
        if (!Guid.TryParse(_settings.TenantId, out var actor) || actor == Guid.Empty)
            return ReleaseMandateOutcome.Ambiguous(null, "Azoa:TenantId is not configured.");
        var records = await RecordCandidatesAsync(order, actor, ct);
        if (records.Outcome is not null)
            return ReleaseMandateOutcome.Ambiguous(null, records.Outcome.Reason ?? "Reserve assets unreadable.");
        var found = await FindMandatesAsync(records.Ids!, ct);
        // A failed or empty status read never settles anything: the Active row waits for the next poll.
        if (found.Outcome is not null)
            return ReleaseMandateOutcome.Ambiguous(null, found.Outcome.Reason ?? "Mandate list unreadable.");
        if (Classify(found.Views!, now, order) is { } outcome)
            return outcome;
        // Only a node-reported time-out (Expired, or Active past its expiry with no operation) lets the window ask again.
        return found.Views!.Count > 0
            ? await EnsureMandateAsync(order, now, recordIntent, budget, ct)
            : ReleaseMandateOutcome.Ambiguous(null, "AZOA lists no mandate for this window.");
    }

    /// <summary>
    /// The node's answer for a window, from every mandate it lists for the window's hold: a receipt wins, then a live
    /// mandate (Active with an operation, or not yet past its expiry). Revoked/Cancelled from ANY period is a decision,
    /// never re-offered past unless an operator acknowledged that mandate id. An Active mandate past its expiry with no
    /// operation cannot execute and AZOA frees its hold on the next offer, so it is shown as expired. Null: offer.
    /// </summary>
    private ReleaseMandateOutcome? Classify(IReadOnlyList<MandateViewWire> views, DateTimeOffset now, ReleaseMandateOrder order)
    {
        var acknowledged = order.AcknowledgedMandateIds;
        if (views.FirstOrDefault(view => view.Status == "Completed" && !string.IsNullOrWhiteSpace(view.OperationId)) is { } receipt)
            return new(ReleaseMandateOutcomeKind.Released, receipt.Id, receipt.OperationId, null);
        // A release that started and never finished is not polled forever; ArdaNova cannot revoke, so an operator resolves it on the node.
        if (views.FirstOrDefault(view => view.Status == "Active" && !string.IsNullOrWhiteSpace(view.OperationId)
                && view.Terms?.NotBefore is { } started
                && now - Latest(started, order.ActiveSince) > TimeSpan.FromHours(_limits.OperationInFlightHours)) is { } stuck)
            return ReleaseMandateOutcome.NeedsReview(stuck.Id,
                $"AZOA release operation {stuck.OperationId} for mandate {stuck.Id} has not completed {_limits.OperationInFlightHours} hours after the window. ArdaNova cannot revoke it; contact the operator to resolve it on the node.",
                "OPERATION_STUCK");
        if (views.FirstOrDefault(view => view.Status == "Active" && (!string.IsNullOrWhiteSpace(view.OperationId) || view.Terms?.ExpiresAt > now)) is { } live)
            return new(ReleaseMandateOutcomeKind.Active, live.Id, live.OperationId, null);
        if (views.FirstOrDefault(view => view.Status is "Revoked" or "Cancelled" && (view.Id is null || !acknowledged.Contains(view.Id))) is { } ended)
            return ReleaseMandateOutcome.NeedsReview(ended.Id, $"AZOA mandate {ended.Id} is {ended.Status}; a release is never re-requested past an unacknowledged revocation: {Truncate(ended.Detail)}", "MANDATE_" + ended.Status!.ToUpperInvariant());
        if (views.FirstOrDefault(view => view.Status == "Completed") is { } bare)
            return ReleaseMandateOutcome.Ambiguous(bare.Id, "AZOA mandate Completed without an operation id is not a receipt.");
        // Deny by default: a new offer needs EVERY listed mandate in a state known to free the hold. Unknown status is never permission.
        return views.FirstOrDefault(view => !FreesTheHold(view, now, acknowledged)) is { } blocking
            ? ReleaseMandateOutcome.Ambiguous(blocking.Id, $"AZOA mandate {blocking.Id} has status {blocking.Status ?? "missing"}, which this client does not treat as freeing the hold; not offering.", "MANDATE_STATUS_UNRECOGNISED")
            : null;
    }

    /// <summary>The later of the window instant and when the mandate was first seen Active (not rewritten by polls).</summary>
    private static DateTimeOffset Latest(DateTimeOffset windowInstant, DateTimeOffset? activeSince)
        => activeSince is { } since && since > windowInstant ? since : windowInstant;

    /// <inheritdoc />
    public async Task<ReleaseMandateOutcome> ReconcileAsync(ReleaseMandateOrder order, DateTimeOffset now, ReleaseMandateCallBudget budget,
        CancellationToken ct = default)
    {
        _budget.Value = budget;
        if (!Guid.TryParse(_settings.TenantId, out var actor) || actor == Guid.Empty)
            return ReleaseMandateOutcome.Ambiguous(null, "Azoa:TenantId is not configured.", AttemptsExhaustedCode);
        var records = await RecordCandidatesAsync(order, actor, ct);
        if (records.Outcome is not null)
            return ReleaseMandateOutcome.Ambiguous(null, records.Outcome.Reason ?? "Reserve assets unreadable.", AttemptsExhaustedCode);
        var found = await FindMandatesAsync(records.Ids!, ct);
        if (found.Outcome is not null)
            return ReleaseMandateOutcome.Ambiguous(null, found.Outcome.Reason ?? "Mandate list unreadable.", AttemptsExhaustedCode);
        if (Classify(found.Views!, now, order) is { } adopted)
            return adopted;
        // Nothing live was listed. The request is spent once it has expired: no mandate can have come of it.
        return order.Attempt.ExpiresAt is { } expiresAt && expiresAt <= now
            ? ReleaseMandateOutcome.NeedsReview(null,
                "No mandate was found on the node before the last request expired, and the attempt ceiling was reached. Check the node, then re-arm.", AttemptsExhaustedCode)
            : ReleaseMandateOutcome.Ambiguous(null, "Attempt ceiling reached; reading the node for a mandate before the request expires.", AttemptsExhaustedCode);
    }

    /// <summary>The failure code a capped attempt carries.</summary>
    public const string AttemptsExhaustedCode = "ATTEMPTS_EXHAUSTED";

    /// <summary>
    /// Expired (Services/Hold/AGENTS.md §mandate-expiry: Active to Expired clears the hold pointer), Active past expiry with no
    /// operation (cannot execute, expired on the next list or offer, HoldReleaseMandateService.cs:121-135), and an acknowledged
    /// Revoked/Cancelled (both clear the pointer, AGENTS.md §mandates).
    /// </summary>
    private static bool FreesTheHold(MandateViewWire view, DateTimeOffset now, IReadOnlySet<string> acknowledged) => view.Status switch
    {
        "Expired" => true,
        "Active" => string.IsNullOrWhiteSpace(view.OperationId) && view.Terms?.ExpiresAt <= now,
        "Revoked" or "Cancelled" => view.Id is not null && acknowledged.Contains(view.Id),
        _ => false,
    };

    /// <summary>
    /// Classifies a failed offer or accept by AZOA's machine code and status family, never by message text.
    /// Definite only on 400/422/409 WITH a recognised code (as MoneyRefusal does); everything else, including a 503
    /// QUOTE_UNAVAILABLE, a code-less 400 and an unknown code, is unknown and retried with the same request.
    /// See Application/Services/Implementations/AGENTS.md §Release mandates.
    /// </summary>
    private ReleaseMandateOutcome Failed<T>(Result<T> result, string? mandateId, ReleaseMandateOrder order, string step)
    {
        var code = result.Code?.Trim().ToUpperInvariant();
        var reason = $"{step} {code ?? "no code"}: {Truncate(result.Error)}";
        _logger.LogWarning("AZOA mandate {Step} for allocation {AllocationId} window {HoldId} failed ({Type}, code {Code})",
            step, order.AllocationId, order.WorkerHoldId, result.Type, code ?? "none");
        var definiteStatus = result.Type is ResultType.BadRequest or ResultType.ValidationError or ResultType.Conflict;
        if (!definiteStatus || code is null)
            return ReleaseMandateOutcome.Ambiguous(mandateId, reason, KnownCode(code));
        if (StopCodes.Contains(code))
            return ReleaseMandateOutcome.NeedsReview(mandateId, reason, code);
        if (code == ImmutableConflict)
            // One rebuild under a new request id; a second conflict in a row is a defect an operator must read.
            return order.Attempt.FailureCode == ImmutableConflict
                ? ReleaseMandateOutcome.NeedsReview(mandateId, reason, code)
                : ReleaseMandateOutcome.NotReady(reason, code);
        return RetryLaterCodes.Contains(code) || RebuildCodes.Contains(code)
            ? ReleaseMandateOutcome.NotReady(reason, code)
            : ReleaseMandateOutcome.Ambiguous(mandateId, reason);
    }

    /// <summary>The code when it is one this client recognises, else null.</summary>
    private static string? KnownCode(string? code)
        => code is not null && (code == QuoteUnavailable || RetryLaterCodes.Contains(code) || RebuildCodes.Contains(code) || StopCodes.Contains(code))
            ? code : null;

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

    /// <summary>Every mandate AZOA lists for this owner on the window's hold records (<c>?holdRecordId=</c>, bounded paging).</summary>
    private async Task<(IReadOnlyList<MandateViewWire>? Views, ReleaseMandateOutcome? Outcome)> FindMandatesAsync(
        IReadOnlyList<string> recordIds, CancellationToken ct)
    {
        var matches = new List<MandateViewWire>();
        foreach (var recordId in recordIds)
        {
            int? offset = 0;
            for (var page = 0; page < MaximumMandatePages && offset is { } at; page++)
            {
                var read = await SendAsync<MandatePageWire>(HttpMethod.Get, MandatesPath,
                    $"?holdRecordId={recordId}&offset={at}&limit={MandatePageSize}", null, ct);
                if (read.IsFailure)
                    return (null, ReleaseMandateOutcome.NotReady("Mandate list unreadable: " + Truncate(read.Error), "MANDATE_LIST_UNREADABLE"));
                matches.AddRange((read.Value!.Items ?? []).Where(view => view.Terms?.HoldRecordId == recordId));
                offset = read.Value.NextOffset;
            }

            if (offset is not null)
                return (null, ReleaseMandateOutcome.NotReady(
                    $"AZOA lists more than {MaximumMandatePages * MandatePageSize} mandates for one hold; cannot prove none is live.", "MANDATE_LIST_TOO_LONG"));
        }

        return (matches, null);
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
        _budget.Value?.Spend();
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

    /// <summary>Node <c>HoldLiabilityView</c>: the fields an offer is built from.</summary>
    internal sealed class LiabilityWire
    {
        [JsonPropertyName("holdId")] public string? HoldId { get; set; }
        [JsonPropertyName("asset")] public AzoaHoldAssetWire? Asset { get; set; }
        [JsonPropertyName("quantityBaseUnits")] public string? QuantityBaseUnits { get; set; }
        [JsonPropertyName("state")] public string? State { get; set; }
        [JsonPropertyName("beneficiaryUserId")] public Guid? BeneficiaryUserId { get; set; }
        [JsonPropertyName("activeReleaseMandateId")] public string? ActiveReleaseMandateId { get; set; }
        [JsonPropertyName("version")] public long? Version { get; set; }
        [JsonPropertyName("releaseNotBefore")] public DateTimeOffset? ReleaseNotBefore { get; set; }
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

/// <summary>
/// Row-locked claims over <c>TokenAllocation</c> with the durable attempt in <c>ReleaseMandateAttempt</c>
/// (request key, lease, backoff, outcome). The allocation's <c>workerHoldState</c> stays the mirror the balance reads.
/// </summary>
public sealed class EfReleaseMandateStore(ArdaNovaDbContext context, IOptions<AzoaSettings> settings) : IReleaseMandateStore
{
    private const int MaximumMessageLength = 500;

    /// <summary>Attempt states that still want work; RELEASED and NEEDS_REVIEW leave the queue.</summary>
    private static readonly ReleaseMandateAttemptState[] OpenStates =
        [ReleaseMandateAttemptState.PENDING, ReleaseMandateAttemptState.UNKNOWN, ReleaseMandateAttemptState.REFUSED];

    /// <summary>The unique key of one window: chain, hold id and the window instant.</summary>
    public static string WindowKeyFor(string chainType, string workerHoldId, DateTime releasesAtUtc)
        => $"{chainType}|{workerHoldId}|{releasesAtUtc:yyyy-MM-ddTHH:mm:ssZ}";

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseMandateCandidate>> ListCandidatesAsync(DateTimeOffset now,
        ReleaseMandateCandidate? after, int limit, CancellationToken ct = default)
    {
        var at = now.UtcDateTime;
        var query =
            from row in context.TokenAllocations.AsNoTracking()
            join config in context.ProjectTokenConfigs.AsNoTracking() on row.projectTokenConfigId equals config.id
            join attemptRow in context.ReleaseMandateAttempts.AsNoTracking()
                on new { Allocation = row.id, Hold = row.workerHoldId } equals new { Allocation = attemptRow.tokenAllocationId, Hold = (string?)attemptRow.holdId }
                into attempts
            from attempt in attempts.DefaultIfEmpty()
            where row.workerHoldId != null && row.status == AllocationStatus.DISTRIBUTED
                && row.workerHoldReleasesAt != null && row.workerHoldReleasesAt <= at
                // TokenLiquidityPolicy.IsLiquid as SQL; the claim re-checks the C# rule under the lock.
                && (config.gateStatus == ProjectGateStatus.SUCCEEDED
                    || (config.gateStatus == ProjectGateStatus.ACTIVE && row.holderClass == TokenHolderClass.CONTRIBUTOR))
                && (row.workerHoldState == null || row.workerHoldState == AzoaHoldStates.Held
                    || row.workerHoldState == ReleaseMandateStates.Pending || row.workerHoldState == ReleaseMandateStates.Active)
                // Lease and backoff live on the attempt row; no attempt yet means never tried.
                && (attempt == null
                    || (OpenStates.Contains(attempt.state)
                        && (attempt.leaseUntil == null || attempt.leaseUntil <= at)
                        && (attempt.nextAttemptAt == null || attempt.nextAttemptAt <= at)))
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
        await LockAsync(allocationId, ct);
        var row = await context.TokenAllocations.AsNoTracking().SingleOrDefaultAsync(item => item.id == allocationId, ct);
        if (row is null || row.workerHoldId is null || row.workerHoldReleasesAt is null)
            return null;
        var gate = await context.ProjectTokenConfigs.AsNoTracking()
            .Where(config => config.id == row.projectTokenConfigId).Select(config => (ProjectGateStatus?)config.gateStatus).SingleOrDefaultAsync(ct);

        var at = now.UtcDateTime;
        string? claimed = row.workerHoldState switch
        {
            null or AzoaHoldStates.Held or ReleaseMandateStates.Pending => ReleaseMandateStates.Pending,
            ReleaseMandateStates.Active => ReleaseMandateStates.Active,
            _ => null,
        };
        // Maturity re-checked under the lock: the window's own date AND the project gate (UnitWindow, the one rule).
        if (claimed is null || row.status != AllocationStatus.DISTRIBUTED || gate is null
            || !UnitWindow.IsAwardLiquid(row, gate.Value, now))
            return null;

        var chain = string.IsNullOrWhiteSpace(row.holdChain) ? settings.Value.ChainType : row.holdChain!;
        var windowKey = WindowKeyFor(chain, row.workerHoldId, row.workerHoldReleasesAt.Value);
        var attempt = await context.ReleaseMandateAttempts.SingleOrDefaultAsync(item => item.windowKey == windowKey, ct);
        // The attempt row decides, under the lock: finished, in review, still leased or backing off all refuse the claim.
        if (attempt is not null && (!OpenStates.Contains(attempt.state) || attempt.nextAttemptAt > at))
            return null;
        // A live lease is judged on the database clock, the same clock that stamped it and that fences intent and completion.
        if (attempt is not null && await context.Database.SqlQuery<int>($@"
                SELECT count(*)::int AS ""Value"" FROM ""ReleaseMandateAttempt""
                WHERE ""id"" = {attempt.id} AND ""leaseUntil"" > (clock_timestamp() AT TIME ZONE 'utc')").SingleAsync(ct) == 1)
            return null;

        if (attempt is null)
        {
            // Intent row first: the request key exists durably before any call can use it.
            attempt = new ReleaseMandateAttempt
            {
                id = Guid.NewGuid().ToString("N"), tokenAllocationId = allocationId, holdId = row.workerHoldId, windowKey = windowKey,
                requestKey = Guid.NewGuid().ToString("N"), createdAt = at,
            };
            context.ReleaseMandateAttempts.Add(attempt);
        }

        attempt.state = ReleaseMandateAttemptState.PENDING;
        // Polling an accepted mandate is not a new attempt; only offers count toward the cap.
        if (claimed != ReleaseMandateStates.Active)
            attempt.attemptCount++;
        attempt.updatedAt = at;
        await context.SaveChangesAsync(ct);
        // The lease is stamped and judged on the DATABASE clock; its value is the fencing token.
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"ReleaseMandateAttempt\" SET \"leaseUntil\" = (clock_timestamp() AT TIME ZONE 'utc') + {lease.TotalSeconds} * interval '1 second' WHERE \"id\" = {attempt.id}", ct);
        var token = await context.Database.SqlQuery<DateTime>(
            $"SELECT \"leaseUntil\" AS \"Value\" FROM \"ReleaseMandateAttempt\" WHERE \"id\" = {attempt.id}").SingleAsync(ct);
        await context.TokenAllocations.Where(item => item.id == allocationId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.workerHoldState, claimed).SetProperty(item => item.updatedAt, at), ct);
        await transaction.CommitAsync(ct);

        var wallet = await context.Users.AsNoTracking().Where(user => user.id == row.recipientUserId)
            .Select(user => new { user.azoaAvatarId, user.azoaWalletId, user.azoaWalletAddress }).SingleOrDefaultAsync(ct);
        var acknowledged = await context.ReleaseMandateAcknowledgements.AsNoTracking()
            .Where(item => item.tokenAllocationId == allocationId).Select(item => item.mandateId).ToListAsync(ct);
        var snapshot = new ReleaseMandateAttemptSnapshot(attempt.id, attempt.requestKey, attempt.attemptCount,
            attempt.expiresAt is { } expires ? AsUtc(expires) : null, attempt.requestPayloadHash, attempt.failureCode, attempt.mandateId, token);
        return new ReleaseMandateClaim(row.workerHoldState, claimed, new ReleaseMandateOrder(
            row.id, chain, row.workerHoldId, AsUtc(row.workerHoldReleasesAt.Value),
            wallet?.azoaAvatarId, wallet?.azoaWalletId, wallet?.azoaWalletAddress,
            ProjectTokenService.BaseUnitsOf(row.tokenAmount), row.holdSyncedAt is { } synced ? AsUtc(synced) : null, snapshot,
            acknowledged.ToHashSet(StringComparer.Ordinal)));
    }

    /// <inheritdoc />
    public async Task RecordIntentAsync(string attemptId, DateTime leaseToken, ReleaseMandateIntent intent, CancellationToken ct = default)
    {
        // Parameters travel as UTC timestamptz and are cast to the column's UTC wall time with AT TIME ZONE.
        var at = DateTime.UtcNow;
        var expires = intent.ExpiresAt.UtcDateTime;
        var token = DateTime.SpecifyKind(leaseToken, DateTimeKind.Utc);
        // Fence: only the worker holding the exact lease it claimed, still unexpired on the database clock, may write the request.
        // A new key drops a mandate id that belonged to the old one.
        var changed = await context.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE ""ReleaseMandateAttempt""
            SET ""mandateId"" = CASE WHEN ""requestKey"" = {intent.RequestKey} THEN ""mandateId"" ELSE NULL END,
                ""requestKey"" = {intent.RequestKey}, ""expiresAt"" = ({expires} AT TIME ZONE 'utc'), ""requestPayloadHash"" = {intent.PayloadHash}, ""updatedAt"" = ({at} AT TIME ZONE 'utc')
            WHERE ""id"" = {attemptId} AND ""state"" = 'PENDING' AND ""leaseUntil"" = ({token} AT TIME ZONE 'utc')
              AND ""leaseUntil"" > (clock_timestamp() AT TIME ZONE 'utc')", ct);
        if (changed != 1)
            throw new ReleaseMandateLeaseLostException(attemptId);
    }

    /// <inheritdoc />
    public async Task<bool> CompleteAsync(string allocationId, string attemptId, DateTime leaseToken, string expectedState, string? nextState,
        DateTimeOffset now, bool synced, ReleaseMandateAttemptResult result, CancellationToken ct = default)
    {
        var at = now.UtcDateTime;
        var message = result.Message is { Length: > MaximumMessageLength } ? result.Message[..MaximumMessageLength] : result.Message;
        var next = result.NextAttemptAt?.UtcDateTime;
        var token = DateTime.SpecifyKind(leaseToken, DateTimeKind.Utc);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await LockAsync(allocationId, ct);
        var holding = await context.Database.SqlQuery<int>($@"
            SELECT count(*)::int AS ""Value"" FROM ""ReleaseMandateAttempt""
            WHERE ""id"" = {attemptId} AND ""leaseUntil"" = ({token} AT TIME ZONE 'utc') AND ""leaseUntil"" > (clock_timestamp() AT TIME ZONE 'utc')").SingleAsync(ct);
        if (holding != 1)
            return false;
        var changed = synced
            ? await context.TokenAllocations.Where(item => item.id == allocationId && item.workerHoldState == expectedState)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.workerHoldState, nextState)
                    .SetProperty(item => item.holdSyncedAt, at).SetProperty(item => item.updatedAt, at), ct)
            : await context.TokenAllocations.Where(item => item.id == allocationId && item.workerHoldState == expectedState)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.workerHoldState, nextState)
                    .SetProperty(item => item.updatedAt, at), ct);
        if (changed != 1)
            return false;
        await context.ReleaseMandateAttempts.Where(item => item.id == attemptId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(item => item.state, result.State)
                .SetProperty(item => item.mandateId, item => result.MandateId ?? item.mandateId)
                .SetProperty(item => item.nodeReceiptReference, item => result.OperationId ?? item.nodeReceiptReference)
                .SetProperty(item => item.failureCode, result.FailureCode)
                .SetProperty(item => item.lastFailureMessage, message)
                .SetProperty(item => item.nextAttemptAt, next)
                .SetProperty(item => item.leaseUntil, (DateTime?)null)
                .SetProperty(item => item.updatedAt, at), ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    private const string RearmedOutcome = "REARMED";
    private const string RefusedOutcome = "REFUSED";
    private static readonly TimeSpan RearmWindow = TimeSpan.FromHours(24);

    /// <inheritdoc />
    public async Task<ReleaseMandateRearm> RearmAsync(string allocationId, IReadOnlyCollection<string> acknowledgedMandateIds,
        string? acknowledgedByUserId, string? reason, DateTimeOffset now, int maximumRearmsPer24Hours, string? windowHoldId = null, CancellationToken ct = default)
    {
        var at = now.UtcDateTime;
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        // The row lock serialises re-arms of one allocation: the cap count below is read after it and committed with the new event.
        await LockAsync(allocationId, ct);
        var row = await context.TokenAllocations.AsNoTracking().Where(item => item.id == allocationId)
            .Select(item => new { item.workerHoldState, item.workerHoldId }).SingleOrDefaultAsync(ct);
        var actorKnown = !string.IsNullOrWhiteSpace(acknowledgedByUserId) && await context.Users.AnyAsync(user => user.id == acknowledgedByUserId, ct);
        var ids = acknowledgedMandateIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();

        string? refusal = null;
        if (row?.workerHoldState != ReleaseMandateStates.NeedsReview)
            refusal = ReleaseMandateRearm.NotInReview;
        // The caller named a window: refuse when the allocation has moved on to another one.
        else if (windowHoldId is not null && !string.Equals(row.workerHoldId, windowHoldId, StringComparison.Ordinal))
            refusal = ReleaseMandateRearm.WindowMismatch;
        else if (!actorKnown)
            refusal = ReleaseMandateRearm.AcknowledgerRequired;
        else if (await context.ReleaseMandateRearmEvents.CountAsync(item => item.tokenAllocationId == allocationId && item.holdId == row.workerHoldId
                     && item.outcome == RearmedOutcome && item.createdAt > at - RearmWindow, ct) >= maximumRearmsPer24Hours)
            refusal = ReleaseMandateRearm.RearmLimitReached;

        List<ReleaseMandateAcknowledgement> fresh = [];
        if (refusal is null)
        {
            var known = await context.ReleaseMandateAcknowledgements.AsNoTracking().Where(item => ids.Contains(item.mandateId))
                .Select(item => new { item.mandateId, item.tokenAllocationId }).ToListAsync(ct);
            // An id acknowledged under another allocation is a mistake to surface, not skip.
            if (known.Any(item => item.tokenAllocationId != allocationId))
                refusal = ReleaseMandateRearm.AcknowledgedElsewhere;
            else
                fresh = ids.Except(known.Select(item => item.mandateId)).Select(id => new ReleaseMandateAcknowledgement
                {
                    id = Guid.NewGuid().ToString("N"), tokenAllocationId = allocationId, mandateId = id,
                    acknowledgedByUserId = acknowledgedByUserId!, acknowledgedAt = at, note = EscapeServerMarker(reason),
                }).ToList();
        }

        if (refusal is not null)
        {
            // A refused request changes nothing else, but its event commits.
            context.ReleaseMandateRearmEvents.Add(NewRearmEvent(allocationId, windowHoldId, actorKnown ? acknowledgedByUserId : null, reason, ids, RefusedOutcome, ReleaseMandateRearm.CodeFor(refusal), at, actorKnown ? null : acknowledgedByUserId));
            await context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new(false, refusal);
        }

        // The accepted event is saved with the acknowledgements and committed with the reset below: no re-arm without its event.
        context.ReleaseMandateAcknowledgements.AddRange(fresh);
        context.ReleaseMandateRearmEvents.Add(NewRearmEvent(allocationId, row!.workerHoldId, acknowledgedByUserId, reason, ids, RearmedOutcome, null, at));
        await context.SaveChangesAsync(ct);

        // Only this allocation's current window, and only while it is in review: an older window's RELEASED row is never touched.
        var holdId = row.workerHoldId;
        await context.ReleaseMandateAttempts
            .Where(item => item.tokenAllocationId == allocationId && item.holdId == holdId && item.state == ReleaseMandateAttemptState.NEEDS_REVIEW)
            .ExecuteUpdateAsync(set => set
                .SetProperty(item => item.state, ReleaseMandateAttemptState.REFUSED)
                .SetProperty(item => item.failureCode, AzoaReleaseMandateClient.Rearmed)
                // A fresh budget of offers; the recorded hash and expiry stay so REARMED mints a new request id.
                .SetProperty(item => item.attemptCount, 0)
                .SetProperty(item => item.mandateId, (string?)null)
                .SetProperty(item => item.nextAttemptAt, (DateTime?)null)
                .SetProperty(item => item.leaseUntil, (DateTime?)null)
                .SetProperty(item => item.updatedAt, at), ct);
        await context.TokenAllocations.Where(item => item.id == allocationId && item.workerHoldState == ReleaseMandateStates.NeedsReview)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.workerHoldState, AzoaHoldStates.Held).SetProperty(item => item.updatedAt, at), ct);
        await transaction.CommitAsync(ct);
        return new(true, null, AzoaHoldStates.Held, ReleaseMandateAttemptState.REFUSED.ToString());
    }

    /// <inheritdoc />
    public async Task RecordRearmRefusalAsync(string allocationId, IReadOnlyCollection<string>? mandateIds, string? actorUserId, string? reason,
        string? windowHoldId, string refusal, DateTimeOffset now, CancellationToken ct = default)
    {
        var actorKnown = !string.IsNullOrWhiteSpace(actorUserId) && await context.Users.AnyAsync(user => user.id == actorUserId, ct);
        context.ReleaseMandateRearmEvents.Add(NewRearmEvent(allocationId, windowHoldId, actorKnown ? actorUserId : null, reason,
            mandateIds ?? [], RefusedOutcome, ReleaseMandateRearm.CodeFor(refusal), now.UtcDateTime, actorKnown ? null : actorUserId));
        await context.SaveChangesAsync(ct);
    }

    private const string ActorMarker = "[actor:";

    // A caller-typed leading "[actor:" is escaped with a backslash so only the server can write an unescaped marker.
    private static string? EscapeServerMarker(string? text)
        => text is not null && text.TrimStart().StartsWith(ActorMarker, StringComparison.OrdinalIgnoreCase) ? "\\" + text : text;

    // Append-only audit row; ids and reason are clipped to the request bounds so a refused oversized request cannot store unbounded text.
    // An asserted actor that is no User row (actorUserId is a foreign key) rides in the reason as "[actor:<id>] ": see Implementations/AGENTS.md §Audit event.
    private static ReleaseMandateRearmEvent NewRearmEvent(string allocationId, string? holdId, string? actorUserId, string? reason,
        IEnumerable<string> mandateIds, string outcome, string? refusalCode, DateTime at, string? unknownActorId = null)
    {
        static string Clip(string value, int length) => value.Length <= length ? value : value[..length];
        var storedReason = EscapeServerMarker(reason is null ? null : Clip(reason, ReleaseMandateRearm.MaximumReasonLength));
        if (!string.IsNullOrWhiteSpace(unknownActorId))
            storedReason = $"[actor:{Clip(unknownActorId.Trim(), 200)}]" + (storedReason is null ? string.Empty : " " + storedReason);
        return new ReleaseMandateRearmEvent
        {
            id = Guid.NewGuid().ToString("N"), tokenAllocationId = allocationId, holdId = holdId is null ? null : Clip(holdId, 200),
            actorUserId = actorUserId, reason = storedReason,
            mandateIdsJson = JsonSerializer.Serialize(mandateIds.Take(ReleaseMandateRearm.MaximumMandateIds).Select(id => Clip(id, ReleaseMandateRearm.MaximumMandateIdLength))),
            outcome = outcome, refusalCode = refusalCode, createdAt = at,
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleaseMandateReviewRow>> ListReviewAsync(int maximumAttempts, int limit, DateTimeOffset now, CancellationToken ct = default)
    {
        var rows = await (
            from attempt in context.ReleaseMandateAttempts.AsNoTracking()
            join allocation in context.TokenAllocations.AsNoTracking() on attempt.tokenAllocationId equals allocation.id
            where allocation.workerHoldId == attempt.holdId
                && (attempt.state == ReleaseMandateAttemptState.NEEDS_REVIEW
                    || (OpenStates.Contains(attempt.state) && attempt.attemptCount > maximumAttempts))
            orderby attempt.updatedAt, attempt.id
            select new
            {
                attempt.tokenAllocationId, attempt.holdId, attempt.state, attempt.attemptCount, attempt.failureCode, attempt.lastFailureMessage,
                attempt.mandateId, attempt.nextAttemptAt, attempt.updatedAt, allocation.workerHoldState,
            }).Take(limit).ToListAsync(ct);

        // Two grouped reads for the whole page, not one per row.
        var allocationIds = rows.Select(row => row.tokenAllocationId).Distinct().ToList();
        var since = now.UtcDateTime - RearmWindow;
        var accepted = context.ReleaseMandateRearmEvents.AsNoTracking().Where(item => allocationIds.Contains(item.tokenAllocationId) && item.outcome == RearmedOutcome);
        var counts = (await accepted.Where(item => item.createdAt > since).GroupBy(item => new { item.tokenAllocationId, item.holdId })
            .Select(group => new { group.Key.tokenAllocationId, group.Key.holdId, Count = group.Count() }).ToListAsync(ct))
            .ToDictionary(item => (item.tokenAllocationId, item.holdId), item => item.Count);
        var latest = (await accepted.GroupBy(item => new { item.tokenAllocationId, item.holdId })
            .Select(group => group.OrderByDescending(item => item.createdAt).First()).ToListAsync(ct))
            .ToDictionary(item => (item.tokenAllocationId, item.holdId));

        return rows.Select(row => new ReleaseMandateReviewRow(row.tokenAllocationId, row.holdId, row.state.ToString(), row.workerHoldState,
            row.attemptCount, row.failureCode, row.lastFailureMessage, row.mandateId,
            row.nextAttemptAt is { } next ? AsUtc(next) : null, AsUtc(row.updatedAt),
            ReadOnlyReconcile: row.state != ReleaseMandateAttemptState.NEEDS_REVIEW,
            RearmsLast24Hours: counts.GetValueOrDefault((row.tokenAllocationId, (string?)row.holdId)),
            LastRearm: latest.TryGetValue((row.tokenAllocationId, (string?)row.holdId), out var last)
                ? new ReleaseMandateLastRearm(last.actorUserId, AsUtc(last.createdAt), last.reason) : null)).ToList();
    }

    private Task<int> LockAsync(string allocationId, CancellationToken ct)
        => context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"TokenAllocation\" WHERE \"id\" = {allocationId} FOR UPDATE", ct);

    private static DateTimeOffset AsUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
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
        services.AddSingleton(ReleaseMandateLimits.FromConfiguration(configuration));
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
