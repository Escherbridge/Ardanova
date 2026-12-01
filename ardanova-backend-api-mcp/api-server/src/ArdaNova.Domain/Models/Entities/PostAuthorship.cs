using System;
using System.Linq.Expressions;
using ArdaNova.Domain.Models.Enums;

namespace ArdaNova.Domain.Models.Entities;

/// <summary>The single answer to "did a person write this row?"; every person-facing mutator and listing uses it.</summary>
/// <remarks>A system or object card (projector envelope, or an object's subject card) changes only through the feed
/// services. Holds whether or not the projector stamps sourceType on its cards. See Application/Feed/AGENTS.md §S3 publish.</remarks>
public static class PostAuthorship
{
    /// <summary>A post a person wrote: no provenance, and no subject other than NOTE.</summary>
    public static readonly Expression<Func<Post, bool>> WrittenByAPerson = post =>
        post.sourceType == null && (post.subjectKind == null || post.subjectKind == FeedSubjectKind.NOTE);

    private static readonly Func<Post, bool> WrittenCheck = WrittenByAPerson.Compile();

    public static bool IsWrittenByAPerson(Post post) => WrittenCheck(post);

    /// <summary>A projector envelope or an object's card.</summary>
    public static bool IsSystemCard(Post post) => !WrittenCheck(post);
}
