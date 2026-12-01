namespace ArdaNova.API.Tests.Flows;

using System.Security.Claims;
using ArdaNova.API.Controllers;
using ArdaNova.API.Middleware;
using ArdaNova.Application;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Feed;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tasks;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Feed;
using ArdaNova.Infrastructure.Repositories;
using ArdaNova.Infrastructure.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Npgsql.NameTranslation;
using TaskStatus = ArdaNova.Domain.Models.Enums.TaskStatus;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>
/// S3, the publish API end to end: <see cref="FeedItemsController"/> and <see cref="PostsController"/> over the app's own
/// service graph on a throwaway Postgres database; visibility is asserted through the real read gate
/// (<see cref="PostReadFilters.ReadableBy"/>). Without <c>ARDANOVA_TEST_POSTGRES</c> every test reports SKIPPED.
/// </summary>
[Trait("Category", "Database")]
public sealed class FeedPublishFlowTests : IAsyncLifetime
{
    private const string Fern = "user-fern"; // founds the barn, posts the opportunity, organizes the events
    private const string Lee = "user-lee"; // a member of the barn and of the guild
    private const string Cy = "user-cy"; // a stranger to all of it
    private const string Bea = "user-bea"; // owns the guild
    private const string Zed = "user-zed"; // new to the platform
    private const string Nia = "user-nia"; // signed up, email not yet verified
    private static readonly string[] Crew = ["user-ari", "user-ash", "user-ola", "user-pip"]; // more barn members, to race

    private const string BarnId = "project-barn";
    private const string DraftId = "project-draft";
    private const string GuildId = "guild-carpenters";

    private readonly Readiness _readiness = new();
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;
    private ServiceProvider? _services;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_feedpublish_" + Guid.NewGuid().ToString("N")[..12],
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

        await using (var context = NewContext())
        {
            await context.Database.EnsureCreatedAsync();
            await context.Database.ExecuteSqlRawAsync("""
                ALTER TABLE "Post" ADD CONSTRAINT "Post_sourceType_sourceId_check"
                  CHECK (("sourceType" IS NULL) = ("sourceId" IS NULL));
                ALTER TABLE "Post" ADD CONSTRAINT "Post_taskId_help_wanted_only"
                  CHECK ("taskId" IS NULL OR "type"::text = 'HELP_WANTED');
                """);
            await SeedAsync(context);
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build());
        services.AddApplication();
        services.AddScoped(_ => NewContext());
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IUnitOfWork, UnitOfWorkOverContext>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IProjectDeletionBlockers, ProjectDeletionBlockers>();
        services.AddScoped<ITaskClaimStore, TaskClaimStore>();
        services.AddScoped<IFeedPublishLock, FeedPublishLock>();
        services.AddSingleton<IAzoaValueEligibilityService>(_readiness);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public async Task DisposeAsync()
    {
        if (_services is not null)
            await _services.DisposeAsync();
        if (_options is null)
            return;

        await using (var context = NewContext())
            await context.Database.EnsureDeletedAsync();
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
    }

    // -- Who may publish what ------------------------------------------------------------------

    [PostgresFact]
    public async Task EveryObjectKind_AnswersByTheCallersRelationship_AndLeavesOneCardPerObject()
    {
        // kind, the object a caller can see, the one only its team can see (null: none), owner, a member.
        var table = new (FeedSubjectKind Kind, string Visible, string? Hidden, string Owner, string Member)[]
        {
            (FeedSubjectKind.PROJECT, BarnId, DraftId, Fern, Lee),
            (FeedSubjectKind.TASK, "task-open", "task-draft", Fern, Lee),
            (FeedSubjectKind.OPPORTUNITY, "opp-open", "opp-draft", Fern, Lee),
            (FeedSubjectKind.PROPOSAL, "prop-active", "prop-draft", Fern, Lee),
            (FeedSubjectKind.EVENT, "event-public", "event-members", Fern, Lee),
            (FeedSubjectKind.GUILD, GuildId, null, Bea, Lee),
            (FeedSubjectKind.PRODUCT, "product-live", "product-off", Fern, Lee),
        };

        foreach (var row in table)
        {
            StatusOf(await PublishAsync(row.Owner, row.Kind, row.Visible)).Should().Be(200, $"{row.Kind}: its owner");
            StatusOf(await PublishAsync(row.Member, row.Kind, row.Visible)).Should().Be(200, $"{row.Kind}: a team member");
            StatusOf(await PublishAsync(Cy, row.Kind, row.Visible)).Should().Be(403, $"{row.Kind}: a stranger who can see it");
            if (row.Hidden is not null)
                StatusOf(await PublishAsync(Cy, row.Kind, row.Hidden)).Should().Be(404, $"{row.Kind}: what a stranger cannot see");
            StatusOf(await PublishAsync(Cy, row.Kind, "no-such-object")).Should().Be(404, $"{row.Kind}: a missing object reads the same");
        }

        await using var context = NewContext();
        foreach (var row in table)
        {
            (await context.Posts.CountAsync(post => post.subjectKind == row.Kind && post.subjectId == row.Visible))
                .Should().Be(1, $"{row.Kind}: owner and member share one card");
            if (row.Hidden is not null)
                (await context.Posts.CountAsync(post => post.subjectKind == row.Kind && post.subjectId == row.Hidden))
                    .Should().Be(0, $"{row.Kind}: a refused publish writes nothing");
        }
    }

    [PostgresFact]
    public async Task TheTeamOfAnObjectItCannotYetShow_IsToldItIsNotReady_NotThatItIsMissing()
    {
        // Fern sees her own draft project, opportunity and proposal, but a draft has no card to share.
        StatusOf(await PublishAsync(Fern, FeedSubjectKind.PROJECT, DraftId)).Should().Be(422);
        StatusOf(await PublishAsync(Fern, FeedSubjectKind.OPPORTUNITY, "opp-draft")).Should().Be(422);
        StatusOf(await PublishAsync(Fern, FeedSubjectKind.PROPOSAL, "prop-draft")).Should().Be(422);
        await using var context = NewContext();
        (await context.Posts.CountAsync()).Should().Be(0);
    }

    // -- One card per object ---------------------------------------------------------------------

    [PostgresFact]
    public async Task PublishingTheSameObjectTwiceWithTheSameWords_LeavesOneCardAndOneSharedActivity()
    {
        var first = await PublishOkAsync(Fern, FeedSubjectKind.OPPORTUNITY, "opp-open", "We need a roofer, see the post.");
        first.Outcome.Should().Be("Created");
        var again = await PublishOkAsync(Fern, FeedSubjectKind.OPPORTUNITY, "opp-open", "We need a roofer, see the post.");
        again.Outcome.Should().Be("Unchanged", "an identical repeat inside the cooldown is a no-op");
        again.CardId.Should().Be(first.CardId);

        await using var context = NewContext();
        (await context.Posts.CountAsync(post => post.subjectId == "opp-open")).Should().Be(1);
        var activity = await context.FeedActivities.Where(row => row.postId == first.CardId).SingleAsync();
        activity.kind.Should().Be(FeedPublishService.SharedKind);
        activity.actorId.Should().Be(Fern);
        activity.text.Should().Be("We need a roofer, see the post.");
        activity.state.Should().BeNull("the words are in text, not state");
        (await context.Posts.SingleAsync(post => post.id == first.CardId)).activityCount.Should().Be(1);
    }

    [PostgresFact]
    public async Task ANewShareMovesTheCardUpOnlyOncePerCooldown_ButAlwaysCounts()
    {
        var card = await PublishOkAsync(Fern, FeedSubjectKind.PROJECT, BarnId, "Doors are on.");
        var created = await ReadCardAsync(card.CardId);

        await PublishOkAsync(Lee, FeedSubjectKind.PROJECT, BarnId, "Windows next.");
        var second = await ReadCardAsync(card.CardId);
        second.activityCount.Should().Be(2);
        second.lastActivityAt.Should().Be(created.lastActivityAt, "inside the cooldown only the badge changes");

        await using (var context = NewContext())
        {
            var stored = await context.Posts.SingleAsync(post => post.id == card.CardId);
            stored.lastActivityAt = DateTime.UtcNow.AddHours(-7);
            await context.SaveChangesAsync();
        }

        await PublishOkAsync(Fern, FeedSubjectKind.PROJECT, BarnId, "Roof trusses arrive Monday.");
        var third = await ReadCardAsync(card.CardId);
        third.activityCount.Should().Be(3);
        third.lastActivityAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(-1), "past the cooldown the card moves up");
    }

    [PostgresFact]
    public async Task ACardTheProjectorDrewBeforeTheBackfill_IsTheObjectsCard_NotAnotherOne()
    {
        string legacyId;
        await using (var context = NewContext())
        {
            legacyId = Guid.NewGuid().ToString();
            context.Posts.Add(new Post
            {
                id = legacyId,
                authorId = Fern,
                projectId = BarnId,
                type = PostType.PROJECT_LAUNCHED,
                visibility = PostVisibility.PUBLIC,
                title = "Barn raising",
                content = "Opened to the public.",
                sourceType = FeedSourceType.PROJECT,
                sourceId = BarnId,
                createdAt = DateTime.UtcNow.AddDays(-3),
                updatedAt = DateTime.UtcNow.AddDays(-3),
            });
            await context.SaveChangesAsync();
        }

        var published = await PublishOkAsync(Lee, FeedSubjectKind.PROJECT, BarnId, "Come and see it.");

        published.CardId.Should().Be(legacyId);
        await using var check = NewContext();
        (await check.Posts.CountAsync()).Should().Be(1);
        var adopted = await check.Posts.SingleAsync();
        adopted.subjectKind.Should().Be(FeedSubjectKind.PROJECT);
        adopted.subjectId.Should().Be(BarnId);
        adopted.lastActivityAt.Should().NotBeNull();
    }

    [PostgresFact]
    public async Task FiveMembersPublishingTheSameFreshObjectAtOnce_LeaveOneCard()
    {
        var racers = Crew.Append(Fern).ToArray();
        var results = await Task.WhenAll(racers.Select(member =>
            PublishAsync(member, FeedSubjectKind.OPPORTUNITY, "opp-open", $"{member} here")));

        results.Select(StatusOf).Should().OnlyContain(status => status == 200);
        await using var context = NewContext();
        (await context.Posts.CountAsync(post => post.subjectId == "opp-open")).Should().Be(1);
        (await context.FeedActivities.CountAsync(row => row.kind == FeedPublishService.SharedKind)).Should().Be(5);
    }

    [PostgresFact]
    public async Task ARetractedCardOfAnEligibleObject_IsRestored_ButAModeratedOneIsNot()
    {
        var card = await PublishOkAsync(Fern, FeedSubjectKind.OPPORTUNITY, "opp-open");
        await using (var context = NewContext())
        {
            var stored = await context.Posts.SingleAsync(post => post.id == card.CardId);
            stored.retractedAt = DateTime.UtcNow;
            await context.SaveChangesAsync();
        }

        var restored = await PublishOkAsync(Fern, FeedSubjectKind.OPPORTUNITY, "opp-open");
        restored.Outcome.Should().Be("Restored");
        restored.CardId.Should().Be(card.CardId);
        (await ReadCardAsync(card.CardId)).retractedAt.Should().BeNull();

        // An operator's retraction is a decision the author cannot undo by publishing again.
        var retract = await AsAdminAsync(Fern, admin => admin.Retract(card.CardId, new RetractCardRequest("Spam"), CancellationToken.None));
        StatusOf(retract).Should().Be(200);
        StatusOf(await PublishAsync(Fern, FeedSubjectKind.OPPORTUNITY, "opp-open")).Should().Be(422);
        (await ReadCardAsync(card.CardId)).retractedAt.Should().NotBeNull();
    }

    // -- Audience --------------------------------------------------------------------------------

    [PostgresFact]
    public async Task TheRequestedAudienceOnlyNarrows_ItNeverWidensWhatTheObjectAllows()
    {
        // A members-only event requested as public stays members-only; the read gate is what proves it.
        var widened = await PublishOkAsync(Fern, FeedSubjectKind.EVENT, "event-members", visibility: PostVisibility.PUBLIC);
        widened.Audience.Should().Be(nameof(PostVisibility.PROJECT_MEMBERS));

        // A public project may be shared to its members only.
        var narrowed = await PublishOkAsync(Fern, FeedSubjectKind.PROJECT, BarnId, visibility: PostVisibility.PROJECT_MEMBERS);
        narrowed.Audience.Should().Be(nameof(PostVisibility.PROJECT_MEMBERS));

        await using var context = NewContext();
        var readableByStranger = await context.Posts.ReadableBy(Cy).Select(post => post.id).ToListAsync();
        var readableByMember = await context.Posts.ReadableBy(Lee).Select(post => post.id).ToListAsync();
        readableByStranger.Should().NotContain(new[] { widened.CardId, narrowed.CardId });
        readableByMember.Should().Contain(new[] { widened.CardId, narrowed.CardId });
    }

    // -- Limits ----------------------------------------------------------------------------------

    [PostgresFact]
    public async Task The21stPublishInAnHour_Is429WithRetryAfter_AndWritesNothing()
    {
        for (var written = 1; written <= 20; written++)
            StatusOf(await PublishAsync(Cy, FeedSubjectKind.NOTE, null, $"Note number {written}")).Should().Be(200);

        var (refused, context) = await PublishWithContextAsync(Cy, FeedSubjectKind.NOTE, null, "One too many");

        StatusOf(refused).Should().Be(429);
        int.Parse(context.Response.Headers.RetryAfter.ToString()).Should().BeInRange(1, 3600);
        await using var db = NewContext();
        (await db.Posts.CountAsync(post => post.authorId == Cy)).Should().Be(20);
        StatusOf(await PublishAsync(Fern, FeedSubjectKind.NOTE, null, "Someone else is not limited")).Should().Be(200);
    }

    // -- Ask -------------------------------------------------------------------------------------

    [PostgresFact]
    public async Task AskOnATask_LeavesTheShapeTheProjectorLeaves_AnAbsorbedAskAndAHelpRequestedFlag()
    {
        var asked = await PublishOkAsync(Lee, FeedSubjectKind.TASK, "task-open", "Two hands on Saturday?", ask: true);

        await using (var context = NewContext())
        {
            var ask = await context.Posts.SingleAsync(post => post.type == PostType.HELP_WANTED);
            ask.taskId.Should().Be("task-open");
            ask.authorId.Should().Be(Lee);
            ask.content.Should().Be("Two hands on Saturday?");
            (ask.retractedAt != null, ask.activityState).Should().Be((true, FeedStates.Absorbed), "out of the feed, still its author's");
            (await context.Posts.ReadableBy(Cy).AnyAsync(post => post.id == ask.id)).Should().BeFalse("one card, not two");

            var card = await context.Posts.SingleAsync(post => post.id == asked.CardId);
            card.subjectKind.Should().Be(FeedSubjectKind.TASK);
            card.activityState.Should().NotBe(FeedStates.Absorbed, "the flag is on the task, its state is untouched");
            System.Text.Json.JsonDocument.Parse(card.snapshot!).RootElement.GetProperty("helpWanted").GetBoolean().Should().BeTrue();
            var activities = await context.FeedActivities.Where(row => row.postId == card.id).ToListAsync();
            var request = activities.Should().ContainSingle().Subject;
            request.kind.Should().Be(FeedActivityKinds.HelpRequested);
            request.text.Should().Be("Two hands on Saturday?");
            request.sourceKey.Should().EndWith(":" + ask.id, "the projector's key scheme, so a later pass finds it applied");
        }

        var again = await PublishOkAsync(Fern, FeedSubjectKind.TASK, "task-open", ask: true);
        again.Outcome.Should().Be("Unchanged", "a task is asked for once");
        await using (var once = NewContext())
            (await once.Posts.CountAsync(post => post.type == PostType.HELP_WANTED)).Should().Be(1);

        var refusals = new (string Actor, FeedSubjectKind Kind, string Id, int Status, string Why)[]
        {
            (Cy, FeedSubjectKind.TASK, "task-open", 403, "only the project's members ask on its tasks"),
            (Lee, FeedSubjectKind.TASK, "task-done", 422, "a done task needs no help"),
            (Lee, FeedSubjectKind.PROJECT, BarnId, 400, "only a task asks for help"),
        };
        foreach (var refusal in refusals)
            StatusOf(await PublishAsync(refusal.Actor, refusal.Kind, refusal.Id, ask: true)).Should().Be(refusal.Status, refusal.Why);
    }

    [PostgresFact]
    public async Task AskOnATaskTheProjectorAlreadyMarked_AddsNoSecondHelpRequest()
    {
        var card = await PublishOkAsync(Fern, FeedSubjectKind.TASK, "task-open");
        await using (var context = NewContext())
        {
            context.FeedActivities.Add(new FeedActivity
            {
                id = Guid.NewGuid().ToString(),
                postId = card.CardId,
                kind = FeedActivityKinds.HelpRequested,
                actorId = Lee,
                occurredAt = DateTime.UtcNow,
                sourceKey = "TASK:task-open:HELP_REQUESTED:legacy-ask-post",
                createdAt = DateTime.UtcNow,
            });
            await context.SaveChangesAsync();
        }

        (await PublishOkAsync(Lee, FeedSubjectKind.TASK, "task-open", ask: true)).Outcome.Should().Be("Unchanged");
        await using var check = NewContext();
        (await check.Posts.CountAsync(post => post.type == PostType.HELP_WANTED)).Should().Be(0, "no second ask next to the projector's");
        (await check.FeedActivities.CountAsync(row => row.postId == card.CardId && row.kind == FeedActivityKinds.HelpRequested))
            .Should().Be(1);
    }

    // -- Introduction ----------------------------------------------------------------------------

    [PostgresFact]
    public async Task AMembersIntroduction_IsOneActivityOnTheirOwnCard_ASecondCallEditsIt_AndNobodyElseCanWriteIt()
    {
        var first = await PublishOkAsync(Zed, FeedSubjectKind.MEMBER, null, "Hi, I build timber frames.");
        first.Outcome.Should().Be("Created");
        first.SubjectId.Should().Be(Zed);

        var edited = await PublishOkAsync(Zed, FeedSubjectKind.MEMBER, null, "Hi, I build timber frames and teach it.");
        edited.Outcome.Should().Be("Updated");
        edited.CardId.Should().Be(first.CardId);

        StatusOf(await PublishAsync(Cy, FeedSubjectKind.MEMBER, Zed, "Zed is great")).Should().Be(403);

        await using var context = NewContext();
        (await context.Posts.CountAsync(post => post.subjectKind == FeedSubjectKind.MEMBER)).Should().Be(1);
        var introduction = await context.FeedActivities.SingleAsync(row => row.postId == first.CardId);
        introduction.kind.Should().Be(FeedPublishService.IntroducedKind);
        introduction.actorId.Should().Be(Zed);
        introduction.text.Should().Be("Hi, I build timber frames and teach it.");
        (await context.Posts.SingleAsync(post => post.id == first.CardId)).authorId.Should().Be(Zed);
    }

    [PostgresFact]
    public async Task AnIntroductionNeedsTheSameMemberCardTheProjectorWouldDraw()
    {
        StatusOf(await PublishAsync(Nia, FeedSubjectKind.MEMBER, null, "Hello")).Should().Be(422, "no verified email, no member card");
        await using var context = NewContext();
        (await context.Posts.CountAsync(post => post.subjectKind == FeedSubjectKind.MEMBER)).Should().Be(0);

        var card = await PublishOkAsync(Zed, FeedSubjectKind.MEMBER, null, "Hello");
        var stored = await ReadCardAsync(card.CardId);
        stored.type.Should().Be(PostType.MEMBER_JOINED);
        stored.activityState.Should().Be(FeedStates.Joined);
        (await context.Posts.ReadableBy(null).AnyAsync(post => post.id == card.CardId)).Should().BeFalse("anonymous viewers never see member cards");
        (await context.Posts.ReadableBy(Cy).AnyAsync(post => post.id == card.CardId)).Should().BeTrue();
    }

    // -- The introduce-yourself prompt -----------------------------------------------------------

    [PostgresFact]
    public async Task TheIntroPrompt_ShowsForANewMember_AndTurnsOffAfterAnIntroductionANoteOrADismissal()
    {
        // Fern only shares her barn: an object's card is not a post she wrote, so the prompt stays.
        await PublishOkAsync(Fern, FeedSubjectKind.PROJECT, BarnId);

        var table = new (string Member, Func<string, Task> Act, string Why)[]
        {
            (Zed, member => PublishOkAsync(member, FeedSubjectKind.MEMBER, null, "Hi, I build timber frames."), "an introduction"),
            (Cy, member => PublishOkAsync(member, FeedSubjectKind.NOTE, null, "First note"), "any note"),
            (Lee, member => DismissIntroAsync(member), "a dismissal"),
        };
        foreach (var row in table)
            (await ShowIntroAsync(row.Member)).Should().BeTrue($"{row.Member} before {row.Why}");
        (await ShowIntroAsync(Fern)).Should().BeTrue("a shared object card is not a written post");

        foreach (var row in table)
        {
            await row.Act(row.Member);
            (await ShowIntroAsync(row.Member)).Should().BeFalse($"after {row.Why}");
        }

        var firstDismissal = (await ReadUserAsync(Lee)).introDismissedAt;
        await DismissIntroAsync(Lee);
        (await ReadUserAsync(Lee)).introDismissedAt.Should().Be(firstDismissal, "the dismissal is stamped once");
        await using var context = NewContext();
        var stamped = await context.Users.AsNoTracking().Where(user => user.introDismissedAt != null).Select(user => user.id).ToListAsync();
        stamped.Should().Equal(new[] { Lee }, "another member's dismissal changes nobody else, and a second call is a no-op");
        (await ShowIntroAsync(Bea)).Should().BeTrue();
        (await ShowIntroAsync(Lee)).Should().BeFalse("still off");
    }

    [PostgresFact]
    public async Task TheWordsLiveInText_AndRowsWrittenBeforeTheColumnStillReadFromState()
    {
        var shared = await PublishOkAsync(Fern, FeedSubjectKind.OPPORTUNITY, "opp-open", "New words");
        await using (var context = NewContext())
        {
            var row = await context.FeedActivities.SingleAsync(activity => activity.postId == shared.CardId);
            (row.text, row.state).Should().Be(("New words", null));
            FeedActivityText.Of(row.kind, row.text, row.state).Should().Be("New words");

            // Old shape: the words in state, no text. Another card, an introduction and a share.
            var oldShare = new FeedActivity
            {
                id = "old-share", postId = shared.CardId, kind = FeedPublishService.SharedKind, state = "Old words",
                actorId = Lee, occurredAt = DateTime.UtcNow, sourceKey = "shared:old", createdAt = DateTime.UtcNow,
            };
            context.FeedActivities.Add(oldShare);
            await context.SaveChangesAsync();
            FeedActivityText.Of(oldShare.kind, oldShare.text, oldShare.state).Should().Be("Old words");
            FeedActivityText.Of("STATE", null, "OPEN").Should().BeNull("a state code is never words");
        }

        // The same old words again inside the cooldown are recognised, not stacked.
        (await PublishOkAsync(Lee, FeedSubjectKind.OPPORTUNITY, "opp-open", "Old words")).Outcome.Should().Be("Unchanged");

        // An old-shape introduction: same words are a no-op, new words move to text and clear state.
        await using (var context = NewContext())
        {
            var card = await PublishOkAsync(Zed, FeedSubjectKind.MEMBER, null, "Placeholder");
            var intro = await context.FeedActivities.SingleAsync(activity => activity.postId == card.CardId);
            intro.text = null;
            intro.state = "Old introduction";
            await context.SaveChangesAsync();
        }

        (await PublishOkAsync(Zed, FeedSubjectKind.MEMBER, null, "Old introduction")).Outcome.Should().Be("Unchanged");
        (await PublishOkAsync(Zed, FeedSubjectKind.MEMBER, null, "New introduction")).Outcome.Should().Be("Updated");
        await using var check = NewContext();
        var migrated = await check.FeedActivities.SingleAsync(activity => activity.kind == FeedPublishService.IntroducedKind);
        (migrated.text, migrated.state).Should().Be(("New introduction", null));
    }

    // -- The old route ---------------------------------------------------------------------------

    [PostgresFact]
    public async Task PostCreate_StillWritesANote_AndNoLongerAcceptsProposalOrShopItem()
    {
        var created = await AsAsync<PostsController>(Fern, posts => posts.Create(
            new PostsController.CreatePostRequest("Raised the first wall today.", BarnId, null, null, null, null, null, null),
            CancellationToken.None));
        StatusOf(created).Should().Be(201);
        var id = ((PostDto)((ObjectResult)created).Value!).Id;

        await using (var context = NewContext())
        {
            var post = await context.Posts.SingleAsync(row => row.id == id);
            post.subjectKind.Should().Be(FeedSubjectKind.NOTE);
            post.lastActivityAt.Should().NotBeNull();
            post.projectId.Should().Be(BarnId);
        }

        foreach (var removed in new[] { PostType.PROPOSAL, PostType.SHOP_ITEM })
        {
            var refused = await AsAsync<PostsController>(Fern, posts => posts.Create(
                new PostsController.CreatePostRequest("A proposal by hand", null, null, removed, null, null, null, null),
                CancellationToken.None));
            StatusOf(refused).Should().Be(400, $"{removed} is an object kind now, published through feed/items");
        }

        // A note through the new route attaches under the same rules as the old one.
        StatusOf(await PublishAsync(Cy, FeedSubjectKind.NOTE, null, "Not on the barn's record", projectId: BarnId)).Should().Be(403);
        var viaFeed = await PublishOkAsync(Lee, FeedSubjectKind.NOTE, null, "Windows are in", projectId: BarnId);
        viaFeed.Outcome.Should().Be("Created");
        await using var check = NewContext();
        (await check.Posts.CountAsync(post => post.subjectKind == FeedSubjectKind.NOTE)).Should().Be(2);
    }

    // -- Cards are not field notes -------------------------------------------------------------

    [PostgresFact]
    public async Task TheAuthorOfAnObjectCard_CannotWidenEditOrDeleteItThroughTheLegacyPostRoutes()
    {
        var card = await PublishOkAsync(Lee, FeedSubjectKind.EVENT, "event-members", "See you there");
        card.Audience.Should().Be(nameof(PostVisibility.PROJECT_MEMBERS));
        var before = await ReadCardAsync(card.CardId);

        StatusOf(await AsAsync<PostsController>(Lee, posts => posts.Update(
            card.CardId, new UpdatePostDto { Visibility = PostVisibility.PUBLIC }, CancellationToken.None))).Should().Be(403);
        StatusOf(await AsAsync<PostsController>(Lee, posts => posts.Update(
            card.CardId, new UpdatePostDto { Content = "Rewritten", IsPinned = true }, CancellationToken.None))).Should().Be(403);
        StatusOf(await AsAsync<PostsController>(Lee, posts => posts.Delete(card.CardId, CancellationToken.None))).Should().Be(403);

        var after = await ReadCardAsync(card.CardId);
        (after.visibility, after.content, after.isPinned).Should().Be((before.visibility, before.content, before.isPinned));

        // A note is still its author to edit, and it is the only thing "my posts" lists.
        var note = await PublishOkAsync(Lee, FeedSubjectKind.NOTE, null, "A plain note");
        StatusOf(await AsAsync<PostsController>(Lee, posts => posts.Update(
            note.CardId, new UpdatePostDto { Content = "A plain note, edited" }, CancellationToken.None))).Should().Be(200);
        var mine = await AsAsync<PostsController>(Lee, posts => posts.GetByUserId(Lee, CancellationToken.None));
        var listed = ((IEnumerable<PostDto>)((ObjectResult)mine).Value!).Select(post => post.Id).ToList();
        listed.Should().Contain(note.CardId).And.NotContain(card.CardId);
    }

    // -- Whatever hangs off a private project has no public card ---------------------------------

    [PostgresFact]
    public async Task AProposalOrProductUnderADraftProject_GetsATeamOnlyCard_AndAStrangerReadsNone()
    {
        foreach (var (kind, id) in new[] { (FeedSubjectKind.PROPOSAL, "prop-on-draft-project"), (FeedSubjectKind.PRODUCT, "product-on-draft-project") })
        {
            var card = await PublishOkAsync(Fern, kind, id, "Not yet");
            card.Audience.Should().Be(nameof(PostVisibility.PROJECT_MEMBERS), $"{kind}: the projector's Scoped rule gives the same");
            StatusOf(await PublishAsync(Cy, kind, id)).Should().Be(404, $"{kind}: a stranger cannot see it at all");
        }

        await using var context = NewContext();
        (await context.Posts.ReadableBy(Cy).CountAsync()).Should().Be(0);
        (await context.Posts.ReadableBy(Lee).CountAsync()).Should().Be(2, "the team reads both");
    }

    [PostgresFact]
    public async Task ACardWhoseProjectWentBackToPrivate_IsNarrowedToItsTeam_NotLeftPublic()
    {
        var card = await PublishOkAsync(Fern, FeedSubjectKind.PROPOSAL, "prop-goes-private");
        card.Audience.Should().Be(nameof(PostVisibility.PUBLIC));
        await using (var context = NewContext())
        {
            (await context.Posts.ReadableBy(Cy).AnyAsync(post => post.id == card.CardId)).Should().BeTrue();
            var project = await context.Projects.SingleAsync(row => row.id == BarnId);
            project.status = ProjectStatus.DRAFT;
            project.publishedAt = null;
            await context.SaveChangesAsync();
        }

        (await PublishOkAsync(Fern, FeedSubjectKind.PROPOSAL, "prop-goes-private", "Again")).Audience
            .Should().Be(nameof(PostVisibility.PROJECT_MEMBERS));

        await using var check = NewContext();
        (await ReadCardAsync(card.CardId)).visibility.Should().Be(PostVisibility.PROJECT_MEMBERS);
        (await check.Posts.ReadableBy(Cy).AnyAsync(post => post.id == card.CardId)).Should().BeFalse();
        (await check.Posts.ReadableBy(Lee).AnyAsync(post => post.id == card.CardId)).Should().BeTrue();
    }

    [PostgresFact]
    public async Task AProjectManager_CanWithdrawAnAbsorbedAskTheyDidNotWrite_AStrangerCannot()
    {
        await PublishOkAsync(Lee, FeedSubjectKind.TASK, "task-open", ask: true);
        string askId;
        await using (var context = NewContext())
            askId = (await context.Posts.SingleAsync(post => post.type == PostType.HELP_WANTED)).id;

        StatusOf(await AsAsync<PostsController>(Cy, posts => posts.Delete(askId, CancellationToken.None))).Should().Be(404);
        StatusOf(await AsAsync<PostsController>(Fern, posts => posts.Delete(askId, CancellationToken.None))).Should().Be(204, "the founder manages the project");

        await using var check = NewContext();
        (await check.Posts.CountAsync(post => post.type == PostType.HELP_WANTED)).Should().Be(0);
    }

    // -- Moderation ------------------------------------------------------------------------------

    [PostgresFact]
    public async Task AnOperatorRetraction_NeedsAReason_AndHidesTheCardFromEveryRead()
    {
        var card = await PublishOkAsync(Fern, FeedSubjectKind.PROJECT, BarnId, "Open house Saturday");

        StatusOf(await AsAdminAsync(Fern, admin => admin.Retract(card.CardId, new RetractCardRequest("  "), CancellationToken.None)))
            .Should().Be(400);
        StatusOf(await AsAdminAsync(Fern, admin => admin.Retract("missing", new RetractCardRequest("Spam"), CancellationToken.None)))
            .Should().Be(404);
        StatusOf(await AsAdminAsync(Fern, admin => admin.Retract(card.CardId, new RetractCardRequest("Spam"), CancellationToken.None)))
            .Should().Be(200);

        await using var context = NewContext();
        (await context.Posts.ReadableBy(Lee).AnyAsync(post => post.id == card.CardId)).Should().BeFalse();
        (await context.Posts.ReadableBy(Fern).AnyAsync(post => post.id == card.CardId)).Should().BeFalse("not even its author");
        (await context.FeedActivities.SingleAsync(row => row.kind == FeedActivityKinds.Moderated)).text.Should().Be("Spam");
    }

    [PostgresFact]
    public async Task AnUnretraction_NeedsAReason_AndLetsTheCardComeBack()
    {
        var card = await PublishOkAsync(Fern, FeedSubjectKind.PROJECT, BarnId, "Open house");
        StatusOf(await AsAdminAsync(Fern, admin => admin.Retract(card.CardId, new RetractCardRequest("Spam"), CancellationToken.None))).Should().Be(200);
        StatusOf(await PublishAsync(Fern, FeedSubjectKind.PROJECT, BarnId)).Should().Be(422);

        StatusOf(await AsAdminAsync(Fern, admin => admin.Unretract(card.CardId, new RetractCardRequest(" "), CancellationToken.None))).Should().Be(400);
        StatusOf(await AsAdminAsync(Fern, admin => admin.Unretract("missing", new RetractCardRequest("Mistake"), CancellationToken.None))).Should().Be(404);
        StatusOf(await AsAdminAsync(Fern, admin => admin.Unretract(card.CardId, new RetractCardRequest("Mistake"), CancellationToken.None))).Should().Be(200);

        await using (var context = NewContext())
        {
            var moderated = await context.FeedActivities.SingleAsync(row => row.kind == FeedActivityKinds.Moderated);
            var lifted = await context.FeedActivities.SingleAsync(row => row.kind == FeedActivityKinds.ModerationLifted);
            lifted.occurredAt.Should().BeAfter(moderated.occurredAt);
            lifted.text.Should().Be("Mistake");
        }

        (await PublishOkAsync(Fern, FeedSubjectKind.PROJECT, BarnId)).Outcome.Should().Be("Restored");
    }

    // -- Seams -----------------------------------------------------------------------------------

    private Task<IActionResult> PublishAsync(
        string actor,
        FeedSubjectKind kind,
        string? subjectId,
        string? content = null,
        PostVisibility? visibility = null,
        bool? ask = null,
        string? projectId = null)
        => AsAsync<FeedItemsController>(actor, items => items.Publish(
            new FeedPublishRequest(kind, subjectId, content, visibility, ask, projectId), CancellationToken.None));

    private async Task<(IActionResult Result, HttpContext Context)> PublishWithContextAsync(
        string actor, FeedSubjectKind kind, string? subjectId, string? content)
    {
        await using var scope = _services!.CreateAsyncScope();
        var controller = ActivatorUtilities.CreateInstance<FeedItemsController>(scope.ServiceProvider);
        controller.ControllerContext = ContextFor(scope, actor);
        var result = await controller.Publish(new FeedPublishRequest(kind, subjectId, content), CancellationToken.None);
        return (result, controller.HttpContext);
    }

    /// <summary>A publish that must succeed, returning the wire body.</summary>
    private async Task<FeedPublishResponse> PublishOkAsync(
        string actor,
        FeedSubjectKind kind,
        string? subjectId,
        string? content = null,
        PostVisibility? visibility = null,
        bool? ask = null,
        string? projectId = null)
    {
        var result = await PublishAsync(actor, kind, subjectId, content, visibility, ask, projectId);
        StatusOf(result).Should().Be(200, $"{actor} publishing {kind} {subjectId}");
        return ((OkObjectResult)result).Value.Should().BeOfType<FeedPublishResponse>().Subject;
    }

    private async Task<User> ReadUserAsync(string id)
    {
        await using var context = NewContext();
        return await context.Users.AsNoTracking().SingleAsync(user => user.id == id);
    }

    private async Task<bool> ShowIntroAsync(string member)
    {
        var result = await AsAsync<FeedIntroController>(member, intro => intro.Get(CancellationToken.None));
        StatusOf(result).Should().Be(200);
        return ((FeedIntroResponse)((OkObjectResult)result).Value!).Show;
    }

    private async Task DismissIntroAsync(string member)
        => StatusOf(await AsAsync<FeedIntroController>(member, intro => intro.Dismiss(CancellationToken.None))).Should().Be(200);

    private Task<IActionResult> AsAdminAsync(string actor, Func<AdminFeedController, Task<IActionResult>> request)
        => AsAsync<AdminFeedController>(actor, request);

    private async Task<Post> ReadCardAsync(string cardId)
    {
        await using var context = NewContext();
        return await context.Posts.AsNoTracking().SingleAsync(post => post.id == cardId);
    }

    private async Task<IActionResult> AsAsync<TController>(string actor, Func<TController, Task<IActionResult>> request)
        where TController : ControllerBase
    {
        await using var scope = _services!.CreateAsyncScope();
        var controller = typeof(TController) == typeof(AdminFeedController)
            ? (TController)(object)new AdminFeedController(
                null!, null!, null!, scope.ServiceProvider.GetRequiredService<IFeedPublishService>(), NullLogger<AdminFeedController>.Instance)
            : ActivatorUtilities.CreateInstance<TController>(scope.ServiceProvider);
        controller.ControllerContext = ContextFor(scope, actor);
        return await request(controller);
    }

    private static ControllerContext ContextFor(AsyncServiceScope scope, string actor) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, actor),
                    new Claim("sub", actor),
                    new Claim(ActorAssertionMiddleware.ClaimType, "v2"),
                ],
                ActorAssertionMiddleware.AuthenticationType)),
        },
    };

    private static int StatusOf(IActionResult result) => result switch
    {
        ForbidResult => 403,
        ObjectResult objectResult => objectResult.StatusCode ?? 200,
        StatusCodeResult statusResult => statusResult.StatusCode,
        _ => throw new InvalidOperationException($"Unexpected result {result.GetType().Name}"),
    };

    /// <summary>
    /// The barn (Fern founded it, Lee is on the team, Cy is outside) and Fern's draft; a task, opportunity, proposal,
    /// event and product each open and not-yet-shown; Bea's guild with Lee in it.
    /// </summary>
    private static async Task SeedAsync(ArdaNovaDbContext context)
    {
        var monthAgo = DateTime.UtcNow.AddDays(-30);
        foreach (var id in new[] { Fern, Lee, Cy, Bea, Zed, Nia }.Concat(Crew))
            context.Users.Add(new User
            {
                id = id,
                email = $"{id}@example.test",
                emailVerified = id == Nia ? null : monthAgo,
                name = char.ToUpperInvariant(id[5]) + id[6..],
                createdAt = monthAgo,
                updatedAt = monthAgo,
            });

        context.Projects.Add(NewProject(BarnId, Fern, ProjectStatus.PUBLISHED, monthAgo));
        context.Projects.Add(NewProject(DraftId, Fern, ProjectStatus.DRAFT, monthAgo));
        foreach (var crew in Crew)
            context.ProjectMembers.Add(new ProjectMember
            {
                id = $"member-{BarnId}-{crew}",
                projectId = BarnId,
                userId = crew,
                role = ProjectRole.CONTRIBUTOR,
                joinedAt = monthAgo,
            });
        foreach (var projectId in new[] { BarnId, DraftId })
            context.ProjectMembers.Add(new ProjectMember
            {
                id = $"member-{projectId}-{Lee}",
                projectId = projectId,
                userId = Lee,
                role = ProjectRole.CONTRIBUTOR,
                joinedAt = monthAgo,
            });

        context.ProjectTasks.Add(NewTask("task-open", BarnId, TaskStatus.TODO, monthAgo));
        context.ProjectTasks.Add(NewTask("task-done", BarnId, TaskStatus.COMPLETED, monthAgo));
        context.ProjectTasks.Add(NewTask("task-draft", DraftId, TaskStatus.TODO, monthAgo));
        context.Opportunities.Add(NewOpportunity("opp-open", OpportunityStatus.OPEN, monthAgo));
        context.Opportunities.Add(NewOpportunity("opp-draft", OpportunityStatus.DRAFT, monthAgo));
        context.Proposals.Add(NewProposal("prop-active", ProposalStatus.ACTIVE, monthAgo));
        context.Proposals.Add(NewProposal("prop-draft", ProposalStatus.DRAFT, monthAgo));
        context.Proposals.Add(NewProposal("prop-on-draft-project", ProposalStatus.ACTIVE, monthAgo, DraftId));
        context.Proposals.Add(NewProposal("prop-goes-private", ProposalStatus.ACTIVE, monthAgo));
        context.Events.Add(NewEvent("event-public", EventVisibility.PUBLIC, monthAgo));
        context.Events.Add(NewEvent("event-members", EventVisibility.PROJECT_MEMBERS, monthAgo));
        context.Products.Add(NewProduct("product-live", true, monthAgo));
        context.Products.Add(NewProduct("product-off", false, monthAgo));
        context.Products.Add(NewProduct("product-on-draft-project", true, monthAgo, DraftId));
        context.Guilds.Add(new Guild
        {
            id = GuildId,
            name = "Carpenters",
            slug = GuildId,
            description = "People who frame things.",
            email = "carpenters@example.test",
            ownerId = Bea,
            createdAt = monthAgo,
            updatedAt = monthAgo,
        });
        context.GuildMembers.Add(new GuildMember
        {
            id = "guild-member-lee",
            guildId = GuildId,
            userId = Lee,
            role = GuildMemberRole.MEMBER,
            joinedAt = monthAgo,
        });
        await context.SaveChangesAsync();
    }

    private static Project NewProject(string id, string founder, ProjectStatus status, DateTime at) => new()
    {
        id = id,
        title = id,
        slug = id,
        description = "A community project.",
        problemStatement = "Something is missing.",
        solution = "Build it together.",
        categories = "CONSTRUCTION",
        status = status,
        createdById = founder,
        createdAt = at,
        updatedAt = at,
        publishedAt = status == ProjectStatus.DRAFT ? null : at,
    };

    private static ProjectTask NewTask(string id, string projectId, TaskStatus status, DateTime at) => new()
    {
        id = id,
        projectId = projectId,
        title = id,
        status = status,
        priority = TaskPriority.MEDIUM,
        taskType = TaskType.FEATURE,
        escrowStatus = EscrowStatus.NONE,
        completedAt = status == TaskStatus.COMPLETED ? at : null,
        createdAt = at,
        updatedAt = at,
    };

    private static Opportunity NewOpportunity(string id, OpportunityStatus status, DateTime at) => new()
    {
        id = id,
        title = id,
        slug = id,
        description = "Come and help.",
        type = OpportunityType.PROJECT_ROLE,
        origin = OpportunityOrigin.TEAM_POSITION,
        status = status,
        experienceLevel = ExperienceLevel.MID,
        posterId = Fern,
        projectId = BarnId,
        createdAt = at,
        updatedAt = at,
    };

    private static Proposal NewProposal(string id, ProposalStatus status, DateTime at, string projectId = BarnId) => new()
    {
        id = id,
        projectId = projectId,
        creatorId = Fern,
        type = ProposalType.GOVERNANCE,
        title = id,
        description = "A decision for the team.",
        options = "[\"Yes\",\"No\"]",
        quorum = 50,
        threshold = 51,
        status = status,
        createdAt = at,
        updatedAt = at,
    };

    private static Event NewEvent(string id, EventVisibility visibility, DateTime at) => new()
    {
        id = id,
        title = id,
        slug = id,
        type = EventType.WORKSHOP,
        visibility = visibility,
        status = EventStatus.SCHEDULED,
        isOnline = true,
        timezone = "UTC",
        startDate = DateTime.UtcNow.AddDays(3),
        endDate = DateTime.UtcNow.AddDays(3).AddHours(2),
        organizerId = Fern,
        projectId = BarnId,
        createdAt = at,
        updatedAt = at,
    };

    private static Product NewProduct(string id, bool isActive, DateTime at, string projectId = BarnId) => new()
    {
        id = id,
        projectId = projectId,
        name = id,
        price = 10m,
        isActive = isActive,
        userId = Fern,
        createdAt = at,
        updatedAt = at,
    };

    private ArdaNovaDbContext NewContext() => new(_options!);

    /// <summary>The AZOA account read: always ready; the publish path never reaches it.</summary>
    private sealed class Readiness : IAzoaValueEligibilityService
    {
        public Task<Result<AzoaCustodialAccountStatusDto>> RequireReadyAsync(
            string userId,
            string action,
            CancellationToken ct = default)
            => Task.FromResult(Result<AzoaCustodialAccountStatusDto>.Success(new AzoaCustodialAccountStatusDto()));
    }
}
