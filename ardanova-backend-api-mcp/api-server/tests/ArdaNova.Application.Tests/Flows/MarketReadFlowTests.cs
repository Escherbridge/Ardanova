namespace ArdaNova.Application.Tests.Flows;

using System.Text.Json;
using ArdaNova.Application.Market;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>
/// The market read end to end on a throwaway Postgres database: visibility, sort, filter, search and keyset
/// paging run as SQL, over real rows. Gated like <see cref="FeedReadFlowTests"/>: without
/// <c>ARDANOVA_TEST_POSTGRES</c> every test reports SKIPPED.
/// </summary>
[Trait("Category", "Database")]
public sealed class MarketReadFlowTests : IClassFixture<MarketReadFlowTests.Database>
{
    private const string Owner = "user-owner";
    private const string Member = "user-member";
    private const string Stranger = "user-stranger";
    private const string HolderOne = "user-holder-1";
    private const string HolderTwo = "user-holder-2";
    private const string HolderThree = "user-holder-3";
    private const string HolderZero = "user-holder-zero";

    // Distinctive private quote values (100 units, 2 decimals): per unit 0.7319 and 0.9461. Small values like 0.4
    // also occur in timestamp fractions, so leak checks compare parsed JSON values, never substrings of the wire.
    private const long OldQuoteMinorUnits = 7319;
    private const long NewQuoteMinorUnits = 9461;
    private const decimal OldQuotePerUnit = 0.7319m;
    private const decimal NewQuotePerUnit = 0.9461m;

    private readonly Database _database;

    public MarketReadFlowTests(Database database)
    {
        _database = database;
    }

    /// <summary>One throwaway database for the class: every test here only reads.</summary>
    public sealed class Database : IAsyncLifetime
    {
        private DbContextOptions<ArdaNovaDbContext>? _options;
        private NpgsqlDataSource? _dataSource;

        public async Task InitializeAsync()
        {
            if (PostgresTestServer.ConnectionString is null)
                return;

            var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
            {
                Database = "ardanova_market_" + Guid.NewGuid().ToString("N")[..12],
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
            await MarketReadFlowTests.SeedAsync(context);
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

        public DbContextOptions<ArdaNovaDbContext>? Options => _options;

        public ArdaNovaDbContext NewContext() => new(_options!);
    }

    [PostgresFact]
    public async Task ADraftProjectsToken_NeverReachesAStranger_ButReachesItsCreatorAndMembers()
    {
        (await SymbolsAsync(null)).Should().NotContain("DRAFT");
        (await SymbolsAsync(Stranger)).Should().NotContain("DRAFT");
        (await SymbolsAsync(Owner)).Should().Contain("DRAFT");
        (await SymbolsAsync(Member)).Should().Contain("DRAFT");
        (await SymbolsAsync(Stranger, isAdmin: true)).Should().Contain("DRAFT", "an admin reads the projects list the same way");

        var strangersView = await PageAsync(Stranger, limit: 50);
        strangersView.Items.Select(item => item.Project.Id).Should().NotContain("project-draft");
        JsonSerializer.Serialize(strangersView).Should().NotContain("Hidden draft");
    }

    [PostgresFact]
    public async Task EachSort_OrdersTheRows_AndAFilterNeverWidensWhatAViewerMaySee()
    {
        (await SymbolsAsync(Stranger, sort: "activity")).Should().Equal("ALPHA", "GAMMA", "BETA", "EPSILON");
        (await SymbolsAsync(Stranger, sort: "funding")).Should().Equal("ALPHA", "GAMMA", "EPSILON", "BETA");
        (await SymbolsAsync(Stranger, sort: "holders")).Should().Equal("ALPHA", "GAMMA", "EPSILON", "BETA");
        (await SymbolsAsync(Stranger, sort: "newest")).Should().Equal("BETA", "EPSILON", "GAMMA", "ALPHA");

        // The draft's category and stage filters match it, but a stranger still never sees it.
        (await SymbolsAsync(Stranger, category: "TECHNOLOGY")).Should().Equal("ALPHA");
        (await SymbolsAsync(Owner, category: "TECHNOLOGY")).Should().BeEquivalentTo("ALPHA", "DRAFT");
        (await SymbolsAsync(Stranger, stage: "IN_PROGRESS")).Should().Equal("BETA");
        (await SymbolsAsync(Stranger, stage: "DRAFT")).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task SearchMatchesProjectNameAndSymbol_WithoutCaseOrWildcardSurprises()
    {
        (await SymbolsAsync(Stranger, search: "alpha barn")).Should().Equal("ALPHA");
        (await SymbolsAsync(Stranger, search: "gamma")).Should().Equal("GAMMA");
        (await SymbolsAsync(Stranger, search: "%")).Should().BeEmpty("a percent sign is text, not a wildcard");
        (await SymbolsAsync(Stranger, search: "no such thing")).Should().BeEmpty();
    }

    [PostgresTheory]
    [InlineData("activity")]
    [InlineData("funding")]
    [InlineData("holders")]
    [InlineData("newest")]
    public async Task KeysetPaging_VisitsEveryRowOnce_InTheSameOrderAsOnePage_EvenWhenKeysTie(string sort)
    {
        var whole = (await PageAsync(Stranger, sort: sort, limit: 50)).Items.Select(item => item.Token.Symbol).ToList();

        var walked = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await PageAsync(Stranger, sort: sort, limit: 1, cursor: cursor);
            walked.AddRange(page.Items.Select(item => item.Token.Symbol));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null && pages < 20);

        walked.Should().Equal(whole);
        walked.Should().OnlyHaveUniqueItems();
        walked.Should().HaveCount(4);
    }

    [PostgresFact]
    public async Task ATokenWithNoHistory_ReportsNullNotZero_ForPriceVolumeChangeQuoteAndEvents()
    {
        var beta = (await PageAsync(Stranger, search: "beta")).Items.Single();

        beta.Trading.LastPrice.Should().BeNull();
        beta.Trading.Volume24h.Should().BeNull();
        beta.Trading.PriceChange24h.Should().BeNull();
        beta.YourQuote.Should().BeNull();
        beta.Activity.LastEventType.Should().BeNull();
        beta.Activity.LastEventAt.Should().BeNull();
        beta.Funding.MarkChange7d.Should().BeNull("the token is two days old, so there is no seven-day baseline");
        beta.Funding.LastMarkAt.Should().BeNull("the mark is derived from the figures but no card was recorded");
        beta.Funding.MarkHistory.Should().BeEmpty();
        beta.Funding.OfferPerUnit.Should().BeNull("no sponsor partition was declared");

        var epsilon = (await PageAsync(Stranger, search: "epsilon")).Items.Single();
        epsilon.Funding.Target.Should().BeNull("no ask was declared");
        epsilon.Funding.Percent.Should().BeNull();
        epsilon.Funding.LastMark.Should().BeNull();
    }

    [PostgresFact]
    public async Task ATokenWithHistory_ReportsSupplyFundingActivityAndTheDeclaredOffer()
    {
        var alpha = (await PageAsync(Stranger, search: "alpha")).Items.Single();

        alpha.Project.Name.Should().Be("Alpha barn");
        alpha.Project.Categories.Should().Equal("TECHNOLOGY");
        alpha.Project.Stage.Should().Be("PUBLISHED");
        alpha.Token.TotalSupply.Should().Be(1000);
        alpha.Token.Allocated.Should().Be(600);
        alpha.Token.Remaining.Should().Be(350, "total less allocated less burned");
        alpha.Funding.Raised.Should().Be(5000m);
        alpha.Funding.Target.Should().Be(10000m);
        alpha.Funding.Percent.Should().BeApproximately(50, 0.0001);
        alpha.Funding.LastMark.Should().Be(50);
        alpha.Funding.LastMarkAt.Should().NotBeNull();
        alpha.Funding.MarkChange7d.Should().Be(25, "the 25 mark was reached before the window and 50 inside it");
        alpha.Funding.MarkHistory.Select(mark => mark.Mark).Should().Equal(25, 50);
        alpha.Activity.LastEventType.Should().Be("MILESTONE");
        alpha.Activity.Events24h.Should().Be(1);
        alpha.Activity.Events7d.Should().Be(3, "the milestone, the update and the 50 mark; the 25 mark is older");
        alpha.Funding.OfferPerUnit.Should().Be(20m, "a $10,000 ask over 500 sponsor units");
        alpha.AmountsWithheld.Should().BeFalse();
        alpha.Trading.LastPrice.Should().BeNull("a quote is not a trade");
    }

    [PostgresFact]
    public async Task AMembersSaleQuote_IsNeverInAnyoneElsesResponse_AndTheirOwnSeesOnlyTheirOwn()
    {
        foreach (var other in new string?[] { null, Stranger, HolderOne })
        {
            var page = await PageAsync(other, search: "alpha");
            var quote = page.Items.Single().YourQuote;
            if (other == HolderOne)
                quote.Should().NotBeNull("their own quote, and not the newer one by someone else");
            else
                quote.Should().BeNull();
        }

        var own = (await PageAsync(HolderTwo, search: "alpha")).Items.Single().YourQuote;
        own!.PerUnit.Should().Be(NewQuotePerUnit, "94.61 for 100 units");
        own.CurrencyCode.Should().Be("ARDA");

        var firstHoldersQuote = (await PageAsync(HolderOne, search: "alpha")).Items.Single().YourQuote;
        firstHoldersQuote!.PerUnit.Should().Be(OldQuotePerUnit);

        foreach (var other in new string?[] { null, Stranger })
        {
            var everything = await PageAsync(other, limit: 50);
            everything.Items.Should().OnlyContain(item => item.YourQuote == null);
            AssertNoPrivateQuoteValue(JsonSerializer.Serialize(everything));
        }

        // The quote's owner sees it only on their own row, and never the other member's.
        var ownersPage = await PageAsync(HolderTwo, limit: 50);
        ownersPage.Items.Where(item => item.YourQuote != null).Select(item => item.Token.Symbol).Should().Equal("ALPHA");
        ownersPage.Items.Single(item => item.Token.Symbol == "ALPHA").YourQuote!.PerUnit.Should().Be(NewQuotePerUnit);
        JsonSerializer.Serialize(ownersPage).Should().NotContain("quote-old").And.NotContain(OldQuotePerUnit.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Fails if any JSON number equals a private quote figure or any string carries a quote id.</summary>
    private static void AssertNoPrivateQuoteValue(string wire)
    {
        decimal[] privateNumbers = [OldQuotePerUnit, NewQuotePerUnit, OldQuoteMinorUnits, NewQuoteMinorUnits, OldQuoteMinorUnits / 100m, NewQuoteMinorUnits / 100m];
        var stack = new Stack<JsonElement>();
        stack.Push(JsonDocument.Parse(wire).RootElement);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                        stack.Push(property.Value);
                    break;
                case JsonValueKind.Array:
                    foreach (var child in element.EnumerateArray())
                        stack.Push(child);
                    break;
                case JsonValueKind.Number:
                    privateNumbers.Should().NotContain(element.GetDecimal(), "a private quote figure is a number nobody else may receive");
                    break;
                case JsonValueKind.String:
                    element.GetString().Should().NotContain("quote-", "a quote id is private");
                    break;
            }
        }
    }

    [PostgresFact]
    public async Task ATokenWithFewerThanThreeHolders_ShowsTheCountAndNoAmounts()
    {
        var gamma = (await PageAsync(Stranger, search: "gamma")).Items.Single();

        gamma.Holders.Should().Be(2);
        gamma.AmountsWithheld.Should().BeTrue();
        gamma.Token.Allocated.Should().BeNull();
        gamma.Token.Remaining.Should().BeNull();
        gamma.Funding.Raised.Should().BeNull();
        gamma.Funding.Percent.Should().BeNull();
        gamma.Funding.LastMark.Should().BeNull();
        gamma.Funding.MarkHistory.Should().BeEmpty();
        gamma.Token.TotalSupply.Should().Be(500, "the supply is the project's own declaration, not anyone's holding");
    }

    [PostgresFact]
    public async Task Holders_IsADistinctCountOfPeopleWithUnits_AndNoIdentityLeaves()
    {
        var page = await PageAsync(Stranger, limit: 50);

        page.Items.Single(item => item.Token.Symbol == "ALPHA").Holders
            .Should().Be(3, "two classes held by one person count once, and a zero balance is not a holder");

        var wire = JsonSerializer.Serialize(page);
        foreach (var identity in new[] { HolderOne, HolderTwo, HolderThree, HolderZero, "example.test" })
            wire.Should().NotContain(identity);
    }

    [PostgresFact]
    public async Task ACursorFromAnotherSort_AndAnUnknownSortOrStage_AreRefusedNotGuessed()
    {
        var first = await PageAsync(Stranger, sort: "holders", limit: 1);
        first.NextCursor.Should().NotBeNull();

        var service = NewService();
        (await service.GetPageAsync(new MarketPageRequest(null, false, Sort: "funding", Cursor: first.NextCursor))).IsSuccess
            .Should().BeFalse();
        (await service.GetPageAsync(new MarketPageRequest(null, false, Sort: "price"))).IsSuccess.Should().BeFalse();
        (await service.GetPageAsync(new MarketPageRequest(null, false, Stage: "SOLD_OUT"))).IsSuccess.Should().BeFalse();
        (await service.GetPageAsync(new MarketPageRequest(null, false, Cursor: "not-a-cursor"))).IsSuccess.Should().BeFalse();

        (await PageAsync(Stranger, limit: 1000)).Items.Should().HaveCountLessThanOrEqualTo(MarketService.MaxLimit);
    }

    private async Task<List<string>> SymbolsAsync(
        string? viewer,
        string? sort = null,
        string? category = null,
        string? stage = null,
        string? search = null,
        bool isAdmin = false)
        => (await PageAsync(viewer, sort, category, stage, search, limit: 50, isAdmin: isAdmin))
            .Items.Select(item => item.Token.Symbol).ToList();

    private async Task<MarketPageDto> PageAsync(
        string? viewer,
        string? sort = null,
        string? category = null,
        string? stage = null,
        string? search = null,
        string? cursor = null,
        int? limit = null,
        bool isAdmin = false)
    {
        var result = await NewService().GetPageAsync(
            new MarketPageRequest(viewer, isAdmin, sort, category, stage, search, cursor, limit));
        result.IsSuccess.Should().BeTrue(result.Error);
        return result.Value!;
    }

    private MarketService NewService()
    {
        var context = NewContext();
        return new MarketService(
            new Repository<Project>(context),
            new Repository<Post>(context),
            new Repository<PayoutSaleQuote>(context),
            TimeProvider.System);
    }

    private ArdaNovaDbContext NewContext() => _database.NewContext();

    internal static async Task SeedAsync(ArdaNovaDbContext context)
    {
        var now = DateTime.UtcNow;
        foreach (var id in new[] { Owner, Member, Stranger, HolderOne, HolderTwo, HolderThree, HolderZero })
            context.Users.Add(new User { id = id, email = $"{id}@example.test", name = id, createdAt = now, updatedAt = now });

        context.Projects.Add(NewProject("project-alpha", "Alpha barn", ProjectStatus.PUBLISHED, "TECHNOLOGY"));
        context.Projects.Add(NewProject("project-beta", "Beta kitchen", ProjectStatus.IN_PROGRESS, "FOOD_BEVERAGE"));
        context.Projects.Add(NewProject("project-gamma", "Gamma loom", ProjectStatus.PUBLISHED, "MANUFACTURING"));
        context.Projects.Add(NewProject("project-epsilon", "Epsilon press", ProjectStatus.PUBLISHED, "MANUFACTURING"));
        context.Projects.Add(NewProject("project-draft", "Hidden draft", ProjectStatus.DRAFT, "TECHNOLOGY"));
        context.ProjectMembers.Add(new ProjectMember
        {
            id = "member-draft", projectId = "project-draft", userId = Member, role = ProjectRole.CONTRIBUTOR, joinedAt = now,
        });
        await context.SaveChangesAsync();

        // Config ids sort the opposite way round to creation, so a tie-break on id is visible.
        var alphaConfig = NewConfig("cfg-alpha", "project-alpha", "ALPHA", now.AddDays(-30), 1000, 100, 200, 300, 50, 10000, 5000);
        alphaConfig.investorPartitionSupply = 500;
        context.ProjectTokenConfigs.Add(alphaConfig);
        context.ProjectTokenConfigs.Add(NewConfig("cfg-beta", "project-beta", "BETA", now.AddDays(-2), 500, 0, 0, 0, 0, 1000, 900));
        context.ProjectTokenConfigs.Add(NewConfig("cfg-gamma", "project-gamma", "GAMMA", now.AddDays(-20), 500, 0, 0, 0, 0, 0, 0));
        context.ProjectTokenConfigs.Add(NewConfig("cfg-epsilon", "project-epsilon", "EPSILON", now.AddDays(-10), 500, 0, 0, 0, 0, 0, 0));
        context.ProjectTokenConfigs.Add(NewConfig("cfg-draft", "project-draft", "DRAFT", now.AddDays(-5), 500, 0, 0, 0, 0, 100, 100));
        await context.SaveChangesAsync();

        // ALPHA: three people hold units (one of them in two classes), one holds a zero balance.
        context.TokenBalances.Add(Balance("bal-1", HolderOne, "cfg-alpha", TokenHolderClass.CONTRIBUTOR, 10));
        context.TokenBalances.Add(Balance("bal-1b", HolderOne, "cfg-alpha", TokenHolderClass.INVESTOR, 5));
        context.TokenBalances.Add(Balance("bal-2", HolderTwo, "cfg-alpha", TokenHolderClass.INVESTOR, 20));
        context.TokenBalances.Add(Balance("bal-3", HolderThree, "cfg-alpha", TokenHolderClass.CONTRIBUTOR, 1));
        context.TokenBalances.Add(Balance("bal-0", HolderZero, "cfg-alpha", TokenHolderClass.CONTRIBUTOR, 0));
        // BETA: one holder. GAMMA and EPSILON: two each, so they tie on holders.
        context.TokenBalances.Add(Balance("bal-b1", HolderOne, "cfg-beta", TokenHolderClass.INVESTOR, 4));
        context.TokenBalances.Add(Balance("bal-g1", HolderOne, "cfg-gamma", TokenHolderClass.CONTRIBUTOR, 2));
        context.TokenBalances.Add(Balance("bal-g2", HolderTwo, "cfg-gamma", TokenHolderClass.CONTRIBUTOR, 2));
        context.TokenBalances.Add(Balance("bal-e1", HolderOne, "cfg-epsilon", TokenHolderClass.CONTRIBUTOR, 2));
        context.TokenBalances.Add(Balance("bal-e2", HolderTwo, "cfg-epsilon", TokenHolderClass.CONTRIBUTOR, 2));

        context.Posts.Add(Event("post-alpha-milestone", "project-alpha", PostType.MILESTONE, now.AddHours(-2)));
        context.Posts.Add(Event("post-alpha-update", "project-alpha", PostType.PROJECT_UPDATE, now.AddDays(-3)));
        context.Posts.Add(Mark("post-alpha-25", "project-alpha", "cfg-alpha", 25, now.AddDays(-20)));
        context.Posts.Add(Mark("post-alpha-50", "project-alpha", "cfg-alpha", 50, now.AddDays(-3)));
        context.Posts.Add(Event("post-gamma-update", "project-gamma", PostType.PROJECT_UPDATE, now.AddDays(-1)));
        // Chatter is not market news.
        context.Posts.Add(Event("post-beta-chat", "project-beta", PostType.DISCUSSION, now.AddMinutes(-5)));

        context.PayoutSaleQuotes.Add(new PayoutSaleQuote
        {
            id = "quote-old", userId = HolderOne, projectTokenConfigId = "cfg-alpha", holderClass = TokenHolderClass.CONTRIBUTOR,
            sourceUnitAmount = 100, platformMinorUnits = OldQuoteMinorUnits, usdReferenceMinorUnits = OldQuoteMinorUnits, commandJson = "{}",
            createdAt = now.AddDays(-4), expiresAt = now.AddDays(-4).AddMinutes(10),
        });
        context.PayoutSaleQuotes.Add(new PayoutSaleQuote
        {
            id = "quote-new", userId = HolderTwo, projectTokenConfigId = "cfg-alpha", holderClass = TokenHolderClass.INVESTOR,
            sourceUnitAmount = 100, platformMinorUnits = NewQuoteMinorUnits, usdReferenceMinorUnits = NewQuoteMinorUnits, commandJson = "{}",
            createdAt = now.AddHours(-6), expiresAt = now.AddHours(-6).AddMinutes(10),
        });
        await context.SaveChangesAsync();
    }

    private static Project NewProject(string id, string title, ProjectStatus status, string categories)
    {
        var then = DateTime.UtcNow.AddDays(-40);
        return new Project
        {
            id = id, title = title, slug = id, description = $"{title}, a community project.",
            problemStatement = "Something is missing.", solution = "Build it together.", categories = categories,
            status = status, createdById = Owner, createdAt = then, updatedAt = then,
            publishedAt = status == ProjectStatus.DRAFT ? null : then,
        };
    }

    private static ProjectTokenConfig NewConfig(
        string id, string projectId, string symbol, DateTime createdAt, int total, int contributor, int investor,
        int founder, int burned, double goal, double raised)
        => new()
        {
            id = id, projectId = projectId, assetName = $"{symbol} units", unitName = symbol, totalSupply = total,
            contributorSupply = contributor, investorSupply = investor, founderSupply = founder, burnedSupply = burned,
            fundingGoal = goal, fundingRaised = raised, status = ProjectTokenStatus.ACTIVE,
            gateStatus = ProjectGateStatus.FUNDING, createdAt = createdAt, updatedAt = createdAt,
        };

    private static TokenBalance Balance(string id, string userId, string configId, TokenHolderClass holderClass, long balance)
        => new()
        {
            id = id, userId = userId, projectTokenConfigId = configId, holderClass = holderClass,
            balance = balance, updatedAt = DateTime.UtcNow,
        };

    private static Post Event(string id, string projectId, PostType type, DateTime at)
        => new()
        {
            id = id, authorId = Owner, projectId = projectId, type = type, visibility = PostVisibility.PUBLIC,
            content = type.ToString(), createdAt = at, updatedAt = at,
        };

    private static Post Mark(string id, string projectId, string configId, int percent, DateTime at)
    {
        var post = Event(id, projectId, PostType.FUNDING_PROGRESS, at);
        post.sourceType = FeedSourceType.PROJECT_TOKEN_CONFIG;
        post.sourceId = $"{configId}:{percent}";
        return post;
    }
}
