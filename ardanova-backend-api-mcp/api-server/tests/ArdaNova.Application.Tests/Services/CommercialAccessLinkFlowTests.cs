using System.Web;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Azoa;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace ArdaNova.Application.Tests.Services;

/// <summary>Member-minted access links: who may mint what, for whose resource, returning where. See Implementations/AGENTS.md §Access links.</summary>
public class CommercialAccessLinkFlowTests
{
    private const string MemberA = "member_a";
    private const string MemberB = "member_b";
    private const string Origin = "https://portal.ardanova.test";

    private sealed class Rig(
        CommercialDocumentsService service,
        IConfigurationRoot config,
        InMemoryRepository<CommercialInvoice> invoices,
        InMemoryRepository<TokenAllocation> allocations)
    {
        public CommercialDocumentsService Service { get; } = service;
        public IConfigurationRoot Config { get; } = config;
        public InMemoryRepository<CommercialInvoice> Invoices { get; } = invoices;
        public InMemoryRepository<TokenAllocation> Allocations { get; } = allocations;
    }

    private static Rig NewRig(params (string Key, string Value)[] extra)
    {
        var values = new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Production",
            ["CommercialLinks:HmacKey"] = "flow-test-hmac-signing-secret-32chars!!",
            ["CommercialLinks:BaseUrl"] = Origin
        };
        foreach (var (key, value) in extra) values[key] = value;
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var invoices = new InMemoryRepository<CommercialInvoice>();
        var allocations = new InMemoryRepository<TokenAllocation>();
        var service = new CommercialDocumentsService(
            invoices, new InMemoryRepository<OwnershipReceiptRecord>(), new InMemoryRepository<AccountDocumentRecord>(),
            new InMemoryUnitOfWork(), config, allocationRepository: allocations);
        return new Rig(service, config, invoices, allocations);
    }

    private static Task<Result<SignedAccessLinkDto>> Mint(
        Rig rig, string actor, string scope, string? target = null, string? returnUrl = null)
        => rig.Service.MintSignedAccessLinkAsync(actor, new MintSignedAccessLinkRequest(scope, target, returnUrl));

    private static Task<bool> Verify(Rig rig, string subject, SignedAccessLinkDto link)
        => rig.Service.VerifySignedAccessLinkAsync(
            subject, link.Scope, link.TargetResourceId, link.RideAlongToken, link.ExpiresAt, link.Signature, link.ReturnUrl);

    private static async Task<string> InvoiceOf(Rig rig, string owner)
        => (await rig.Service.CreateInvoiceAsync(owner, new CreateCommercialInvoiceRequest(
            Title: "Retainer", LineItems: [new InvoiceLineItemDto("Work", 1, 1000, 1000)]))).Value!.Id;

    private static async Task<OwnershipReceiptDocumentDto> ReceiptOf(Rig rig, string owner)
    {
        await rig.Allocations.AddAsync(new TokenAllocation
        {
            id = $"alloc_{owner}", projectTokenConfigId = "ptc_1", recipientUserId = owner, tokenAmount = 5,
            status = AllocationStatus.DISTRIBUTED, holderClass = TokenHolderClass.CONTRIBUTOR,
            createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow
        });
        return (await rig.Service.IssueOwnershipReceiptAsync(owner, new IssueOwnershipReceiptRequest($"alloc_{owner}"))).Value!;
    }

    private static async Task<string> StatementOf(Rig rig, string owner)
        => (await rig.Service.GenerateAccountDocumentAsync(owner, new GenerateAccountDocumentRequest(
            AccountDocumentTypes.MonthlyStatement))).Value!.DocumentId;

    [Fact]
    public async Task AMemberCannotMintALinkToAnotherMembersInvoiceReceiptOrStatement()
    {
        var rig = NewRig();
        var invoiceId = await InvoiceOf(rig, MemberA);
        var receipt = await ReceiptOf(rig, MemberA);
        var statementId = await StatementOf(rig, MemberA);

        foreach (var (scope, target) in new[]
        {
            (CommercialAccessLinkScopes.InvoicePay, invoiceId),
            (CommercialAccessLinkScopes.ReceiptView, receipt.ReceiptId),
            (CommercialAccessLinkScopes.ReceiptView, receipt.ReceiptNumber),
            (CommercialAccessLinkScopes.StatementView, statementId)
        })
        {
            var refused = await Mint(rig, MemberB, scope, target);
            refused.IsSuccess.Should().BeFalse($"{scope} for someone else's {target}");
            refused.Type.Should().Be(ResultType.Forbidden);
            refused.Value.Should().BeNull();

            var own = await Mint(rig, MemberA, scope, target);
            own.IsSuccess.Should().BeTrue($"the owner may re-issue {scope}");
            (await Verify(rig, MemberA, own.Value!)).Should().BeTrue();
        }
    }

    [Fact]
    public async Task AMissingResourceAndAnotherMembersResourceAreRefusedWithTheSameAnswer()
    {
        var rig = NewRig();
        var invoiceId = await InvoiceOf(rig, MemberA);

        var foreign = await Mint(rig, MemberB, CommercialAccessLinkScopes.InvoicePay, invoiceId);
        var missing = await Mint(rig, MemberB, CommercialAccessLinkScopes.InvoicePay, "inv_does_not_exist");

        foreign.Error.Should().Be(missing.Error);
    }

    [Fact]
    public async Task VerifyRefusesALinkWhoseTargetTheVerifierNoLongerOwns()
    {
        var rig = NewRig();
        var invoiceId = await InvoiceOf(rig, MemberA);
        var link = (await Mint(rig, MemberA, CommercialAccessLinkScopes.InvoicePay, invoiceId)).Value!;
        (await Verify(rig, MemberA, link)).Should().BeTrue();

        var invoice = (await rig.Invoices.GetByIdAsync(invoiceId))!;
        invoice.userId = MemberB;
        await rig.Invoices.UpdateAsync(invoice);

        (await Verify(rig, MemberA, link)).Should().BeFalse();
    }

    [Theory]
    [InlineData(CommercialAccessLinkScopes.Kyc)]
    [InlineData(CommercialAccessLinkScopes.AddFunds)]
    [InlineData("admin_override")]
    [InlineData("")]
    public async Task AScopeOutsideTheMemberAllowListIsRefused(string scope)
    {
        var rig = NewRig(("Azoa:EnableCashOut", "true"), ("Azoa:OnRamp:Enabled", "true"));

        var result = await Mint(rig, MemberA, scope);

        result.IsSuccess.Should().BeFalse();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task AFreeTextTargetOnATargetlessScopeIsRefused()
    {
        var rig = NewRig(("Azoa:EnableCashOut", "true"));

        (await Mint(rig, MemberA, CommercialAccessLinkScopes.Consent, "someone_elses_account")).IsSuccess.Should().BeFalse();
        (await Mint(rig, MemberA, CommercialAccessLinkScopes.CashOut, "someone_elses_account")).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task CashOutLinksNeedTheCashOutSwitchAtMintAndAtVerify()
    {
        var rig = NewRig();
        var off = await Mint(rig, MemberA, CommercialAccessLinkScopes.CashOut);
        off.IsSuccess.Should().BeFalse();
        off.Type.Should().Be(ResultType.Forbidden);
        off.Error.Should().Be(CommercialDocumentsService.AccessLinkSwitchRefusal);

        rig.Config["Azoa:EnableCashOut"] = "true";
        var link = (await Mint(rig, MemberA, CommercialAccessLinkScopes.CashOut, returnUrl: "/portfolio/withdraw")).Value!;
        (await Verify(rig, MemberA, link)).Should().BeTrue();

        rig.Config["Azoa:EnableCashOut"] = "false";
        (await Verify(rig, MemberA, link)).Should().BeFalse();
    }

    [Fact]
    public void TheServiceSwitchKeysAreTheOnesTheMoneySwitchesRead()
    {
        CommercialDocumentsService.CashOutSwitchKey.Should().Be(MoneySwitches.CashOutKey);
        CommercialDocumentsService.OnRampSwitchKey.Should().Be(MoneySwitches.OnRampKey);
    }

    [Theory]
    [InlineData("/%2F%2Fevil.example")]
    [InlineData("//evil.example")]
    [InlineData("https://evil.example")]
    [InlineData("https://evil.example/portfolio")]
    [InlineData("/\\evil")]
    [InlineData("/portfolio%5Cevil")]
    [InlineData("/portfolio/%2e%2e/admin")]
    [InlineData("/portfolio/%252e%252e/admin")]
    [InlineData("/portfolio%0d%0aSet-Cookie:x=1")]
    [InlineData("/portfolioevil")]
    [InlineData("/admin")]
    [InlineData("https://portal.ardanova.test/admin")]
    public async Task AReturnUrlOffTheAllowListOrOffSiteIsRefused(string returnUrl)
    {
        var rig = NewRig();

        var result = await Mint(rig, MemberA, CommercialAccessLinkScopes.Consent, returnUrl: returnUrl);

        result.IsSuccess.Should().BeFalse();
        result.Value.Should().BeNull();
    }

    [Theory]
    [InlineData("/portfolio")]
    [InlineData("/portfolio/withdraw")]
    [InlineData("/settings/verification")]
    [InlineData("/swap")]
    [InlineData("/portfolio/withdraw?note=a%20b")]
    [InlineData("https://portal.ardanova.test/portfolio/add-funds")]
    public async Task AnAllowListedSameOriginReturnPathIsAcceptedAndVerifies(string returnUrl)
    {
        var rig = NewRig();

        var result = await Mint(rig, MemberA, CommercialAccessLinkScopes.Consent, returnUrl: returnUrl);

        result.IsSuccess.Should().BeTrue();
        (await Verify(rig, MemberA, result.Value!)).Should().BeTrue();
    }

    [Fact]
    public async Task TheAccountSetupStepStillMintsConsentAndCashOutWithThePagePath()
    {
        var rig = NewRig(("Azoa:EnableCashOut", "true"));

        foreach (var scope in new[] { CommercialAccessLinkScopes.Consent, CommercialAccessLinkScopes.CashOut })
        {
            var result = await Mint(rig, MemberA, scope, returnUrl: "/portfolio/withdraw");
            result.IsSuccess.Should().BeTrue(scope);
            result.Value!.SignedUrl.Should().StartWith($"{Origin}/access/{scope}?");
        }
    }

    [Fact]
    public async Task InvoiceAndStatementLinksTheServerMintsStillVerifyForTheirOwnerOnly()
    {
        var rig = NewRig();
        var invoice = (await rig.Service.CreateInvoiceAsync(MemberA, new CreateCommercialInvoiceRequest(
            Title: "Retainer", LineItems: [new InvoiceLineItemDto("Work", 1, 1000, 1000)]))).Value!;

        invoice.PaymentLinkUrl.Should().NotBeNullOrWhiteSpace();
        var query = HttpUtility.ParseQueryString(new Uri(invoice.PaymentLinkUrl!).Query);
        var expiresAt = DateTime.Parse(query["expiresAt"]!, null, System.Globalization.DateTimeStyles.RoundtripKind);
        Task<bool> VerifyAs(string subject) => rig.Service.VerifySignedAccessLinkAsync(
            subject, "invoice_pay", query["resource"], query["token"]!, expiresAt, query["sig"]!);

        (await VerifyAs(MemberA)).Should().BeTrue();
        // Another subject fails the signature, and would fail ownership even with a valid one.
        (await VerifyAs(MemberB)).Should().BeFalse();
    }

    [Theory]
    [InlineData("Production", null, null, false)]
    [InlineData("Staging", "shared-actor-secret-value-32-bytes!!", null, false)]
    [InlineData("Staging", null, "dedicated-link-secret-value-32-bytes", true)]
    [InlineData("Development", "shared-actor-secret-value-32-bytes!!", null, true)]
    public async Task TheLinkKeyIsDedicatedOutsideNamedNonProductionEnvironments(
        string environment, string? actorKey, string? linkKey, bool mints)
    {
        var values = new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = environment,
            ["ACTOR_ASSERTION_HMAC_KEY"] = actorKey,
            ["CommercialLinks:HmacKey"] = linkKey,
            ["CommercialLinks:BaseUrl"] = Origin
        };
        var service = new CommercialDocumentsService(
            new InMemoryRepository<CommercialInvoice>(), new InMemoryRepository<OwnershipReceiptRecord>(),
            new InMemoryRepository<AccountDocumentRecord>(), new InMemoryUnitOfWork(),
            new ConfigurationBuilder().AddInMemoryCollection(values).Build());

        var result = await service.MintSignedAccessLinkAsync(
            MemberA, new MintSignedAccessLinkRequest(CommercialAccessLinkScopes.Consent));

        result.IsSuccess.Should().Be(mints);
        if (!mints) result.Error.Should().Contain("COMMERCIAL_LINK_SIGNING_KEY_REQUIRED");
    }
}
