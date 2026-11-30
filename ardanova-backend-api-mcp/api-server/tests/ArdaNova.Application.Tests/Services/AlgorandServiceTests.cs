namespace ArdaNova.Application.Tests.Services;

using System.Net;
using System.Text;
using System.Text.Json;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Infrastructure.Algorand;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;

/// <summary>
/// Read-only tests for the quarantined Legacy AlgorandService (value operations: LegacyProviderQuarantineTests).
/// Uses a mocked HttpMessageHandler to intercept HTTP calls to Algorand REST APIs.
/// </summary>
public class AlgorandServiceTests
{
    private readonly Mock<HttpMessageHandler> _httpHandlerMock;
    private readonly HttpClient _httpClient;
    private readonly AlgorandSettings _settings;
    private readonly Mock<ILogger<AlgorandService>> _loggerMock;
    private readonly IAlgorandService _sut;

    public AlgorandServiceTests()
    {
        _httpHandlerMock = new Mock<HttpMessageHandler>();
        _httpClient = new HttpClient(_httpHandlerMock.Object);
        _settings = new AlgorandSettings
        {
            Network = "testnet",
            NodeUrl = "https://testnet-api.algonode.cloud",
            IndexerUrl = "https://testnet-idx.algonode.cloud",
            PlatformAddress = "PLATFORMADDRESS"
        };
        _loggerMock = new Mock<ILogger<AlgorandService>>();

        _sut = new AlgorandService(
            Options.Create(_settings),
            _httpClient,
            _loggerMock.Object);
    }

    // ========================================================================
    // BuildARC19MetadataAsync
    // ========================================================================

    [Fact]
    public async Task BuildARC19MetadataAsync_WithValidInput_ReturnsValidJson()
    {
        // Arrange
        var input = CreateTestMetadataInput();

        // Act
        var result = await _sut.BuildARC19MetadataAsync(input);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNullOrEmpty();

        var json = JsonDocument.Parse(result.Value!);
        var root = json.RootElement;

        root.GetProperty("standard").GetString().Should().Be("arc19");
        root.GetProperty("name").GetString().Should().Be("ArdaNova Membership Credential");

        var props = root.GetProperty("properties");
        props.GetProperty("credentialId").GetString().Should().Be(input.CredentialId);
        props.GetProperty("scope").GetString().Should().Be("PROJECT");
        props.GetProperty("scopeId").GetString().Should().Be(input.ScopeId);
        props.GetProperty("scopeName").GetString().Should().Be(input.ScopeName);
        props.GetProperty("userId").GetString().Should().Be(input.UserId);
        props.GetProperty("tier").GetString().Should().Be("GOLD");
        props.GetProperty("grantedVia").GetString().Should().Be("FOUNDER");
        props.GetProperty("isTransferable").GetBoolean().Should().BeFalse();
        props.GetProperty("platform").GetString().Should().Be("ArdaNova");
        props.GetProperty("version").GetString().Should().Be("1.0");
    }

    [Fact]
    public async Task BuildARC19MetadataAsync_WithNullTier_SetsTierToNull()
    {
        // Arrange
        var input = CreateTestMetadataInput(tier: null);

        // Act
        var result = await _sut.BuildARC19MetadataAsync(input);

        // Assert
        result.IsSuccess.Should().BeTrue();

        var json = JsonDocument.Parse(result.Value!);
        var props = json.RootElement.GetProperty("properties");
        props.GetProperty("tier").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task BuildARC19MetadataAsync_WithGuildScope_SetsDescriptionCorrectly()
    {
        // Arrange
        var input = CreateTestMetadataInput(scope: "GUILD", scopeName: "TestGuild");

        // Act
        var result = await _sut.BuildARC19MetadataAsync(input);

        // Assert
        result.IsSuccess.Should().BeTrue();

        var json = JsonDocument.Parse(result.Value!);
        var description = json.RootElement.GetProperty("description").GetString();
        description.Should().Contain("TestGuild");
    }






    // ========================================================================
    // GetASAInfoAsync
    // ========================================================================

    [Fact]
    public async Task GetASAInfoAsync_WhenAssetExists_ReturnsAsaInfo()
    {
        // Arrange
        var assetId = "12345";
        var indexerResponse = new
        {
            asset = new
            {
                index = 12345,
                @params = new
                {
                    name = "Test Credential",
                    total = 1UL,
                    decimals = 0,
                    creator = "CREATORADDR",
                    manager = "PLATFORMADDRESS",
                    freeze = "PLATFORMADDRESS",
                    clawback = "PLATFORMADDRESS",
                    reserve = "PLATFORMADDRESS",
                    url = "https://metadata.example.com/cred.json",
                    deleted = false,
                    @default_frozen = true,
                    unit_name = "CRED"
                }
            }
        };

        // The indexer uses kebab-case, let me build the JSON manually
        var jsonResponse = @"{
            ""asset"": {
                ""index"": 12345,
                ""params"": {
                    ""name"": ""Test Credential"",
                    ""unit-name"": ""CRED"",
                    ""total"": 1,
                    ""decimals"": 0,
                    ""default-frozen"": true,
                    ""url"": ""https://metadata.example.com/cred.json"",
                    ""manager"": ""PLATFORMADDRESS"",
                    ""freeze"": ""PLATFORMADDRESS"",
                    ""clawback"": ""PLATFORMADDRESS"",
                    ""reserve"": ""PLATFORMADDRESS"",
                    ""creator"": ""CREATORADDR"",
                    ""deleted"": false
                }
            }
        }";

        SetupIndexerResponse($"/v2/assets/{assetId}", jsonResponse);

        // Act
        var result = await _sut.GetASAInfoAsync(assetId);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.AssetId.Should().Be("12345");
        result.Value!.AssetName.Should().Be("Test Credential");
        result.Value!.UnitName.Should().Be("CRED");
        result.Value!.Total.Should().Be(1);
        result.Value!.Decimals.Should().Be(0);
        result.Value!.DefaultFrozen.Should().BeTrue();
        result.Value!.ManagerAddress.Should().Be("PLATFORMADDRESS");
        result.Value!.ClawbackAddress.Should().Be("PLATFORMADDRESS");
        result.Value!.CreatorAddress.Should().Be("CREATORADDR");
        result.Value!.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task GetASAInfoAsync_WhenAssetNotFound_ReturnsNotFound()
    {
        // Arrange
        var assetId = "99999";

        _httpHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r =>
                    r.RequestUri != null && r.RequestUri.ToString().Contains($"/v2/assets/{assetId}")),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("{\"message\": \"asset not found\"}")
            });

        // Act
        var result = await _sut.GetASAInfoAsync(assetId);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Type.Should().Be(ResultType.NotFound);
    }

    // ========================================================================
    // VerifyOwnershipAsync
    // ========================================================================

    [Fact]
    public async Task VerifyOwnershipAsync_WhenAddressHoldsAsset_ReturnsTrue()
    {
        // Arrange
        var assetId = "12345";
        var address = "HOLDERADDRESS";

        var jsonResponse = @"{
            ""account"": {
                ""address"": ""HOLDERADDRESS"",
                ""assets"": [
                    { ""asset-id"": 12345, ""amount"": 1 }
                ]
            }
        }";

        SetupIndexerResponse($"/v2/accounts/{address}", jsonResponse);

        // Act
        var result = await _sut.VerifyOwnershipAsync(assetId, address);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeTrue();
    }

    [Fact]
    public async Task VerifyOwnershipAsync_WhenAddressDoesNotHoldAsset_ReturnsFalse()
    {
        // Arrange
        var assetId = "12345";
        var address = "OTHERADDRESS";

        var jsonResponse = @"{
            ""account"": {
                ""address"": ""OTHERADDRESS"",
                ""assets"": [
                    { ""asset-id"": 99999, ""amount"": 1 }
                ]
            }
        }";

        SetupIndexerResponse($"/v2/accounts/{address}", jsonResponse);

        // Act
        var result = await _sut.VerifyOwnershipAsync(assetId, address);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeFalse();
    }

    [Fact]
    public async Task VerifyOwnershipAsync_WhenAddressHasNoAssets_ReturnsFalse()
    {
        // Arrange
        var assetId = "12345";
        var address = "EMPTYADDRESS";

        var jsonResponse = @"{
            ""account"": {
                ""address"": ""EMPTYADDRESS"",
                ""assets"": []
            }
        }";

        SetupIndexerResponse($"/v2/accounts/{address}", jsonResponse);

        // Act
        var result = await _sut.VerifyOwnershipAsync(assetId, address);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeFalse();
    }





    // ========================================================================
    // GetASABalanceAsync (Track 09 support)
    // ========================================================================

    [Fact]
    public async Task GetASABalanceAsync_WhenAccountHoldsAsset_ReturnsBalance()
    {
        // Arrange
        var assetId = "12345";
        var address = "HOLDERADDRESS";

        var jsonResponse = @"{
            ""account"": {
                ""address"": ""HOLDERADDRESS"",
                ""assets"": [
                    { ""asset-id"": 12345, ""amount"": 500 }
                ]
            }
        }";

        SetupIndexerResponse($"/v2/accounts/{address}", jsonResponse);

        // Act
        var result = await _sut.GetASABalanceAsync(assetId, address);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(500UL);
    }

    [Fact]
    public async Task GetASABalanceAsync_WhenAccountDoesNotHoldAsset_ReturnsZero()
    {
        // Arrange
        var assetId = "12345";
        var address = "EMPTYADDRESS";

        var jsonResponse = @"{
            ""account"": {
                ""address"": ""EMPTYADDRESS"",
                ""assets"": []
            }
        }";

        SetupIndexerResponse($"/v2/accounts/{address}", jsonResponse);

        // Act
        var result = await _sut.GetASABalanceAsync(assetId, address);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(0UL);
    }



    // ========================================================================
    // Helpers
    // ========================================================================

    private static CredentialMetadataInput CreateTestMetadataInput(
        string scope = "PROJECT",
        string scopeName = "TestProject",
        string? tier = "GOLD")
    {
        return new CredentialMetadataInput
        {
            CredentialId = "cred_123",
            Scope = scope,
            ScopeId = "proj_456",
            ScopeName = scopeName,
            UserId = "user_789",
            Tier = tier,
            GrantedVia = "FOUNDER",
            GrantedAt = new DateTime(2025, 1, 15, 0, 0, 0, DateTimeKind.Utc)
        };
    }

    private void SetupIndexerResponse(string pathContains, string jsonResponse)
    {
        _httpHandlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(r =>
                    r.RequestUri != null && r.RequestUri.ToString().Contains(pathContains)),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(jsonResponse, Encoding.UTF8, "application/json")
            });
    }
}
