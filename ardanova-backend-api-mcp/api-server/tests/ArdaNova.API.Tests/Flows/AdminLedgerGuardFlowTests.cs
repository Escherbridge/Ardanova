namespace ArdaNova.API.Tests.Flows;

using System.Security.Claims;
using ArdaNova.API.Controllers;
using ArdaNova.Application;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tasks;
using ArdaNova.Infrastructure.Tasks;
using Moq;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Npgsql.NameTranslation;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>
/// Admin ledger entries that claim money with no rail behind them are refused unless explicitly switched on, driven
/// through the real controllers and services over a throwaway Postgres database. Nothing is faked except the AZOA
/// readiness read. Without <c>ARDANOVA_TEST_POSTGRES</c> every test reports SKIPPED.
/// </summary>
[Trait("Category", "Database")]
public sealed class AdminLedgerGuardFlowTests : IAsyncLifetime
{
    private const string Founder = "user-founder";
    private const string Backer = "user-backer";
    private const string Bound = "user-bound";
    private const string ProjectId = "project-barn";
    private const string ConfigId = "config-barn";
    private const string InvestmentId = "investment-1";
    private const string PlatformAsset = "platform-asset";
    private const string ProjectAsset = "project-asset";

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;
    private FakeNode? _node;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_w1_admin_ledger_guards_" + Guid.NewGuid().ToString("N")[..8],
        };
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(PostType).Assembly.GetTypes()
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
        await SeedAsync(context);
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

    // -- Treasury ledger ---------------------------------------------------------------------------

    [PostgresFact]
    public async Task ManualLedgerRoutes_WithTheSwitchAbsent_AreRefused_AndTheTreasuryIsUnchanged()
    {
        await using var graph = Graph();
        var treasury = graph.Treasury();
        var before = await TreasurySnapshotAsync();

        var refusals = new[]
        {
            await treasury.ProcessFundingInflow(500, ProjectId, default),
            await treasury.ApplyIndexFundReturn(default),
            await treasury.Rebalance(1_000_000, default),
        };

        refusals.Select(StatusOf).Should().OnlyContain(status => status == 403);
        (await TreasurySnapshotAsync()).Should().Be(before);
    }

    [PostgresFact]
    public async Task ManualLedgerRoutes_WithTheSwitchOn_StillBookTheEntry()
    {
        await using var graph = Graph(("Treasury:EnableManualLedger", "true"));
        var before = await TreasurySnapshotAsync();

        StatusOf(await graph.Treasury().ProcessFundingInflow(500, ProjectId, default)).Should().Be(200);

        var after = await TreasurySnapshotAsync();
        after.Should().NotBe(before, "the switch is the only thing standing between the admin and the ledger");
        after.TransactionCount.Should().Be(before.TransactionCount + 3);
    }

    [PostgresFact]
    public async Task Reconcile_AnswersUnavailable_NotAFalseAllClear()
    {
        await using var graph = Graph(("Treasury:EnableManualLedger", "true"));

        var result = await graph.Treasury().Reconcile(default);

        StatusOf(result).Should().Be(503);
        ((ObjectResult)result).Value!.ToString().Should().Contain("unavailable");
        (await TreasurySnapshotAsync()).LastReconciledAt.Should().BeNull();
    }

    // -- Reconciliation ----------------------------------------------------------------------------

    [PostgresFact]
    public async Task Reconcile_WhenTheNodeDisagreesInThePlatformAsset_ReportsConflict_AndDoesNotStamp()
    {
        // The USD receipt (10_000 cents) equals the PROJECT-asset balance, so a project-asset comparison would pass.
        await SeedFundingAsync("key-1", receiptCents: 10_000, platformBaseUnits: 1_000_000);
        _node = new FakeNode { [ProjectAsset] = 10_000, [PlatformAsset] = 900_000 };
        await using var graph = Graph();

        var result = await graph.Treasury().Reconcile(default);

        StatusOf(result).Should().Be(409);
        ReasonOf(result).Should().Be("drift");
        (await TreasurySnapshotAsync()).LastReconciledAt.Should().BeNull("drift must not read as a confirmed ledger");
        _node.AssetsRead.Should().OnlyContain(asset => asset == PlatformAsset);
    }

    [PostgresFact]
    public async Task Reconcile_WhenTheNodeMatchesThePlatformAmounts_StampsOnce()
    {
        await SeedFundingAsync("key-1", receiptCents: 10_000, platformBaseUnits: 1_000_000);
        _node = new FakeNode { [PlatformAsset] = 1_000_000 };
        await using var graph = Graph();

        StatusOf(await graph.Treasury().Reconcile(default)).Should().Be(200);

        (await TreasurySnapshotAsync()).LastReconciledAt.Should().NotBeNull();
    }

    [PostgresFact]
    public async Task Reconcile_WhenANodeReadFails_DoesNotStamp()
    {
        await SeedFundingAsync("key-1", receiptCents: 10_000, platformBaseUnits: 1_000_000);
        _node = new FakeNode();
        await using var graph = Graph();

        var result = await graph.Treasury().Reconcile(default);

        StatusOf(result).Should().Be(503);
        ReasonOf(result).Should().Be("node_unavailable");
        (await TreasurySnapshotAsync()).LastReconciledAt.Should().BeNull();
    }

    [PostgresFact]
    public async Task Reconcile_WhenTheProjectHasAnOutflowReceipt_CannotVerify_AndDoesNotStamp()
    {
        await SeedFundingAsync("key-1", receiptCents: 10_000, platformBaseUnits: 1_000_000);
        await using (var context = NewContext())
        {
            context.Set<PlatformTreasuryTransaction>().Add(new PlatformTreasuryTransaction
            {
                id = "payout-debit",
                type = PlatformTreasuryTransactionType.PAYOUT_DEBIT,
                amountMinorUnits = 2_500,
                relatedProjectId = ProjectId,
                createdAt = DateTime.UtcNow,
            });
            await context.SaveChangesAsync();
        }
        _node = new FakeNode { [PlatformAsset] = 1_000_000 };
        await using var graph = Graph();

        var result = await graph.Treasury().Reconcile(default);

        StatusOf(result).Should().Be(503);
        ReasonOf(result).Should().Be("cannot_verify");
        ((ObjectResult)result).Value!.ToString().Should().Contain("cannot verify");
        (await TreasurySnapshotAsync()).LastReconciledAt.Should().BeNull();
    }

    // -- Trust protection --------------------------------------------------------------------------

    [PostgresFact]
    public async Task TrustProtection_WithTheSwitchAbsent_RouteIsRefused_AndFailingTheProjectStillSucceedsWithNoPayout()
    {
        await using var graph = Graph();

        StatusOf(await graph.ProjectTokens().ProcessTrustProtection(ConfigId, default)).Should().Be(403);

        // The project-failure path calls the service directly: it must not fail, and must promise nothing.
        var viaFailure = await graph.Resolve<IProjectTokenService>().ProcessInvestorTrustProtectionAsync(ConfigId);
        viaFailure.IsSuccess.Should().BeTrue();

        await using var context = NewContext();
        (await context.Set<PayoutRequest>().CountAsync()).Should().Be(0);
        var investment = await context.Set<ProjectInvestment>().SingleAsync();
        investment.protectionPaidOut.Should().BeFalse();
        investment.protectionAmount.Should().BeNull();
    }

    [PostgresFact]
    public async Task TrustProtection_WithTheSwitchOn_QueuesOnePendingPayout_AndNeverMarksItPaid()
    {
        await using var graph = Graph(("Treasury:EnableTrustProtection", "true"));
        var tokens = graph.Resolve<IProjectTokenService>();

        StatusOf(await graph.ProjectTokens().ProcessTrustProtection(ConfigId, default)).Should().Be(200);
        (await tokens.ProcessInvestorTrustProtectionAsync(ConfigId)).IsSuccess.Should().BeTrue();

        await using var context = NewContext();
        var payout = await context.Set<PayoutRequest>().SingleAsync();
        payout.status.Should().Be(PayoutStatus.PENDING, "a second run must not queue a duplicate");
        payout.usdAmount.Should().Be(50);
        var investment = await context.Set<ProjectInvestment>().SingleAsync();
        investment.protectionPaidOut.Should().BeFalse("no payment rail has confirmed anything");
        investment.protectionPaidAt.Should().BeNull();
    }

    // -- Invoices ----------------------------------------------------------------------------------

    [PostgresFact]
    public async Task IssuerAttestedPay_WithTheSwitchAbsent_IsRefused_AndTheInvoiceStaysOpen()
    {
        await using var graph = Graph();
        var invoices = graph.Resolve<ICommercialDocumentsService>();
        var invoice = (await invoices.CreateInvoiceAsync(
            Founder,
            new CreateCommercialInvoiceRequest(
                Title: "Retainer",
                LineItems: new[] { new InvoiceLineItemDto("Work", 1, 1000, 1000) },
                CurrencyCode: "EUR",
                FeeMinorUnits: 999))).Value!;

        var pay = await invoices.MarkInvoicePaidAsync(Founder, invoice.Id);

        pay.IsSuccess.Should().BeFalse();
        pay.Type.Should().Be(ResultType.Forbidden);
        await using var context = NewContext();
        var row = await context.Set<CommercialInvoice>().SingleAsync();
        row.status.Should().Be("open");
        row.paidAt.Should().BeNull();
        row.feeMinorUnits.Should().Be(0, "the fee is the platform's, never the caller's");
        row.currencyCode.Should().Be("USD", "the currency is the platform's, never the caller's");
        row.totalMinorUnits.Should().Be(1000);
    }

    [PostgresFact]
    public async Task IssuerAttestedPay_WithTheSwitchOn_MarksTheInvoicePaid()
    {
        await using var graph = Graph(("CommercialDocuments:AllowIssuerAttestedPay", "true"));
        var invoices = graph.Resolve<ICommercialDocumentsService>();
        var invoice = (await invoices.CreateInvoiceAsync(
            Founder,
            new CreateCommercialInvoiceRequest(Title: "Retainer", LineItems: new[] { new InvoiceLineItemDto("Work", 1, 1000, 1000) }))).Value!;

        (await invoices.MarkInvoicePaidAsync(Founder, invoice.Id)).IsSuccess.Should().BeTrue();

        await using var context = NewContext();
        (await context.Set<CommercialInvoice>().SingleAsync()).status.Should().Be("paid");
    }

    // -- Unbind ------------------------------------------------------------------------------------

    [PostgresFact]
    public async Task Unbind_WithAnOpenSettlement_IsRefused_AndTheBindingIsUntouched()
    {
        await using (var context = NewContext())
        {
            context.Set<EconomicSettlement>().Add(Settlement("settlement-open", EconomicSettlementStatus.SUBMITTED));
            await context.SaveChangesAsync();
        }
        await using var graph = Graph();

        var result = await graph.Unbind().Unbind(Bound, new UnbindAzoaAccountRequest("node rebuilt"), default);

        StatusOf(result).Should().Be(409);
        await using var verify = NewContext();
        (await verify.Users.SingleAsync(u => u.id == Bound)).azoaAvatarId.Should().Be("avatar-1");
    }

    [PostgresFact]
    public async Task Unbind_WithAnUnpaidPayout_IsRefused()
    {
        await using (var context = NewContext())
        {
            context.Set<PayoutRequest>().Add(new PayoutRequest
            {
                id = "payout-open",
                userId = Bound,
                status = PayoutStatus.PENDING,
                usdAmount = 10,
                requestedAt = DateTime.UtcNow,
            });
            await context.SaveChangesAsync();
        }
        await using var graph = Graph();

        StatusOf(await graph.Unbind().Unbind(Bound, new UnbindAzoaAccountRequest("node rebuilt"), default)).Should().Be(409);
    }

    [PostgresFact]
    public async Task Unbind_WithOnlyFinishedValue_ClearsTheBinding()
    {
        await using (var context = NewContext())
        {
            context.Set<EconomicSettlement>().Add(Settlement("settlement-done", EconomicSettlementStatus.CONFIRMED));
            await context.SaveChangesAsync();
        }
        await using var graph = Graph();

        StatusOf(await graph.Unbind().Unbind(Bound, new UnbindAzoaAccountRequest("node rebuilt"), default)).Should().Be(200);

        await using var verify = NewContext();
        (await verify.Users.SingleAsync(u => u.id == Bound)).azoaAvatarId.Should().BeNull();
    }

    [PostgresTheory]
    [InlineData("only-in-window", false)]
    [InlineData("mixed-held-and-released", true)]
    public async Task Reconcile_WithFundsInsideAHoldWindow_CannotVerify_AndDoesNotStamp(string why, bool alsoReleased)
    {
        // The node's balance semantics for held funds are unknown, so a hold window must never read as drift or as ok.
        await SeedFundingAsync("key-held", receiptCents: 10_000, platformBaseUnits: 1_000_000,
            releaseNotBefore: DateTime.UtcNow.AddDays(3), holdReference: "hold-1");
        if (alsoReleased)
            await SeedFundingAsync("key-released", receiptCents: 5_000, platformBaseUnits: 500_000,
                releaseNotBefore: DateTime.UtcNow.AddDays(-3), holdReference: "hold-2");
        _node = new FakeNode { [PlatformAsset] = 1_500_000 };
        await using var graph = Graph();

        var result = await graph.Treasury().Reconcile(default);

        StatusOf(result).Should().Be(503, why);
        ReasonOf(result).Should().Be("cannot_verify");
        (await TreasurySnapshotAsync()).LastReconciledAt.Should().BeNull();
    }

    [PostgresFact]
    public async Task Reconcile_WhenTheHoldWindowHasPassed_ComparesAndStamps()
    {
        await SeedFundingAsync("key-released", receiptCents: 10_000, platformBaseUnits: 1_000_000,
            releaseNotBefore: DateTime.UtcNow.AddDays(-3), holdReference: "hold-2");
        _node = new FakeNode { [PlatformAsset] = 1_000_000 };
        await using var graph = Graph();

        StatusOf(await graph.Treasury().Reconcile(default)).Should().Be(200);

        (await TreasurySnapshotAsync()).LastReconciledAt.Should().NotBeNull();
    }

    [PostgresTheory]
    [InlineData("another-project")]
    [InlineData("not-settled")]
    public async Task Reconcile_WhenTheReceiptKeyMatchesTheWrongIntent_CannotVerify(string kind)
    {
        // The matching intent belongs to another project, or never settled: it cannot attest this project's money.
        await SeedFundingAsync(
            "key-1", receiptCents: 10_000, platformBaseUnits: 1_000_000,
            intentProjectId: kind == "another-project" ? "project-other" : ProjectId,
            intentStatus: kind == "not-settled" ? FundingIntentStatus.HOLDING : FundingIntentStatus.SETTLED);
        _node = new FakeNode { [PlatformAsset] = 1_000_000 };
        await using var graph = Graph();

        var result = await graph.Treasury().Reconcile(default);

        StatusOf(result).Should().Be(503);
        ReasonOf(result).Should().Be("cannot_verify");
        (await TreasurySnapshotAsync()).LastReconciledAt.Should().BeNull();
    }

    // -- Service-level ledger switch ---------------------------------------------------------------

    [PostgresFact]
    public async Task TreasuryService_WithTheSwitchAbsent_RefusesTheLedgerWrites_ForAnyCaller()
    {
        await using var graph = Graph();
        var service = graph.Resolve<ITreasuryService>();
        var before = await TreasurySnapshotAsync();

        (await service.ProcessFundingInflowAsync(500, ProjectId)).Type.Should().Be(ResultType.Forbidden);
        (await service.ApplyIndexFundReturnAsync()).Type.Should().Be(ResultType.Forbidden);
        (await service.RebalanceIfNeededAsync(1_000_000)).Type.Should().Be(ResultType.Forbidden);

        (await TreasurySnapshotAsync()).Should().Be(before);
    }

    // -- Trust protection per investment -----------------------------------------------------------

    [PostgresFact]
    public async Task TrustProtection_WithTwoInvestmentsByOneUser_QueuesTwoPayouts_AndARerunQueuesNone()
    {
        await using (var context = NewContext())
        {
            context.Set<ProjectInvestment>().Add(new ProjectInvestment
            {
                id = "investment-2",
                projectTokenConfigId = ConfigId,
                userId = Backer,
                usdAmount = 40,
                tokenAmount = 4,
                investedAt = DateTime.UtcNow,
                protectionEligible = true,
            });
            // An unrelated priced (sale-style) INVESTOR payout must not suppress either investment's payout.
            context.Set<PayoutRequest>().Add(new PayoutRequest
            {
                id = "unrelated",
                userId = Backer,
                sourceProjectTokenConfigId = ConfigId,
                sourceTokenAmount = 0,
                holderClass = TokenHolderClass.INVESTOR,
                status = PayoutStatus.COMPLETED,
                ardaMinorUnits = 5,
                usdAmount = 1,
                requestedAt = DateTime.UtcNow,
            });
            await context.SaveChangesAsync();
        }
        await using var graph = Graph(("Treasury:EnableTrustProtection", "true"));
        var tokens = graph.Resolve<IProjectTokenService>();

        (await tokens.ProcessInvestorTrustProtectionAsync(ConfigId)).IsSuccess.Should().BeTrue();
        (await tokens.ProcessInvestorTrustProtectionAsync(ConfigId)).IsSuccess.Should().BeTrue();

        await using var verify = NewContext();
        var queued = await verify.Set<PayoutRequest>().Where(p => p.requestKey != null).ToListAsync();
        queued.Select(p => p.requestKey).Should().BeEquivalentTo(
            new[] { "trust-protection:" + InvestmentId, "trust-protection:investment-2" });
        queued.Sum(p => p.usdAmount).Should().Be(70);
    }

    [PostgresTheory]
    [InlineData(PayoutStatus.PENDING, 0)]
    [InlineData(PayoutStatus.COMPLETED, 0)]
    [InlineData(PayoutStatus.CANCELLED, 1)]
    public async Task TrustProtection_WithALegacyPayoutWithoutAKey_BlocksRequeueingUnlessItDied(PayoutStatus legacyStatus, int expectedNew)
    {
        // Rows the old code queued carry no requestKey and no investment id; a live one must not be paid twice.
        await using (var context = NewContext())
        {
            context.Set<PayoutRequest>().Add(new PayoutRequest
            {
                id = "legacy",
                userId = Backer,
                sourceProjectTokenConfigId = ConfigId,
                sourceTokenAmount = 0,
                holderClass = TokenHolderClass.INVESTOR,
                status = legacyStatus,
                usdAmount = 50,
                requestedAt = DateTime.UtcNow,
            });
            await context.SaveChangesAsync();
        }
        await using var graph = Graph(("Treasury:EnableTrustProtection", "true"));

        (await graph.Resolve<IProjectTokenService>().ProcessInvestorTrustProtectionAsync(ConfigId)).IsSuccess.Should().BeTrue();

        await using var verify = NewContext();
        (await verify.Set<PayoutRequest>().CountAsync(p => p.requestKey != null)).Should().Be(expectedNew);
    }

    // -- Unbind: every kind of open value ------------------------------------------------------------

    [PostgresTheory]
    [InlineData("settlement-submitted")]
    [InlineData("hold-not-released")]
    [InlineData("payout-pending")]
    [InlineData("funding-intent-holding")]
    [InlineData("funding-intent-draft")]
    [InlineData("funding-intent-settled-inside-hold-window")]
    [InlineData("task-escrow-funded")]
    [InlineData("task-escrow-disputed")]
    [InlineData("live-sale-quote")]
    public async Task Unbind_WithAnyKindOfOpenValue_IsRefused_AndTheBindingIsUntouched(string kind)
    {
        await SeedValueAsync(kind);
        await using var graph = Graph();

        var result = await graph.Unbind().Unbind(Bound, new UnbindAzoaAccountRequest("node rebuilt"), default);

        StatusOf(result).Should().Be(409, kind);
        await using var verify = NewContext();
        (await verify.Users.SingleAsync(u => u.id == Bound)).azoaAvatarId.Should().Be("avatar-1");
    }

    [PostgresFact]
    public async Task Unbind_WhenEveryKindOfValueIsTerminal_ClearsTheBinding()
    {
        foreach (var kind in new[]
                 {
                     "settlement-confirmed", "hold-released", "payout-completed", "funding-intent-settled-past-window",
                     "funding-intent-cancelled", "task-escrow-released", "expired-sale-quote",
                 })
            await SeedValueAsync(kind);
        await using var graph = Graph();

        StatusOf(await graph.Unbind().Unbind(Bound, new UnbindAzoaAccountRequest("node rebuilt"), default)).Should().Be(200);

        await using var verify = NewContext();
        (await verify.Users.SingleAsync(u => u.id == Bound)).azoaAvatarId.Should().BeNull();
    }

    [PostgresFact]
    public async Task Unbind_RacingAnInFlightSettlement_WaitsForIt_ThenRefuses()
    {
        // The settlement's FK insert holds FOR KEY SHARE on the user row, which the unbind's FOR UPDATE must wait for.
        await using var writer = NewContext();
        await using var transaction = await writer.Database.BeginTransactionAsync();
        writer.Set<EconomicSettlement>().Add(Settlement("settlement-racing", EconomicSettlementStatus.AUTHORIZED));
        await writer.SaveChangesAsync();

        await using var graph = Graph();
        var unbind = Task.Run(async () =>
            await graph.Unbind().Unbind(Bound, new UnbindAzoaAccountRequest("node rebuilt"), default));

        await Task.Delay(1500);
        unbind.IsCompleted.Should().BeFalse("the unbind must wait for the uncommitted settlement, not read around it");
        await transaction.CommitAsync();

        StatusOf(await unbind.WaitAsync(TimeSpan.FromSeconds(30))).Should().Be(409);
        await using var verify = NewContext();
        (await verify.Users.SingleAsync(u => u.id == Bound)).azoaAvatarId.Should().Be("avatar-1");
        (await verify.Set<EconomicSettlement>().CountAsync(s => s.id == "settlement-racing")).Should().Be(1);
    }

    // -- Harness -----------------------------------------------------------------------------------

    private static string? ReasonOf(IActionResult result)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(((ObjectResult)result).Value);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty("reason", out var reason) ? reason.GetString() : null;
    }

    private async Task SeedValueAsync(string kind)
    {
        await using var context = NewContext();
        var now = DateTime.UtcNow;
        switch (kind)
        {
            case "settlement-submitted":
                context.Set<EconomicSettlement>().Add(Settlement("s-" + kind, EconomicSettlementStatus.SUBMITTED));
                break;
            case "settlement-confirmed":
                context.Set<EconomicSettlement>().Add(Settlement("s-" + kind, EconomicSettlementStatus.CONFIRMED));
                break;
            case "hold-not-released":
            case "hold-released":
                context.Set<TokenAllocation>().Add(new TokenAllocation
                {
                    id = "a-" + kind,
                    projectTokenConfigId = ConfigId,
                    recipientUserId = Bound,
                    holdId = "hold-" + kind,
                    holdState = kind == "hold-released" ? "Released" : "Held",
                    status = AllocationStatus.DISTRIBUTED,
                    holderClass = TokenHolderClass.CONTRIBUTOR,
                    createdAt = now,
                    updatedAt = now,
                });
                break;
            case "payout-pending":
            case "payout-completed":
                context.Set<PayoutRequest>().Add(new PayoutRequest
                {
                    id = "p-" + kind,
                    userId = Bound,
                    status = kind == "payout-pending" ? PayoutStatus.PENDING : PayoutStatus.COMPLETED,
                    usdAmount = 10,
                    requestedAt = now,
                });
                break;
            case "funding-intent-holding":
                context.Set<FundingIntent>().Add(Intent(kind, FundingIntentStatus.HOLDING, null));
                break;
            case "funding-intent-draft":
                context.Set<FundingIntent>().Add(Intent(kind, FundingIntentStatus.DRAFT, null));
                break;
            case "funding-intent-settled-inside-hold-window":
                context.Set<FundingIntent>().Add(Intent(kind, FundingIntentStatus.SETTLED, now.AddDays(2)));
                break;
            case "funding-intent-settled-past-window":
                context.Set<FundingIntent>().Add(Intent(kind, FundingIntentStatus.SETTLED, now.AddDays(-2)));
                break;
            case "funding-intent-cancelled":
                context.Set<FundingIntent>().Add(Intent(kind, FundingIntentStatus.CANCELLED, null));
                break;
            case "task-escrow-funded":
            case "task-escrow-disputed":
            case "task-escrow-released":
                context.Set<ProjectTask>().Add(new ProjectTask
                {
                    id = "t-" + kind,
                    projectId = ProjectId,
                    title = kind,
                    status = ArdaNova.Domain.Models.Enums.TaskStatus.TODO,
                    priority = TaskPriority.MEDIUM,
                    taskType = TaskType.FEATURE,
                    createdAt = now,
                    updatedAt = now,
                });
                context.Set<ProjectShare>().Add(new ProjectShare
                {
                    id = "share-" + kind,
                    projectId = ProjectId,
                    name = "Share",
                    symbol = "SHR",
                    allocation = "{}",
                    createdAt = now,
                    updatedAt = now,
                });
                context.Set<TaskEscrow>().Add(new TaskEscrow
                {
                    id = "e-" + kind,
                    taskId = "t-" + kind,
                    funderId = Bound,
                    shareId = "share-" + kind,
                    amount = 10,
                    status = kind switch
                    {
                        "task-escrow-funded" => EscrowStatus.FUNDED,
                        "task-escrow-disputed" => EscrowStatus.DISPUTED,
                        _ => EscrowStatus.RELEASED,
                    },
                    createdAt = now,
                });
                break;
            case "live-sale-quote":
            case "expired-sale-quote":
                context.Set<PayoutSaleQuote>().Add(new PayoutSaleQuote
                {
                    id = "q-" + kind,
                    userId = Bound,
                    projectTokenConfigId = ConfigId,
                    holderClass = TokenHolderClass.CONTRIBUTOR,
                    commandJson = "{}",
                    createdAt = now.AddHours(-2),
                    expiresAt = kind == "live-sale-quote" ? now.AddHours(1) : now.AddHours(-1),
                });
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }

        await context.SaveChangesAsync();
    }

    private static FundingIntent Intent(string id, FundingIntentStatus status, DateTime? releaseNotBefore) => new()
    {
        id = "fi-" + id,
        semanticKey = "semantic-" + id,
        idempotencyKey = "idem-" + id,
        status = status,
        funderUserId = Bound,
        projectId = ProjectId,
        projectTokenConfigId = ConfigId,
        releaseNotBefore = releaseNotBefore,
        eligibilitySnapshot = "{}",
        termsSnapshot = "{}",
        declaredRateDeclaredAt = DateTime.UtcNow,
        createdAt = DateTime.UtcNow,
        updatedAt = DateTime.UtcNow,
    };

    private sealed record TreasurySnapshot(double Index, double Liquid, double Ops, double Inflows, int TransactionCount, DateTime? LastReconciledAt);

    private async Task<TreasurySnapshot> TreasurySnapshotAsync()
    {
        await using var context = NewContext();
        var treasury = await context.Set<PlatformTreasury>().SingleAsync();
        return new TreasurySnapshot(
            treasury.indexFundBalance,
            treasury.liquidReserveBalance,
            treasury.operationsBalance,
            treasury.totalInflows,
            await context.Set<PlatformTreasuryTransaction>().CountAsync(),
            treasury.lastReconciliationAt);
    }

    private static int StatusOf(IActionResult result) => result switch
    {
        ObjectResult { StatusCode: { } code } => code,
        ObjectResult => 200,
        StatusCodeResult status => status.StatusCode,
        _ => throw new InvalidOperationException($"Unexpected {result.GetType().Name}"),
    };

    private ArdaNovaDbContext NewContext() => new(_options!);

    private ServiceGraph Graph(params (string Key, string Value)[] switches)
    {
        var values = switches.ToDictionary(pair => pair.Key, pair => (string?)pair.Value);
        values["ASPNETCORE_ENVIRONMENT"] = "Development";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddApplication();
        services.AddScoped(_ => NewContext());
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IUnitOfWork, UnitOfWorkOverContext>();
        services.AddSingleton<IAzoaValueEligibilityService>(new AlwaysReady());
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IProjectDeletionBlockers, ProjectDeletionBlockers>();
        services.AddScoped<ITaskClaimStore, TaskClaimStore>();
        // The AZOA node is the process edge: nothing here reaches it.
        services.AddSingleton(new Mock<IAzoaCustodialAccountGateway>().Object);
        if (_node is not null)
            services.AddSingleton<IAzoaProjectTreasuryReadModel>(_node);
        return new ServiceGraph(services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }));
    }

    private sealed class ServiceGraph(ServiceProvider provider) : IAsyncDisposable
    {
        private readonly IServiceScope _scope = provider.CreateScope();

        public T Resolve<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

        public TreasuryController Treasury() => Create<TreasuryController>();

        public ProjectTokensController ProjectTokens() => Create<ProjectTokensController>();

        public AdminAzoaBindingController Unbind() => Create<AdminAzoaBindingController>();

        private T Create<T>() where T : ControllerBase
        {
            var controller = ActivatorUtilities.CreateInstance<T>(_scope.ServiceProvider);
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, "operator-1")], "test")),
                },
            };
            return controller;
        }

        public async ValueTask DisposeAsync()
        {
            _scope.Dispose();
            await provider.DisposeAsync();
        }
    }

    private async Task SeedFundingAsync(
        string key,
        long receiptCents,
        long platformBaseUnits,
        DateTime? releaseNotBefore = null,
        string? holdReference = null,
        string? intentProjectId = null,
        FundingIntentStatus intentStatus = FundingIntentStatus.SETTLED)
    {
        await using var context = NewContext();
        context.Set<PlatformTreasuryTransaction>().Add(new PlatformTreasuryTransaction
        {
            id = "receipt-" + key,
            type = PlatformTreasuryTransactionType.FUNDING_INFLOW,
            amountMinorUnits = receiptCents,
            relatedProjectId = ProjectId,
            azoaIdempotencyKey = key,
            chainAssetId = PlatformAsset,
            createdAt = DateTime.UtcNow,
        });
        context.Set<FundingIntent>().Add(new FundingIntent
        {
            id = "intent-" + key,
            semanticKey = "semantic-" + key,
            idempotencyKey = "idem-" + key,
            status = intentStatus,
            funderUserId = Backer,
            projectId = intentProjectId ?? ProjectId,
            releaseNotBefore = releaseNotBefore,
            holdReference = holdReference,
            projectTokenConfigId = ConfigId,
            exchangeIdempotencyKey = key,
            platformAmountBaseUnits = platformBaseUnits,
            usdReferenceMinorUnits = receiptCents,
            eligibilitySnapshot = "{}",
            termsSnapshot = "{}",
            declaredRateDeclaredAt = DateTime.UtcNow,
            createdAt = DateTime.UtcNow,
            updatedAt = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    /// <summary>The node, faked at the edge: a balance per asset id, and a failure for any asset it does not know.</summary>
    private sealed class FakeNode : Dictionary<string, long>, IAzoaProjectTreasuryReadModel
    {
        public List<string?> AssetsRead { get; } = new();

        public Task<Result<ProjectTreasuryBalance>> GetBalanceAsync(
            string chainType, string projectReference, string? assetId, CancellationToken ct = default)
        {
            AssetsRead.Add(assetId);
            return Task.FromResult(assetId is not null && TryGetValue(assetId, out var balance)
                ? Result<ProjectTreasuryBalance>.Success(
                    new ProjectTreasuryBalance(projectReference, chainType, "ADDR", assetId, balance, DateTimeOffset.UtcNow))
                : Result<ProjectTreasuryBalance>.Failure("node unreachable"));
        }
    }

    private sealed class AlwaysReady : IAzoaValueEligibilityService
    {
        public Task<Result<AzoaCustodialAccountStatusDto>> RequireReadyAsync(
            string userId, string action, CancellationToken ct = default)
            => Task.FromResult(Result<AzoaCustodialAccountStatusDto>.Success(new AzoaCustodialAccountStatusDto()));
    }

    private static EconomicSettlement Settlement(string id, EconomicSettlementStatus status) => new()
    {
        id = id,
        idempotencyKey = id,
        status = status,
        beneficiaryUserId = Bound,
        assetCode = "USD",
        createdAt = DateTime.UtcNow,
        updatedAt = DateTime.UtcNow,
    };

    private static async Task SeedAsync(ArdaNovaDbContext context)
    {
        var at = DateTime.UtcNow.AddDays(-30);
        foreach (var id in new[] { Founder, Backer, Bound })
            context.Users.Add(new User
            {
                id = id,
                email = $"{id}@example.test",
                name = id,
                createdAt = at,
                updatedAt = at,
                azoaAvatarId = id == Bound ? "avatar-1" : null,
                azoaWalletId = id == Bound ? "wallet-1" : null,
            });
        context.Projects.Add(new Project
        {
            id = ProjectId,
            title = "Barn raising",
            slug = ProjectId,
            description = "A community project.",
            problemStatement = "Something is missing.",
            solution = "Build it together.",
            categories = "CONSTRUCTION",
            status = ProjectStatus.PUBLISHED,
            createdById = Founder,
            createdAt = at,
            updatedAt = at,
            publishedAt = at,
        });
        context.Projects.Add(new Project
        {
            id = "project-other",
            title = "Other",
            slug = "project-other",
            description = "Another project.",
            problemStatement = "Something is missing.",
            solution = "Build it together.",
            categories = "CONSTRUCTION",
            status = ProjectStatus.PUBLISHED,
            createdById = Founder,
            createdAt = at,
            updatedAt = at,
            publishedAt = at,
        });
        context.Set<PlatformTreasury>().Add(new PlatformTreasury
        {
            id = "treasury-1",
            singletonKey = "platform",
            indexFundBalance = 1000,
            liquidReserveBalance = 100,
            operationsBalance = 100,
            indexFundAllocationPct = 0.4,
            liquidReserveAllocationPct = 0.3,
            operationsAllocationPct = 0.3,
            indexFundAnnualReturn = 0.08,
            platformProfitSharePct = 0.1,
            trustProtectionRate = 0.5,
            ardaAssetId = PlatformAsset,
            updatedAt = at,
        });
        context.Set<ProjectTokenConfig>().Add(new ProjectTokenConfig
        {
            id = ConfigId,
            projectId = ProjectId,
            gateStatus = ProjectGateStatus.FAILED,
            assetId = ProjectAsset,
            treasuryChain = "Algorand",
            treasuryReference = "barn-treasury",
            createdAt = at,
            updatedAt = at,
        });
        context.Set<ProjectInvestment>().Add(new ProjectInvestment
        {
            id = InvestmentId,
            projectTokenConfigId = ConfigId,
            userId = Backer,
            usdAmount = 100,
            tokenAmount = 10,
            investedAt = at,
            protectionEligible = true,
        });
        await context.SaveChangesAsync();
    }
}
