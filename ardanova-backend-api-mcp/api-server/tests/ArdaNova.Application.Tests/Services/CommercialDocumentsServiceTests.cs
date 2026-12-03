using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Azoa;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArdaNova.Application.Tests.Services;

public class CommercialDocumentsServiceTests
{
    private static IConfiguration BuildConfig(Dictionary<string, string?>? values = null)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values ?? new Dictionary<string, string?>())
            .Build();

    private static (
        CommercialDocumentsService Service,
        AzoaDeferralLedger Deferrals,
        InMemoryRepository<CommercialInvoice> Invoices,
        InMemoryRepository<OwnershipReceiptRecord> Receipts,
        InMemoryRepository<AccountDocumentRecord> Documents,
        InMemoryRepository<TokenAllocation> Allocations,
        InMemoryRepository<PayoutRequest> Payouts)
        CreateSut(Dictionary<string, string?>? configValues = null)
    {
        // Signed links refuse to run on an unnamed environment; tests that want the dev fallback key say so.
        configValues ??= new Dictionary<string, string?>();
        configValues.TryAdd("ASPNETCORE_ENVIRONMENT", "Development");
        // Links need a configured address; a test that wants none sets "CommercialLinks:BaseUrl" to "".
        configValues.TryAdd("CommercialLinks:BaseUrl", "https://portal.ardanova.test");
        var config = BuildConfig(configValues);
        var deferrals = new AzoaDeferralLedger(config, NullLogger<AzoaDeferralLedger>.Instance);
        var invoices = new InMemoryRepository<CommercialInvoice>();
        var receipts = new InMemoryRepository<OwnershipReceiptRecord>();
        var documents = new InMemoryRepository<AccountDocumentRecord>();
        var allocations = new InMemoryRepository<TokenAllocation>();
        var payouts = new InMemoryRepository<PayoutRequest>();
        var unitOfWork = new InMemoryUnitOfWork();

        var service = new CommercialDocumentsService(
            invoices,
            receipts,
            documents,
            unitOfWork,
            config,
            deferrals,
            allocations,
            payouts);

        return (service, deferrals, invoices, receipts, documents, allocations, payouts);
    }

    [Fact]
    public async Task MintSignedAccessLink_WhenAllCredentialsConfigured_ReturnsActiveLinkAndVerifies()
    {
        var (service, deferrals, _, _, _, _, _) = CreateSut(new Dictionary<string, string?>
        {
            ["Azoa:Mode"] = "Live",
            ["Azoa:BaseUrl"] = "https://azoa.example.internal",
            ["Azoa:TenantId"] = Guid.NewGuid().ToString(),
            ["Azoa:CustodyApiKey"] = "custody-secret-key-123",
            ["Azoa:ValueApiKey"] = "value-secret-key-123",
            ["Azoa:Identomat:BaseUrl"] = "https://identomat.example.com",
            ["Azoa:Identomat:ApiKey"] = "identomat-key-123",
            ["Azoa:CashOut:VendorApiKey"] = "bank-payout-key-123",
            ["Azoa:CashOut:SettlementAccountId"] = "acct-settlement-01",
            ["Azoa:EnableCashOut"] = "true",
            ["CommercialLinks:HmacKey"] = "unit-test-hmac-signing-secret-32chars!",
            ["CommercialLinks:BaseUrl"] = "https://portal.ardanova.test"
        });

        deferrals.GetEntries().Where(e => e.Status == "deferred").Should().BeEmpty();

        var result = await service.MintSignedAccessLinkAsync(
            "user_abc",
            new MintSignedAccessLinkRequest(
                Scope: CommercialAccessLinkScopes.CashOut,
                ReturnUrl: "https://portal.ardanova.test/portfolio/withdraw",
                ExpiresInMinutes: 20));

        result.IsSuccess.Should().BeTrue();
        var link = result.Value!;
        link.DeferralStatus.Should().Be("active");
        link.DeferredReason.Should().BeNull();
        link.SignedUrl.Should().StartWith("https://portal.ardanova.test/access/cash_out?");
        link.SignedUrl.Should().Contain("sig=");

        (await service.VerifySignedAccessLinkAsync(
            link.ExternalSubject,
            link.Scope,
            link.TargetResourceId,
            link.RideAlongToken,
            link.ExpiresAt,
            link.Signature,
            link.ReturnUrl)).Should().BeTrue();

        // returnUrl is signed: swapping it (even to another allowed same-site address) must not verify.
        (await service.VerifySignedAccessLinkAsync(
            link.ExternalSubject,
            link.Scope,
            link.TargetResourceId,
            link.RideAlongToken,
            link.ExpiresAt,
            link.Signature,
            "https://portal.ardanova.test/settings")).Should().BeFalse();
        (await service.VerifySignedAccessLinkAsync(
            link.ExternalSubject,
            link.Scope,
            link.TargetResourceId,
            link.RideAlongToken,
            link.ExpiresAt,
            link.Signature,
            "https://evil.example/steal")).Should().BeFalse();

        (await service.VerifySignedAccessLinkAsync(
            "user_tampered",
            link.Scope,
            link.TargetResourceId,
            link.RideAlongToken,
            link.ExpiresAt,
            link.Signature,
            link.ReturnUrl)).Should().BeFalse();

        (await service.VerifySignedAccessLinkAsync(
            link.ExternalSubject,
            link.Scope,
            link.TargetResourceId,
            link.RideAlongToken,
            DateTime.UtcNow.AddMinutes(-1),
            link.Signature,
            link.ReturnUrl)).Should().BeFalse();
    }

    [Fact]
    public async Task MintSignedAccessLink_InProductionWithoutHmacKey_FailsClosed()
    {
        var (service, _, _, _, _, _, _) = CreateSut(new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Production"
        });

        var result = await service.MintSignedAccessLinkAsync(
            "user_prod",
            new MintSignedAccessLinkRequest(CommercialAccessLinkScopes.Consent));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("COMMERCIAL_LINK_SIGNING_KEY_REQUIRED");
    }

    [Fact]
    public async Task MintSignedAccessLink_WithNoBaseAddress_RefusesAndNeverInventsAHost()
    {
        var (unconfigured, _, _, _, _, _, _) = CreateSut(new Dictionary<string, string?> { ["CommercialLinks:BaseUrl"] = "" });
        var refused = await unconfigured.MintSignedAccessLinkAsync(
            "user_nobase", new MintSignedAccessLinkRequest(CommercialAccessLinkScopes.Consent, ReturnUrl: "/settings/verification"));

        refused.IsSuccess.Should().BeFalse();
        refused.Error.Should().Contain("COMMERCIAL_LINK_BASE_URL_REQUIRED");
        refused.Value.Should().BeNull();

        var (configured, _, _, _, _, _, _) = CreateSut(new Dictionary<string, string?> { ["CommercialLinks:BaseUrl"] = "https://app.example.test/" });
        var minted = (await configured.MintSignedAccessLinkAsync(
            "user_base", new MintSignedAccessLinkRequest(CommercialAccessLinkScopes.Consent))).Value!;

        minted.SignedUrl.Should().StartWith("https://app.example.test/access/consent?");
    }

    [Fact]
    public async Task MintSignedAccessLink_SurvivesTheSdkRideAlongRoundTripThroughUnixSeconds()
    {
        var (service, _, _, _, _, _, _) = CreateSut();
        var link = (await service.MintSignedAccessLinkAsync(
            "user_ride", new MintSignedAccessLinkRequest(CommercialAccessLinkScopes.Consent))).Value!;

        // What the SDK's ride-along URL carries (`exp` in Unix seconds) and what a consumer sends back to verify.
        var exp = new DateTimeOffset(link.ExpiresAt).ToUnixTimeSeconds();
        var restored = DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;

        (await service.VerifySignedAccessLinkAsync(
            link.ExternalSubject, link.Scope, link.TargetResourceId, link.RideAlongToken, restored, link.Signature, link.ReturnUrl))
            .Should().BeTrue();
    }

    [Fact]
    public async Task MintSignedAccessLink_WithUnnamedEnvironmentAndNoKey_FailsClosed()
    {
        // A deployment that never names its environment must not fall back to the key that is in the source.
        var config = BuildConfig();
        var service = new CommercialDocumentsService(
            new InMemoryRepository<CommercialInvoice>(), new InMemoryRepository<OwnershipReceiptRecord>(),
            new InMemoryRepository<AccountDocumentRecord>(), new InMemoryUnitOfWork(), config);

        var result = await service.MintSignedAccessLinkAsync(
            "user_unnamed", new MintSignedAccessLinkRequest(CommercialAccessLinkScopes.Consent));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("COMMERCIAL_LINK_SIGNING_KEY_REQUIRED");
    }

    [Theory]
    [InlineData("https://evil.example/steal", null)]
    [InlineData("//evil.example/steal", null)]
    [InlineData(null, "inv_1|kyc")]
    public async Task MintSignedAccessLink_RefusesOffSiteReturnAndDelimiterTargets(string? returnUrl, string? target)
    {
        var (service, _, _, _, _, _, _) = CreateSut(new Dictionary<string, string?>
        {
            ["CommercialLinks:BaseUrl"] = "https://portal.ardanova.test"
        });

        var result = await service.MintSignedAccessLinkAsync(
            "user_abc",
            new MintSignedAccessLinkRequest(CommercialAccessLinkScopes.Consent, target, returnUrl));

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task StartOrGetIdentomatSession_WhenVendorCredentialsPresent_NeverInventsAVendorSession()
    {
        var (service, _, _, _, _, _, _) = CreateSut(new Dictionary<string, string?>
        {
            ["Azoa:Identomat:BaseUrl"] = "https://identomat.example.com",
            ["Azoa:Identomat:ApiKey"] = "identomat-key-123"
        });

        var session = (await service.StartOrGetIdentomatSessionAsync("user_kyc_2")).Value!;

        session.Status.Should().Be("PendingVendorCredentials");
        session.VerificationUrl.Should().BeNull();
        session.DeferredReason.Should().Be(AzoaDeferralReasons.IdentomatClientNotImplemented);
    }

    [Fact]
    public async Task StartOrGetIdentomatSession_WhenVendorKeysMissing_LogsDeferralAndReturnsPreviewUrl()
    {
        var (service, deferrals, _, _, _, _, _) = CreateSut(new Dictionary<string, string?>
        {
            ["Azoa:Mode"] = "Simulated"
        });

        var sessionResult = await service.StartOrGetIdentomatSessionAsync(
            "user_kyc_1",
            new StartIdentomatSessionRequest(ReturnUrl: "/settings/verification"));

        sessionResult.IsSuccess.Should().BeTrue();
        var session = sessionResult.Value!;
        session.Provider.Should().Be("Identomat");
        session.Status.Should().Be("PendingVendorCredentials");
        session.DeferralLogged.Should().BeTrue();
        session.DeferredReason.Should().Be(AzoaDeferralReasons.IdentomatVendorCredentialsPending);
        session.VerificationUrl.Should().BeNull();
        session.SignedAccessUrl.Should().NotBeNullOrWhiteSpace();

        deferrals.HasUnresolvedDeferral(AzoaDeferralReasons.AzoaNodeTransportUnconfigured).Should().BeTrue();
        deferrals.HasUnresolvedDeferral(AzoaDeferralReasons.IdentomatVendorCredentialsPending).Should().BeTrue();
        deferrals.HasUnresolvedDeferral(AzoaDeferralReasons.LiveBankPayoutCredentialsPending).Should().BeTrue();
    }

    [Fact]
    public void AzoaDeferralLedger_TransitionsDeferredToResolvedWhenKeysAppear()
    {
        var mutable = new Dictionary<string, string?>
        {
            ["Azoa:Mode"] = "Simulated"
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(mutable).Build();
        var ledger = new AzoaDeferralLedger(config, NullLogger<AzoaDeferralLedger>.Instance);

        ledger.HasUnresolvedDeferral(AzoaDeferralReasons.IdentomatVendorCredentialsPending).Should().BeTrue();

        config["Azoa:Identomat:BaseUrl"] = "https://identomat.vendor.example";
        config["Azoa:Identomat:ApiKey"] = "identomat-live-key";
        ledger.EvaluateAndRecordConfiguredGaps();

        ledger.HasUnresolvedDeferral(AzoaDeferralReasons.IdentomatVendorCredentialsPending).Should().BeFalse();
        ledger.GetEntries()
            .Single(e => e.ReasonCode == AzoaDeferralReasons.IdentomatVendorCredentialsPending)
            .Status.Should().Be("resolved");
    }

    [Fact]
    public async Task InvoiceLifecycle_CreatePayVoidAndEnforceCrossActorIsolation()
    {
        var (service, _, invoices, _, _, _, _) = CreateSut(new Dictionary<string, string?>
        {
            ["CommercialDocuments:AllowIssuerAttestedPay"] = "true",
        });

        var created = await service.CreateInvoiceAsync(
            "actor_a",
            new CreateCommercialInvoiceRequest(
                Title: "Milestone Sprint Retainer",
                ProjectId: "proj_99",
                CurrencyCode: "eur",
                LineItems: new[]
                {
                    new InvoiceLineItemDto("Engineering Hours", 2, 15000, 30000),
                    new InvoiceLineItemDto("Design Review", 1, 5000, 5000)
                },
                FeeMinorUnits: 500));

        created.IsSuccess.Should().BeTrue();
        var inv = created.Value!;
        inv.InvoiceNumber.Should().StartWith("INV-");
        inv.CurrencyCode.Should().Be("USD");
        inv.SubtotalMinorUnits.Should().Be(35000);
        inv.FeeMinorUnits.Should().Be(0, "a caller-supplied fee is ignored");
        inv.TotalMinorUnits.Should().Be(35000);
        inv.Status.Should().Be(CommercialInvoiceStatuses.Open);
        inv.PaymentLinkUrl.Should().Contain("/access/invoice_pay?");

        var crossRead = await service.GetInvoiceAsync("actor_b", inv.Id);
        crossRead.IsSuccess.Should().BeFalse();

        var crossPay = await service.MarkInvoicePaidAsync("actor_b", inv.Id);
        crossPay.IsSuccess.Should().BeFalse();

        var paid = await service.MarkInvoicePaidAsync("actor_a", inv.Id);
        paid.IsSuccess.Should().BeTrue();
        paid.Value!.Status.Should().Be(CommercialInvoiceStatuses.Paid);
        paid.Value.PaidAt.Should().NotBeNull();

        var voidPaid = await service.VoidInvoiceAsync("actor_a", inv.Id);
        voidPaid.IsSuccess.Should().BeFalse();

        var second = await service.CreateInvoiceAsync(
            "actor_a",
            new CreateCommercialInvoiceRequest(
                Title: "Draft Retainer",
                LineItems: new[] { new InvoiceLineItemDto("Consulting", 1, 2000, 2000) }));

        var voided = await service.VoidInvoiceAsync("actor_a", second.Value!.Id);
        voided.IsSuccess.Should().BeTrue();
        voided.Value!.Status.Should().Be(CommercialInvoiceStatuses.Void);
        voided.Value.VoidedAt.Should().NotBeNull();

        var payVoided = await service.MarkInvoicePaidAsync("actor_a", second.Value.Id);
        payVoided.IsSuccess.Should().BeFalse();

        (await service.ListInvoicesAsync("actor_a")).Value.Should().HaveCount(2);
        invoices.Query().Count().Should().Be(2);
    }

    [Fact]
    public async Task PaymentRequests_CreateAndListFiltersOutRegularInvoices()
    {
        var (service, _, _, _, _, _, _) = CreateSut();

        await service.CreateInvoiceAsync(
            "actor_req",
            new CreateCommercialInvoiceRequest(
                Title: "Standard Invoice",
                LineItems: new[] { new InvoiceLineItemDto("Item", 1, 1000, 1000) }));

        var reqResult = await service.CreatePaymentRequestAsync(
            "actor_req",
            new CreatePaymentRequestInput(
                Title: "Settlement Top-up",
                AmountMinorUnits: 4200,
                CurrencyCode: "USD",
                Memo: "Escrow funding request"));

        reqResult.IsSuccess.Should().BeTrue();
        reqResult.Value!.RequestNumber.Should().StartWith("REQ-");
        reqResult.Value.AmountMinorUnits.Should().Be(4200);
        reqResult.Value.Memo.Should().Be("Escrow funding request");
        reqResult.Value.PaymentLinkUrl.Should().Contain("/access/invoice_pay?");

        var listed = await service.ListPaymentRequestsAsync("actor_req");
        listed.IsSuccess.Should().BeTrue();
        listed.Value.Should().HaveCount(1);
        listed.Value![0].Id.Should().Be(reqResult.Value.Id);
    }

    private const string NotFoundForAccount = "Allocation or completed sale not found for this account.";

    [Theory]
    [InlineData("alloc_other", "holder_1")]    // someone else's DISTRIBUTED allocation
    [InlineData("sale_other", "holder_1")]     // someone else's COMPLETED sale
    [InlineData("sale_pending", "holder_1")]   // own sale that has not completed
    [InlineData("alloc_revoked", "holder_1")]  // own allocation that was revoked, chain hash still set
    [InlineData("alloc_reserved", "holder_1")] // own allocation not yet distributed
    [InlineData("nothing_here", "holder_1")]   // absent: must be indistinguishable from the rows above
    public async Task OwnershipReceipt_RefusesEveryUnreceiptableRecordWithOneIdenticalAnswer(string recordId, string actor)
    {
        var (service, _, _, receipts, _, allocations, payouts) = CreateSut();
        TokenAllocation Allocation(string id, string owner, AllocationStatus status) => new()
        {
            id = id, projectTokenConfigId = "ptc_1", recipientUserId = owner, tokenAmount = 5, status = status,
            holderClass = TokenHolderClass.CONTRIBUTOR, distributionTxHash = "0xTX",
            createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow
        };
        PayoutRequest Sale(string id, string owner, PayoutStatus status) => new()
        {
            id = id, userId = owner, sourceTokenAmount = 5, usdReferenceMinorUnits = 100, status = status,
            holderClass = TokenHolderClass.CONTRIBUTOR, requestedAt = DateTime.UtcNow
        };
        await allocations.AddAsync(Allocation("alloc_other", "someone_else", AllocationStatus.DISTRIBUTED));
        await allocations.AddAsync(Allocation("alloc_revoked", "holder_1", AllocationStatus.REVOKED));
        await allocations.AddAsync(Allocation("alloc_reserved", "holder_1", AllocationStatus.RESERVED));
        await payouts.AddAsync(Sale("sale_other", "someone_else", PayoutStatus.COMPLETED));
        await payouts.AddAsync(Sale("sale_pending", "holder_1", PayoutStatus.PENDING));

        var result = await service.IssueOwnershipReceiptAsync(actor, new IssueOwnershipReceiptRequest(recordId));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(NotFoundForAccount);
        (await receipts.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task OwnershipReceipt_TakesProjectSymbolAndUsdFromServerRows()
    {
        var config = new InMemoryRepository<ProjectTokenConfig>();
        await config.AddAsync(new ProjectTokenConfig { id = "ptc_9", projectId = "proj_9", unitName = "GRN" });
        var allocations = new InMemoryRepository<TokenAllocation>();
        await allocations.AddAsync(new TokenAllocation
        {
            id = "alloc_9", projectTokenConfigId = "ptc_9", recipientUserId = "holder_9", tokenAmount = 7,
            status = AllocationStatus.DISTRIBUTED, holderClass = TokenHolderClass.INVESTOR,
            createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow
        });
        var service = new CommercialDocumentsService(
            new InMemoryRepository<CommercialInvoice>(), new InMemoryRepository<OwnershipReceiptRecord>(),
            new InMemoryRepository<AccountDocumentRecord>(), new InMemoryUnitOfWork(),
            BuildConfig(new Dictionary<string, string?> { ["ASPNETCORE_ENVIRONMENT"] = "Development" }),
            allocationRepository: allocations, tokenConfigRepository: config);

        var receipt = (await service.IssueOwnershipReceiptAsync(
            "holder_9", new IssueOwnershipReceiptRequest("alloc_9", CurrencyCode: "EUR", AssetSymbol: "FAKE"))).Value!;

        receipt.CurrencyCode.Should().Be("USD");
        receipt.AssetSymbol.Should().Be("GRN");
        receipt.ProjectId.Should().Be("proj_9");
    }

    [Fact]
    public async Task OwnershipReceipt_IssueAndVerify_EnforcesOwnershipAndHashIntegrity()
    {
        var (service, _, _, receipts, _, allocations, _) = CreateSut();

        await allocations.AddAsync(new TokenAllocation
        {
            id = "alloc_1",
            projectTokenConfigId = "ptc_1",
            recipientUserId = "holder_1",
            tokenAmount = 250,
            status = AllocationStatus.DISTRIBUTED,
            holderClass = TokenHolderClass.CONTRIBUTOR,
            distributionTxHash = "0xCHAIN_TX_001",
            createdAt = DateTime.UtcNow,
            updatedAt = DateTime.UtcNow
        });

        var crossActor = await service.IssueOwnershipReceiptAsync(
            "holder_other",
            new IssueOwnershipReceiptRequest(AllocationOrSaleId: "alloc_1"));
        crossActor.IsSuccess.Should().BeFalse();

        var invented = await service.IssueOwnershipReceiptAsync(
            "holder_1",
            new IssueOwnershipReceiptRequest(AllocationOrSaleId: "alloc_that_does_not_exist", UnitsFormatted: "1000000"));
        invented.IsSuccess.Should().BeFalse();

        var issued = await service.IssueOwnershipReceiptAsync(
            "holder_1",
            new IssueOwnershipReceiptRequest(
                AllocationOrSaleId: "alloc_1",
                UnitsFormatted: "999999",
                HolderClass: "FOUNDER",
                ChainTxHash: "0xFORGED",
                FiatMinorUnits: 125000,
                AssetSymbol: "ARDA"));

        issued.IsSuccess.Should().BeTrue();
        var receipt = issued.Value!;
        receipt.ReceiptNumber.Should().StartWith("RCPT-");
        // Attested fields come from the allocation row, never from the request.
        receipt.UnitsFormatted.Should().Be("250");
        receipt.HolderClass.Should().Be("CONTRIBUTOR");
        receipt.ChainTxHash.Should().Be("0xCHAIN_TX_001");
        receipt.VerificationStatus.Should().Be(OwnershipReceiptVerificationStatuses.Verified);
        receipt.ContentHash.Should().StartWith("sha256:");

        var verified = await service.VerifyOwnershipReceiptAsync("holder_1", receipt.ReceiptNumber);
        verified.IsSuccess.Should().BeTrue();

        var stored = await receipts.GetByIdAsync(receipt.ReceiptId);
        stored!.unitsAmount = "999999";

        var tampered = await service.VerifyOwnershipReceiptAsync("holder_1", receipt.ReceiptId);
        tampered.IsSuccess.Should().BeFalse();
        tampered.Error.Should().Contain("hash verification failed");
    }

    [Fact]
    public async Task GenerateAccountDocument_AggregatesActorSummaryAndMintsDownloadLink()
    {
        var (service, _, _, _, _, _, payouts) = CreateSut(new Dictionary<string, string?>
        {
            ["CommercialDocuments:AllowIssuerAttestedPay"] = "true",
        });
        await payouts.AddAsync(new PayoutRequest
        {
            id = "sale_77",
            userId = "actor_doc",
            sourceTokenAmount = 100,
            usdReferenceMinorUnits = 8000,
            status = PayoutStatus.COMPLETED,
            holderClass = TokenHolderClass.CONTRIBUTOR,
            requestedAt = DateTime.UtcNow
        });

        var inv = await service.CreateInvoiceAsync(
            "actor_doc",
            new CreateCommercialInvoiceRequest(
                Title: "Advisory Fee",
                LineItems: new[] { new InvoiceLineItemDto("Advisory", 1, 8000, 8000) }));
        await service.MarkInvoicePaidAsync("actor_doc", inv.Value!.Id);

        await service.IssueOwnershipReceiptAsync(
            "actor_doc",
            new IssueOwnershipReceiptRequest(
                AllocationOrSaleId: "sale_77"));

        var docResult = await service.GenerateAccountDocumentAsync(
            "actor_doc",
            new GenerateAccountDocumentRequest(AccountDocumentTypes.MonthlyStatement));

        docResult.IsSuccess.Should().BeTrue();
        var doc = docResult.Value!;
        doc.DocumentType.Should().Be(AccountDocumentTypes.MonthlyStatement);
        doc.ContentHash.Should().StartWith("sha256:");
        doc.DownloadUrl.Should().Contain("/access/statement_view?");
        doc.SummaryMetrics["invoiceCount"].Should().Be("1");
        doc.SummaryMetrics["paidInvoiceMinorUnits"].Should().Be("8000");
        doc.SummaryMetrics["ownershipReceiptCount"].Should().Be("1");
        doc.SummaryMetrics["receiptTotalMinorUnits"].Should().Be("8000");

        var listed = await service.ListAccountDocumentsAsync("actor_doc", AccountDocumentTypes.MonthlyStatement);
        listed.IsSuccess.Should().BeTrue();
        listed.Value.Should().HaveCount(1);
    }
}
