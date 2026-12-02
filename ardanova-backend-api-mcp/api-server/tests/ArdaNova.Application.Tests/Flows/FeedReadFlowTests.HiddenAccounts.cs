namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Feed;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Settings;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Feed;
using ArdaNova.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>Directory:HiddenAccountIdPrefixes: the directory, the projector and the feed read, with it empty and with qa- set.</summary>
public sealed partial class FeedReadFlowTests
{
    private const string QaAna = "qa-ana";
    private const string RealBea = "real-bea";

    private static DirectoryOptions HidingQa => DirectoryOptions.FromConfiguration(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Directory:HiddenAccountIdPrefixes"] = "qa-" }).Build());

    [PostgresFact]
    public async Task WithTheSettingEmpty_NothingChanges_AQaAccountIsInTheDirectoryAndTheFeed()
    {
        await SeedFixtureAccountsAsync();
        var qaNote = await WriteNoteAsync(QaAna, BarnId, "Fixture note from the QA account.");
        var realNote = await WriteNoteAsync(RealBea, BarnId, "A real note from a real member.");
        await RunCycleAsync();

        var walk = await WalkAsync(Ada);
        walk.Should().Contain(new[] { qaNote, realNote });
        (await JoinedCardIdsAsync()).Should().HaveCount(2, "both verified sign-ups earn a joined card");
        (await Users(DirectoryOptions.None).GetPagedAsync(1, 50)).Value!.Items.Select(user => user.Id)
            .Should().Contain(new[] { QaAna, RealBea });
    }

    [PostgresFact]
    public async Task WithQaHidden_ThePeopleListAndTheFeedOmitTheQaAccount_ButItSeesItsOwnCards_AndRealAccountsAreUntouched()
    {
        await SeedFixtureAccountsAsync();
        var qaNote = await WriteNoteAsync(QaAna, BarnId, "Fixture note from the QA account.");
        var realNote = await WriteNoteAsync(RealBea, BarnId, "A real note from a real member.");
        await RunCycleAsync();
        var joined = await JoinedCardIdsAsync();
        var qaJoined = joined[QaAna];
        var realJoined = joined[RealBea];

        var hiding = HidingQa;
        var othersSee = await WalkAsync(Ada, hiding);
        othersSee.Should().Contain(new[] { realNote, realJoined }, "a real account is unaffected");
        othersSee.Should().NotContain(new[] { qaNote, qaJoined }, "cards authored by a hidden account reach nobody else");
        (await WalkAsync(null, hiding)).Should().NotContain(qaNote);
        Succeeded(await Feed(hiding).GetPageAsync(new FeedPageRequest(Ada, $"project:{BarnId}", Limit: 50))).Items
            .Select(card => card.Id).Should().Contain(realNote).And.NotContain(qaNote);
        var since = DateTime.UtcNow.AddDays(-2);
        Succeeded(await Feed(hiding).CountNewSinceAsync(new FeedNewSinceRequest(Ada, since))).Count
            .Should().Be(Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Ada, since))).Count - 2,
                "the new-since pill never counts what a page would not serve");

        (await WalkAsync(QaAna, hiding)).Should().Contain(new[] { qaNote, qaJoined }, "the account still sees its own cards");

        var directory = (await Users(hiding).GetPagedAsync(1, 50)).Value!.Items.Select(user => user.Id).ToList();
        directory.Should().Contain(RealBea).And.NotContain(QaAna);
        (await Users(hiding).SearchAsync("ana", 1, 50)).Value!.Items.Should().BeEmpty("search is part of the directory read");
        (await Users(hiding).SearchAsync("bea", 1, 50)).Value!.Items.Select(user => user.Id).Should().ContainSingle().Which.Should().Be(RealBea);
        (await Users(hiding).GetAllAsync()).Value!.Select(user => user.Id).Should().NotContain(QaAna);
        (await Users(hiding).GetByIdAsync(QaAna)).IsSuccess.Should().BeTrue("hiding is a listing rule; the account itself is untouched");
    }

    [PostgresFact]
    public async Task TheProjector_DrawsNoJoinedCardForAQaAccount_AndRetractsAnExistingOneOnTheNextSubjectSweep()
    {
        await SeedFixtureAccountsAsync();
        await RunCycleAsync();
        (await JoinedCardIdsAsync()).Keys.Should().BeEquivalentTo(QaAna, RealBea);

        await RunCycleAsync(HidingQa, subjectSweep: true);

        await using (var context = NewContext())
        {
            var cards = await context.Posts.AsNoTracking().Where(post => post.subjectKind == FeedSubjectKind.MEMBER).ToListAsync();
            cards.Single(card => card.subjectId == QaAna).retractedAt.Should().NotBeNull("an existing joined card is retracted");
            cards.Single(card => card.subjectId == RealBea).retractedAt.Should().BeNull();
        }

        await AddVerifiedUserAsync("qa-late");
        await RunCycleAsync(HidingQa);
        (await JoinedCardIdsAsync()).Keys.Should().NotContain("qa-late", "a new QA sign-up earns no joined card");
    }

    private async Task SeedFixtureAccountsAsync()
    {
        await AddVerifiedUserAsync(QaAna);
        await AddVerifiedUserAsync(RealBea);
    }

    private async Task AddVerifiedUserAsync(string id)
    {
        await using var context = NewContext();
        var signedUp = DateTime.UtcNow.AddMinutes(-2);
        context.Users.Add(new User { id = id, email = $"{id}@example.test", name = id[(id.IndexOf('-') + 1)..], emailVerified = signedUp, createdAt = signedUp, updatedAt = signedUp });
        await context.SaveChangesAsync();
    }

    /// <summary>The live MEMBER cards by member id (retracted ones left out).</summary>
    private async Task<Dictionary<string, string>> JoinedCardIdsAsync()
    {
        await using var context = NewContext();
        return await context.Posts.AsNoTracking()
            .Where(post => post.subjectKind == FeedSubjectKind.MEMBER && post.retractedAt == null)
            .ToDictionaryAsync(post => post.subjectId!, post => post.id);
    }

    private UserService Users(DirectoryOptions directory)
    {
        var context = NewContext();
        return new UserService(new Repository<User>(context), new UnitOfWorkOverContext(context), Mapper, directory);
    }

    private FeedService Feed(DirectoryOptions directory)
    {
        var context = NewContext();
        return new FeedService(
            new Repository<Post>(context), new Repository<Project>(context), new Repository<Guild>(context),
            new FeedSourceReader(context), new FeedReadStore(context), _clock, directory: directory);
    }

    private async Task<List<string>> WalkAsync(string? viewerId, DirectoryOptions directory)
    {
        var ids = new List<string>();
        string? cursor = null;
        for (var pages = 0; pages < 30; pages++)
        {
            var page = Succeeded(await Feed(directory).GetPageAsync(new FeedPageRequest(viewerId, Cursor: cursor, Limit: 10)));
            ids.AddRange(page.Items.Select(card => card.Id));
            cursor = page.NextCursor;
            if (cursor is null)
                break;
        }

        return ids;
    }

    private async Task RunCycleAsync(DirectoryOptions directory, bool subjectSweep = false)
    {
        await using var context = NewContext();
        await new FeedProjectorCycle(
            new FeedSourceReader(context),
            new FeedEnvelopeStore(context),
            new Repository<Post>(context),
            new FeedProjectorOptions(),
            _clock,
            directory: directory).RunAsync(sweep: false, new FeedProjectorWatermark(), subjectSweep: subjectSweep);
    }
}
