using System.Globalization;
using ArdaNova.Application.Common;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using MapsterMapper;
using Microsoft.Extensions.Configuration;

namespace ArdaNova.Application.Services.Implementations;

/// <summary>
/// Projects a treasury status as what it is: a POLICY VIEW over one balance, plus whether a
/// chain read actually backed it.
/// </summary>
/// <remarks>
/// The three buckets are null unless a chain read produced them. A null cannot be rendered as
/// "$0.00", so nobody can mistake an unavailable read for an empty treasury - which is exactly
/// how a database number came to look like money in the first place.
/// </remarks>
public static class TreasuryPolicyView
{
    /// <summary>Reason stamped when the caller's route has no project to read a treasury for.</summary>
    public const string NoChainReadOnThisRoute =
        "This status is the platform's policy configuration only. A project's balance of record "
        + "is its treasury account on the node; ask for that project's treasury to see it.";

    /// <summary>Reason stamped when no node read-model is wired at all.</summary>
    public const string NoChainReadConfigured =
        "No treasury balance read is wired to the node, so no balance is reported. Unblocked by "
        + "an API-key-reachable project-treasury read on AZOA (W3.7 exposes only an operator route).";

    /// <summary>Strips every bucket balance and says why, leaving the policy percentages intact.</summary>
    public static TreasuryStatusDto WithoutChainBalance(TreasuryStatusDto dto, string reason) =>
        dto with
        {
            IndexFundBalance = null,
            LiquidReserveBalance = null,
            OperationsBalance = null,
            IsChainBacked = false,
            ChainBalanceMinorUnits = null,
            TreasuryAddress = null,
            BalanceObservedAt = null,
            BalanceUnavailableReason = reason,
        };

    /// <summary>
    /// Presents the three buckets as what they now are: a POLICY VIEW of the one balance the
    /// node reported for this project's treasury account.
    /// </summary>
    /// <remarks>
    /// Cents are assigned exactly and the rounding remainder goes to operations, so the three
    /// views always sum back to the observed balance. A negative balance is impossible on a
    /// chain read, so it is reported as unavailable rather than split into negative buckets.
    /// <para>
    /// The ACCOUNT the balance was read from never travels with it. No overload here accepts
    /// an address, so a caller cannot re-attach one: a sponsor is owed the amount, not the
    /// rail (OI-89). An operator who needs the account reads it from an Operator-policy route.
    /// </para>
    /// </remarks>
    public static TreasuryStatusDto WithChainBalance(
        TreasuryStatusDto dto,
        long chainBalanceMinorUnits,
        DateTimeOffset observedAt)
    {
        if (chainBalanceMinorUnits < 0)
            return WithoutChainBalance(dto, NoChainReadConfigured);

        var balance = Money.FromMinorUnits(chainBalanceMinorUnits);
        Money.TryToMinorUnitsFloor(balance * (decimal)dto.IndexFundAllocationPct, out var indexMinorUnits);
        Money.TryToMinorUnitsFloor(balance * (decimal)dto.LiquidReserveAllocationPct, out var liquidMinorUnits);
        var operationsMinorUnits = chainBalanceMinorUnits - indexMinorUnits - liquidMinorUnits;

        return dto with
        {
            IndexFundBalance = Money.FromMinorUnits(indexMinorUnits),
            LiquidReserveBalance = Money.FromMinorUnits(liquidMinorUnits),
            OperationsBalance = Money.FromMinorUnits(operationsMinorUnits),
            IsChainBacked = true,
            ChainBalanceMinorUnits = chainBalanceMinorUnits,
            TreasuryAddress = null,
            BalanceObservedAt = observedAt,
            BalanceUnavailableReason = null,
        };
    }
}

/// <summary>What a project can pay for its own units right now, and on what terms.</summary>
/// <remarks>
/// Every figure here is a READ of the project's treasury account on the node plus the rate
/// ArdaNova declares. Nothing is a stored balance, and a figure that could not be read is null
/// with <see cref="UnavailableReason"/> set - never a zero that reads as "no funds".
/// <para>
/// Amounts and dates ONLY. There is no address field and no rail fact on this record, because
/// a sponsor asking what a project would pay for their units must never be handed the node
/// account it would pay from, nor told which technology moved it (OI-89).
/// </para>
/// </remarks>
/// <param name="TreasuryFundsMinorUnits">
/// What the project's treasury holds of the platform unit, in minor units. ARDA carries two
/// decimals, so its base units and its minor units are the same number.
/// </param>
/// <param name="MaxWholeUnitsFillableNow">Whole project units those funds could buy back at the declared rate.</param>
/// <param name="TreasuryFundsVisible">
/// Whether this reader is being shown the project's treasury position at all. False for a
/// non-member, whose answer is the declared terms and nothing read from the treasury.
/// </param>
/// <param name="FundsHiddenNote">Why the funds line is missing, when it is. Null when the reader may see it.</param>
/// <param name="Disclosure">The sentence a seller is shown before they commit. Plain words, no market terms.</param>
public sealed record ProjectBuyBackFigures(
    string ProjectId,
    long? TreasuryFundsMinorUnits,
    DateTimeOffset? ObservedAt,
    bool TreasuryFundsVisible,
    string? FundsHiddenNote,
    string? ArdaPerWholeProjectUnit,
    string? UsdMajorUnitsPerWholeProjectUnit,
    int ProjectUnitDecimals,
    long? MaxWholeUnitsFillableNow,
    string? RateSource,
    DateTimeOffset? RateDeclaredAt,
    string Disclosure,
    string? UnavailableReason);

/// <summary>The sentences a seller is shown. Constants so the wording cannot drift per caller.</summary>
public static class BuyBackDisclosures
{
    /// <summary>The whole promise, in one sentence a non-financial person can hold.</summary>
    public const string FilledFromProjectFunds =
        "Sell requests are filled from this project's own funds. When those funds are short, "
        + "your request is recorded and filled in turn.";

    /// <summary>Stamped when the project has no treasury account on the node yet.</summary>
    public const string NoTreasuryYet =
        "This project cannot buy units back yet: it has no funds account of its own.";

    /// <summary>Stamped when the platform unit has not been configured.</summary>
    public const string NoPlatformUnit =
        "This platform has no funds unit configured, so no buy-back figure can be quoted.";

    /// <summary>Why a non-member is quoted the terms without the project's own funds line.</summary>
    public const string FundsHiddenFromNonMembers =
        "What this project currently holds is shown to the people working on it. The price "
        + "and the promise above are the terms anyone is offered.";

    /// <summary>Stamped for a non-member when no price is declared. Carries no internal detail.</summary>
    public const string NoDeclaredPrice =
        "This project has not declared a price for its units yet.";

    /// <summary>
    /// Stamped when the ports that decide who is asking are not wired, so the audience cannot
    /// be established. The read REFUSES rather than falling through to the wider answer.
    /// </summary>
    public const string ScopeUndecidable =
        "Buy-back figures cannot be answered on this deployment: the project-membership check "
        + "they are scoped by is not wired, and an unscoped answer would publish one project's "
        + "position to anyone signed in.";
}

/// <summary>
/// The project-scoped treasury reads: the balance of record, and what a buy-back would pay.
/// </summary>
/// <remarks>
/// A separate port rather than more members on <c>ITreasuryService</c>, whose interface file
/// belongs to another wave item. <c>TreasuryService</c> implements both, so the existing
/// <c>AddScoped&lt;ITreasuryService, TreasuryService&gt;</c> registration already produces an
/// instance that satisfies this port too.
/// </remarks>
public interface IProjectBuyBackReadModel
{
    /// <summary>The platform's policy split, applied to the balance the node reports for one project.</summary>
    Task<Result<TreasuryStatusDto>> GetProjectStatusAsync(string projectId, CancellationToken ct = default);

    /// <summary>The declared figures the node's buy-back policy is asked to honour for one project.</summary>
    /// <remarks>
    /// <paramref name="viewer"/> is REQUIRED by the signature, not optional, so no caller can
    /// reach these figures without naming who is asking. Membership branches the payload the
    /// way the money page does; a project this viewer may not see answers NotFound.
    /// </remarks>
    Task<Result<ProjectBuyBackFigures>> GetBuyBackFiguresAsync(
        string projectId,
        ProjectViewer viewer,
        CancellationToken ct = default);
}

/// <summary>
/// The treasury READ-MODEL and its receipts. ArdaNova records what moved; the node holds it.
/// </summary>
/// <remarks>
/// Every row this service writes is a receipt (<c>PlatformTreasuryTransaction</c>), carrying an
/// exact minor-unit amount and, where one exists, the AZOA operation it attests to. The bucket
/// balances persisted on <c>PlatformTreasury</c> remain the ARDA backing inputs the rate is
/// derived from; they are NOT a project's money, and <see cref="GetStatusAsync"/> refuses to
/// present them as a chain balance.
/// <para>
/// <see cref="ReconcileAsync"/> is the control: it compares ArdaNova's receipts against the
/// node's treasury balance and FAILS when it cannot read the node, because a reconciliation
/// that reconciled nothing must never report success.
/// </para>
/// </remarks>
/// <summary>Machine-readable reasons a reconcile did not stamp; the controller surfaces them as <c>reason</c>.</summary>
public static class ReconcileReasons
{
    public const string Drift = "drift";
    public const string CannotVerify = "cannot_verify";
    public const string NodeUnavailable = "node_unavailable";
}

public class TreasuryService : ITreasuryService, IProjectBuyBackReadModel, IPlatformUnitSyncService
{
    private readonly IRepository<PlatformTreasury> _treasuryRepository;
    private readonly IRepository<PlatformTreasuryTransaction> _transactionRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly IAzoaProjectTreasuryReadModel? _projectTreasuryReadModel;
    private readonly IRepository<ProjectTokenConfig>? _projectTokenConfigRepository;
    private readonly IRepository<FundingIntent>? _fundingIntentRepository;
    private readonly bool _manualLedgerEnabled;
    private readonly IProjectUnitRateSource? _projectUnitRateSource;
    private readonly IProjectVisibility? _projectVisibility;
    private readonly IHierarchyAuthorizationService? _hierarchyAuthorization;
    private readonly IAzoaPlatformUnitReadModel? _platformUnitReadModel;

    /// <param name="projectTreasuryReadModel">
    /// The node read-model. Optional in the constructor only so the type still constructs
    /// without a container; when it is absent every balance-of-record read REFUSES rather than
    /// falling back to a database number.
    /// </param>
    /// <param name="projectVisibility">
    /// The one definition of which projects a viewer may see. Optional for the same reason as
    /// the read-model above, and resolved the same way: absent means the project-scoped
    /// buy-back read REFUSES, because an unscoped answer is the wider one.
    /// </param>
    /// <param name="hierarchyAuthorization">Decides membership, which branches the buy-back payload.</param>
    public TreasuryService(
        IRepository<PlatformTreasury> treasuryRepository,
        IRepository<PlatformTreasuryTransaction> transactionRepository,
        IUnitOfWork unitOfWork,
        IMapper mapper,
        IAzoaProjectTreasuryReadModel? projectTreasuryReadModel = null,
        IRepository<ProjectTokenConfig>? projectTokenConfigRepository = null,
        IProjectUnitRateSource? projectUnitRateSource = null,
        IProjectVisibility? projectVisibility = null,
        IHierarchyAuthorizationService? hierarchyAuthorization = null,
        IRepository<FundingIntent>? fundingIntentRepository = null,
        IConfiguration? configuration = null,
        IAzoaPlatformUnitReadModel? platformUnitReadModel = null)
    {
        _fundingIntentRepository = fundingIntentRepository;
        _manualLedgerEnabled = AdminMoneySwitches.IsOn(configuration, AdminMoneySwitches.ManualLedgerKey);
        _treasuryRepository = treasuryRepository;
        _transactionRepository = transactionRepository;
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _projectTreasuryReadModel = projectTreasuryReadModel;
        _projectTokenConfigRepository = projectTokenConfigRepository;
        _projectUnitRateSource = projectUnitRateSource;
        _projectVisibility = projectVisibility;
        _hierarchyAuthorization = hierarchyAuthorization;
        _platformUnitReadModel = platformUnitReadModel;
    }

    public async Task<Result<bool>> ProcessFundingInflowAsync(
        double usdAmount,
        string? projectId,
        CancellationToken ct = default)
    {
        if (!_manualLedgerEnabled)
            return Result<bool>.Forbidden(AdminMoneySwitches.ManualLedgerRefusal);

        if (usdAmount <= 0)
        {
            return Result<bool>.Failure("Funding amount must be positive");
        }

        // Fix the scale at the door. An amount that cannot be stated exactly in cents is
        // refused, never rounded into the treasury.
        if (!Money.TryToMinorUnits((decimal)usdAmount, out var inflowMinorUnits) || inflowMinorUnits <= 0)
        {
            return Result<bool>.ValidationError(
                "Funding amount must be an exact number of cents.");
        }

        var treasury = await GetOrCreateTreasuryAsync(ct);
        var inflow = Money.FromMinorUnits(inflowMinorUnits);

        var indexPct = (decimal)treasury.indexFundAllocationPct;
        var liquidPct = (decimal)treasury.liquidReserveAllocationPct;
        var operationsPct = (decimal)treasury.operationsAllocationPct;

        // The split is the policy view of one inflow. Cents are assigned exactly and the
        // rounding remainder goes to operations, so the three receipts always sum to the inflow.
        Money.TryToMinorUnitsFloor(inflow * indexPct, out var indexMinorUnits);
        Money.TryToMinorUnitsFloor(inflow * liquidPct, out var liquidMinorUnits);
        var operationsMinorUnits = inflowMinorUnits - indexMinorUnits - liquidMinorUnits;

        var indexAmount = Money.FromMinorUnits(indexMinorUnits);
        var liquidAmount = Money.FromMinorUnits(liquidMinorUnits);
        var operationsAmount = Money.FromMinorUnits(operationsMinorUnits);

        var indexBalance = (decimal)treasury.indexFundBalance + indexAmount;
        var liquidBalance = (decimal)treasury.liquidReserveBalance + liquidAmount;
        var operationsBalance = (decimal)treasury.operationsBalance + operationsAmount;

        treasury.indexFundBalance = Money.ToDisplayDouble(indexBalance);
        treasury.liquidReserveBalance = Money.ToDisplayDouble(liquidBalance);
        treasury.operationsBalance = Money.ToDisplayDouble(operationsBalance);
        treasury.totalInflows = Money.ToDisplayDouble((decimal)treasury.totalInflows + inflow);
        treasury.updatedAt = DateTime.UtcNow;

        await _treasuryRepository.UpdateAsync(treasury, ct);

        var projectTreasuryAddress = await TryResolveTreasuryAddressAsync(projectId, ct);
        var now = DateTime.UtcNow;

        var receipts = new[]
        {
            NewReceipt(
                PlatformTreasuryTransactionType.ALLOCATION_INDEX,
                indexMinorUnits,
                indexBalance,
                projectId != null ? $"Index fund allocation from project {projectId}" : "Index fund allocation",
                projectId,
                projectTreasuryAddress,
                toBucket: "index",
                createdAt: now),
            NewReceipt(
                PlatformTreasuryTransactionType.ALLOCATION_LIQUID,
                liquidMinorUnits,
                liquidBalance,
                projectId != null ? $"Liquid reserve allocation from project {projectId}" : "Liquid reserve allocation",
                projectId,
                projectTreasuryAddress,
                toBucket: "liquid",
                createdAt: now),
            NewReceipt(
                PlatformTreasuryTransactionType.ALLOCATION_OPS,
                operationsMinorUnits,
                operationsBalance,
                projectId != null ? $"Operations allocation from project {projectId}" : "Operations allocation",
                projectId,
                projectTreasuryAddress,
                toBucket: "operations",
                createdAt: now),
        };

        foreach (var receipt in receipts)
        {
            await _transactionRepository.AddAsync(receipt, ct);
        }

        await _unitOfWork.SaveChangesAsync(ct);

        return Result<bool>.Success(true);
    }

    public async Task<Result<bool>> ApplyIndexFundReturnAsync(CancellationToken ct = default)
    {
        if (!_manualLedgerEnabled)
            return Result<bool>.Forbidden(AdminMoneySwitches.ManualLedgerRefusal);

        var treasury = await GetOrCreateTreasuryAsync(ct);

        if (treasury.indexFundBalance == 0)
        {
            return Result<bool>.Failure("Index fund balance is zero, no returns to apply");
        }

        var indexBalance = (decimal)treasury.indexFundBalance;
        var monthlyReturn = indexBalance * (decimal)treasury.indexFundAnnualReturn / 12m;
        var profitShare = monthlyReturn * (decimal)treasury.platformProfitSharePct;

        // Whole cents only: the remainder stays in the index fund rather than evaporating.
        if (!Money.TryToMinorUnitsFloor(monthlyReturn, out var monthlyReturnMinorUnits)
            || !Money.TryToMinorUnitsFloor(profitShare, out var profitShareMinorUnits))
        {
            return Result<bool>.Failure(
                "The index fund return is outside the range this platform can represent exactly.");
        }

        var monthlyReturnExact = Money.FromMinorUnits(monthlyReturnMinorUnits);
        var profitShareExact = Money.FromMinorUnits(profitShareMinorUnits);

        var newIndexBalance = indexBalance + (monthlyReturnExact - profitShareExact);
        var newOperationsBalance = (decimal)treasury.operationsBalance + profitShareExact;

        treasury.indexFundBalance = Money.ToDisplayDouble(newIndexBalance);
        treasury.operationsBalance = Money.ToDisplayDouble(newOperationsBalance);
        treasury.updatedAt = DateTime.UtcNow;

        await _treasuryRepository.UpdateAsync(treasury, ct);

        var now = DateTime.UtcNow;

        await _transactionRepository.AddAsync(
            NewReceipt(
                PlatformTreasuryTransactionType.INDEX_RETURN,
                monthlyReturnMinorUnits,
                newIndexBalance,
                $"Monthly index fund return applied ({treasury.indexFundAnnualReturn:P2} annual)",
                relatedProjectId: null,
                projectTreasuryAddress: null,
                toBucket: "index",
                createdAt: now),
            ct);

        await _transactionRepository.AddAsync(
            NewReceipt(
                PlatformTreasuryTransactionType.PROFIT_SHARE,
                profitShareMinorUnits,
                newOperationsBalance,
                $"Platform profit share from index returns ({treasury.platformProfitSharePct:P2})",
                relatedProjectId: null,
                projectTreasuryAddress: null,
                toBucket: "operations",
                createdAt: now),
            ct);

        await _unitOfWork.SaveChangesAsync(ct);

        return Result<bool>.Success(true);
    }

    public async Task<Result<double>> RebalanceIfNeededAsync(double requiredLiquid, CancellationToken ct = default)
    {
        if (!_manualLedgerEnabled)
            return Result<double>.Forbidden(AdminMoneySwitches.ManualLedgerRefusal);

        var treasury = await GetOrCreateTreasuryAsync(ct);

        var liquidBalance = (decimal)treasury.liquidReserveBalance;
        var required = (decimal)requiredLiquid;

        if (liquidBalance >= required)
        {
            return Result<double>.Success(0);
        }

        var indexBalance = (decimal)treasury.indexFundBalance;
        var deficit = required - liquidBalance;
        var transferAmount = Math.Min(deficit, indexBalance);

        // A transfer is only ever whole cents; a sub-cent deficit is not a rebalance.
        if (!Money.TryToMinorUnitsFloor(transferAmount, out var transferMinorUnits) || transferMinorUnits <= 0)
        {
            return Result<double>.Failure("Insufficient index fund balance to rebalance");
        }

        var transferExact = Money.FromMinorUnits(transferMinorUnits);
        var newLiquidBalance = liquidBalance + transferExact;

        treasury.indexFundBalance = Money.ToDisplayDouble(indexBalance - transferExact);
        treasury.liquidReserveBalance = Money.ToDisplayDouble(newLiquidBalance);
        treasury.totalRebalanceTransfers = Money.ToDisplayDouble(
            (decimal)treasury.totalRebalanceTransfers + transferExact);
        treasury.lastRebalanceAt = DateTime.UtcNow;
        treasury.updatedAt = DateTime.UtcNow;

        await _treasuryRepository.UpdateAsync(treasury, ct);

        var receipt = NewReceipt(
            PlatformTreasuryTransactionType.REBALANCE,
            transferMinorUnits,
            newLiquidBalance,
            $"Rebalanced {transferExact:N2} from index fund to liquid reserve (deficit: {deficit:N2})",
            relatedProjectId: null,
            projectTreasuryAddress: null,
            toBucket: "liquid",
            createdAt: DateTime.UtcNow);
        receipt.fromBucket = "index";

        await _transactionRepository.AddAsync(receipt, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return Result<double>.Success(Money.ToDisplayDouble(transferExact));
    }

    /// <summary>
    /// Compares ArdaNova's receipts against what the node says each project's treasury holds.
    /// </summary>
    /// <remarks>
    /// This REFUSES when no node read-model is wired. A reconciliation whose only source is the
    /// same database it is checking proves nothing, and reporting success for it is how a
    /// database number came to be trusted as money.
    /// </remarks>
    public async Task<Result<bool>> ReconcileAsync(CancellationToken ct = default)
    {
        if (_projectTreasuryReadModel is null || _projectTokenConfigRepository is null)
        {
            return Result<bool>.Failure(
                "Treasury reconciliation is unavailable: no node treasury read is wired, and a "
                + "reconciliation against ArdaNova's own rows proves nothing. "
                + TreasuryPolicyView.NoChainReadConfigured)
                .WithCode(ReconcileReasons.NodeUnavailable);
        }

        var treasury = await GetOrCreateTreasuryAsync(ct);

        // The node balance is read in the PLATFORM asset, the unit funding is credited in.
        if (string.IsNullOrWhiteSpace(treasury.ardaAssetId) || _fundingIntentRepository is null)
        {
            return Result<bool>.Failure(
                "Treasury reconciliation cannot verify: the platform asset is not declared, so the node balance "
                + "has no like-for-like figure to be compared with. No reconciliation is recorded.")
                .WithCode(ReconcileReasons.CannotVerify);
        }

        var configs = await _projectTokenConfigRepository.FindAsync(
            config => config.treasuryReference != null && config.treasuryChain != null, ct);

        // An empty set is not evidence of an empty treasury - it is evidence that nothing was
        // checked. Stamping success here is how "reconciled" came to mean "nothing was wired".
        if (configs.Count == 0)
        {
            return Result<bool>.Failure(
                "Treasury reconciliation found no project treasuries wired to the node to check; "
                + "no reconciliation is recorded.")
                .WithCode(ReconcileReasons.CannotVerify);
        }

        var drifted = new List<string>();
        var unreadable = new List<string>();
        var unverifiable = new List<string>();

        foreach (var config in configs)
        {
            var balance = await _projectTreasuryReadModel.GetBalanceAsync(
                config.treasuryChain!, config.treasuryReference!, treasury.ardaAssetId, ct);

            if (!balance.IsSuccess || balance.Value is null)
            {
                unreadable.Add(config.projectId);
                continue;
            }

            var expected = await TryExpectedPlatformBaseUnitsAsync(config.projectId, ct);
            if (expected is null)
            {
                unverifiable.Add(config.projectId);
                continue;
            }

            if (expected.Value != balance.Value.BalanceBaseUnits)
                drifted.Add(config.projectId);
        }

        if (unreadable.Count > 0)
        {
            return Result<bool>.Failure(
                $"{AdminMoneySwitches.ReconcileUnavailable} Could not read {unreadable.Count} project treasuries on the node; "
                + "no reconciliation is recorded.")
                .WithCode(ReconcileReasons.NodeUnavailable);
        }

        if (unverifiable.Count > 0)
        {
            return Result<bool>.Failure(
                $"Treasury reconciliation cannot verify {unverifiable.Count} project treasuries: their receipts do not "
                + "carry the platform-unit amounts, include outflows with none, or have funds inside a hold window "
                + "(the node's balance semantics for held funds are unknown). No reconciliation is recorded.")
                .WithCode(ReconcileReasons.CannotVerify);
        }

        // Drift is reported, never stamped: lastReconciliationAt means "the books were confirmed".
        if (drifted.Count > 0)
        {
            return Result<bool>.Conflict(
                $"Treasury reconciliation found {drifted.Count} projects whose receipts disagree with the node.")
                .WithCode(ReconcileReasons.Drift);
        }

        treasury.lastReconciliationAt = DateTime.UtcNow;
        treasury.updatedAt = DateTime.UtcNow;
        await _treasuryRepository.UpdateAsync(treasury, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return Result<bool>.Success(true);
    }

    /// <summary>
    /// What the node should hold for one project, in platform base units: the platform amounts of the funding
    /// intents its FUNDING_INFLOW receipts attest. Null when that cannot be known - a receipt's own amount is USD
    /// reference cents, and no row records an outflow in platform units.
    /// </summary>
    private async Task<long?> TryExpectedPlatformBaseUnitsAsync(string projectId, CancellationToken ct)
    {
        var receipts = await _transactionRepository.FindAsync(row => row.relatedProjectId == projectId, ct);

        if (receipts.Any(row => row.type is PlatformTreasuryTransactionType.PAYOUT_DEBIT
                or PlatformTreasuryTransactionType.TRUST_PROTECTION))
            return null;

        var inflows = receipts.Where(row => row.type == PlatformTreasuryTransactionType.FUNDING_INFLOW).ToList();
        if (inflows.Any(row => string.IsNullOrWhiteSpace(row.azoaIdempotencyKey)))
            return null;

        var keys = inflows.Select(row => row.azoaIdempotencyKey!).Distinct().ToList();
        if (keys.Count == 0)
            return 0;

        // Only this project's SETTLED intents may attest its receipts; any other match leaves a key unmatched.
        var intents = await _fundingIntentRepository!.FindAsync(
            intent => intent.projectId == projectId
                && intent.status == FundingIntentStatus.SETTLED
                && intent.exchangeIdempotencyKey != null
                && keys.Contains(intent.exchangeIdempotencyKey), ct);

        if (intents.Select(intent => intent.exchangeIdempotencyKey).Distinct().Count() != keys.Count)
            return null;

        // Whether the node balance counts funds held for a sponsorship is not knowable from this code (the client is
        // a stub that always refuses), so funds inside - or of unknown - hold window make the project unverifiable.
        var now = DateTime.UtcNow;
        if (intents.Any(intent => intent.releaseNotBefore > now
                || (intent.releaseNotBefore == null && !string.IsNullOrWhiteSpace(intent.holdReference))))
            return null;

        return intents.Sum(intent => intent.platformAmountBaseUnits);
    }

    public async Task<Result<TreasuryStatusDto>> GetStatusAsync(CancellationToken ct = default)
    {
        var treasury = await GetOrCreateTreasuryAsync(ct);
        var dto = _mapper.Map<TreasuryStatusDto>(treasury);

        // No project is named on this route, so there is no single treasury account to read.
        // The percentages are real configuration; the balances are not reported at all.
        return Result<TreasuryStatusDto>.Success(
            TreasuryPolicyView.WithoutChainBalance(
                dto,
                _projectTreasuryReadModel is null
                    ? TreasuryPolicyView.NoChainReadConfigured
                    : TreasuryPolicyView.NoChainReadOnThisRoute));
    }

    public async Task<Result<IReadOnlyList<PlatformTreasuryTransactionDto>>> GetTransactionHistoryAsync(int limit = 50, CancellationToken ct = default)
    {
        var allTransactions = await _transactionRepository.GetAllAsync(ct);

        var recentTransactions = allTransactions
            .OrderByDescending(t => t.createdAt)
            .Take(limit)
            .ToList();

        var dtos = _mapper.Map<List<PlatformTreasuryTransactionDto>>(recentTransactions);
        return Result<IReadOnlyList<PlatformTreasuryTransactionDto>>.Success(dtos);
    }

    /// <summary>Builds a receipt whose exact figure is the minor-unit amount; the double is its projection.</summary>
    private static PlatformTreasuryTransaction NewReceipt(
        PlatformTreasuryTransactionType type,
        long amountMinorUnits,
        decimal balanceAfter,
        string description,
        string? relatedProjectId,
        string? projectTreasuryAddress,
        string? toBucket,
        DateTime createdAt)
    {
        Money.TryToMinorUnitsFloor(balanceAfter, out var balanceAfterMinorUnits);

        return new PlatformTreasuryTransaction
        {
            id = Guid.NewGuid().ToString(),
            type = type,
            amountMinorUnits = amountMinorUnits,
            amount = Money.ToDisplayDouble(Money.FromMinorUnits(amountMinorUnits)),
            balanceAfterMinorUnits = balanceAfterMinorUnits,
            balanceAfter = Money.ToDisplayDouble(Money.FromMinorUnits(balanceAfterMinorUnits)),
            description = description,
            relatedProjectId = relatedProjectId,
            projectTreasuryAddress = projectTreasuryAddress,
            toBucket = toBucket,
            createdAt = createdAt,
        };
    }

    /// <summary>The project's node-side treasury address, when W5.2's provisioning recorded one.</summary>
    private async Task<string?> TryResolveTreasuryAddressAsync(string? projectId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(projectId) || _projectTokenConfigRepository is null)
            return null;

        var config = await _projectTokenConfigRepository.FindOneAsync(
            row => row.projectId == projectId, ct);
        return config?.treasuryAddress;
    }

    private async Task<PlatformTreasury> GetOrCreateTreasuryAsync(CancellationToken ct = default)
    {
        var treasuries = await _treasuryRepository.GetAllAsync(ct);
        var treasury = treasuries.FirstOrDefault();

        if (treasury == null)
        {
            // Default treasury: policy percentages only. Balances start at zero because nothing
            // has been credited, and the genesis seed is the node's to set, not ArdaNova's.
            treasury = new PlatformTreasury
            {
                id = Guid.NewGuid().ToString(),
                indexFundBalance = 0,
                liquidReserveBalance = 0,
                operationsBalance = 0,
                ardaTotalSupply = 0,
                ardaCirculatingSupply = 0,
                indexFundAllocationPct = 0.60,
                liquidReserveAllocationPct = 0.30,
                operationsAllocationPct = 0.10,
                indexFundAnnualReturn = 0.12,
                platformProfitSharePct = 0.20,
                trustProtectionRate = 0.30,
                totalInflows = 0,
                totalPayouts = 0,
                totalRebalanceTransfers = 0,
                lastReconciliationAt = null,
                updatedAt = DateTime.UtcNow
            };

            await _treasuryRepository.AddAsync(treasury, ct);
            await _unitOfWork.SaveChangesAsync(ct);
        }

        return treasury;
    }

    /// <inheritdoc />
    public async Task<Result<PlatformUnitSyncResult>> SyncPlatformUnitAsync(CancellationToken ct = default)
    {
        if (_platformUnitReadModel is null)
        {
            return Result<PlatformUnitSyncResult>.Failure(
                "Platform unit read model is not configured; cannot synchronize ardaAssetId.");
        }

        var unit = await _platformUnitReadModel.GetPlatformUnitAsync(ct);
        if (unit.IsFailure || unit.Value is null)
        {
            return Result<PlatformUnitSyncResult>.Failure(
                unit.Error ?? "Could not read platform unit from the AZOA node.")
                .WithCode(unit.Code);
        }

        var descriptor = unit.Value;
        var treasury = await GetOrCreateTreasuryAsync(ct);
        if (!string.IsNullOrWhiteSpace(treasury.ardaAssetId))
        {
            if (string.Equals(treasury.ardaAssetId, descriptor.AssetId, StringComparison.Ordinal))
            {
                return Result<PlatformUnitSyncResult>.Success(
                    new PlatformUnitSyncResult(descriptor.AssetId, descriptor.UnitName, descriptor.Decimals, Updated: false));
            }

            return Result<PlatformUnitSyncResult>.Conflict(
                $"PlatformTreasury already records a different ardaAssetId ({treasury.ardaAssetId}); refusing to overwrite with {descriptor.AssetId}.");
        }

        treasury.ardaAssetId = descriptor.AssetId;
        treasury.updatedAt = DateTime.UtcNow;
        await _treasuryRepository.UpdateAsync(treasury, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return Result<PlatformUnitSyncResult>.Success(
            new PlatformUnitSyncResult(descriptor.AssetId, descriptor.UnitName, descriptor.Decimals, Updated: true));
    }

    /// <inheritdoc />
    public async Task<Result<TreasuryStatusDto>> GetProjectStatusAsync(
        string projectId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectId))
            return Result<TreasuryStatusDto>.ValidationError("A project id is required.");

        var treasury = await GetOrCreateTreasuryAsync(ct);
        var dto = _mapper.Map<TreasuryStatusDto>(treasury);

        var read = await ReadProjectTreasuryAsync(projectId, treasury.ardaAssetId, ct);
        var projectRead = read.Value;
        if (!read.IsSuccess || projectRead is null)
        {
            // The reason travels with the status. A project whose treasury could not be read is
            // reported as unreadable, never as a treasury holding nothing.
            return Result<TreasuryStatusDto>.Success(
                TreasuryPolicyView.WithoutChainBalance(
                    dto, read.Error ?? TreasuryPolicyView.NoChainReadConfigured));
        }

        return Result<TreasuryStatusDto>.Success(
            TreasuryPolicyView.WithChainBalance(
                dto,
                projectRead.Balance.BalanceBaseUnits,
                projectRead.Balance.ObservedAt));
    }

    /// <inheritdoc />
    public async Task<Result<ProjectBuyBackFigures>> GetBuyBackFiguresAsync(
        string projectId, ProjectViewer viewer, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectId))
            return Result<ProjectBuyBackFigures>.ValidationError("A project id is required.");

        if (string.IsNullOrWhiteSpace(viewer.UserId) && !viewer.IsAdmin)
            return Result<ProjectBuyBackFigures>.Unauthorized("A verified signed-in person is required.");

        // Fail CLOSED when the ports that decide the audience are absent: without them this
        // method cannot tell a member from a stranger, and the wider answer is the wrong guess.
        if (_projectVisibility is null || _hierarchyAuthorization is null)
            return Result<ProjectBuyBackFigures>.Forbidden(BuyBackDisclosures.ScopeUndecidable);

        // The project's own visibility rule decides whether this reader may know it exists -
        // the same ProjectQueryFilters.VisibleTo every project route answers through, so a
        // DRAFT's terms are as private as the draft. NotFound rather than Forbidden, because
        // confirming the project exists is itself the leak.
        var visible = await _projectVisibility.GetVisibleByIdAsync(viewer, projectId, ct);
        if (!visible.IsSuccess)
        {
            return Result<ProjectBuyBackFigures>.NotFound(
                visible.Error ?? $"Project with id {projectId} not found");
        }

        var isMember = viewer.IsAdmin
            || await _hierarchyAuthorization.IsProjectMemberAsync(viewer.UserId!, projectId, ct);

        // Membership branches the PAYLOAD - the rule the money page established. A non-member's
        // answer is built WITHOUT reading the treasury at all, so this project's funds and its
        // fill capacity are absent from the returned object rather than blanked inside it.
        if (!isMember)
            return await GetPublishedTermsAsync(projectId, ct);

        var treasury = await GetOrCreateTreasuryAsync(ct);

        var read = await ReadProjectTreasuryAsync(projectId, treasury.ardaAssetId, ct);
        var projectRead = read.Value;
        if (!read.IsSuccess || projectRead is null)
            return Result<ProjectBuyBackFigures>.Success(Unavailable(projectId, read.Error));

        var config = projectRead.Config;
        var balance = projectRead.Balance;

        if (_projectUnitRateSource is null)
        {
            return Result<ProjectBuyBackFigures>.Success(
                Unavailable(projectId, "No rate source is wired, so no buy-back price can be quoted.")
                with
                {
                    TreasuryFundsMinorUnits = balance.BalanceBaseUnits,
                    ObservedAt = balance.ObservedAt,
                });
        }

        var rate = await _projectUnitRateSource.GetDeclaredRateAsync(config.id, ct);
        if (!rate.IsSuccess || rate.Value is null)
        {
            return Result<ProjectBuyBackFigures>.Success(
                Unavailable(projectId, rate.Error ?? BuyBackDisclosures.NoDeclaredPrice)
                with
                {
                    TreasuryFundsMinorUnits = balance.BalanceBaseUnits,
                    ObservedAt = balance.ObservedAt,
                });
        }

        var declared = rate.Value;
        var fillable = MaxWholeUnitsFillable(balance.BalanceBaseUnits, declared.ArdaPerWholeProjectUnit);

        return Result<ProjectBuyBackFigures>.Success(new ProjectBuyBackFigures(
            ProjectId: projectId,
            TreasuryFundsMinorUnits: balance.BalanceBaseUnits,
            ObservedAt: balance.ObservedAt,
            TreasuryFundsVisible: true,
            FundsHiddenNote: null,
            ArdaPerWholeProjectUnit: declared.ArdaPerWholeProjectUnit,
            UsdMajorUnitsPerWholeProjectUnit: declared.UsdMajorUnitsPerWholeProjectUnit,
            ProjectUnitDecimals: declared.ProjectUnitDecimals,
            MaxWholeUnitsFillableNow: fillable,
            RateSource: declared.Source,
            RateDeclaredAt: declared.DeclaredAt,
            Disclosure: BuyBackDisclosures.FilledFromProjectFunds,
            UnavailableReason: null));
    }

    /// <summary>A non-member's answer: the declared terms and the promise, with no treasury read.</summary>
    /// <remarks>
    /// This path never calls <see cref="ReadProjectTreasuryAsync"/>. Nothing about the project's
    /// position is fetched, so nothing about it can be returned - the withholding is the absence
    /// of the read, not a field set to null after one.
    /// </remarks>
    private async Task<Result<ProjectBuyBackFigures>> GetPublishedTermsAsync(
        string projectId, CancellationToken ct)
    {
        if (_projectTokenConfigRepository is null)
            return Result<ProjectBuyBackFigures>.Success(PublishedTerms(projectId, null, BuyBackDisclosures.NoDeclaredPrice));

        var config = await _projectTokenConfigRepository.FindOneAsync(row => row.projectId == projectId, ct);
        if (config is null)
        {
            return Result<ProjectBuyBackFigures>.NotFound(
                $"No project token configuration exists for project {projectId}.");
        }

        if (_projectUnitRateSource is null)
            return Result<ProjectBuyBackFigures>.Success(PublishedTerms(projectId, null, BuyBackDisclosures.NoDeclaredPrice));

        var rate = await _projectUnitRateSource.GetDeclaredRateAsync(config.id, ct);

        // The rate source's own failure text is NOT relayed to a non-member: it can name
        // configuration this reader has no business learning. They get the plain sentence.
        return Result<ProjectBuyBackFigures>.Success(
            rate.IsSuccess && rate.Value is not null
                ? PublishedTerms(projectId, rate.Value, null)
                : PublishedTerms(projectId, null, BuyBackDisclosures.NoDeclaredPrice));
    }

    /// <summary>Figures with nothing read, and the reason in the open. Never zeroes standing in for a read.</summary>
    /// <remarks>The reader was entitled to the funds line; the read is what failed, so it says so.</remarks>
    private static ProjectBuyBackFigures Unavailable(string projectId, string? reason) =>
        new(
            ProjectId: projectId,
            TreasuryFundsMinorUnits: null,
            ObservedAt: null,
            TreasuryFundsVisible: true,
            FundsHiddenNote: null,
            ArdaPerWholeProjectUnit: null,
            UsdMajorUnitsPerWholeProjectUnit: null,
            ProjectUnitDecimals: 0,
            MaxWholeUnitsFillableNow: null,
            RateSource: null,
            RateDeclaredAt: null,
            Disclosure: BuyBackDisclosures.FilledFromProjectFunds,
            UnavailableReason: reason ?? TreasuryPolicyView.NoChainReadConfigured);

    /// <summary>The published terms, with the funds line withheld and the reason for that said.</summary>
    private static ProjectBuyBackFigures PublishedTerms(
        string projectId, DeclaredProjectUnitRate? declared, string? unavailableReason) =>
        new(
            ProjectId: projectId,
            TreasuryFundsMinorUnits: null,
            ObservedAt: null,
            TreasuryFundsVisible: false,
            FundsHiddenNote: BuyBackDisclosures.FundsHiddenFromNonMembers,
            ArdaPerWholeProjectUnit: declared?.ArdaPerWholeProjectUnit,
            UsdMajorUnitsPerWholeProjectUnit: declared?.UsdMajorUnitsPerWholeProjectUnit,
            ProjectUnitDecimals: declared?.ProjectUnitDecimals ?? 0,
            MaxWholeUnitsFillableNow: null,
            RateSource: declared?.Source,
            RateDeclaredAt: declared?.DeclaredAt,
            Disclosure: BuyBackDisclosures.FilledFromProjectFunds,
            UnavailableReason: unavailableReason);

    /// <summary>
    /// Whole project units the observed funds could buy back at the declared price, rounded
    /// DOWN. An unreadable or non-positive price quotes nothing rather than dividing by it.
    /// </summary>
    private static long? MaxWholeUnitsFillable(long treasuryFundsMinorUnits, string? ardaPerWholeUnitText)
    {
        if (treasuryFundsMinorUnits <= 0
            || !decimal.TryParse(
                ardaPerWholeUnitText,
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out var ardaPerWholeUnit)
            || ardaPerWholeUnit <= 0m)
        {
            return null;
        }

        var funds = Money.FromMinorUnits(treasuryFundsMinorUnits);
        return Money.TryToWholeUnitsFloor(funds / ardaPerWholeUnit, out var wholeUnits) ? wholeUnits : null;
    }

    /// <summary>
    /// One project's node-side treasury and what it holds of the platform unit, or the reason
    /// no such read is possible. Never falls back to a stored number.
    /// </summary>
    private async Task<Result<ProjectTreasuryRead>> ReadProjectTreasuryAsync(
        string projectId, string? platformAssetId, CancellationToken ct)
    {
        if (_projectTreasuryReadModel is null || _projectTokenConfigRepository is null)
            return Result<ProjectTreasuryRead>.Failure(TreasuryPolicyView.NoChainReadConfigured);

        var config = await _projectTokenConfigRepository.FindOneAsync(row => row.projectId == projectId, ct);
        if (config is null)
        {
            return Result<ProjectTreasuryRead>.NotFound(
                $"No project token configuration exists for project {projectId}.");
        }

        if (string.IsNullOrWhiteSpace(config.treasuryChain) || string.IsNullOrWhiteSpace(config.treasuryReference))
            return Result<ProjectTreasuryRead>.Failure(BuyBackDisclosures.NoTreasuryYet);

        if (string.IsNullOrWhiteSpace(platformAssetId))
            return Result<ProjectTreasuryRead>.Failure(BuyBackDisclosures.NoPlatformUnit);

        // The project's FUNDS, not its own units: a buy-back is paid in the platform unit.
        var balance = await _projectTreasuryReadModel.GetBalanceAsync(
            config.treasuryChain!, config.treasuryReference!, platformAssetId, ct);

        return balance.IsSuccess && balance.Value is not null
            ? Result<ProjectTreasuryRead>.Success(new ProjectTreasuryRead(config, balance.Value))
            : Result<ProjectTreasuryRead>.Failure(
                balance.Error ?? "This project's funds could not be read right now.");
    }

    /// <summary>One project's configuration paired with what the node says its treasury holds.</summary>
    private sealed record ProjectTreasuryRead(ProjectTokenConfig Config, ProjectTreasuryBalance Balance);

}
