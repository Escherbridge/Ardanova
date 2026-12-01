namespace ArdaNova.Application.Feed;

using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Domain.Models.Entities;
using Microsoft.EntityFrameworkCore;

/// <summary>The introduce-yourself prompt (Feed/AGENTS.md §S3 publish); the dismissal is <c>User.introDismissedAt</c>.</summary>
public sealed class FeedIntroService : IFeedIntroService
{
    private readonly IRepository<User> _users;
    private readonly IRepository<Post> _posts;
    private readonly IRepository<FeedActivity> _activities;
    private readonly IUnitOfWork _unitOfWork;

    public FeedIntroService(
        IRepository<User> users,
        IRepository<Post> posts,
        IRepository<FeedActivity> activities,
        IUnitOfWork unitOfWork)
    {
        _users = users;
        _posts = posts;
        _activities = activities;
        _unitOfWork = unitOfWork;
    }

    public async Task<bool> ShowAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return false;

        var user = await _users.Query().Where(candidate => candidate.id == userId)
            .Select(candidate => new { candidate.introDismissedAt })
            .FirstOrDefaultAsync(ct);
        if (user is null || user.introDismissedAt is not null)
            return false;

        // Written by a person: the one system-card predicate, negated (a projected "joined" card is not a post they wrote).
        var wrotePost = await _posts.Query()
            .Where(post => post.authorId == userId)
            .Where(FeedPostOrigin.WrittenByAPerson)
            .AnyAsync(ct);
        if (wrotePost)
            return false;

        return !await _activities.Query()
            .AnyAsync(activity => activity.actorId == userId && activity.kind == FeedPublishService.IntroducedKind, ct);
    }

    public async Task DismissAsync(string userId, CancellationToken ct = default)
    {
        var user = await _users.Query().FirstOrDefaultAsync(candidate => candidate.id == userId, ct);
        if (user is null || user.introDismissedAt is not null)
            return;

        user.introDismissedAt = DateTime.UtcNow;
        await _unitOfWork.SaveChangesAsync(ct);
    }
}
