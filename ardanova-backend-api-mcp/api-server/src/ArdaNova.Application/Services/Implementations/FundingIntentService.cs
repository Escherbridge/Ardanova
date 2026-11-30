namespace ArdaNova.Application.Services.Implementations;

using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Domain.Policies;
using ArdaNova.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Whether sponsorship runs the funding authorization policy. Required by the service: a host that forgets it cannot resolve one.</summary>
public sealed record FundingAuthorizationOptions(bool Enforce);

/// <summary>Whether the facts the funding authorization policy needs exist at all (the platform payment asset), read briefly cached.</summary>
public interface IFundingAuthorizationFacts
{
    Task<bool> PlatformPaymentAssetPresentAsync(CancellationToken ct = default);
}

/// <summary>
/// Sponsorship is an exchange: the sponsor's platform units become real project units on the node.
/// </summary>
/// <remarks>
/// The shape of this service is one sentence long - lock the terms, ask the node once, record what
/// the node did. The reasoning lives in
/// <c>src/ArdaNova.Application/Services/Implementations/AGENTS.md</c> section sponsorship.
/// <para>
/// There is no card here. The fiat rail terminates on the node and only ever buys platform units,
/// so by the time a person presses Support they already hold them and a sponsorship never touches a
/// currency amount. The old "USD"-cents settlement is gone, and the card-webhook entry points below
/// refuse rather than linger.
/// </para>
/// <para>
/// One idempotency key, <c>{avatarId}:funding-intent:{intentId}</c>, is written onto the settlement
/// row as well as the intent. The synchronous attempt this service makes and the outbox worker that
/// covers for it therefore address the SAME node operation, so a second attempt can only ever read
/// back the first one's receipt.
/// </para>
/// </remarks>
public sealed class FundingIntentService : IFundingIntentService
{
    /// <summary>
    /// How long freshly issued stake sits in the node's hold before it is the sponsor's to move
    /// (D14 / Q5). Declared here rather than read from configuration because no operator setting
    /// exists yet; W6.5 owns <c>AzoaSettings</c> and can lift it there without changing this file's
    /// behaviour. Surfaced to the sponsor as "yours after N days", never as a hold or a chain word.
    /// </summary>
    public static readonly TimeSpan StakeHoldWindow = TimeSpan.FromDays(30);

    /// <summary>Attempts this service makes on one intent before it leaves the work to the outbox worker.</summary>
    private const int MaximumIntentAttempts = 5;

    /// <summary>
    /// How long the outbox waits before covering for the synchronous attempt. Without it the worker
    /// and the request race for the same settlement; with it the worker only ever picks up work the
    /// request failed to finish. Public because the hosted promoter waits the SAME grace period
    /// before touching a pending sponsorship - two numbers here would be two loops racing.
    /// </summary>
    public static readonly TimeSpan OutboxHandoverDelay = TimeSpan.FromMinutes(2);

    private const string FundAction = "fund a project";
    private const string ReceiveAction = "receive project funding";
    private const int TermsSchemaVersion = 2;
    private const string ProjectUnitLeg = "projectUnit";
    private const string ExchangePurpose = "sponsorship";

    /// <summary>
    /// Where the sponsor's naming choice lives on the intent, as one name shared by the writer and
    /// the reader below so the two cannot drift apart.
    /// </summary>
    /// <remarks>
    /// It rides in <see cref="FundingIntent.eligibilitySnapshot"/> - ArdaNova's own jsonb column,
    /// which is never part of an <see cref="AzoaSettlementRequest"/> - rather than in a column of
    /// its own, because <c>FundingIntent</c> and the Prisma schema that shapes it belong to other
    /// items in this wave. A person's naming preference is ArdaNova's business and must not travel
    /// to the node with the terms, so the local snapshot is also the RIGHT home, not merely the
    /// reachable one. Absent, malformed, or anything but a literal <c>true</c> reads as no consent.
    /// </remarks>
    private const string SponsorChoicesProperty = "sponsorChoices";

    private const string DisplayNameConsentProperty = "displayNameConsent";

    /// <summary>
    /// Currency codes a project unit may never be symbolised by. It mirrors the gateway's own
    /// refusal so a sponsor is told at authorization time, instead of watching a settlement die
    /// later for a reason no page can explain.
    /// </summary>
    private static readonly HashSet<string> CurrencyCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "USD", "EUR", "GBP", "CAD", "AUD", "NZD", "CHF", "JPY", "SEK", "NOK", "DKK",
    };

    private readonly IRepository<User> _userRepository;
    private readonly IRepository<Project> _projectRepository;
    private readonly IRepository<ProjectTokenConfig> _tokenConfigRepository;
    private readonly IRepository<FundingIntent> _intentRepository;
    private readonly IRepository<EconomicSettlement> _settlementRepository;
    private readonly IRepository<EconomicOutbox> _outboxRepository;
    private readonly IRepository<ProjectInvestment> _investmentRepository;
    private readonly IRepository<PlatformTreasuryTransaction> _treasuryReceiptRepository;
    private readonly IRepository<PlatformTreasury> _treasuryRepository;
    private readonly IAzoaSettlementGateway _settlementGateway;
    private readonly IProjectUnitRateSource _rateSource;
    private readonly IProjectGateService _projectGate;
    private readonly IFundingSettlementReadiness _settlementReadiness;
    private readonly IAzoaValueEligibilityService _valueEligibility;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRepository<FundingIntentVoid> _voidRepository;
    private readonly IEconomicOutboxLeaseStore _outboxLeases;
    private readonly ExchangeAdmissionPolicy _admission;
    private readonly ILogger<FundingIntentService> _logger;
    private readonly IRepository<AssetDefinition> _assetRepository;
    private readonly IRepository<ProjectTokenPolicy> _policyRepository;
    private readonly FundingAuthorizationOptions _authorization;

    /// <summary>The failure code a sponsor's own void stamps on the settlement and outbox it cancelled.</summary>
    public const string VoidedBySponsorCode = "VOIDED_BY_SPONSOR";

    private const string VoidedBeforeDispatchDetail =
        "You cancelled this sponsorship before it was sent, so nothing was taken.";

    private const string RequestVoidedMessage =
        "This sponsorship request was cancelled, so nothing was taken and nothing will be. Start a new one.";

    private const string StillChangingMessage = "This sponsorship is being completed; check back shortly.";

    /// <summary>Decisions a void makes before it answers "check back" rather than race a moving row forever.</summary>
    private const int VoidAttempts = 3;

    public FundingIntentService(
        IRepository<User> userRepository,
        IRepository<Project> projectRepository,
        IRepository<ProjectTokenConfig> tokenConfigRepository,
        IRepository<FundingIntent> intentRepository,
        IRepository<EconomicSettlement> settlementRepository,
        IRepository<EconomicOutbox> outboxRepository,
        IRepository<ProjectInvestment> investmentRepository,
        IRepository<PlatformTreasuryTransaction> treasuryReceiptRepository,
        IRepository<PlatformTreasury> treasuryRepository,
        IAzoaSettlementGateway settlementGateway,
        IProjectUnitRateSource rateSource,
        IProjectGateService projectGate,
        IFundingSettlementReadiness settlementReadiness,
        IAzoaValueEligibilityService valueEligibility,
        IUnitOfWork unitOfWork,
        IRepository<FundingIntentVoid> voidRepository,
        IEconomicOutboxLeaseStore outboxLeases,
        IRepository<AssetDefinition> assetRepository,
        IRepository<ProjectTokenPolicy> policyRepository,
        FundingAuthorizationOptions authorization,
        ILogger<FundingIntentService>? logger = null,
        ExchangeAdmissionPolicy? admission = null)
    {
        _assetRepository = assetRepository;
        _policyRepository = policyRepository;
        _authorization = authorization;
        _logger = logger ?? NullLogger<FundingIntentService>.Instance;
        _admission = admission ?? ExchangeAdmissionPolicy.Default;
        _voidRepository = voidRepository;
        _outboxLeases = outboxLeases;
        _userRepository = userRepository;
        _projectRepository = projectRepository;
        _tokenConfigRepository = tokenConfigRepository;
        _intentRepository = intentRepository;
        _settlementRepository = settlementRepository;
        _outboxRepository = outboxRepository;
        _investmentRepository = investmentRepository;
        _treasuryReceiptRepository = treasuryReceiptRepository;
        _treasuryRepository = treasuryRepository;
        _settlementGateway = settlementGateway;
        _rateSource = rateSource;
        _projectGate = projectGate;
        _settlementReadiness = settlementReadiness;
        _valueEligibility = valueEligibility;
        _unitOfWork = unitOfWork;
    }

    /// <inheritdoc/>
    public async Task<Result<FundingCheckoutDto>> CreateCheckoutAsync(
        CreateFundingIntentDto request,
        string actorId,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(actorId))
            return Result<FundingCheckoutDto>.Unauthorized("A sponsor is required");
        if (!Guid.TryParse(idempotencyKey, out _))
            return Result<FundingCheckoutDto>.ValidationError("A canonical idempotency key is required");
        if (!TryParsePlatformAmount(request.Amount, out var requestedBaseUnits))
            return Result<FundingCheckoutDto>.ValidationError(
                "The amount must be a positive figure with at most two decimal places");
        if (string.IsNullOrWhiteSpace(request.DisclosureVersion) || request.DisclosureVersion.Length > 100)
            return Result<FundingCheckoutDto>.ValidationError("A disclosure version is required");

        // Half the checkout gate: this deployment can settle at all. The other half - this person
        // and this project - is below, and neither half is skippable.
        if (!_settlementReadiness.IsReady)
            return Result<FundingCheckoutDto>.Conflict(_settlementReadiness.UnavailableReason);

        var actor = await _userRepository.GetByIdAsync(actorId, ct);
        if (actor is null)
            return Result<FundingCheckoutDto>.NotFound("Sponsor not found");

        // Replay is answered BEFORE the sponsor's readiness and the project's fundability are
        // re-checked: an intent this key already admitted must replay even if either has moved on
        // since. It also makes every refusal below a pre-admission one. See AGENTS.md §Sponsorship request keys.
        var existing = await _intentRepository.FindOneAsync(
            intent => intent.funderUserId == actorId && intent.idempotencyKey == idempotencyKey,
            ct);
        if (existing is not null)
            return await ReplayAsync(existing, request, requestedBaseUnits, actorId, ct);

        // A key its sponsor voided admits nothing, ever - checked before readiness for the same
        // reason replay is: the answer for this key must not depend on what changed since.
        if (await IsVoidedKeyAsync(actorId, idempotencyKey, ct))
            return RequestVoided();

        var funderReadiness = await _valueEligibility.RequireReadyAsync(actorId, FundAction, ct);
        if (!funderReadiness.IsSuccess)
            return ValueEligibilityFailure.Propagate<AzoaCustodialAccountStatusDto, FundingCheckoutDto>(
                funderReadiness);

        var avatarId = funderReadiness.Value?.AvatarId;
        if (string.IsNullOrWhiteSpace(avatarId))
            return Result<FundingCheckoutDto>.Conflict(
                "Your account has no node reference yet, so nothing was taken.");

        var fundable = await LoadFundableAsync(request.ProjectTokenConfigId, ct);
        if (!fundable.IsSuccess)
            return Propagate<FundableProject, FundingCheckoutDto>(fundable);

        var (config, project, assetScale) = (fundable.Value!.Config, fundable.Value.Project, fundable.Value.AssetScale);

        if (!string.Equals(project.createdById, actorId, StringComparison.Ordinal))
        {
            var recipientReadiness = await _valueEligibility.RequireReadyAsync(
                project.createdById,
                ReceiveAction,
                ct);
            if (!recipientReadiness.IsSuccess)
                return ValueEligibilityFailure.Propagate<AzoaCustodialAccountStatusDto, FundingCheckoutDto>(
                    recipientReadiness,
                    "This project cannot receive sponsorship until its owner completes account setup.");
        }

        var declaredRate = await _rateSource.GetDeclaredRateAsync(config.id, ct);
        if (!declaredRate.IsSuccess)
            return Result<FundingCheckoutDto>.Conflict(
                "We could not price this project right now, so nothing was taken.");

        if (!TryQuote(requestedBaseUnits, declaredRate.Value!, assetScale, out var quote, out var quoteError))
            return Result<FundingCheckoutDto>.ValidationError(quoteError!);

        // A price without a ceiling is not an offer. This is the LAST point at which ArdaNova can
        // still say no - after it, the node is asked to move the sponsor's funds - so the project's
        // declared sponsor allowance and its uncommitted supply are both checked here. Settlement
        // records the draw against those counters; it deliberately does not refuse (see there).
        if (DescribeSponsorSupplyRefusal(config, quote.Quantity) is { } supplyRefusal)
            return Result<FundingCheckoutDto>.ValidationError(supplyRefusal);

        var intent = BuildIntent(
            actorId,
            avatarId!,
            idempotencyKey,
            request,
            project,
            config,
            assetScale,
            requestedBaseUnits,
            quote,
            declaredRate.Value!);

        // Pure check on the unsaved intent: a refusal here leaves no row and makes no node call.
        if (_authorization.Enforce
            && await RefuseUnauthorizedFundingAsync(intent, config, quote.Quantity, ct) is { } unauthorized)
            return unauthorized;

        var settlement = BuildExchangeSettlement(intent);
        var outbox = BuildOutbox(settlement.id, intent.createdAt);
        intent.settlementId = settlement.id;

        try
        {
            await _unitOfWork.BeginTransactionAsync(ct);
            await _intentRepository.AddAsync(intent, ct);
            await _settlementRepository.AddAsync(settlement, ct);
            await _outboxRepository.AddAsync(outbox, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
        }
        catch (DbUpdateException failure) when (IsUniquenessViolation(failure))
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _unitOfWork.ClearTrackedChanges();
            var concurrent = await _intentRepository.FindOneAsync(
                item => item.funderUserId == actorId && item.idempotencyKey == idempotencyKey,
                ct);
            return concurrent is null
                ? throw new InvalidOperationException(
                    "A sponsorship uniqueness conflict did not expose a durable intent.")
                : await ReplayAsync(concurrent, request, requestedBaseUnits, actorId, ct);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        return await ReleaseAndDispatchAsync(intent, settlement, outbox, config, project, ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Void-or-reveal by request key. Releases nothing it cannot prove is dead: a key with no
    /// sponsorship gets a tombstone, an AUTHORIZED one is cancelled by compare-and-set, and anything
    /// released for dispatch is revealed. Decision table: Implementations/AGENTS.md §Sponsorship void.
    /// </remarks>
    public async Task<Result<FundingIntentVoidDto>> VoidRequestAsync(
        string actorId,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(actorId))
            return Result<FundingIntentVoidDto>.Unauthorized("A sponsor is required");
        if (!Guid.TryParse(idempotencyKey, out _))
            return Result<FundingIntentVoidDto>.ValidationError("A canonical idempotency key is required");

        var intent = await FindIntentAsync(actorId, idempotencyKey, ct);
        if (intent is null)
        {
            // Dekker-style handshake with an in-flight create: the tombstone is written FIRST and
            // the intent read AFTER it commits, while create commits its intent and only then reads
            // the tombstone - so at least one of the two always sees the other.
            await AddTombstoneAsync(actorId, idempotencyKey, ct);
            intent = await FindIntentAsync(actorId, idempotencyKey, ct);
            if (intent is null)
                return VoidAnswer(FundingIntentVoidOutcomes.Voided, intentId: null);
        }

        for (var attempt = 0; attempt < VoidAttempts; attempt++)
        {
            var decided = await DecideVoidAsync(intent, ct);
            if (decided is not null)
                return decided;

            // Lost a compare-and-set to a create, a replay or another void: decide on a fresh read.
            _unitOfWork.ClearTrackedChanges();
            intent = await FindIntentAsync(actorId, idempotencyKey, ct);
            if (intent is null)
                break;
        }

        return Result<FundingIntentVoidDto>.Conflict(StillChangingMessage);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A read that can finish work. The node may confirm after the request that started it has
    /// gone, so the poll the success page already makes is what promotes the intent. It is
    /// idempotent and bounded, and it never dispatches: dispatch belongs to the outbox worker.
    /// </remarks>
    public async Task<Result<FundingIntentStatusDto>> GetStatusAsync(
        string intentId,
        string actorId,
        CancellationToken ct = default)
    {
        var intent = await _intentRepository.GetByIdAsync(intentId, ct);
        if (intent is null)
            return Result<FundingIntentStatusDto>.NotFound("Sponsorship not found");
        if (!string.Equals(intent.funderUserId, actorId, StringComparison.Ordinal))
            return Result<FundingIntentStatusDto>.Forbidden("You cannot view this sponsorship");

        if (intent.status == FundingIntentStatus.SETTLEMENT_PENDING)
            await AdvancePendingAsync(intent, ct);
        else if (intent.status == FundingIntentStatus.DRAFT)
            await FollowDormantReleaseAsync(intent, ct);

        return Result<FundingIntentStatusDto>.Success(ToStatus(intent));
    }

    // -- Authorization-time loading and pricing ------------------------------

    /// <summary>A project that may take a sponsorship right now, with the precision its units carry.</summary>
    private sealed record FundableProject(ProjectTokenConfig Config, Project Project, int AssetScale);

    /// <summary>Loads the project and its token configuration only when both can actually take a sponsorship.</summary>
    /// <summary>SQLSTATE for a unique-constraint violation - the only replayable write failure.</summary>
    private const string UniqueViolationSqlState = "23505";

    /// <summary>
    /// True only when the write failed on a uniqueness constraint, which is the one failure a
    /// concurrent request with the same idempotency key can cause. Every other
    /// <see cref="DbUpdateException"/> - an undefined column, a foreign-key or check violation, a
    /// bad cast - means the write was WRONG, not raced, and must surface as itself. Reading them
    /// all as a race is what let a malformed value present as "a sponsorship uniqueness conflict
    /// did not expose a durable intent" (OI-36). <c>SqlState</c> is provider-agnostic
    /// (<see cref="DbException"/>), so this needs no Npgsql reference in the Application layer.
    /// </summary>
    private static bool IsUniquenessViolation(DbUpdateException failure)
        => failure.InnerException is DbException { SqlState: UniqueViolationSqlState };

    private async Task<Result<FundableProject>> LoadFundableAsync(
        string projectTokenConfigId,
        CancellationToken ct)
    {
        var config = await _tokenConfigRepository.GetByIdAsync(projectTokenConfigId, ct);
        if (config is null)
            return Result<FundableProject>.NotFound("Project token configuration not found");

        // The gate the item names: a project with no minted asset has nothing to sell, so this
        // refuses before any row exists rather than discovering it at the node.
        if (string.IsNullOrWhiteSpace(config.assetId))
            return Result<FundableProject>.ValidationError(
                "This project has no units to offer yet");
        if (config.assetScale is not int assetScale || !FixedScaleAmount.IsSupportedScale(assetScale))
            return Result<FundableProject>.ValidationError(
                "This project's units have an unsupported precision");
        if (!config.IsFundable)
            return Result<FundableProject>.ValidationError(
                "This project is not set up to receive sponsorship yet");
        if (config.gateStatus != ProjectGateStatus.FUNDING)
            return Result<FundableProject>.ValidationError(
                "Sponsorship is not open for this project");
        if (CurrencyCodes.Contains(config.unitName.Trim()))
            return Result<FundableProject>.ValidationError(
                "This project's unit symbol collides with a currency code and cannot be exchanged");
        if (string.IsNullOrWhiteSpace(config.treasuryReference) || string.IsNullOrWhiteSpace(config.assetChain))
            return Result<FundableProject>.ValidationError(
                "This project's account on the node is not ready to receive sponsorship");

        var project = await _projectRepository.GetByIdAsync(config.projectId, ct);
        if (project is null)
            return Result<FundableProject>.NotFound("Project not found");
        if (!project.commerceEnabled)
            return Result<FundableProject>.ValidationError(
                "Sponsorship is not enabled for this project");
        if (project.status is ProjectStatus.DRAFT or ProjectStatus.CANCELLED)
            return Result<FundableProject>.ValidationError(
                "This project is not eligible for sponsorship");

        return Result<FundableProject>.Success(new FundableProject(config, project, assetScale));
    }

    /// <summary>What one sponsorship buys, priced once and never re-derived after authorization.</summary>
    private readonly record struct SponsorshipQuote(
        long Quantity,
        long PlatformBaseUnits,
        long UsdReferenceMinorUnits,
        string ProjectUnitBaseUnits);

    /// <summary>
    /// Whether this project has room to promise <paramref name="wholeUnits"/> of stake, in the
    /// same words and against the same declared allowances every other draw is checked against.
    /// </summary>
    /// <remarks>
    /// This runs BEFORE the node is asked to move anything, because that is the moment ArdaNova
    /// commits to issuing the units. Nothing on the sponsorship path used to count them at all:
    /// a settled sponsorship moved the raise and left <c>investorSupply</c> untouched, so the
    /// declared sponsor allowance bounded nothing and a project could promise its whole supply
    /// over and over.
    /// </remarks>
    private static string? DescribeSponsorSupplyRefusal(ProjectTokenConfig config, long wholeUnits)
    {
        if (wholeUnits is <= 0 or > int.MaxValue)
            return "That number of units is outside the range this project can issue.";

        return ProjectStakePartitions.DescribeSponsorDraw(config, (int)wholeUnits);
    }

    /// <summary>Turns "this much of my balance" into whole project units and the exact amount actually spent.</summary>
    /// <remarks>
    /// Two refusals here are money controls, not validation niceties. A rate of zero would make the
    /// quantity unbounded - a person would receive the whole project for nothing - so a non-positive
    /// rate is refused outright; the offering price a project has before its first sponsorship is
    /// <see cref="IProjectUnitRateSource"/>'s to supply. And the charge is the rounded-UP cost of
    /// the WHOLE units bought, never the whole amount offered, so the remainder below one unit stays
    /// with the sponsor instead of evaporating.
    /// </remarks>
    private static bool TryQuote(
        long requestedBaseUnits,
        DeclaredProjectUnitRate rate,
        int assetScale,
        out SponsorshipQuote quote,
        out string? error)
    {
        quote = default;
        error = null;

        if (!TryParseExact(rate.ArdaPerWholeProjectUnit, out var platformPerUnit) || platformPerUnit <= 0)
        {
            error = "This project has no price yet, so nothing was taken.";
            return false;
        }

        if (!TryParseExact(rate.UsdMajorUnitsPerWholeProjectUnit, out var referencePerUnit) || referencePerUnit < 0)
        {
            error = "This project has no price yet, so nothing was taken.";
            return false;
        }

        var offered = Money.FromMinorUnits(requestedBaseUnits);
        if (!Money.TryToWholeUnitsFloor(offered / platformPerUnit, out var quantity)
            || quantity <= 0
            || quantity > int.MaxValue)
        {
            error = quantity > int.MaxValue
                ? "That number of units is outside the range this project can issue."
                : "That amount does not buy a whole unit of this project.";
            return false;
        }

        if (!TryToMinorUnitsCeiling(quantity * platformPerUnit, out var chargedBaseUnits)
            || chargedBaseUnits <= 0
            || chargedBaseUnits > requestedBaseUnits)
        {
            error = "That amount cannot be exchanged exactly, so nothing was taken.";
            return false;
        }

        if (!Money.TryToMinorUnitsFloor(quantity * referencePerUnit, out var referenceMinorUnits)
            || referenceMinorUnits < 0)
        {
            error = "That amount cannot be exchanged exactly, so nothing was taken.";
            return false;
        }

        if (!FixedScaleAmount.TryFromPositiveDecimal(quantity, assetScale, out var projectUnits))
        {
            error = "That number of units is outside the range this project can issue.";
            return false;
        }

        quote = new SponsorshipQuote(quantity, chargedBaseUnits, referenceMinorUnits, projectUnits.BaseUnits);
        return true;
    }

    /// <summary>Builds the intent with every locked field written exactly once.</summary>
    private static FundingIntent BuildIntent(
        string actorId,
        string avatarId,
        string idempotencyKey,
        CreateFundingIntentDto request,
        Project project,
        ProjectTokenConfig config,
        int assetScale,
        long requestedBaseUnits,
        SponsorshipQuote quote,
        DeclaredProjectUnitRate rate)
    {
        var now = DateTime.UtcNow;
        var intentId = Guid.NewGuid().ToString("D");
        var releaseNotBefore = now.Add(StakeHoldWindow);
        var intent = new FundingIntent
        {
            id = intentId,
            semanticKey = $"funding:{actorId}:{idempotencyKey}",
            idempotencyKey = idempotencyKey,
            status = FundingIntentStatus.DRAFT,
            funderUserId = actorId,
            projectId = project.id,
            projectTokenConfigId = config.id,
            disclosureVersion = request.DisclosureVersion,
            platformAssetCode = ProjectFundingUnits.Arda,
            platformAmountBaseUnits = quote.PlatformBaseUnits,
            platformScale = Money.MinorUnitDigits,
            requestedPlatformBaseUnits = requestedBaseUnits,
            projectUnitAssetCode = config.unitName,
            projectUnitQuantity = quote.Quantity,
            projectUnitScale = assetScale,
            projectAssetId = config.assetId!,
            usdReferenceMinorUnits = quote.UsdReferenceMinorUnits,
            declaredRateArdaPerUnit = rate.ArdaPerWholeProjectUnit,
            declaredRateUsdPerUnit = rate.UsdMajorUnitsPerWholeProjectUnit,
            declaredRateSource = rate.Source,
            declaredRateDeclaredAt = rate.DeclaredAt.UtcDateTime,
            declaredRateVersion = rate.Version,
            eligibilitySnapshot = CreateEligibilitySnapshot(project, config, request.DisplayNameConsent),
            exchangeIdempotencyKey = ExchangeIdempotencyKey(avatarId, intentId),
            releaseNotBefore = releaseNotBefore,
            settlementAttemptCount = 0,
            createdAt = now,
            updatedAt = now,
        };

        intent.termsSnapshot = CreateTermsSnapshot(intent, config, quote, rate, releaseNotBefore);
        intent.termsHash = Hash(intent.termsSnapshot);
        return intent;
    }

    /// <summary>The one ARDA ecosystem asset no other candidate supersedes; null when none or more than one.</summary>
    public static AssetDefinition? SelectCurrentPaymentAsset(IReadOnlyList<AssetDefinition> candidates)
    {
        var superseded = candidates
            .Select(asset => asset.supersedesAssetDefinitionId)
            .Where(id => id is not null)
            .ToHashSet(StringComparer.Ordinal);
        var current = candidates.Where(asset => !superseded.Contains(asset.id)).ToList();
        return current.Count == 1 ? current[0] : null;
    }

    private const string FundingNotAuthorizedMessage =
        "This project is not authorised to take sponsorship yet, so nothing was taken.";

    /// <summary>
    /// Resolves the payment asset, award asset and utility policy, stamps them on the unsaved intent,
    /// and runs <see cref="FinancialAuthorizationPolicy.TryValidateFundingAuthorization"/>. Any missing
    /// fact refuses (fail closed); returns null only when the policy passes.
    /// </summary>
    private async Task<Result<FundingCheckoutDto>?> RefuseUnauthorizedFundingAsync(
        FundingIntent intent,
        ProjectTokenConfig config,
        long awardQuantity,
        CancellationToken ct)
    {
        Result<FundingCheckoutDto> Refuse(string reason)
        {
            _logger.LogWarning(
                "Sponsorship of project {ProjectId} refused by the funding authorization policy: {Reason}",
                config.projectId,
                reason);
            return Result<FundingCheckoutDto>.ValidationError(FundingNotAuthorizedMessage);
        }

        if (string.IsNullOrWhiteSpace(config.assetDefinitionId))
            return Refuse("the project has no canonical asset definition");

        var awardAsset = await _assetRepository.GetByIdAsync(config.assetDefinitionId, ct);
        var paymentCandidates = await _assetRepository.FindAsync(
            asset => asset.kind == AssetDefinitionKind.ECOSYSTEM_UTILITY && asset.symbol == ProjectFundingUnits.Arda,
            ct);
        var paymentAsset = SelectCurrentPaymentAsset(paymentCandidates);
        if (paymentAsset is null)
            return Refuse("the platform payment asset is missing or ambiguous");

        var policies = await _policyRepository.FindAsync(
            policy => policy.projectId == config.projectId && policy.assetDefinitionId == config.assetDefinitionId,
            ct);
        var utilityPolicy = policies.OrderByDescending(policy => policy.version).FirstOrDefault();

        intent.paymentAssetDefinitionId = paymentAsset.id;
        intent.awardAssetDefinitionId = awardAsset?.id;
        intent.awardAmountAtoms = awardQuantity.ToString(CultureInfo.InvariantCulture);
        intent.projectTokenPolicyId = utilityPolicy?.id;

        return FinancialAuthorizationPolicy.TryValidateFundingAuthorization(
                intent, config, paymentAsset, awardAsset, utilityPolicy, null, null, DateTime.UtcNow, out var error)
            ? null
            : Refuse(error);
    }

    /// <summary>The one key a sponsorship is ever settled under, everywhere.</summary>
    private static string ExchangeIdempotencyKey(string avatarId, string intentId)
        => $"{avatarId}:funding-intent:{intentId}";

    // -- The node call and its outcomes --------------------------------------

    /// <summary>
    /// The request-path dispatch of a still-AUTHORIZED settlement: re-reads the tombstone (a void
    /// that saw no intent yet), then wins AUTHORIZED -> PENDING_DISPATCH (against a void that did),
    /// and only then asks the node. Nothing else ever dispatches an AUTHORIZED settlement.
    /// </summary>
    private async Task<Result<FundingCheckoutDto>> ReleaseAndDispatchAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        ProjectTokenConfig config,
        Project project,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (await IsVoidedKeyAsync(intent.funderUserId, intent.idempotencyKey, ct))
        {
            return await TryCancelUndispatchedAsync(intent, settlement, outbox, now, ct)
                ? RequestVoided()
                : await AnswerUnreleasableAsync(settlement.id, ct);
        }

        if (!await _outboxLeases.TryReleaseForDispatchAsync(settlement.id, now, ct))
            return await AnswerUnreleasableAsync(settlement.id, ct);

        // Mirrors the compare-and-set onto the tracked row AS PERSISTED: a later save must neither write it
        // back nor repeat it over a worker that moves the row from here on (M2).
        settlement.status = EconomicSettlementStatus.PENDING_DISPATCH;
        settlement.submittedAt = now;
        settlement.updatedAt = now;
        settlement.version += 1;
        _unitOfWork.MarkPersisted(settlement, ReleasedSettlementColumns);

        return await DispatchJustReleasedAsync(intent, settlement, outbox, config, project, releasedAt: now, ct);
    }

    /// <summary>
    /// A settlement this request could neither release nor cancel: closed by a void (final), or
    /// released by a concurrent replay of the same key that is dispatching it now (keep the key).
    /// </summary>
    private async Task<Result<FundingCheckoutDto>> AnswerUnreleasableAsync(string settlementId, CancellationToken ct)
        => await _outboxLeases.ReadSettlementStatusAsync(settlementId, ct) == EconomicSettlementStatus.CANCELLED
            ? RequestVoided()
            : Result<FundingCheckoutDto>.Conflict(StillChangingMessage);

    /// <summary>
    /// The ONE unleased send there is: only ever right after THIS call's release. A readiness refusal
    /// is raised by the gateway before it sends, so here - and only here - it proves nothing was
    /// submitted and the hold needs no node read. See AGENTS.md §Node proof.
    /// </summary>
    private async Task<Result<FundingCheckoutDto>> DispatchJustReleasedAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        ProjectTokenConfig config,
        Project project,
        DateTime releasedAt,
        CancellationToken ct)
    {
        intent.settlementAttemptCount += 1;
        // Admit-Before = the release CAS's durable submittedAt + W_admit (AGENTS.md §Node proof).
        var request = BuildSettlementRequest(intent) with { AdmitBefore = _admission.AdmitBefore(releasedAt) };
        var outcome = await _settlementGateway.DispatchAsync(request, ct);
        return outcome.Outcome switch
        {
            AzoaSettlementGatewayOutcome.Accepted => await CompleteAsync(
                intent, settlement, outbox, config, project, outcome, ct),
            AzoaSettlementGatewayOutcome.Unknown => await ParkForReconciliationAsync(
                intent, settlement, outbox, project, outcome, ct),
            _ when IsReadinessLapse(outcome.Code) => await TryHoldAsync(
                    intent, settlement, outbox, outcome.Code, outcome.Detail, nothingWasSubmitted: true, ct)
                ? Finished(intent.holdingReasonDetail!)
                : await FollowPendingAsync(intent, project, outcome.Code, ct),
            _ => await LeaveToOutboxAsync(intent, settlement, outbox, project, outcome, ct),
        };
    }

    // The columns each store compare-and-set writes, named next to the mirrors that copy them onto tracked rows
    // (IUnitOfWork.MarkPersisted accepts exactly these; any other pending change stays pending). Keep in step with
    // EconomicOutboxLeaseStore's ExecuteUpdate setters.
    private static readonly string[] ReleasedSettlementColumns =
        [nameof(EconomicSettlement.status), nameof(EconomicSettlement.submittedAt), nameof(EconomicSettlement.updatedAt), nameof(EconomicSettlement.version)];

    private static readonly string[] CancelledSettlementColumns =
    [
        nameof(EconomicSettlement.status), nameof(EconomicSettlement.failureCode), nameof(EconomicSettlement.failureDetail),
        nameof(EconomicSettlement.submittedAt), nameof(EconomicSettlement.updatedAt), nameof(EconomicSettlement.version),
    ];

    private static readonly string[] CancelledOutboxColumns =
        [nameof(EconomicOutbox.status), nameof(EconomicOutbox.failureCode), nameof(EconomicOutbox.failureDetail), nameof(EconomicOutbox.updatedAt)];

    private static readonly string[] ParkedSettlementColumns =
    [
        nameof(EconomicSettlement.status), nameof(EconomicSettlement.failureCode), nameof(EconomicSettlement.failureDetail),
        nameof(EconomicSettlement.submittedAt), nameof(EconomicSettlement.updatedAt), nameof(EconomicSettlement.version),
    ];

    private static readonly string[] ParkedOutboxColumns =
    [
        nameof(EconomicOutbox.status), nameof(EconomicOutbox.reconciliationRequiredAt), nameof(EconomicOutbox.availableAt),
        nameof(EconomicOutbox.failureCode), nameof(EconomicOutbox.failureDetail), nameof(EconomicOutbox.updatedAt),
    ];

    private static readonly string[] LeftSettlementColumns =
    [
        nameof(EconomicSettlement.failureCode), nameof(EconomicSettlement.failureDetail),
        nameof(EconomicSettlement.updatedAt), nameof(EconomicSettlement.version),
    ];

    private static readonly string[] LeftOutboxColumns =
    [
        nameof(EconomicOutbox.availableAt), nameof(EconomicOutbox.failureCode), nameof(EconomicOutbox.failureDetail),
        nameof(EconomicOutbox.updatedAt),
    ];

    /// <summary>What a sponsor reads while their sponsorship follows the worker; never gateway or node wording.</summary>
    private const string PendingMessage =
        "This sponsorship is still being completed. Nothing more is needed from you, and nothing is taken twice.";

    /// <summary>
    /// The intent follows the outbox worker instead of claiming "nothing taken": a lapse whose hold lost
    /// to a lease, or a released settlement the node could not (yet) account for. The code is kept for
    /// operators; the sponsor reads <see cref="PendingMessage"/>.
    /// </summary>
    private async Task<Result<FundingCheckoutDto>> FollowPendingAsync(
        FundingIntent intent,
        Project project,
        string? reasonCode,
        CancellationToken ct)
    {
        MarkPending(intent, reasonCode, DateTime.UtcNow);
        await _intentRepository.UpdateAsync(intent, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return Result<FundingCheckoutDto>.Success(BuildCheckout(intent, project));
    }

    private static void MarkPending(FundingIntent intent, string? reasonCode, DateTime now)
    {
        intent.status = FundingIntentStatus.SETTLEMENT_PENDING;
        intent.holdingReasonCode = reasonCode;
        intent.holdingReasonDetail = PendingMessage;
        intent.updatedAt = now;
    }

    /// <summary>
    /// Everything the confirmed exchange means, in one transaction: the stake, the treasury receipt,
    /// the funding gate and the settled intent. A partial write here would be a person who paid and
    /// owns nothing, so there is exactly one commit.
    /// </summary>
    private async Task<Result<FundingCheckoutDto>> CompleteAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        ProjectTokenConfig config,
        Project project,
        AzoaSettlementGatewayResult outcome,
        CancellationToken ct)
    {
        var receipt = EconomicSettlementReceipt.FromJson(outcome.Receipt);
        var now = DateTime.UtcNow;
        var operationId = outcome.OperationId!;
        var platformAssetId = await ResolvePlatformAssetIdAsync(ct);

        try
        {
            await _unitOfWork.BeginTransactionAsync(ct);

            // Compare-and-set, never a blind full-row write: a closed settlement (CANCELLED may already
            // have been answered `voided`) is not rewritten as confirmed. The node holding an exchange
            // for it is an operator incident, and the key stays held (uncoded 409).
            if (!await _outboxLeases.TryConfirmOpenAsync(settlement.id, now, ct))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                _logger.LogCritical(
                    "Sponsorship {IntentId}: the node accepted exchange {OperationId} for settlement {SettlementId}, "
                    + "which is recorded as closed. Nothing was overwritten; reconcile it by hand.",
                    intent.id, operationId, settlement.id);
                return Result<FundingCheckoutDto>.Conflict(StillChangingMessage);
            }

            settlement.status = EconomicSettlementStatus.CONFIRMED;
            settlement.azoaOperationId = operationId;
            settlement.azoaReceipt = outcome.Receipt;
            settlement.azoaReplayed = outcome.Replayed;
            settlement.azoaGrossBaseUnits = receipt?.GrossBaseUnits;
            settlement.azoaFeeBaseUnits = receipt?.FeeBaseUnits;
            settlement.azoaNetBaseUnits = receipt?.NetBaseUnits;
            settlement.submittedAt ??= now;
            settlement.confirmedAt = now;
            settlement.failureCode = null;
            settlement.failureDetail = null;
            settlement.updatedAt = now;
            settlement.version += 1;
            await _settlementRepository.UpdateAsync(settlement, ct);

            outbox.status = EconomicOutboxStatus.COMPLETED;
            outbox.dispatchedAt ??= now;
            outbox.updatedAt = now;
            await _outboxRepository.UpdateAsync(outbox, ct);

            intent.status = FundingIntentStatus.SETTLED;
            intent.azoaOperationId = operationId;
            intent.holdReference = receipt?.HoldReference;
            // The node's own release time wins when it gives one. The declared window is what
            // ArdaNova asked for, and only one of the two can be the promise a person is shown.
            intent.releaseNotBefore = receipt?.HoldReleasesAt?.UtcDateTime ?? intent.releaseNotBefore;
            intent.settledAt = now;
            intent.holdingReasonCode = null;
            intent.holdingReasonDetail = null;
            intent.updatedAt = now;
            await _intentRepository.UpdateAsync(intent, ct);

            // One sponsorship, one stake. The investment carries the intent's own id, so a second
            // promotion of the same intent cannot mint a second row even if two callers race.
            var existingInvestment = await _investmentRepository.GetByIdAsync(intent.id, ct);
            if (existingInvestment is null)
            {
                // The quote already refused a quantity no int could hold, so this cannot overflow;
                // `checked` keeps that an exception rather than a silently wrapped supply figure.
                var sponsoredUnitsToCommit = checked((int)intent.projectUnitQuantity);

                await _investmentRepository.AddAsync(BuildInvestment(intent, now), ct);
                await _treasuryReceiptRepository.AddAsync(
                    BuildTreasuryReceipt(intent, config, receipt, operationId, platformAssetId, now),
                    ct);

                // NOT a second refusal. The node has already moved the sponsor's funds by the
                // time this runs, so turning them away here would be a person who paid and owns
                // nothing - the exact failure this transaction exists to prevent. The refusal
                // lives at the quote, before any node call; what belongs here is the record.
                if (ProjectStakePartitions.DescribeSponsorDraw(config, sponsoredUnitsToCommit) is { } overdrawn)
                {
                    _logger.LogWarning(
                        "Sponsorship {IntentId} settled beyond project {ConfigId}'s declared sponsor allowance: {Detail}",
                        intent.id, config.id, overdrawn);
                }

                // The gate reads whole units, so the raise moves by the same exact reference the
                // disclosure showed - never by a figure re-derived from a rate that has since moved.
                config.fundingRaised = Money.ToDisplayDouble(
                    (decimal)config.fundingRaised + Money.FromMinorUnits(intent.usdReferenceMinorUnits));
                // The units this sponsorship promised are now committed. Leaving these where they
                // were let the sponsor allowance be drawn without limit and made every later
                // "units remaining" figure on the project overstate what was actually free.
                config.investorSupply += sponsoredUnitsToCommit;
                config.allocatedSupply += sponsoredUnitsToCommit;
                config.updatedAt = now;
                await _tokenConfigRepository.UpdateAsync(config, ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);

            // Gate 1 is the gate service's, not a second copy of it. This sponsorship may be the one
            // that clears the goal, and it has to clear inside the same transaction that recorded
            // the money that cleared it.
            await _projectGate.EvaluateGate1Async(config.id, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        return Result<FundingCheckoutDto>.Success(BuildCheckout(intent, project));
    }

    /// <summary>
    /// The node did not finish: park the row for the reconciliation loop - by compare-and-set, never a
    /// full-row write, so a worker that took the lease (or SUBMITTED it) meanwhile is never overwritten (M2).
    /// </summary>
    private async Task<Result<FundingCheckoutDto>> ParkForReconciliationAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        Project project,
        AzoaSettlementGatewayResult outcome,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var availableAt = now.Add(OutboxHandoverDelay);
        var parked = await CompareAndSetInOneTransactionAsync(
            () => _outboxLeases.TryParkUnleasedForReconciliationAsync(
                settlement.id, settlement.version, outcome.Code, outcome.Detail, availableAt, now, ct),
            (settlement, ParkedSettlementColumns),
            (outbox, ParkedOutboxColumns),
            () =>
            {
                settlement.status = EconomicSettlementStatus.AWAITING_RECONCILIATION;
                settlement.failureCode = outcome.Code;
                settlement.failureDetail = outcome.Detail;
                settlement.submittedAt ??= now;
                settlement.updatedAt = now;
                settlement.version += 1;

                outbox.status = EconomicOutboxStatus.AWAITING_RECONCILIATION;
                outbox.reconciliationRequiredAt = now;
                outbox.availableAt = availableAt;
                outbox.failureCode = outcome.Code;
                outbox.failureDetail = outcome.Detail;
                outbox.updatedAt = now;

                MarkPending(intent, outcome.Code, now);
            },
            intent,
            ct);

        // Lost to a worker: it owns the row and its outcome; the sponsorship follows it.
        return parked
            ? Result<FundingCheckoutDto>.Success(BuildCheckout(intent, project))
            : await FollowPendingAsync(intent, project, outcome.Code, ct);
    }

    /// <summary>
    /// A refusal the gateway calls safely retryable: leave it queued, bounded by the worker's ceiling - by the
    /// same compare-and-set as the park, so a worker's lease or SUBMITTED is never written over (M2).
    /// </summary>
    private async Task<Result<FundingCheckoutDto>> LeaveToOutboxAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        Project project,
        AzoaSettlementGatewayResult outcome,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var availableAt = now.Add(OutboxHandoverDelay);
        var left = await CompareAndSetInOneTransactionAsync(
            () => _outboxLeases.TryLeaveUnleasedToWorkerAsync(
                settlement.id, settlement.version, outcome.Code, outcome.Detail, availableAt, now, ct),
            (settlement, LeftSettlementColumns),
            (outbox, LeftOutboxColumns),
            () =>
            {
                settlement.failureCode = outcome.Code;
                settlement.failureDetail = outcome.Detail;
                settlement.updatedAt = now;
                settlement.version += 1;

                outbox.availableAt = availableAt;
                outbox.failureCode = outcome.Code;
                outbox.failureDetail = outcome.Detail;
                outbox.updatedAt = now;

                MarkPending(intent, outcome.Code, now);
            },
            intent,
            ct);

        return left
            ? Result<FundingCheckoutDto>.Success(BuildCheckout(intent, project))
            : await FollowPendingAsync(intent, project, outcome.Code, ct);
    }

    /// <summary>
    /// Parks a lapsed sponsorship HOLDING and cancels its settlement and outbox, in ONE transaction.
    /// The caller already holds the proof nothing was taken (AGENTS.md §Node proof). False - nothing
    /// written - when a worker holds the lease or moved the row: it may be mid-dispatch (M-5).
    /// </summary>
    private async Task<bool> TryHoldAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        string? reasonCode,
        string? reasonDetail,
        bool nothingWasSubmitted,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await CompareAndSetInOneTransactionAsync(
            () => _outboxLeases.TryCancelUnleasedAsync(
                settlement.id, settlement.version, reasonCode, reasonDetail, nothingWasSubmitted, now, ct),
            (settlement, CancelledSettlementColumns),
            (outbox, CancelledOutboxColumns),
            () =>
            {
                MirrorCancelled(settlement, outbox, reasonCode, reasonDetail, now);
                if (nothingWasSubmitted)
                    settlement.submittedAt = null;

                intent.status = FundingIntentStatus.HOLDING;
                intent.holdingReasonCode = reasonCode;
                // From the CODE, never the worker's or gateway's sentence ("remains pending" is false once CANCELLED).
                intent.holdingReasonDetail = HoldingMessage(reasonCode);
                intent.heldAt = now;
                intent.updatedAt = now;
            },
            intent,
            ct);
    }

    /// <summary>
    /// The void's (and a voided create's) only cancel: AUTHORIZED -> CANCELLED by compare-and-set,
    /// which no dispatcher can lose to, and the intent CANCELLED in the same transaction. False when
    /// it was released first.
    /// </summary>
    private async Task<bool> TryCancelUndispatchedAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox? outbox,
        DateTime now,
        CancellationToken ct)
        => await CompareAndSetInOneTransactionAsync(
            () => _outboxLeases.TryCancelUndispatchedAsync(
                settlement.id, VoidedBySponsorCode, VoidedBeforeDispatchDetail, now, ct),
            (settlement, CancelledSettlementColumns),
            (outbox, CancelledOutboxColumns),
            () =>
            {
                MirrorCancelled(settlement, outbox, VoidedBySponsorCode, VoidedBeforeDispatchDetail, now);
                MarkVoided(intent, now, now);
            },
            intent,
            ct);

    /// <summary>
    /// A store compare-and-set and the intent write that names it, committed together or not at all,
    /// so an abort between them (<paramref name="ct"/> is the request's) cannot leave DRAFT + CANCELLED.
    /// The CAS's values are mirrored onto the tracked rows AS PERSISTED, so no later save writes them again.
    /// </summary>
    private async Task<bool> CompareAndSetInOneTransactionAsync(
        Func<Task<bool>> compareAndSet,
        (EconomicSettlement Row, string[] Columns) settlement,
        (EconomicOutbox? Row, string[] Columns) outbox,
        Action mirrorOntoTrackedRows,
        FundingIntent intent,
        CancellationToken ct)
    {
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // The store sees the ambient transaction and writes inside a savepoint of it.
            if (!await compareAndSet())
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return false;
            }

            mirrorOntoTrackedRows();
            _unitOfWork.MarkPersisted(settlement.Row, settlement.Columns);
            if (outbox.Row is not null)
                _unitOfWork.MarkPersisted(outbox.Row, outbox.Columns);
            await _intentRepository.UpdateAsync(intent, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return true;
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>The intent side of a void's cancel: nothing was sent, so nothing was or will be taken.</summary>
    private static void MarkVoided(FundingIntent intent, DateTime cancelledAt, DateTime now)
    {
        intent.status = FundingIntentStatus.CANCELLED;
        intent.holdingReasonCode = VoidedBySponsorCode;
        intent.holdingReasonDetail = VoidedBeforeDispatchDetail;
        intent.cancelledAt = cancelledAt;
        intent.updatedAt = now;
    }

    /// <summary>
    /// Finishes a void whose settlement cancel landed but whose intent write did not (a pre-fix
    /// two-commit abort): the cancel was AUTHORIZED-only, so nothing was ever sent.
    /// </summary>
    private async Task RepairVoidedIntentAsync(FundingIntent intent, EconomicSettlement settlement, CancellationToken ct)
    {
        MarkVoided(intent, settlement.updatedAt, DateTime.UtcNow);
        await _intentRepository.UpdateAsync(intent, ct);
        await _unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Cancelled by the void's AUTHORIZED-only compare-and-set, which stamps this code in the same
    /// statement: proof the settlement was never released, so no send ever existed.
    /// </summary>
    private static bool IsCancelledBeforeRelease(EconomicSettlement settlement)
        => settlement.status == EconomicSettlementStatus.CANCELLED
            && string.Equals(settlement.failureCode, VoidedBySponsorCode, StringComparison.Ordinal);

    /// <summary>Copies a landed cancel onto tracked rows, so the next save repeats it rather than overwriting it.</summary>
    private static void MirrorCancelled(
        EconomicSettlement settlement,
        EconomicOutbox? outbox,
        string? failureCode,
        string? failureDetail,
        DateTime now)
    {
        settlement.status = EconomicSettlementStatus.CANCELLED;
        settlement.failureCode = failureCode;
        settlement.failureDetail = failureDetail;
        settlement.updatedAt = now;
        settlement.version += 1;

        if (outbox is null)
            return;

        outbox.status = EconomicOutboxStatus.CANCELLED;
        outbox.failureCode = failureCode;
        outbox.failureDetail = failureDetail;
        outbox.updatedAt = now;
    }

    // -- Finishing work a previous request started ---------------------------

    /// <summary>Promotes, parks or fails a pending sponsorship from what is now durably known.</summary>
    /// <remarks>
    /// The branches are the ways a node call ends. A settlement the outbox worker accepted is
    /// SUBMITTED, not CONFIRMED - the worker only knows the gateway said yes - so both count as
    /// confirmed here. A readiness code left on a still-queued settlement is the lapse gotcha 29
    /// describes; it becomes HOLDING here instead of being retried until a ceiling - but only on the
    /// node's proof that nothing landed (AGENTS.md §Node proof), never on the lease state alone.
    /// </remarks>
    private async Task AdvancePendingAsync(FundingIntent intent, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(intent.settlementId))
            return;

        var settlement = await _settlementRepository.GetByIdAsync(intent.settlementId, ct);
        if (settlement is null)
            return;

        var outbox = await _outboxRepository.FindOneAsync(item => item.settlementId == settlement.id, ct);
        if (outbox is null)
            return;

        if (IsNodeConfirmed(settlement))
        {
            await PromoteConfirmedAsync(intent, settlement, outbox, ct);
            return;
        }

        // A lapse to hold, or a settlement closed as taking nothing: both are "nothing was taken" on a
        // RELEASED settlement, which an earlier request may have sent without a lease. Only the node's
        // receipt decides them (AGENTS.md §Node proof).
        var lapsed = IsReadinessLapse(settlement.failureCode)
            && settlement.status == EconomicSettlementStatus.PENDING_DISPATCH;
        var closed = settlement.status is EconomicSettlementStatus.FAILED
            or EconomicSettlementStatus.REJECTED
            or EconomicSettlementStatus.CANCELLED;
        if (lapsed || closed)
        {
            await SettleOnNodeProofAsync(intent, settlement, outbox, closed, ct);
            return;
        }

        if (settlement.status != EconomicSettlementStatus.AWAITING_RECONCILIATION
            || intent.settlementAttemptCount >= MaximumIntentAttempts)
        {
            return;
        }

        // A reconcile is a READ of an operation that already exists. It can never create a second
        // economic effect, which is why a poll may make it and a dispatch may not.
        intent.settlementAttemptCount += 1;
        var outcome = await _settlementGateway.ReconcileAsync(BuildSettlementRequest(intent), ct);
        // A read the value-key guard refused asked the node nothing, so it spends no attempt.
        if (EconomicSettlementFailureCodes.IsValueKeyBlock(outcome.Code))
            intent.settlementAttemptCount -= 1;
        if (outcome.Outcome != AzoaSettlementGatewayOutcome.Accepted)
        {
            intent.updatedAt = DateTime.UtcNow;
            await _intentRepository.UpdateAsync(intent, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            return;
        }

        var config = await _tokenConfigRepository.GetByIdAsync(intent.projectTokenConfigId, ct);
        var project = await _projectRepository.GetByIdAsync(intent.projectId, ct);
        if (config is null || project is null)
            return;

        await CompleteAsync(intent, settlement, outbox, config, project, outcome, ct);
    }

    /// <summary>
    /// M3: a DRAFT whose request released its settlement and then lost the answer (the 30 s abort). The
    /// worker may settle it, but nothing would record the stake until the sponsor resent - so the poll and
    /// the promoter follow it here: read-only (never released, never sent), and only once the releasing
    /// request has had the handover delay to finish.
    /// </summary>
    private async Task FollowDormantReleaseAsync(FundingIntent intent, CancellationToken ct)
    {
        var settlement = await LoadSettlementAsync(intent, ct);
        if (settlement is null || settlement.status == EconomicSettlementStatus.AUTHORIZED)
            return;
        if (settlement.submittedAt is { } releasedAt && DateTime.UtcNow < releasedAt.Add(OutboxHandoverDelay))
            return;

        var outbox = await _outboxRepository.FindOneAsync(item => item.settlementId == settlement.id, ct);
        var config = await _tokenConfigRepository.GetByIdAsync(intent.projectTokenConfigId, ct);
        var project = await _projectRepository.GetByIdAsync(intent.projectId, ct);
        if (outbox is null || config is null || project is null)
            return;

        if (IsCancelledBeforeRelease(settlement))
        {
            await RepairVoidedIntentAsync(intent, settlement, ct);
            return;
        }

        if (IsNodeConfirmed(settlement))
        {
            await PromoteConfirmedAsync(intent, settlement, outbox, ct);
            return;
        }

        if (intent.settlementAttemptCount >= MaximumIntentAttempts)
        {
            await FollowPendingAsync(intent, project, settlement.failureCode, ct);
            return;
        }

        await FollowReleasedAsync(intent, settlement, outbox, config, project, ct);
    }

    /// <summary>Completes an intent whose settlement someone else already confirmed at the node.</summary>
    private async Task PromoteConfirmedAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        CancellationToken ct)
    {
        var config = await _tokenConfigRepository.GetByIdAsync(intent.projectTokenConfigId, ct);
        var project = await _projectRepository.GetByIdAsync(intent.projectId, ct);
        if (config is null || project is null)
            return;

        await CompleteAsync(
            intent,
            settlement,
            outbox,
            config,
            project,
            AzoaSettlementGatewayResult.Accepted(
                settlement.azoaOperationId!,
                settlement.azoaReceipt,
                settlement.azoaReplayed ?? false),
            ct);
    }

    // -- Node proof: "nothing was taken" only on the authority's word ------------------------

    /// <summary>How long a poll waits before asking the node again about a sponsorship it could not prove.</summary>
    private static readonly TimeSpan NodeProofReadInterval = TimeSpan.FromMinutes(1);

    /// <summary>What the node's receipt, read by idempotency key, proves about a released settlement.</summary>
    private enum NodeReceipt
    {
        /// <summary>The node holds an accepted exchange under the key: value moved.</summary>
        Landed,

        /// <summary>The node's own NOT_FOUND, read after every send had its quiet window: nothing was or can be taken.</summary>
        Absent,

        /// <summary>Anything else: a 5xx, a timeout, a non-terminal receipt, or a 404 read too early to mean anything.</summary>
        Unproven,
    }

    /// <summary>
    /// Asks THE AUTHORITY. A local label ("CANCELLED, no operation id") is not proof, because the
    /// operation id is written only after the node answers. See AGENTS.md §Node proof.
    /// </summary>
    private async Task<(NodeReceipt Verdict, AzoaSettlementGatewayResult Receipt)> ReadNodeReceiptAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox? outbox,
        CancellationToken ct)
    {
        // Judged on the rows as read BEFORE the receipt, at the instant the read STARTS: a send that starts
        // later must take a lease or move the row, which the caller's compare-and-set then loses to.
        var absenceIsBelievable = _admission.AbsenceIsBelievable(LatestSendStamp(settlement, outbox), DateTime.UtcNow);
        var receipt = await _settlementGateway.ReconcileAsync(BuildSettlementRequest(intent), ct);

        if (receipt.Outcome == AzoaSettlementGatewayOutcome.Accepted && !string.IsNullOrWhiteSpace(receipt.OperationId))
            return (NodeReceipt.Landed, receipt);

        return absenceIsBelievable
            && receipt is { Outcome: AzoaSettlementGatewayOutcome.Retry, Code: EconomicSettlementFailureCodes.ExchangeNeverLanded }
            ? (NodeReceipt.Absent, receipt)
            : (NodeReceipt.Unproven, receipt);
    }

    /// <summary>
    /// The latest durable stamp a send to the node can have started after - the release's <c>submittedAt</c>
    /// (request path) or the claim's <c>lastAttemptAt</c> (worker); each send's <c>Admit-Before</c> is that
    /// stamp + W_admit, so the later of the two bounds every admission. Null when nothing was ever sent.
    /// </summary>
    private static DateTime? LatestSendStamp(EconomicSettlement settlement, EconomicOutbox? outbox)
        => (settlement.submittedAt, outbox?.lastAttemptAt) switch
        {
            ({ } submitted, { } claimed) => submitted > claimed ? submitted : claimed,
            ({ } submitted, null) => submitted,
            (null, { } claimed) => claimed,
            _ => null,
        };

    /// <summary>
    /// Holds (a lapse) or fails (a closed settlement) a pending sponsorship only on the node's proof,
    /// completes it when the node says the exchange landed, and otherwise leaves it following the worker.
    /// </summary>
    private async Task SettleOnNodeProofAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        bool closed,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        // Read scheduling only: inside the window a read is not worth making; past it the read can still find
        // an exchange that LANDED, while its NOT_FOUND counts only under the strict rule in ReadNodeReceiptAsync.
        if (!_admission.ProofWindowHasPassed(LatestSendStamp(settlement, outbox), now)
            || now < intent.updatedAt.Add(NodeProofReadInterval))
        {
            return;
        }

        var (verdict, receipt) = await ReadNodeReceiptAsync(intent, settlement, outbox, ct);
        if (verdict == NodeReceipt.Landed)
        {
            var config = await _tokenConfigRepository.GetByIdAsync(intent.projectTokenConfigId, ct);
            var project = await _projectRepository.GetByIdAsync(intent.projectId, ct);
            if (config is not null
                && project is not null
                && (await CompleteAsync(intent, settlement, outbox, config, project, receipt, ct)).IsSuccess)
            {
                return;
            }
        }
        else if (verdict == NodeReceipt.Absent && closed)
        {
            await FailAsync(intent, settlement, ct);
            return;
        }
        else if (verdict == NodeReceipt.Absent
            && await TryHoldAsync(
                intent, settlement, outbox, settlement.failureCode, settlement.failureDetail, nothingWasSubmitted: false, ct))
        {
            return;
        }

        // Unproven, or a hold that lost to a worker's lease: keep following it, and wait before asking again.
        intent.updatedAt = now;
        await _intentRepository.UpdateAsync(intent, ct);
        await _unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>Fails a sponsorship the node proved untaken; the sponsor reads consumer copy, never the worker's operator text.</summary>
    private async Task FailAsync(FundingIntent intent, EconomicSettlement settlement, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        intent.status = FundingIntentStatus.FAILED;
        intent.holdingReasonCode = settlement.failureCode;
        intent.holdingReasonDetail = "This sponsorship could not be completed, and nothing was taken.";
        intent.updatedAt = now;
        await _intentRepository.UpdateAsync(intent, ct);
        await _unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>Replays an idempotent request against the intent it already created.</summary>
    private async Task<Result<FundingCheckoutDto>> ReplayAsync(
        FundingIntent intent,
        CreateFundingIntentDto request,
        long requestedBaseUnits,
        string actorId,
        CancellationToken ct)
    {
        // The key covers the REQUEST, so the request is what has to match. The quote may differ on a
        // later call because the rate moved; that is not the caller sending different terms.
        if (!string.Equals(intent.funderUserId, actorId, StringComparison.Ordinal)
            || !string.Equals(intent.projectTokenConfigId, request.ProjectTokenConfigId, StringComparison.Ordinal)
            || intent.requestedPlatformBaseUnits != requestedBaseUnits
            || !string.Equals(intent.disclosureVersion, request.DisclosureVersion, StringComparison.Ordinal))
        {
            // This request was never admitted under the key: a different sponsorship owns it.
            return Result<FundingCheckoutDto>.Conflict("That key was already used for a different sponsorship")
                .WithCode(UpstreamFailureCodes.RequestKeyInUse);
        }

        var project = await _projectRepository.GetByIdAsync(intent.projectId, ct);
        if (project is null)
            return Result<FundingCheckoutDto>.NotFound("Project not found");

        switch (intent.status)
        {
            case FundingIntentStatus.SETTLED:
                return Result<FundingCheckoutDto>.Success(BuildCheckout(intent, project));

            case FundingIntentStatus.SETTLEMENT_PENDING:
                await AdvancePendingAsync(intent, ct);
                return intent.status == FundingIntentStatus.HOLDING
                    ? Finished(intent.holdingReasonDetail!)
                    : Result<FundingCheckoutDto>.Success(BuildCheckout(intent, project));

            case FundingIntentStatus.DRAFT:
                return await ResumeDraftAsync(intent, project, ct);

            case FundingIntentStatus.HOLDING:
                return Finished(intent.holdingReasonDetail ?? HoldingMessage(null));

            // Only a void writes CANCELLED, and it does so only on a settlement nothing dispatched.
            case FundingIntentStatus.CANCELLED:
                return RequestVoided();

            default:
                return Finished(intent.holdingReasonDetail ?? "This sponsorship is closed and nothing was taken.");
        }
    }

    /// <summary>
    /// A 409 for an intent that reached a state nothing will move it out of, labelled with the node's
    /// own <see cref="UpstreamFailureCodes.IntentFinished"/>. The caller does NOT release on it; it asks
    /// the void route, which knows whether that final state took anything.
    /// </summary>
    private static Result<FundingCheckoutDto> Finished(string message)
        => Result<FundingCheckoutDto>.Conflict(message).WithCode(UpstreamFailureCodes.IntentFinished);

    /// <summary>The final 409 for a voided key: nothing was, or ever will be, taken under it.</summary>
    private static Result<FundingCheckoutDto> RequestVoided()
        => Result<FundingCheckoutDto>.Conflict(RequestVoidedMessage).WithCode(UpstreamFailureCodes.RequestVoided);

    /// <summary>Finishes an intent that was committed but never reached the node.</summary>
    private async Task<Result<FundingCheckoutDto>> ResumeDraftAsync(
        FundingIntent intent,
        Project project,
        CancellationToken ct)
    {
        var settlement = string.IsNullOrWhiteSpace(intent.settlementId)
            ? null
            : await _settlementRepository.GetByIdAsync(intent.settlementId, ct);
        var outbox = settlement is null
            ? null
            : await _outboxRepository.FindOneAsync(item => item.settlementId == settlement.id, ct);
        var config = await _tokenConfigRepository.GetByIdAsync(intent.projectTokenConfigId, ct);
        if (settlement is null || outbox is null || config is null)
            return Result<FundingCheckoutDto>.Conflict("This sponsorship has no settlement to complete.");
        if (intent.settlementAttemptCount >= MaximumIntentAttempts)
            return Result<FundingCheckoutDto>.Conflict(StillChangingMessage);

        // Never released (the request that created it stopped before sending): it is released here,
        // through the same tombstone check and compare-and-set a fresh create goes through. Nothing
        // but an AUTHORIZED settlement is ever released or sent from this path.
        if (settlement.status == EconomicSettlementStatus.AUTHORIZED)
            return await ReleaseAndDispatchAsync(intent, settlement, outbox, config, project, ct);

        // A void's cancel landed but its intent write did not: repair it, and the key stays dead.
        if (IsCancelledBeforeRelease(settlement))
        {
            await RepairVoidedIntentAsync(intent, settlement, ct);
            return RequestVoided();
        }

        if (IsNodeConfirmed(settlement))
        {
            await PromoteConfirmedAsync(intent, settlement, outbox, ct);
            return intent.status == FundingIntentStatus.SETTLED
                ? Result<FundingCheckoutDto>.Success(BuildCheckout(intent, project))
                : Result<FundingCheckoutDto>.Conflict(StillChangingMessage);
        }

        return await FollowReleasedAsync(intent, settlement, outbox, config, project, ct);
    }

    /// <summary>
    /// A settlement an earlier request released and then lost the answer for: that send may have
    /// landed, and it took no lease, so the node decides. Landed completes the sponsorship; anything
    /// else is handed to the leased outbox worker (which re-sends under the same key), never re-sent here.
    /// </summary>
    private async Task<Result<FundingCheckoutDto>> FollowReleasedAsync(
        FundingIntent intent,
        EconomicSettlement settlement,
        EconomicOutbox outbox,
        ProjectTokenConfig config,
        Project project,
        CancellationToken ct)
    {
        intent.settlementAttemptCount += 1;
        var (verdict, receipt) = await ReadNodeReceiptAsync(intent, settlement, outbox, ct);
        if (EconomicSettlementFailureCodes.IsValueKeyBlock(receipt.Code))
            intent.settlementAttemptCount -= 1;
        return verdict == NodeReceipt.Landed
            ? await CompleteAsync(intent, settlement, outbox, config, project, receipt, ct)
            : await FollowPendingAsync(intent, project, receipt.Code, ct);
    }

    // -- Voiding a request key ------------------------------------------------

    /// <summary>
    /// Decides one admitted sponsorship for a void; null when a compare-and-set was lost and the row
    /// must be re-read. Voided only where nothing was, or can be, taken.
    /// </summary>
    private async Task<Result<FundingIntentVoidDto>?> DecideVoidAsync(FundingIntent intent, CancellationToken ct)
    {
        // The same bounded, read-only advance a status poll makes, so the decision is on fresh state.
        if (intent.status == FundingIntentStatus.SETTLEMENT_PENDING)
            await AdvancePendingAsync(intent, ct);

        switch (intent.status)
        {
            case FundingIntentStatus.CANCELLED:
                return VoidAnswer(FundingIntentVoidOutcomes.Voided, intent.id);

            case FundingIntentStatus.DRAFT:
            {
                var settlement = await LoadSettlementAsync(intent, ct);
                if (settlement is { status: EconomicSettlementStatus.AUTHORIZED })
                {
                    return await TryCancelUndispatchedAsync(intent, settlement, outbox: null, DateTime.UtcNow, ct)
                        ? VoidAnswer(FundingIntentVoidOutcomes.Voided, intent.id)
                        : null;
                }

                // An earlier void's cancel whose intent write was lost: it never left AUTHORIZED, so it is dead.
                if (settlement is not null && IsCancelledBeforeRelease(settlement))
                {
                    await RepairVoidedIntentAsync(intent, settlement, ct);
                    return VoidAnswer(FundingIntentVoidOutcomes.Voided, intent.id);
                }

                // Released for dispatch: the request that released it may be asking the node right now.
                return Revealed(intent);
            }

            case FundingIntentStatus.HOLDING:
            case FundingIntentStatus.FAILED:
            case FundingIntentStatus.REJECTED:
                return await DecideRecordedAsNothingTakenAsync(intent, ct);

            default:
                // SETTLED, or still SETTLEMENT_PENDING after the advance: value moved or may yet.
                return Revealed(intent);
        }
    }

    /// <summary>
    /// A terminal intent RECORDED as taking nothing. The record is a label, so it is voided only when
    /// its settlement is closed with no node operation AND it either never left AUTHORIZED or the node
    /// itself answers NOT_FOUND after every send's quiet window. Anything else is revealed.
    /// </summary>
    private async Task<Result<FundingIntentVoidDto>> DecideRecordedAsNothingTakenAsync(
        FundingIntent intent,
        CancellationToken ct)
    {
        var settlement = await LoadSettlementAsync(intent, ct);
        if (settlement is not
            {
                azoaOperationId: null,
                status: EconomicSettlementStatus.CANCELLED
                    or EconomicSettlementStatus.FAILED
                    or EconomicSettlementStatus.REJECTED,
            })
        {
            return Revealed(intent);
        }

        if (IsCancelledBeforeRelease(settlement))
            return VoidAnswer(FundingIntentVoidOutcomes.Voided, intent.id);

        var outbox = await _outboxRepository.FindOneAsync(item => item.settlementId == settlement.id, ct);
        var (verdict, receipt) = await ReadNodeReceiptAsync(intent, settlement, outbox, ct);
        if (verdict == NodeReceipt.Landed)
        {
            _logger.LogCritical(
                "Sponsorship {IntentId} is recorded as taking nothing, but the node holds accepted exchange "
                + "{OperationId} under its key. It was revealed, not voided; reconcile it by hand.",
                intent.id, receipt.OperationId);
        }

        return verdict == NodeReceipt.Absent
            ? VoidAnswer(FundingIntentVoidOutcomes.Voided, intent.id)
            : Revealed(intent);
    }

    private Task<FundingIntent?> FindIntentAsync(string actorId, string idempotencyKey, CancellationToken ct)
        => _intentRepository.FindOneAsync(
            intent => intent.funderUserId == actorId && intent.idempotencyKey == idempotencyKey,
            ct);

    private async Task<EconomicSettlement?> LoadSettlementAsync(FundingIntent intent, CancellationToken ct)
        => string.IsNullOrWhiteSpace(intent.settlementId)
            ? null
            : await _settlementRepository.GetByIdAsync(intent.settlementId, ct);

    private async Task<bool> IsVoidedKeyAsync(string actorId, string idempotencyKey, CancellationToken ct)
        => await _voidRepository.FindOneAsync(
            tombstone => tombstone.funderUserId == actorId && tombstone.idempotencyKey == idempotencyKey,
            ct) is not null;

    /// <summary>Writes the key's tombstone; a second void of the same key finds it already there.</summary>
    private async Task AddTombstoneAsync(string actorId, string idempotencyKey, CancellationToken ct)
    {
        try
        {
            await _voidRepository.AddAsync(
                new FundingIntentVoid
                {
                    id = Guid.NewGuid().ToString("D"),
                    funderUserId = actorId,
                    idempotencyKey = idempotencyKey,
                    createdAt = DateTime.UtcNow,
                },
                ct);
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateException failure) when (IsUniquenessViolation(failure))
        {
            _unitOfWork.ClearTrackedChanges();
        }
    }

    private static Result<FundingIntentVoidDto> VoidAnswer(string outcome, string? intentId)
        => Result<FundingIntentVoidDto>.Success(new FundingIntentVoidDto { Outcome = outcome, IntentId = intentId });

    private static Result<FundingIntentVoidDto> Revealed(FundingIntent intent)
        => Result<FundingIntentVoidDto>.Success(new FundingIntentVoidDto
        {
            Outcome = FundingIntentVoidOutcomes.Revealed,
            IntentId = intent.id,
            Intent = ToStatus(intent),
        });

    // -- Rows the confirmed exchange produces --------------------------------

    private static EconomicSettlement BuildExchangeSettlement(FundingIntent intent)
        => new()
        {
            id = Guid.NewGuid().ToString("D"),
            kind = EconomicSettlementKind.EXCHANGE,
            // Authorized, NOT yet dispatchable: the outbox worker only takes PENDING_DISPATCH, so
            // until the request releases it a void can still cancel it outright.
            status = EconomicSettlementStatus.AUTHORIZED,
            idempotencyKey = intent.exchangeIdempotencyKey!,
            beneficiaryUserId = intent.funderUserId,
            authorizedByUserId = intent.funderUserId,
            projectId = intent.projectId,
            assetCode = intent.projectUnitAssetCode,
            amount = intent.projectUnitQuantity,
            scale = intent.projectUnitScale,
            termsSnapshot = intent.termsSnapshot,
            version = 1,
            authorizedAt = intent.createdAt,
            createdAt = intent.createdAt,
            updatedAt = intent.createdAt,
        };

    private static EconomicOutbox BuildOutbox(string settlementId, DateTime now)
        => new()
        {
            id = Guid.NewGuid().ToString("D"),
            settlementId = settlementId,
            status = EconomicOutboxStatus.PENDING,
            payloadVersion = 1,
            attemptCount = 0,
            availableAt = now.Add(OutboxHandoverDelay),
            createdAt = now,
            updatedAt = now,
        };

    private static ProjectInvestment BuildInvestment(FundingIntent intent, DateTime now)
        => new()
        {
            // The intent's own id: one sponsorship can only ever produce one stake, and the primary
            // key is what enforces that rather than a check the promotion path could forget.
            id = intent.id,
            projectTokenConfigId = intent.projectTokenConfigId,
            userId = intent.funderUserId,
            usdAmount = Money.ToDisplayDouble(Money.FromMinorUnits(intent.usdReferenceMinorUnits)),
            tokenAmount = checked((int)intent.projectUnitQuantity),
            investedAt = now,
            protectionEligible = true,
            protectionPaidOut = false,
            // The one writer of this column. ProjectLedgerService and ProjectTokensController read
            // it to decide whether a sponsor is named; before this nothing set it, so every row was
            // permanently false and the choice offered on the invest page was decorative.
            showBackerName = ReadDisplayNameConsent(intent),
        };

    /// <summary>A receipt for the credit the exchange already made to the project's node-side treasury.</summary>
    /// <remarks>
    /// It attests; it does not compute. No bucket split runs here and no balance is invented - the
    /// project's balance of record is its treasury account on the node, so
    /// <c>balanceAfterMinorUnits</c> stays null. <c>amountMinorUnits</c> is the currency reference
    /// the disclosure showed, in exact cents, which is also the figure the funding gate counts; the
    /// platform units actually credited are named in the description and counted on the settlement.
    /// </remarks>
    private static PlatformTreasuryTransaction BuildTreasuryReceipt(
        FundingIntent intent,
        ProjectTokenConfig config,
        EconomicSettlementReceipt? receipt,
        string operationId,
        string? platformAssetId,
        DateTime now)
        => new()
        {
            id = Guid.NewGuid().ToString("D"),
            type = PlatformTreasuryTransactionType.FUNDING_INFLOW,
            amountMinorUnits = intent.usdReferenceMinorUnits,
            amount = Money.ToDisplayDouble(Money.FromMinorUnits(intent.usdReferenceMinorUnits)),
            balanceAfter = 0,
            balanceAfterMinorUnits = null,
            toBucket = "project-treasury",
            relatedProjectId = intent.projectId,
            description =
                $"Sponsorship credit of {WholeUnits(intent.platformAmountBaseUnits, intent.platformScale)} "
                + $"{intent.platformAssetCode} to project {intent.projectId} for "
                + $"{intent.projectUnitQuantity} {intent.projectUnitAssetCode}",
            azoaOperationId = operationId,
            azoaIdempotencyKey = intent.exchangeIdempotencyKey,
            azoaReceiptReference = receipt?.ReceiptReference,
            chainAssetId = platformAssetId,
            projectTreasuryAddress = config.treasuryAddress,
            createdAt = now,
        };

    /// <summary>The platform asset the treasury credit was counted in; null until genesis has run.</summary>
    private async Task<string?> ResolvePlatformAssetIdAsync(CancellationToken ct)
    {
        var treasuries = await _treasuryRepository.GetAllAsync(ct);
        return treasuries.FirstOrDefault()?.ardaAssetId;
    }

    private static AzoaSettlementRequest BuildSettlementRequest(FundingIntent intent)
    {
        if (!FixedScaleAmount.TryFromPositiveDecimal(
                intent.projectUnitQuantity,
                intent.projectUnitScale,
                out var amount))
        {
            throw new InvalidOperationException(
                "A durable sponsorship carries a project-unit quantity the node cannot express.");
        }

        return new AzoaSettlementRequest(
            intent.settlementId!,
            intent.exchangeIdempotencyKey!,
            intent.funderUserId,
            intent.projectUnitAssetCode,
            amount,
            intent.termsSnapshot);
    }

    // -- Snapshots, projections and small conversions ------------------------

    /// <summary>The exchange terms the node is asked to honour, written once and never edited.</summary>
    private static string CreateTermsSnapshot(
        FundingIntent intent,
        ProjectTokenConfig config,
        SponsorshipQuote quote,
        DeclaredProjectUnitRate rate,
        DateTime releaseNotBefore)
        => JsonSerializer.Serialize(new
        {
            schemaVersion = TermsSchemaVersion,
            settlementLeg = ProjectUnitLeg,
            chainType = config.assetChain,
            isBuy = true,
            projectReference = config.treasuryReference,
            projectAssetId = config.assetId,
            reservePartition = ProjectTokenService.InvestorPartitionName,
            platformAssetCode = intent.platformAssetCode,
            platformAmountBaseUnits = quote.PlatformBaseUnits.ToString(CultureInfo.InvariantCulture),
            projectUnitAssetCode = intent.projectUnitAssetCode,
            projectUnitAmountBaseUnits = quote.ProjectUnitBaseUnits,
            projectUnitQuantity = quote.Quantity,
            releaseNotBefore = new DateTimeOffset(releaseNotBefore, TimeSpan.Zero),
            purpose = ExchangePurpose,
            previewOnly = false,
            usdReferenceMinorUnits = quote.UsdReferenceMinorUnits.ToString(CultureInfo.InvariantCulture),
            disclosureVersion = intent.disclosureVersion,
            declaredRate = new
            {
                projectTokenConfigId = rate.ProjectTokenConfigId,
                ardaPerWholeProjectUnit = rate.ArdaPerWholeProjectUnit,
                usdMajorUnitsPerWholeProjectUnit = rate.UsdMajorUnitsPerWholeProjectUnit,
                projectUnitDecimals = rate.ProjectUnitDecimals,
                source = rate.Source,
                declaredAt = rate.DeclaredAt,
                version = rate.Version,
            },
        });

    /// <summary>What made this sponsorship eligible, plus the one choice its sponsor made about it.</summary>
    private static string CreateEligibilitySnapshot(
        Project project,
        ProjectTokenConfig config,
        bool displayNameConsent)
        => JsonSerializer.Serialize(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["schemaVersion"] = TermsSchemaVersion,
            ["projectId"] = project.id,
            ["projectStatus"] = project.status.ToString(),
            ["commerceEnabled"] = project.commerceEnabled,
            ["projectTokenConfigId"] = config.id,
            ["gateStatus"] = config.gateStatus.ToString(),
            ["assetId"] = config.assetId,
            ["treasuryAddress"] = config.treasuryAddress,
            [SponsorChoicesProperty] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [DisplayNameConsentProperty] = displayNameConsent,
            },
        });

    /// <summary>
    /// The sponsor's naming choice, read back off their own intent. Anything that is not a literal
    /// <c>true</c> - an absent key, an intent written before the choice existed, an unparseable
    /// snapshot - is no consent, so the direction of failure is always "stay unnamed".
    /// </summary>
    private static bool ReadDisplayNameConsent(FundingIntent intent)
    {
        if (string.IsNullOrWhiteSpace(intent.eligibilitySnapshot))
            return false;

        try
        {
            using var snapshot = JsonDocument.Parse(intent.eligibilitySnapshot);
            return snapshot.RootElement.ValueKind == JsonValueKind.Object
                && snapshot.RootElement.TryGetProperty(SponsorChoicesProperty, out var choices)
                && choices.ValueKind == JsonValueKind.Object
                && choices.TryGetProperty(DisplayNameConsentProperty, out var consent)
                && consent.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Where the sponsor watches their sponsorship finish. No provider redirect exists any more.</summary>
    private static FundingCheckoutDto BuildCheckout(FundingIntent intent, Project project)
        => new()
        {
            IntentId = intent.id,
            CheckoutUrl = $"/projects/{project.slug}/invest/success?intent={intent.id}",
        };

    private static FundingIntentStatusDto ToStatus(FundingIntent intent)
        => new()
        {
            IntentId = intent.id,
            ProjectTokenConfigId = intent.projectTokenConfigId,
            // The DTO still carries the card rail's field names; the values are the exchange's - the
            // platform unit spent, and the moment the node confirmed it.
            CurrencyCode = intent.platformAssetCode,
            Amount = WholeUnits(intent.platformAmountBaseUnits, intent.platformScale),
            Status = intent.status.ToString(),
            PaymentVerifiedAt = intent.settledAt,
            // The server's own promise, and the server's own reason. Without these the success page
            // had to guess a hold window from a hard-coded 30 days, and could not repeat a refusal
            // in the words this service had already written onto the row.
            ReleaseNotBefore = intent.releaseNotBefore,
            HoldingReasonDetail = intent.holdingReasonDetail,
        };

    private static bool IsNodeConfirmed(EconomicSettlement settlement)
        => !string.IsNullOrWhiteSpace(settlement.azoaOperationId)
            && settlement.status is EconomicSettlementStatus.SUBMITTED or EconomicSettlementStatus.CONFIRMED;

    /// <summary>
    /// Whether a refusal means a person's account readiness lapsed between the click and the
    /// confirmation. Those are the ONLY refusals that park a sponsorship instead of failing it,
    /// because nothing was taken and the sponsor's balance is untouched.
    /// </summary>
    /// <remarks>
    /// Deliberately delegated to <see cref="EconomicSettlementReadinessCodes"/> rather than kept
    /// as a second copy of the same four strings: the dispatcher WRITES these codes onto the
    /// settlement row and this reads them back off it, so a rename in one place and not the other
    /// silently drops sponsorships out of HOLDING and fails them instead.
    /// </remarks>
    private static bool IsReadinessLapse(string? code)
        => EconomicSettlementReadinessCodes.IsReadinessLapse(code);

    /// <summary>
    /// What a sponsor reads once a hold CANCELLED the settlement: keyed on the readiness CODE, never built from
    /// the worker's or gateway's sentence, which may say "remains pending" or "stays reserved" (L2).
    /// </summary>
    private static string HoldingMessage(string? reasonCode)
        => reasonCode switch
        {
            EconomicSettlementReadinessCodes.BeneficiaryNotReady
                => "This sponsorship was not completed because your account setup is unfinished. Nothing was taken.",
            EconomicSettlementReadinessCodes.BeneficiaryUnconfirmed
                => "This sponsorship was not completed because we could not confirm your account setup. Nothing was taken.",
            EconomicSettlementReadinessCodes.ProjectOwnerNotReady
                => "This sponsorship was not completed because the project owner has not finished account setup. Nothing was taken.",
            EconomicSettlementReadinessCodes.ProjectOwnerUnavailable
                => "This sponsorship was not completed because we could not verify the project owner. Nothing was taken.",
            _ => "This sponsorship is on hold until account setup is complete. Nothing was taken.",
        };

    /// <summary>Propagates a typed failure across result payload types without inventing a status.</summary>
    private static Result<TOut> Propagate<TIn, TOut>(Result<TIn> source)
        => (source.Type switch
        {
            ResultType.NotFound => Result<TOut>.NotFound(source.Error!),
            ResultType.ValidationError => Result<TOut>.ValidationError(source.Error!),
            ResultType.Conflict => Result<TOut>.Conflict(source.Error!),
            ResultType.Forbidden => Result<TOut>.Forbidden(source.Error!),
            ResultType.Unauthorized => Result<TOut>.Unauthorized(source.Error!),
            ResultType.BadRequest => Result<TOut>.BadRequest(source.Error!),
            _ => Result<TOut>.Failure(source.Error ?? "The request could not be completed"),
        }).WithCode(source.Code);

    /// <summary>Parses a person-facing amount of the platform unit into exact base units.</summary>
    private static bool TryParsePlatformAmount(string? value, out long baseUnits)
    {
        baseUnits = 0;
        return TryParseExact(value, out var parsed)
            && parsed > 0
            && Money.TryToMinorUnits(parsed, out baseUnits)
            && baseUnits > 0;
    }

    private static bool TryParseExact(string? value, out decimal parsed)
        => decimal.TryParse(
            value,
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out parsed);

    /// <summary>Minor units, rounding UP. The platform never under-charges for units it issued.</summary>
    private static bool TryToMinorUnitsCeiling(decimal wholeUnits, out long minorUnits)
    {
        minorUnits = 0;
        if (wholeUnits < 0 || wholeUnits > long.MaxValue / Money.MinorUnitsPerWholeUnit)
            return false;

        minorUnits = (long)decimal.Ceiling(wholeUnits * Money.MinorUnitsPerWholeUnit);
        return true;
    }

    /// <summary>Exact whole-unit text for a base-unit count. Display only; never an input.</summary>
    private static string WholeUnits(long baseUnits, int scale)
    {
        var divisor = 1m;
        for (var index = 0; index < scale; index++)
            divisor *= 10m;

        return (baseUnits / divisor).ToString(
            "F" + scale.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
    }

    private static string Hash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
