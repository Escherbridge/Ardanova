namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Mappings;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using FluentAssertions;
using MapsterMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>
/// An award held on the node is never spendable in ArdaNova until the mirror says Released: the
/// balance read and the reservation/debit seams share one rule (see Services/Implementations/AGENTS.md).
/// </summary>
/// <remarks>Needs <c>ARDANOVA_TEST_POSTGRES</c>; without it every test reports SKIPPED.</remarks>
[Trait("Category", "Database")]
public sealed class HeldAwardSpendabilityFlowTests : IAsyncLifetime
{
    private const string Worker = "user-worker";
    private const string ProjectId = "project-held";
    private const string ConfigId = "config-held";
    private const string AwardId = "award-held";

    private static readonly IMapper Mapper = MappingProfile.CreateMapper();

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_held_" + Guid.NewGuid().ToString("N")[..12],
        };
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(ProjectType).Assembly.GetTypes()
            .Where(type => type.IsEnum && type.Namespace == "ArdaNova.Domain.Models.Enums")
            .ToList();
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var enumType in enumTypes)
            dataSourceBuilder.MapEnum(enumType, enumType.Name, translator);
        _dataSource = dataSourceBuilder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>()
            .UseNpgsql(_dataSource, npgsql =>
            {
                foreach (var enumType in enumTypes)
                    npgsql.MapEnum(enumType, enumType.Name, "public", translator);
            })
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options;

        await using var context = NewContext();
        await context.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null)
            return;

        await using (var context = NewContext())
            await context.Database.EnsureDeletedAsync();
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
    }

    [PostgresFact]
    public async Task MaturedAwardStillHeldOnTheNode_ReadsAsNotSpendable_AndNoSpendTouchesTheRows()
    {
        await SeedAsync(balance: 100, awardUnits: 100, workerHoldId: "worker-hold-1", state: "Held", matured: true);

        var read = await Service().GetBalanceAsync(Worker, ConfigId, TokenHolderClass.CONTRIBUTOR);
        read.IsSuccess.Should().BeTrue(read.Error);
        read.Value!.IsLiquid.Should().BeFalse("matured is not released");
        read.Value.RestrictedUnits.Should().Be(100);
        read.Value.PendingReleaseUnits.Should().Be(100, "the window ended; only the node release is outstanding");
        read.Value.RestrictedUntil.Should().BeNull("a matured hold has no future date to promise");

        var locked = await Service().LockAsync(Worker, ConfigId, 10, TokenHolderClass.CONTRIBUTOR);
        locked.IsSuccess.Should().BeFalse();
        locked.Code.Should().Be(TokenBalanceService.UnitsHeldCode);

        var row = await StoredBalanceAsync();
        row.balance.Should().Be(100);
        row.lockedBalance.Should().Be(0);
    }

    [PostgresFact]
    public async Task MaturedAwardWithNoHoldId_StaysSpendableAsBefore()
    {
        await SeedAsync(balance: 100, awardUnits: 100, workerHoldId: null, state: null, matured: true);

        var read = await Service().GetBalanceAsync(Worker, ConfigId, TokenHolderClass.CONTRIBUTOR);
        read.Value!.IsLiquid.Should().BeTrue();
        read.Value.RestrictedUnits.Should().Be(0);
        read.Value.PendingReleaseUnits.Should().Be(0);

        (await Service().LockAsync(Worker, ConfigId, 40, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeTrue();
        (await StoredBalanceAsync()).lockedBalance.Should().Be(40);
    }

    [PostgresFact]
    public async Task MaturedAwardWhoseMirrorSaysReleased_IsSpendable_BecauseTheUnitsAreInTheMembersWallet()
    {
        await SeedAsync(balance: 100, awardUnits: 100, workerHoldId: "worker-hold-1", state: AzoaHoldStates.Released, matured: true);

        var read = await Service().GetBalanceAsync(Worker, ConfigId, TokenHolderClass.CONTRIBUTOR);
        read.Value!.IsLiquid.Should().BeTrue();
        read.Value.RestrictedUnits.Should().Be(0);

        (await Service().LockAsync(Worker, ConfigId, 100, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeTrue();
        (await StoredBalanceAsync()).lockedBalance.Should().Be(100);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Unknown")]
    [InlineData("Pending")]
    [InlineData("Releasing")]
    [InlineData("Refunded")]
    [InlineData("ReleasedIntoHold")]
    [InlineData("ReleaseMandateActive")]
    [InlineData("SomethingTheNodeInventedLater")]
    public async Task MaturedHeldAward_WithAnyStateOtherThanReleased_IsNotSpendable(string? state)
    {
        await SeedAsync(balance: 100, awardUnits: 100, workerHoldId: "worker-hold-1", state: state, matured: true);

        var locked = await Service().LockAsync(Worker, ConfigId, 1, TokenHolderClass.CONTRIBUTOR);

        locked.IsSuccess.Should().BeFalse();
        (await StoredBalanceAsync()).lockedBalance.Should().Be(0);
    }

    [PostgresFact]
    public async Task OnlyTheHeldPartIsRefused_UnitsOutsideTheAwardStaySpendable()
    {
        // 150 held in total, of which one 100-unit award is still on the node.
        await SeedAsync(balance: 150, awardUnits: 100, workerHoldId: "worker-hold-1", state: "Held", matured: true);

        (await Service().LockAsync(Worker, ConfigId, 51, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeFalse();
        (await StoredBalanceAsync()).lockedBalance.Should().Be(0);

        (await Service().LockAsync(Worker, ConfigId, 50, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeTrue();
        (await StoredBalanceAsync()).lockedBalance.Should().Be(50);
    }

    [PostgresFact]
    public async Task TheAwardRowsThemselves_StampTheSameAnswerAsEnforcement()
    {
        await SeedAsync(balance: 100, awardUnits: 100, workerHoldId: "worker-hold-1", state: "Held", matured: true);
        await using var context = NewContext();
        var award = await context.TokenAllocations.SingleAsync(a => a.id == AwardId);

        UnitWindow.IsAwardLiquid(award, ProjectGateStatus.ACTIVE, DateTimeOffset.UtcNow)
            .Should().BeTrue("IsAwardLiquid keeps meaning 'the window matured' for the release-mandate sweep");
        UnitWindow.IsAwardSpendable(award, ProjectGateStatus.ACTIVE, DateTimeOffset.UtcNow)
            .Should().BeFalse("spendability also needs the node's release");
    }

    [PostgresFact]
    public async Task SaleSettlement_UnlockThenDebit_CompletesEvenWhileAnotherAwardIsHeld()
    {
        // 150 units, one 100-unit award still held; 50 free units are reserved, the node pays, settlement debits.
        await SeedAsync(balance: 150, awardUnits: 100, workerHoldId: "worker-hold-1", state: "Held", matured: true);
        (await Service().LockAsync(Worker, ConfigId, 50, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeTrue();

        (await Service().UnlockAsync(Worker, ConfigId, 50, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeTrue();
        var debited = await Service().DebitAsync(Worker, ConfigId, 50, TokenHolderClass.CONTRIBUTOR);

        debited.IsSuccess.Should().BeTrue(debited.Error);
        var row = await StoredBalanceAsync(TokenHolderClass.CONTRIBUTOR);
        row.balance.Should().Be(100);
        row.lockedBalance.Should().Be(0);
    }

    [PostgresFact]
    public async Task SaleAdmittedBeforeTheUnitsBecameRestricted_StillSettles()
    {
        // A pre-deploy admission: 40 units already locked while the whole balance is now held.
        await SeedAsync(balance: 100, awardUnits: 100, workerHoldId: "worker-hold-1", state: "Held", matured: true, lockedBalance: 40);

        (await Service().UnlockAsync(Worker, ConfigId, 40, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeTrue();
        var debited = await Service().DebitAsync(Worker, ConfigId, 40, TokenHolderClass.CONTRIBUTOR);

        debited.IsSuccess.Should().BeTrue(debited.Error);
        var row = await StoredBalanceAsync(TokenHolderClass.CONTRIBUTOR);
        row.balance.Should().Be(60);
        row.lockedBalance.Should().Be(0);
    }

    [PostgresFact]
    public async Task HeldContributorAward_DoesNotRestrictTheMembersInvestorUnits()
    {
        await SeedAsync(balance: 100, awardUnits: 100, workerHoldId: "worker-hold-1", state: "Held", matured: true, investorBalance: 100);

        (await Service().LockAsync(Worker, ConfigId, 100, TokenHolderClass.INVESTOR)).IsSuccess.Should().BeTrue();
        (await StoredBalanceAsync(TokenHolderClass.INVESTOR)).lockedBalance.Should().Be(100);

        (await Service().LockAsync(Worker, ConfigId, 1, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeFalse();
        (await StoredBalanceAsync(TokenHolderClass.CONTRIBUTOR)).lockedBalance.Should().Be(0);
    }

    [PostgresFact]
    public async Task RefundedHeldAward_IsRestricted_ButIsNotReportedAsAwaitingRelease()
    {
        await SeedAsync(balance: 100, awardUnits: 100, workerHoldId: "worker-hold-1", state: AzoaHoldStates.Refunded, matured: true);

        var read = await Service().GetBalanceAsync(Worker, ConfigId, TokenHolderClass.CONTRIBUTOR);

        read.Value!.RestrictedUnits.Should().Be(100);
        read.Value.PendingReleaseUnits.Should().Be(0);
        (await Service().LockAsync(Worker, ConfigId, 1, TokenHolderClass.CONTRIBUTOR)).IsSuccess.Should().BeFalse();
    }

    private TokenBalanceService Service(ArdaNovaDbContext? context = null)
    {
        context ??= NewContext();
        return new TokenBalanceService(
            new Repository<TokenBalance>(context),
            new Repository<ProjectTokenConfig>(context),
            new UnitOfWorkOverContext(context),
            Mapper,
            new Repository<TokenAllocation>(context));
    }

    private async Task<TokenBalance> StoredBalanceAsync(TokenHolderClass holderClass = TokenHolderClass.CONTRIBUTOR)
    {
        await using var context = NewContext();
        return await context.TokenBalances.AsNoTracking().SingleAsync(b => b.userId == Worker && b.holderClass == holderClass);
    }

    private ArdaNovaDbContext NewContext() => new(_options!);

    private async Task SeedAsync(long balance, int awardUnits, string? workerHoldId, string? state, bool matured,
        long lockedBalance = 0, long investorBalance = 0)
    {
        var now = DateTime.UtcNow;
        await using var context = NewContext();
        context.Users.Add(new User { id = Worker, email = "worker@example.test", name = "Worker", createdAt = now, updatedAt = now });
        context.Projects.Add(new Project
        {
            id = ProjectId, title = "Barn", slug = ProjectId, description = "A barn.", problemStatement = "None.",
            solution = "Build.", categories = "CONSTRUCTION", status = ProjectStatus.PUBLISHED, createdById = Worker,
            createdAt = now, updatedAt = now, publishedAt = now,
        });
        context.ProjectTokenConfigs.Add(new ProjectTokenConfig
        {
            id = ConfigId, projectId = ProjectId, assetName = "Barn units", unitName = "BARN", totalSupply = 1000,
            status = ProjectTokenStatus.ACTIVE, gateStatus = ProjectGateStatus.ACTIVE, createdAt = now, updatedAt = now,
        });
        context.TokenAllocations.Add(new TokenAllocation
        {
            id = AwardId, projectTokenConfigId = ConfigId, recipientUserId = Worker, tokenAmount = awardUnits,
            status = AllocationStatus.DISTRIBUTED, holderClass = TokenHolderClass.CONTRIBUTOR,
            holdId = workerHoldId is null ? null : "escrow-hold-1", workerHoldId = workerHoldId, workerHoldState = state,
            workerHoldReleasesAt = workerHoldId is null ? null : matured ? now.AddDays(-1) : now.AddDays(30),
            distributedAt = now, createdAt = now, updatedAt = now,
        });
        context.TokenBalances.Add(new TokenBalance
        {
            id = "balance-held", userId = Worker, projectTokenConfigId = ConfigId, holderClass = TokenHolderClass.CONTRIBUTOR,
            balance = balance, lockedBalance = lockedBalance, updatedAt = now,
        });
        if (investorBalance > 0)
        {
            context.TokenBalances.Add(new TokenBalance
            {
                id = "balance-investor", userId = Worker, projectTokenConfigId = ConfigId, holderClass = TokenHolderClass.INVESTOR,
                balance = investorBalance, lockedBalance = 0, updatedAt = now,
            });
        }
        await context.SaveChangesAsync();
    }
}
