namespace ArdaNova.Application.Tests.Feed;

using ArdaNova.Application.Feed;
using FluentAssertions;
using Xunit;

public sealed class FeedPostMediaTests
{
    private const string Own = "posts/user_user-lee/20261202/barn.png";

    [Theory]
    [InlineData(Own, true)]
    [InlineData("posts/user_user-cy/20261202/barn.png", false)] // another member's upload
    [InlineData("attachments/user_user-lee/20261202/plan.pdf", false)] // private folder
    [InlineData("projects/user_user-lee/20261202/barn.png", false)] // public, but not a post image
    [InlineData("posts/user_user-lee/20261202/../x.png", false)] // traversal
    [InlineData("posts/user_user-lee/barn.png", false)] // not an upload-shaped key
    public void OnlyTheAuthorsOwnPostsKeys_AreAllowed(string key, bool allowed)
        => FeedPostMedia.IsAllowedKey(key, "user-lee").Should().Be(allowed);

    [Fact]
    public void StoredMetadata_ReadsBackAsCardMedia_AndAHandWrittenForeignKeyNeverSurfaces()
    {
        var stored = FeedPostMedia.ToMetadata([new FeedPublishMedia(Own, " A barn ")]);

        FeedPostMedia.Read(stored, "user-lee").Should().ContainSingle()
            .Which.Should().Be(new ArdaNova.Application.DTOs.FeedMediaDto(Own, "A barn"));
        FeedPostMedia.Read(stored, "user-cy").Should().BeNull("the key is not the post author's");
        FeedPostMedia.Read("{\"media\":[{\"bucketPath\":\"attachments/user_user-lee/20261202/plan.pdf\"}]}", "user-lee")
            .Should().BeNull();
        FeedPostMedia.Read("{\"percent\":40}", "user-lee").Should().BeNull();
        FeedPostMedia.Read("not json", "user-lee").Should().BeNull();
    }

    [Fact]
    public void ACrowdedOrRepeatedList_IsRefused()
    {
        var seven = Enumerable.Range(0, FeedPostMedia.MaxItems + 1)
            .Select(index => new FeedPublishMedia($"posts/user_user-lee/20261202/{index}.png")).ToList();
        FeedPostMedia.Validate(seven, "user-lee").Should().NotBeNull();
        FeedPostMedia.Validate([new FeedPublishMedia(Own), new FeedPublishMedia(Own)], "user-lee").Should().NotBeNull();
        FeedPostMedia.Validate([new FeedPublishMedia(Own, new string('a', FeedPostMedia.MaxAltLength + 1))], "user-lee").Should().NotBeNull();
        FeedPostMedia.Validate([new FeedPublishMedia(Own)], "user-lee").Should().BeNull();
    }
}
