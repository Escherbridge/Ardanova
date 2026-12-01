namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Feed;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Feed;
using ArdaNova.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>
/// S1: the subject backfill on a world written before subjects existed - several cards per object, written notes -
/// on a throwaway Postgres database. The admin action, the planner and the store are the real ones.
/// </summary>
[Trait("Category", "Database")]
public sealed class FeedSubjectBackfillFlowTests : IAsyncLifetime
{
    private const string Founder = "user-founder";
    private const string Teammate = "user-teammate";
    private const string ProjectId = "project-barn";
    private const string TaskId = "task-doors";

    private static readonly DateTime Day1 = new(2026, 9, 1, 9, 0, 0, DateTimeKind.Utc);

    private readonly MutableClock _clock = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_feed_" + Guid.NewGuid().ToString("N")[..12],
        };
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(PostType).Assembly.GetTypes()
            .Where(type => type.IsEnum && type.Namespace == "ArdaNova.Domain.Models.Enums")
            .ToList();
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var enumType in enumTypes)
            dataSourceBuilder.MapEnum(enumType, enumType.Name, translator);
        _dataSource = dataSourceBuilder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>()
            .UseNpgsql(_dataSource, npgsql =>
            {
                foreach (var enumType in enumTypes)
                    npgsql.MapEnum(enumType, enumType.Name, "public", translator);
            })
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options;

        await using var context = NewContext();
        await context.Database.EnsureCreatedAsync();
        await SeedLegacyWorldAsync(context);
    }

    public async Task DisposeAsync()
    {
        if (_options is null)
            return;

        await using (var context = NewContext())
            await context.Database.EnsureDeletedAsync();
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
    }

    [PostgresFact]
    public async Task AProjectWithFiveLegacyCards_EndsWithOneCanonicalCardCarryingFourActivities_AndASecondRunWritesNothing()
    {
        var before = await PostCountAsync();

        var preview = await RunBackfillAsync(dryRun: true);
        preview.Writes.Should().BeGreaterThan(0);
        (await PostsAsync()).Should().OnlyContain(post => post.subjectKind == null, "a dry run writes nothing");

        var applied = await RunBackfillAsync(dryRun: false);

        applied.Subjects.Should().Be(2, "the project's launch card and the task's card");
        applied.Folded.Should().Be(5, "four project cards and the help request");
        applied.Activities.Should().Be(5);
        applied.Notes.Should().Be(2, "the person's note and the project update");
        applied.Unresolved.Should().Be(0);
        (await PostCountAsync()).Should().Be(before, "nothing is ever deleted");

        var posts = await PostsAsync();
        var project = posts.Should().ContainSingle(post => post.subjectKind == FeedSubjectKind.PROJECT).Subject;
        project.sourceType.Should().Be(FeedSourceType.PROJECT);
        project.activityCount.Should().Be(4);
        project.activityState.Should().Be("MEMBER_JOINED", "the newest folded event names the state");
        project.lastActivityAt.Should().Be(Day1.AddDays(4), "history advances the card to the date it happened, not to the day of the backfill");
        project.retractedAt.Should().BeNull();
        (await ActivitiesOfAsync(project.id)).Select(row => row.sourceKey).Should().BeEquivalentTo(
            $"PROJECT:{ProjectId}:MILESTONE_COMPLETED:m1",
            $"PROJECT:{ProjectId}:FUNDING_25",
            $"PROJECT:{ProjectId}:FUNDING_50",
            $"PROJECT:{ProjectId}:MEMBER_JOINED:pm1");

        var task = posts.Should().ContainSingle(post => post.subjectKind == FeedSubjectKind.TASK).Subject;
        (await ActivitiesOfAsync(task.id)).Should().ContainSingle(row => row.sourceKey == $"TASK:{TaskId}:HELP_REQUESTED:ask-doors");

        var folded = posts.Where(post => post.sourceType is FeedSourceType.PROJECT_MILESTONE or FeedSourceType.PROJECT_TOKEN_CONFIG
            or FeedSourceType.PROJECT_MEMBER || post.id == "ask-doors").ToList();
        folded.Should().HaveCount(5).And.OnlyContain(post => post.retractedAt != null && post.subjectKind == FeedSubjectKind.NOTE);
        posts.Single(post => post.id == "note-founder").retractedAt.Should().BeNull("a written note stays on the feed");
        posts.Should().OnlyContain(post => post.subjectKind != null && post.lastActivityAt != null);

        var second = await RunBackfillAsync(dryRun: false);
        second.Writes.Should().Be(0);
        second.Examined.Should().Be(0);
        (await ActivitiesOfAsync(project.id)).Should().HaveCount(4);

        (await DuplicateSubjectsAsync()).Should().BeEmpty("the partial unique index can ship now");
        await using var context = NewContext();
        (await context.Database.SqlQueryRaw<long>(
            $"SELECT count(*) AS \"Value\" FROM ({FeedSubjectBackfillPrecheck.DuplicateSubjects}) duplicates").SingleAsync())
            .Should().Be(0);
    }

    [PostgresFact]
    public async Task ANarrowerHelpRequest_IsNotFoldedIntoTheTaskCard_AndKeepsItsOwnAudience()
    {
        const string teamWords = "Team only: the budget for the doors is tight.";
        await using (var context = NewContext())
        {
            context.Posts.AddRange(
                new Post
                {
                    id = "ask-team", authorId = Teammate, projectId = ProjectId, taskId = "task-team", type = PostType.HELP_WANTED,
                    visibility = PostVisibility.PROJECT_MEMBERS, content = teamWords, createdAt = Day1.AddDays(5), updatedAt = Day1.AddDays(5),
                },
                new Post
                {
                    id = "ask-withdrawn", authorId = Teammate, projectId = ProjectId, taskId = "task-withdrawn", type = PostType.HELP_WANTED,
                    visibility = PostVisibility.PUBLIC, content = "Withdrawn ask.", createdAt = Day1.AddDays(5), updatedAt = Day1.AddDays(5),
                    retractedAt = Day1.AddDays(6),
                });
            foreach (var id in new[] { "task-team", "task-withdrawn" })
            {
                context.ProjectTasks.Add(new ProjectTask { id = id, projectId = ProjectId, title = id, createdAt = Day1, updatedAt = Day1 });
                context.Posts.Add(new Post
                {
                    id = "card-" + id, authorId = Founder, projectId = ProjectId, type = PostType.TASK_COMPLETED,
                    visibility = PostVisibility.PUBLIC, content = "A task.", title = id, sourceType = FeedSourceType.PROJECT_TASK,
                    sourceId = id, createdAt = Day1, updatedAt = Day1,
                });
            }

            await context.SaveChangesAsync();
        }

        var applied = await RunBackfillAsync(dryRun: false);

        applied.Kept.Should().Be(2, "the report counts what was kept apart");
        var posts = await PostsAsync();
        foreach (var id in new[] { "ask-team", "ask-withdrawn" })
        {
            var ask = posts.Single(post => post.id == id);
            ask.subjectKind.Should().Be(FeedSubjectKind.NOTE);
        }

        posts.Single(post => post.id == "ask-team").retractedAt.Should().BeNull("it stays its own card, for its own audience");
        posts.Single(post => post.id == "ask-team").visibility.Should().Be(PostVisibility.PROJECT_MEMBERS);
        var teamCard = posts.Single(post => post.subjectId == "task-team");
        (await ActivitiesOfAsync(teamCard.id)).Should().BeEmpty("nothing of the ask rides on the public card");
        (await ActivitiesOfAsync(posts.Single(post => post.subjectId == "task-withdrawn").id)).Should().BeEmpty();

        await using var context2 = NewContext();
        var strangerReads = await context2.Posts.ReadableBy("user-stranger").ToListAsync();
        strangerReads.Should().NotContain(post => post.id == "ask-team");
        strangerReads.Should().NotContain(post => (post.content + post.title + post.snapshot + post.metadata).Contains(teamWords));
        (await context2.Posts.ReadableBy(Teammate).AnyAsync(post => post.id == "ask-team")).Should().BeTrue("its team still reads it");
    }

    [PostgresFact]
    public async Task ARetractedLegacyChild_IsNeverReplayedOntoItsObject_ItIsKeptAndCounted()
    {
        await using (var context = NewContext())
        {
            var stale = Legacy("card-milestone-undone", PostType.MILESTONE, FeedSourceType.PROJECT_MILESTONE, "m-undone", Day1.AddDays(9), Founder);
            stale.retractedAt = Day1.AddDays(10);
            context.Posts.Add(stale);
            await context.SaveChangesAsync();
        }

        var applied = await RunBackfillAsync(dryRun: false);

        applied.Kept.Should().Be(1);
        var posts = await PostsAsync();
        var undone = posts.Single(post => post.id == "card-milestone-undone");
        (undone.subjectKind, undone.retractedAt).Should().Be((FeedSubjectKind.NOTE, Day1.AddDays(10)), "it keeps its own state: retracted");
        var project = posts.Single(post => post.subjectKind == FeedSubjectKind.PROJECT);
        (await ActivitiesOfAsync(project.id)).Should().NotContain(row => row.sourceKey.Contains("m-undone"));
        project.activityState.Should().Be("MEMBER_JOINED", "a milestone that no longer holds does not state the project's newest news");
    }

    [PostgresFact]
    public async Task TheBackfillAndTheProjector_FoldTheSameEventOnce()
    {
        // The project has a real member row; the legacy world also holds the card the old projector wrote for it.
        await using (var context = NewContext())
        {
            context.ProjectMembers.Add(new ProjectMember
            {
                id = "pm1",
                projectId = ProjectId,
                userId = Teammate,
                role = ProjectRole.CONTRIBUTOR,
                joinedAt = Day1.AddDays(4),
            });
            await context.SaveChangesAsync();
        }

        await RunBackfillAsync(dryRun: false);
        var project = await ProjectCardAsync();
        (await ActivitiesOfAsync(project.id)).Should().Contain(row => row.sourceKey == $"PROJECT:{ProjectId}:MEMBER_JOINED:pm1");
        var rows = (await ActivitiesOfAsync(project.id)).Count;

        FeedProjectorRun run;
        await using (var context = NewContext())
            run = await Cycle(context).BackfillAsync(dryRun: false);

        run.ActivitiesWritten.Should().Be(0, "the projector writes the member's joining under the key the backfill already used");
        (await ActivitiesOfAsync(project.id)).Should().HaveCount(rows);
        (await ProjectCardAsync()).activityCount.Should().Be(project.activityCount);
    }

    private async Task<FeedSubjectBackfillRun> RunBackfillAsync(bool dryRun)
    {
        await using var context = NewContext();
        return await Backfill(context).RunAsync(dryRun);
    }

    private FeedSubjectBackfill Backfill(ArdaNovaDbContext context) => new(
        new Repository<Post>(context), new FeedEnvelopeStore(context), new FeedProjectorOptions(), _clock);

    private FeedProjectorCycle Cycle(ArdaNovaDbContext context) => new(
        new FeedSourceReader(context), new FeedEnvelopeStore(context), new Repository<Post>(context),
        new FeedProjectorOptions(), _clock);

    private async Task<Post> ProjectCardAsync()
    {
        await using var context = NewContext();
        return await context.Posts.AsNoTracking().SingleAsync(post => post.subjectKind == FeedSubjectKind.PROJECT);
    }

    private async Task<List<Post>> PostsAsync()
    {
        await using var context = NewContext();
        return await context.Posts.AsNoTracking().ToListAsync();
    }

    private async Task<int> PostCountAsync()
    {
        await using var context = NewContext();
        return await context.Posts.CountAsync();
    }

    private async Task<List<FeedActivity>> ActivitiesOfAsync(string postId)
    {
        await using var context = NewContext();
        return await context.FeedActivities.AsNoTracking().Where(row => row.postId == postId).ToListAsync();
    }

    private async Task<List<string>> DuplicateSubjectsAsync()
    {
        await using var context = NewContext();
        return await context.Posts
            .Where(post => post.subjectKind != null && post.subjectKind != FeedSubjectKind.NOTE)
            .GroupBy(post => new { post.subjectKind, post.subjectId })
            .Where(group => group.Count() > 1)
            .Select(group => group.Key.subjectId!)
            .ToListAsync();
    }

    /// <summary>A world written by the old projector: five cards for the project, a task card and its help request, a note, an update.</summary>
    private static async Task SeedLegacyWorldAsync(ArdaNovaDbContext context)
    {
        foreach (var id in new[] { Founder, Teammate })
        {
            context.Users.Add(new User { id = id, email = $"{id}@example.test", name = id, createdAt = Day1, updatedAt = Day1 });
        }

        context.Projects.Add(new Project
        {
            id = ProjectId,
            title = "Solar barn",
            slug = ProjectId,
            description = "A community solar barn.",
            problemStatement = "No shared workshop.",
            solution = "Build one.",
            categories = "ENVIRONMENT",
            status = ProjectStatus.PUBLISHED,
            createdById = Founder,
            createdAt = Day1,
            updatedAt = Day1,
            publishedAt = Day1,
        });
        context.ProjectTasks.Add(new ProjectTask
        {
            id = TaskId,
            projectId = ProjectId,
            title = "Hang the barn doors",
            status = ArdaNova.Domain.Models.Enums.TaskStatus.COMPLETED,
            createdAt = Day1,
            updatedAt = Day1,
            completedAt = Day1,
        });
        await context.SaveChangesAsync();

        context.Posts.AddRange(
            Legacy("card-project", PostType.PROJECT_LAUNCHED, FeedSourceType.PROJECT, ProjectId, Day1, Founder),
            Legacy("card-milestone", PostType.MILESTONE, FeedSourceType.PROJECT_MILESTONE, "m1", Day1.AddDays(1), Founder),
            Legacy("card-funding-25", PostType.FUNDING_PROGRESS, FeedSourceType.PROJECT_TOKEN_CONFIG, "cfg1:25", Day1.AddDays(2), Founder),
            Legacy("card-funding-50", PostType.FUNDING_PROGRESS, FeedSourceType.PROJECT_TOKEN_CONFIG, "cfg1:50", Day1.AddDays(3), Founder),
            Legacy("card-member", PostType.MEMBER_JOINED, FeedSourceType.PROJECT_MEMBER, "pm1", Day1.AddDays(4), Teammate),
            Legacy("card-update", PostType.PROJECT_UPDATE, FeedSourceType.PROJECT_UPDATE, "u1", Day1.AddDays(5), Founder),
            new Post
            {
                id = "card-task", authorId = Founder, projectId = ProjectId, type = PostType.TASK_COMPLETED,
                visibility = PostVisibility.PUBLIC, content = "Finished a piece of work.", title = "Hang the barn doors",
                sourceType = FeedSourceType.PROJECT_TASK, sourceId = TaskId, createdAt = Day1.AddDays(6), updatedAt = Day1.AddDays(6),
            },
            new Post
            {
                id = "ask-doors", authorId = Teammate, projectId = ProjectId, taskId = TaskId, type = PostType.HELP_WANTED,
                visibility = PostVisibility.PUBLIC, content = "Need two hands.", createdAt = Day1.AddDays(5), updatedAt = Day1.AddDays(5),
            },
            new Post
            {
                id = "note-founder", authorId = Founder, projectId = ProjectId, type = PostType.POST,
                visibility = PostVisibility.PUBLIC, content = "A field note.", createdAt = Day1.AddDays(7), updatedAt = Day1.AddDays(7),
            });
        await context.SaveChangesAsync();
    }

    private static Post Legacy(string id, PostType type, FeedSourceType source, string sourceId, DateTime at, string authorId) => new()
    {
        id = id,
        authorId = authorId,
        projectId = ProjectId,
        type = type,
        visibility = PostVisibility.PUBLIC,
        title = "Solar barn",
        content = "Legacy card.",
        sourceType = source,
        sourceId = sourceId,
        createdAt = at,
        updatedAt = at,
    };

    private ArdaNovaDbContext NewContext() => new(_options!);

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => start;
    }
}
