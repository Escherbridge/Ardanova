namespace ArdaNova.Application.Common.Security;

using System.Text.RegularExpressions;

/// <summary>Which storage keys the unauthenticated media route will serve. See Infrastructure/Storage/AGENTS.md.</summary>
public static partial class MediaKeyPolicy
{
    public const int MaximumKeyLength = 512;

    /// <summary>Top-level folders whose uploads are public media (project galleries). Anything else is private.</summary>
    public static readonly IReadOnlySet<string> PublicFolders = new HashSet<string>(StringComparer.Ordinal) { "projects", "posts", "avatars" };

    /// <summary>Folders for private attachments; never signed by the media route, read only through the actor-checked attachments path.</summary>
    public static readonly IReadOnlySet<string> PrivateFolders = new HashSet<string>(StringComparer.Ordinal) { "attachments" };

    /// <summary>Whether an upload may name this folder: none (private root), a public folder, or a private folder.</summary>
    public static bool IsAllowedUploadFolder(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
            return true;
        var normalized = folder.Trim('/');
        return PublicFolders.Contains(normalized) || PrivateFolders.Contains(normalized);
    }

    /// <summary>True for a key shaped like the ones uploads mint: [folder/]user_&lt;id&gt;/yyyyMMdd/file, with no traversal.</summary>
    public static bool IsWellFormed(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaximumKeyLength)
            return false;

        // Defence in depth: the shape regex already forbids these, but a traversal must never depend on it alone.
        if (key.Any(char.IsControl) || key.Contains((char)92) || key.Contains('%'))
            return false;

        if (key.Split('/').Any(segment => segment is "." or ".."))
            return false;

        return KeyShape().IsMatch(key);
    }

    /// <summary>True when the key is well formed AND sits under a public folder.</summary>
    public static bool IsPublic(string? key)
        => IsWellFormed(key) && PublicFolders.Contains(key![..key!.IndexOf('/')]);

    [GeneratedRegex(@"^(?:[a-z0-9][a-z0-9-]{0,63}/)?user_[A-Za-z0-9_-]{1,128}/\d{8}/[A-Za-z0-9][A-Za-z0-9._-]{0,200}$")]
    private static partial Regex KeyShape();
}
