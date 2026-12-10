namespace ArdaNova.Application.Tests.Services;

using System.Net;
using System.Text;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Infrastructure.Azoa;
using FluentAssertions;
using MapsterMapper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

public sealed class AzoaExchangeClientReadTests
{
    private static readonly Guid AvatarId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public async Task GetHoldingAsync_CallsExchangeHoldingsRoute_AndParsesBaseUnits()
    {
        var observedAt = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var handler = new StubNodeHandler(
            HttpStatusCode.OK,
            $$"""
            {
              "isError": false,
              "message": "Success",
              "result": {
                "userId": "{{AvatarId:D}}",
                "chainType": "Algorand",
                "assetId": "778954680",
                "walletAddress": "ALGOADDR123",
                "balanceBaseUnits": "45000",
                "observedAt": "{{observedAt:O}}"
              }
            }
            """);

        var client = CreateClient(handler);
        var result = await client.GetHoldingAsync(AvatarId, "778954680", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.AssetId.Should().Be("778954680");
        result.Value.WalletAddress.Should().Be("ALGOADDR123");
        result.Value.BalanceBaseUnits.Should().Be(45_000L);
        result.Value.ObservedAt.Should().Be(observedAt);
        handler.Paths.Should().ContainSingle().Which.Should().Be($"/api/exchange/holdings/{AvatarId:D}/Algorand/778954680");
    }

    [Theory]
    [InlineData("not-a-number")]
    [InlineData("-5")]
    [InlineData("12.34")]
    [InlineData("")]
    public async Task GetHoldingAsync_WhenBalanceIsMalformed_FailsClosed(string badBalance)
    {
        var handler = new StubNodeHandler(
            HttpStatusCode.OK,
            $$"""
            {
              "isError": false,
              "result": {
                "assetId": "778954680",
                "walletAddress": "ALGOADDR123",
                "balanceBaseUnits": "{{badBalance}}"
              }
            }
            """);

        var result = await CreateClient(handler).GetHoldingAsync(AvatarId, "778954680", CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("invalid holding balance");
    }

    [Theory]
    [InlineData("../admin")]
    [InlineData("778954680?extra=1")]
    [InlineData("778954680/sub")]
    [InlineData("778954680%2fextra")]
    public async Task GetHoldingAsync_WithUnsafeSegment_RefusesBeforeNetworkIo(string unsafeAsset)
    {
        var handler = new StubNodeHandler(HttpStatusCode.OK, "{}");

        var result = await CreateClient(handler).GetHoldingAsync(AvatarId, unsafeAsset, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Type.Should().Be(ResultType.Forbidden);
        result.Code.Should().Be(UpstreamFailureCodes.RouteNotAllowed);
        handler.Paths.Should().BeEmpty();
    }

    [Fact]
    public async Task GetBalanceAsync_CallsTreasuryBalanceRoute_WithAndWithoutAssetId()
    {
        var observedAt = new DateTimeOffset(2026, 12, 10, 5, 1, 0, TimeSpan.Zero);
        var handler = new StubNodeHandler(
            HttpStatusCode.OK,
            $$"""
            {
              "isError": false,
              "result": {
                "projectReference": "proj-1",
                "chainType": "Algorand",
                "address": "TREASURY123",
                "assetId": "778954680",
                "balanceBaseUnits": "90000",
                "observedAt": "{{observedAt:O}}"
              }
            }
            """);

        var client = CreateClient(handler);
        var withAsset = await client.GetBalanceAsync("Algorand", "proj-1", "778954680", CancellationToken.None);
        var withoutAsset = await client.GetBalanceAsync("Algorand", "proj-1", null, CancellationToken.None);

        withAsset.IsSuccess.Should().BeTrue();
        withAsset.Value!.BalanceBaseUnits.Should().Be(90_000L);
        withAsset.Value.Address.Should().Be("TREASURY123");
        withoutAsset.IsSuccess.Should().BeTrue();

        handler.Paths.Should().Equal(
            "/api/exchange/treasuries/Algorand/proj-1/balance/778954680",
            "/api/exchange/treasuries/Algorand/proj-1/balance");
    }

    [Fact]
    public async Task GetBalanceAsync_WithUnsafeSegment_RefusesBeforeNetworkIo()
    {
        var handler = new StubNodeHandler(HttpStatusCode.OK, "{}");

        var result = await CreateClient(handler).GetBalanceAsync("Algorand", "../other", "778954680", CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Type.Should().Be(ResultType.Forbidden);
        result.Code.Should().Be(UpstreamFailureCodes.RouteNotAllowed);
        handler.Paths.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPlatformUnitAsync_ReadsVerifiedDescriptor_AndRejectsMissingAssetId()
    {
        var activated = new DateTimeOffset(2026, 12, 5, 20, 3, 13, TimeSpan.Zero);
        var validHandler = new StubNodeHandler(
            HttpStatusCode.OK,
            $$"""
            {
              "isError": false,
              "result": {
                "assetId": "778954680",
                "unitName": "ARDA",
                "decimals": 2,
                "chainType": "Algorand",
                "network": "TestNet",
                "activatedAt": "{{activated:O}}"
              }
            }
            """);

        var valid = await CreateClient(validHandler).GetPlatformUnitAsync(CancellationToken.None);
        valid.IsSuccess.Should().BeTrue();
        valid.Value.Should().Be(new PlatformUnitDescriptor("778954680", "ARDA", 2, "Algorand", "TestNet", activated));
        validHandler.Paths.Should().Equal("/api/exchange/platform-unit");

        var emptyHandler = new StubNodeHandler(
            HttpStatusCode.OK,
            """{"isError":false,"result":{"assetId":"","unitName":"ARDA","decimals":2}}""");
        var missing = await CreateClient(emptyHandler).GetPlatformUnitAsync(CancellationToken.None);
        missing.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task SyncPlatformUnitAsync_StampsMissingAssetId_IsIdempotentOnMatch_AndConflictsOnMismatch()
    {
        var treasuryRow = new PlatformTreasury { id = "t1", singletonKey = "platform", ardaAssetId = null };
        var treasuryRepo = new Mock<IRepository<PlatformTreasury>>();
        treasuryRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new List<PlatformTreasury> { treasuryRow });
        treasuryRepo.Setup(r => r.UpdateAsync(It.IsAny<PlatformTreasury>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var platformUnit = new Mock<IAzoaPlatformUnitReadModel>();
        platformUnit.Setup(m => m.GetPlatformUnitAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PlatformUnitDescriptor>.Success(
                new PlatformUnitDescriptor("778954680", "ARDA", 2, "Algorand", "TestNet", null)));

        var service = new TreasuryService(
            treasuryRepo.Object,
            new Mock<IRepository<PlatformTreasuryTransaction>>().Object,
            uow.Object,
            new Mock<IMapper>().Object,
            platformUnitReadModel: platformUnit.Object);

        var first = await service.SyncPlatformUnitAsync(CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        first.Value!.Updated.Should().BeTrue();
        first.Value.AssetId.Should().Be("778954680");
        treasuryRow.ardaAssetId.Should().Be("778954680");

        var second = await service.SyncPlatformUnitAsync(CancellationToken.None);
        second.IsSuccess.Should().BeTrue();
        second.Value!.Updated.Should().BeFalse();
        treasuryRepo.Verify(r => r.UpdateAsync(It.IsAny<PlatformTreasury>(), It.IsAny<CancellationToken>()), Times.Once);

        platformUnit.Setup(m => m.GetPlatformUnitAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PlatformUnitDescriptor>.Success(
                new PlatformUnitDescriptor("999999999", "ARDA", 2, "Algorand", "TestNet", null)));

        var mismatch = await service.SyncPlatformUnitAsync(CancellationToken.None);
        mismatch.IsSuccess.Should().BeFalse();
        mismatch.Type.Should().Be(ResultType.Conflict);
        treasuryRow.ardaAssetId.Should().Be("778954680");
    }

    private static AzoaExchangeClient CreateClient(HttpMessageHandler handler) => new(
        new HttpClient(handler) { BaseAddress = new Uri("https://azoa.example.test") },
        NullLogger<AzoaExchangeClient>.Instance,
        Options.Create(new AzoaSettings { ChainType = "Algorand" }));

    private sealed class StubNodeHandler(HttpStatusCode statusCode, string payload) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri?.PathAndQuery ?? string.Empty);
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            });
        }
    }
}
