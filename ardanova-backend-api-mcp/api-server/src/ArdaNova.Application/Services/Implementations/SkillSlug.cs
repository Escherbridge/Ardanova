namespace ArdaNova.Application.Services.Implementations;

using System.Text;

/// <summary>The skill identity rule. Same output as slugifySkill (client prisma/skills) and the migration backfill; see prisma/skills/AGENTS.md.</summary>
public static class SkillSlug
{
    public const int MaxSlugLength = 80;
    public const int MaxLabelLength = 100;

    /// <summary>Lower case letters and digits joined by single hyphens; "C++" is "c-plus-plus". Empty when nothing is left.</summary>
    public static string From(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return string.Empty;

        var spelled = label.ToLowerInvariant().Replace("&", " and ").Replace("+", " plus ").Replace("#", " sharp ");
        var slug = new StringBuilder(spelled.Length);
        var pendingHyphen = false;
        foreach (var character in spelled)
        {
            if (char.IsLetterOrDigit(character))
            {
                if (pendingHyphen && slug.Length > 0)
                    slug.Append('-');
                pendingHyphen = false;
                slug.Append(character);
            }
            else
            {
                pendingHyphen = true;
            }
        }

        var text = slug.Length > MaxSlugLength ? slug.ToString(0, MaxSlugLength) : slug.ToString();
        return text.TrimEnd('-');
    }

    /// <summary>The label as stored: whitespace collapsed, commas (the legacy list delimiter) turned into spaces.</summary>
    public static string CleanLabel(string? label)
        => string.Join(' ', (label ?? string.Empty).Replace(',', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
