using System.Web;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Infrastructure.Azoa;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace ArdaNova.Application.Tests.Services;

/// <summary>Server-minted access links (invoice, statement): the key, return-URL and ownership rules. See Implementations/AGENTS.md §Access links.</summary>
public class CommercialAccessLinkFlowTests
{
    private const string MemberA = "member_a";
    private const string MemberB = "member_b";
    private const string Origin = "https://portal.ardanova.test";

    private sealed class Rig(
        CommercialDocumentsService service,
        IConfigurationRoot config,
        InMemoryRepository<CommercialInvoice> invoices)
    {
        public CommercialDocumentsService Service { get; } = service;
        public IConfigurationRoot Config { get; } = config;
        public InMemoryRepository<CommercialInvoice> Invoices { get; } = invoices;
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
        var service = new CommercialDocumentsService(
            invoices, new InMemoryRepository<OwnershipReceiptRecord>(), new InMemoryRepository<AccountDocumentRecord>(),
            new InMemoryUnitOfWork(), config);
        return new Rig(service, config, invoices);
    }

    private static async Task<CommercialInvoiceDto> InvoiceFor(Rig rig, string owner, string? returnUrl = null)
        => (await rig.Service.CreateInvoiceAsync(owner, new CreateCommercialInvoiceRequest(
            Title: "Retainer", LineItems: [new InvoiceLineItemDto("Work", 1, 1000, 1000)], ReturnUrl: returnUrl))).Value!;

    private static Task<bool> Verify(Rig rig, string subject, string scope, string link)
    {
        var query = HttpUtility.ParseQueryString(new Uri(link).Query);
        var expiresAt = DateTime.Parse(query["expiresAt"]!, null, System.Globalization.DateTimeStyles.RoundtripKind);
        return rig.Service.VerifySignedAccessLinkAsync(
            subject, scope, query["resource"], query["token"]!, expiresAt, query["sig"]!, query["returnUrl"]);
    }

    [Fact]
    public async Task InvoiceAndStatementLinksTheServerMintsVerifyForTheirOwnerOnly()
    {
        var rig = NewRig();
        var invoice = await InvoiceFor(rig, MemberA);
        var statement = (await rig.Service.GenerateAccountDocumentAsync(MemberA, new GenerateAccountDocumentRequest(
            AccountDocumentTypes.MonthlyStatement))).Value!;

        invoice.PaymentLinkUrl.Should().StartWith($"{Origin}/access/invoice_pay?");
        statement.DownloadUrl.Should().StartWith($"{Origin}/access/statement_view?");
        (await Verify(rig, MemberA, "invoice_pay", invoice.PaymentLinkUrl!)).Should().BeTrue();
        (await Verify(rig, MemberA, "statement_view", statement.DownloadUrl!)).Should().BeTrue();
        // Another subject fails the signature, and would fail ownership even with a valid one.
        (await Verify(rig, MemberB, "invoice_pay", invoice.PaymentLinkUrl!)).Should().BeFalse();
        (await Verify(rig, MemberB, "statement_view", statement.DownloadUrl!)).Should().BeFalse();
    }

    [Fact]
    public async Task VerifyRefusesALinkWhoseTargetTheVerifierNoLongerOwns()
    {
        var rig = NewRig();
        var invoice = await InvoiceFor(rig, MemberA);
        (await Verify(rig, MemberA, "invoice_pay", invoice.PaymentLinkUrl!)).Should().BeTrue();

        var record = (await rig.Invoices.GetByIdAsync(invoice.Id))!;
        record.userId = MemberB;
        await rig.Invoices.UpdateAsync(record);

        (await Verify(rig, MemberA, "invoice_pay", invoice.PaymentLinkUrl!)).Should().BeFalse();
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
    public async Task AReturnUrlOffTheAllowListOrOffSiteMintsNoLinkButTheInvoiceStillCreates(string returnUrl)
    {
        var invoice = await InvoiceFor(NewRig(), MemberA, returnUrl);

        invoice.Id.Should().NotBeNullOrEmpty();
        invoice.PaymentLinkUrl.Should().BeNull();
    }

    [Theory]
    [InlineData("/portfolio")]
    [InlineData("/portfolio/withdraw")]
    [InlineData("/settings/verification")]
    [InlineData("/swap")]
    [InlineData("/portfolio/withdraw?note=a%20b")]
    [InlineData("https://portal.ardanova.test/portfolio/add-funds")]
    public async Task AnAllowListedSameOriginReturnPathMintsALinkThatVerifies(string returnUrl)
    {
        var rig = NewRig();

        var invoice = await InvoiceFor(rig, MemberA, returnUrl);

        invoice.PaymentLinkUrl.Should().NotBeNull();
        (await Verify(rig, MemberA, "invoice_pay", invoice.PaymentLinkUrl!)).Should().BeTrue();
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

        var invoice = (await service.CreateInvoiceAsync(MemberA, new CreateCommercialInvoiceRequest(
            Title: "Retainer", LineItems: [new InvoiceLineItemDto("Work", 1, 1000, 1000)]))).Value!;

        (invoice.PaymentLinkUrl is not null).Should().Be(mints);
    }
}
