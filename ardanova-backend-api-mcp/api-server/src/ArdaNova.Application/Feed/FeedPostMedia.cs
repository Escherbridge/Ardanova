namespace ArdaNova.Application.Feed;

using System.Text.Json;
using ArdaNova.Application.Common.Security;
using ArdaNova.Application.DTOs;

/// <summary>One image a note carries: a storage key under <c>posts/</c> and optional alt text.</summary>
public sealed record FeedPublishMedia(string BucketPath, string? Alt = null);

/// <summary>
/// Images on a note: the publish-side check, the metadata they are stored in, and the read-back for cards.
/// Stored as {"media":[{"bucketPath","alt"}]} in Post.metadata. See Feed/AGENTS.md §Note images.
/// </summary>
public static class FeedPostMedia
{
    public const int MaxItems = 6;
    public const int MaxAltLength = 200;
    public const string FolderPrefix = "posts/";

    /// <summary>A key a note may carry: well formed, publicly served, under posts/, and stamped with the author's own owner segment.</summary>
    public static bool IsAllowedKey(string? key, string authorId)
        => key is not null
           && MediaKeyPolicy.IsPublic(key)
           && key.StartsWith(FolderPrefix, StringComparison.Ordinal)
           && UserStoragePrefix.PathBelongsTo(key, authorId);

    /// <summary>Why this media list is refused, or null when it may be stored.</summary>
    public static string? Validate(IReadOnlyList<FeedPublishMedia>? media, string authorId)
    {
        if (media is null || media.Count == 0)
            return null;
        if (media.Count > MaxItems)
            return $"A note carries at most {MaxItems} images";
        foreach (var item in media)
        {
            if (!IsAllowedKey(item.BucketPath, authorId))
                return "An image is not one of your uploads";
            if (item.Alt is { Length: > MaxAltLength })
                return $"Image descriptions are limited to {MaxAltLength} characters";
        }
        return media.Select(item => item.BucketPath).Distinct(StringComparer.Ordinal).Count() == media.Count
            ? null
            : "An image is listed twice";
    }

    /// <summary>The metadata JSON for a validated list; null when there are no images.</summary>
    public static string? ToMetadata(IReadOnlyList<FeedPublishMedia>? media)
        => media is null || media.Count == 0
            ? null
            : JsonSerializer.Serialize(new
            {
                media = media.Select(item => new
                {
                    bucketPath = item.BucketPath,
                    alt = string.IsNullOrWhiteSpace(item.Alt) ? null : item.Alt.Trim(),
                }),
            });

    /// <summary>
    /// The images a card may show, read from metadata. Re-checks the public posts/ folder, so a hand-written
    /// metadata value can never surface another folder's or another member's key.
    /// </summary>
    public static IReadOnlyList<FeedMediaDto>? Read(string? metadata, string authorId)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return null;
        try
        {
            using var document = JsonDocument.Parse(metadata);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("media", out var list)
                || list.ValueKind != JsonValueKind.Array)
                return null;

            var items = new List<FeedMediaDto>();
            foreach (var entry in list.EnumerateArray().Take(MaxItems))
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("bucketPath", out var path)
                    || path.ValueKind != JsonValueKind.String)
                    continue;
                var key = path.GetString();
                if (!IsAllowedKey(key, authorId))
                    continue;
                var alt = entry.TryGetProperty("alt", out var altValue) && altValue.ValueKind == JsonValueKind.String
                    ? altValue.GetString()
                    : null;
                items.Add(new FeedMediaDto(key!, alt));
            }
            return items.Count == 0 ? null : items;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
