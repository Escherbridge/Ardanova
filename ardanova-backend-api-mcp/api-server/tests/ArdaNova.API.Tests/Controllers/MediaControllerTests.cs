namespace ArdaNova.API.Tests.Controllers;

using ArdaNova.API.Controllers;
using ArdaNova.Infrastructure.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

/// <summary>
/// The private-bucket read path: a browser asks for a stored key and is redirected to a signed GET.
/// Uses the real S3StorageService (presigning is local, no network) so the redirect is a genuine signed URL.
/// </summary>
public sealed class MediaControllerTests
{
    [Fact]
    public async Task PublicProjectImage_RedirectsToSignedBucketUrl()
    {
        var result = await CreateController().Get(
            "projects/user_abc-123/20261202/photo_1a2b3c4d.png", CancellationToken.None);

        var redirect = result.Should().BeOfType<RedirectResult>().Subject;
        var target = new Uri(redirect.Url);
        target.Host.Should().Be("media-bucket.t3.storageapi.dev", "virtual-hosted addressing against the bucket endpoint");
        target.AbsolutePath.Should().Be("/projects/user_abc-123/20261202/photo_1a2b3c4d.png");
        target.Query.Should().Contain("X-Amz-Signature=").And.Contain($"X-Amz-Expires={MediaController.SignedLinkMinutes * 60}");
    }

    [Theory]
    [InlineData("../secrets/user_abc/20261202/x.png")]
    [InlineData("projects/../user_abc/20261202/x.png")]
    [InlineData("projects/user_abc/20261202/..")]
    [InlineData("projects/user_abc/20261202/%2e%2e")]
    [InlineData("projects\\user_abc\\20261202\\x.png")]
    [InlineData("/projects/user_abc/20261202/x.png")]
    [InlineData("not-an-upload-key.png")]
    [InlineData("projects/other/20261202/x.png")]
    [InlineData("")]
    public async Task TraversalOrForeignKey_IsRefusedWithoutSigning(string key)
    {
        var result = await CreateController().Get(key, CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData("user_abc-123/20261202/id-scan_1a2b3c4d5e6f.png")]
    [InlineData("kyc/user_abc-123/20261202/id-scan_1a2b3c4d5e6f.png")]
    [InlineData("receipts/user_abc-123/20261202/receipt_1a2b3c4d5e6f.pdf")]
    public async Task PrivateUpload_IsNeverSigned_EvenWithAValidKey(string key)
    {
        var result = await CreateController().Get(key, CancellationToken.None);

        result.Should().BeOfType<NotFoundObjectResult>("only public folders are served without an actor");
    }

    [Fact]
    public async Task OneReaderExhaustingTheirBudget_DoesNotThrottleAnotherReader()
    {
        using var limiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(
            ArdaNova.API.Middleware.ActorRateLimiting.MediaReadPartition);
        static HttpContext ReaderAt(string ip)
        {
            var context = new DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity("ApiKey"))
            };
            context.Request.Headers[ArdaNova.API.Middleware.ActorRateLimiting.ClientIpHeader] = ip;
            return context;
        }

        var noisy = ReaderAt("203.0.113.7");
        for (var request = 0; request < ArdaNova.API.Middleware.ActorRateLimiting.MediaReadPermitsPerMinute; request++)
        {
            (await limiter.AcquireAsync(noisy)).IsAcquired.Should().BeTrue();
        }

        (await limiter.AcquireAsync(noisy)).IsAcquired.Should().BeFalse("the noisy reader is over budget");
        (await limiter.AcquireAsync(ReaderAt("198.51.100.9"))).IsAcquired.Should().BeTrue("another reader has their own budget");
    }

    [Fact]
    public async Task ForwardedIp_IsIgnoredWithoutServiceKeyAuthentication()
    {
        using var limiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(
            ArdaNova.API.Middleware.ActorRateLimiting.MediaReadPartition);
        static HttpContext Unauthenticated(string ip)
        {
            var context = new DefaultHttpContext();
            context.Request.Headers[ArdaNova.API.Middleware.ActorRateLimiting.ClientIpHeader] = ip;
            return context;
        }

        for (var request = 0; request < ArdaNova.API.Middleware.ActorRateLimiting.MediaUnknownReaderPermitsPerMinute; request++)
        {
            (await limiter.AcquireAsync(Unauthenticated("203.0.113." + request % 200))).IsAcquired.Should().BeTrue();
        }

        // Rotating the claimed IP bought no fresh budget: spoofers share the unknown bucket.
        (await limiter.AcquireAsync(Unauthenticated("198.51.100.77"))).IsAcquired.Should().BeFalse();
    }

    [Theory]
    [InlineData("kyc")]
    [InlineData("projects/../kyc")]
    [InlineData("projects/secret")]
    public async Task Upload_IntoAnUnknownFolder_IsRefused(string folder)
    {
        var storage = CreateStorage();

        var result = await storage.GetPresignedUploadUrlAsync(
            new ArdaNova.Application.DTOs.UploadRequestDto
            {
                FileName = "id.png", ContentType = "image/png", FileSize = 1_024, Folder = folder
            },
            "abc-123");

        result.IsFailure.Should().BeTrue();
    }

    [Theory]
    [InlineData("posts")]
    [InlineData("avatars")]
    [InlineData("attachments")]
    public async Task Upload_IntoAKnownFolder_IsIssued(string folder)
    {
        var result = await CreateStorage().GetPresignedUploadUrlAsync(
            new ArdaNova.Application.DTOs.UploadRequestDto
            {
                FileName = "a.png", ContentType = "image/png", FileSize = 1_024, Folder = folder
            },
            "abc-123");

        result.IsSuccess.Should().BeTrue();
    }

    private static MediaController CreateController() => new(CreateStorage());

    private static S3StorageService CreateStorage()
    {
        var options = Options.Create(new StorageConfiguration
        {
            S3 = new S3Configuration
            {
                Region = "auto",
                BucketName = "media-bucket",
                AccessKeyId = "test-access-key",
                SecretAccessKey = "test-secret-key",
                ServiceUrl = "https://t3.storageapi.dev"
            }
        });
        return new S3StorageService(options, Mock.Of<ILogger<S3StorageService>>());
    }
}
