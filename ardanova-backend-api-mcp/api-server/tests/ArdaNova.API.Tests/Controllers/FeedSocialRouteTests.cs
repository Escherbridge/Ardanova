namespace ArdaNova.API.Tests.Controllers;

using System.Reflection;
using ArdaNova.API.Controllers;
using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Feed;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

/// <summary>GET api/feed/social: service-key only (no actor required), rate limited per reader, and 400 on a service refusal.</summary>
public sealed class FeedSocialRouteTests
{
    [Fact]
    public void TheRoute_NeedsNoActor_ButIsRateLimitedPerReader()
    {
        var action = typeof(FeedController).GetMethod(nameof(FeedController.Social))!;

        typeof(FeedController).GetCustomAttributes<AuthorizeAttribute>().Should().BeEmpty("signed-out readers get the public subset; the global service-key policy still applies");
        action.GetCustomAttributes<AuthorizeAttribute>().Should().BeEmpty();
        action.GetCustomAttribute<EnableRateLimitingAttribute>()!.PolicyName.Should().Be(ActorRateLimiting.FeedSocialReadPolicy);
        action.GetCustomAttribute<HttpGetAttribute>()!.Template.Should().Be("social");
    }

    [Fact]
    public async Task AServiceRefusal_Is400_AndTheIdsReachTheServiceTrimmedAndWithoutBlanks()
    {
        FeedSocialRequest? seen = null;
        var feed = new Mock<IFeedService>();
        feed.Setup(service => service.GetSocialAsync(It.IsAny<FeedSocialRequest>(), It.IsAny<CancellationToken>()))
            .Callback<FeedSocialRequest, CancellationToken>((request, _) => seen = request)
            .ReturnsAsync(Result<FeedSocialPageDto>.ValidationError("Unknown subject kind"));

        var result = await Controller(feed.Object).Social("4", " a , ,b ,");

        result.Should().BeOfType<BadRequestObjectResult>();
        seen!.SubjectKind.Should().Be("4");
        seen.SubjectIds.Should().Equal("a", "b");
        seen.ViewerId.Should().BeNull("no actor assertion on this request");
    }

    private static FeedController Controller(IFeedService feed)
        => new(feed) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
}
