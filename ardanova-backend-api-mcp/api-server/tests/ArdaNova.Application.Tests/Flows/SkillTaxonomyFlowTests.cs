namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.DTOs;
using ArdaNova.Application.Mappings;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Settings;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using MapsterMapper;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>
/// The skill taxonomy end to end on real Postgres: search across the three tiers, a typed skill that dedups into
/// the node it already is, and an opportunity's required skill finding opportunities and the members who hold it
/// (a specialty also reaches the skills beneath it). Without <c>ARDANOVA_TEST_POSTGRES</c> every test SKIPS.
/// </summary>
[Trait("Category", "Database")]
public sealed class SkillTaxonomyFlowTests : IAsyncLifetime
{
    private const string Ada = "user-ada";
    private const string Cy = "user-cy";
    private const string Dee = "user-dee";

    private static readonly IMapper Mapper = MappingProfile.CreateMapper();

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_skills_" + Guid.NewGuid().ToString("N")[..12],
        };
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(ProjectType).Assembly.GetTypes()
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
        await SeedAsync(context);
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
    public async Task Search_FindsTheSameTermAcrossTiers_WithItsPath_AndByAlias()
    {
        var graph = Graph();

        var design = (await graph.Skills.SearchAsync("design", null, 0)).Value!;
        var figma = (await graph.Skills.SearchAsync("figma", null, 0)).Value!;
        var byAlias = (await graph.Skills.SearchAsync("figjam", null, 0)).Value!;
        var categories = (await graph.Skills.SearchAsync(null, null, 0)).Value!;
        var inside = (await graph.Skills.SearchAsync(null, "ux-and-product-design", 0)).Value!;

        design.Select(node => (node.Tier, node.Label)).Should().Contain(new[]
        {
            ("CATEGORY", "Design & Creative"),
            ("SPECIALTY", "UX & Product Design"),
            ("SKILL", "Design Systems"),
        });
        figma.Single().Path.Should().Equal("Design & Creative", "UX & Product Design");
        byAlias.Select(node => node.Slug).Should().Equal("figma");
        categories.Select(node => node.Label).Should().Equal("Design & Creative", "Land & Ecology");
        inside.Select(node => node.Label).Should().Equal("Figma", "Design Systems");
    }

    [PostgresFact]
    public async Task ATypedSkill_DedupsByCaseSpacingAndAlias_AndAnUnknownOneBecomesOneSharedUnreviewedNode()
    {
        var graph = Graph();

        var first = await graph.Skills.AddCustomAsync(Ada, new AddCustomSkillDto { Label = "  Rain   Garden Design ", ParentSlug = "ecological-restoration" });
        var again = await Graph().Skills.AddCustomAsync(Cy, new AddCustomSkillDto { Label = "rain garden DESIGN" });
        var alias = await Graph().Skills.AddCustomAsync(Cy, new AddCustomSkillDto { Label = "FigJam" });
        var misfiled = await Graph().Skills.AddCustomAsync(Cy, new AddCustomSkillDto { Label = "Hedgelaying", ParentSlug = "design-and-creative" });

        first.Value!.Created.Should().BeTrue();
        first.Value.Status.Should().Be("UNREVIEWED");
        first.Value.Path.Should().Equal("Land & Ecology", "Ecological Restoration");
        again.Value!.Slug.Should().Be("rain-garden-design");
        again.Value.Created.Should().BeFalse("the second member typed the same skill in another case");
        alias.Value!.Slug.Should().Be("figma");
        misfiled.IsSuccess.Should().BeFalse("a new skill can only be filed under a specialty");

        await using var context = NewContext();
        (await context.SkillNodes.CountAsync(node => node.slug == "rain-garden-design")).Should().Be(1);
        (await context.SkillNodes.CountAsync(node => node.status == SkillStatus.UNREVIEWED)).Should().Be(1);

        // It is selectable by everyone now, not only its author.
        var others = (await Graph().Skills.SearchAsync("rain garden", null, 0)).Value!;
        others.Single().Slug.Should().Be("rain-garden-design");
    }

    [PostgresFact]
    public async Task ARequiredSkill_FindsTheOpportunity_AndTheMembersWhoHoldIt_SpecialtyReachingItsSkills()
    {
        var graph = Graph();
        // Ada holds both asked-for skills, Cy one (typed as text, no slug: it still lands on the node), Dee none.
        (await graph.UserSkills.CreateAsync(new CreateUserSkillDto { UserId = Ada, Skill = "Figma", SkillSlug = "figma", Level = 8 })).IsSuccess.Should().BeTrue();
        (await graph.UserSkills.CreateAsync(new CreateUserSkillDto { UserId = Ada, Skill = "x", SkillSlug = "design-systems", Level = 6 })).IsSuccess.Should().BeTrue();
        var typed = await graph.UserSkills.CreateAsync(new CreateUserSkillDto { UserId = Cy, Skill = "  figma ", Level = 4 });
        typed.Value!.SkillSlug.Should().Be("figma");
        (await graph.UserSkills.CreateAsync(new CreateUserSkillDto { UserId = Dee, Skill = "Native Plant Propagation", SkillSlug = "native-plant-propagation" })).IsSuccess.Should().BeTrue();
        var duplicate = await graph.UserSkills.CreateAsync(new CreateUserSkillDto { UserId = Ada, Skill = "FIGMA", Level = 2 });
        duplicate.IsSuccess.Should().BeFalse("Ada already lists that skill, whatever the spelling");

        var created = await graph.Opportunities.CreateAsync(new CreateOpportunityDto
        {
            PosterId = Dee,
            Title = "Redesign the seed library",
            Description = "Interface work for a community seed library.",
            Type = OpportunityType.FREELANCE,
            ExperienceLevel = ExperienceLevel.MID,
            IsOpenForApplications = true,
            SkillSlugs = ["figma", "design-systems"],
            Origin = OpportunityOrigin.TEAM_POSITION,
        });
        created.IsSuccess.Should().BeTrue(created.Error);
        created.Value!.RequiredSkills.Select(skill => skill.Label).Should().Equal("Design Systems", "Figma");
        created.Value.Skills.Should().Be("Figma,Design Systems", "the text column keeps the labels for older readers");

        var admin = new ProjectViewer(Dee, IsAdmin: true);
        var bySkill = await Graph().Opportunities.SearchAsync(admin, null, null, null, null, null, null, 1, 10, "figma");
        var bySpecialty = await Graph().Opportunities.SearchAsync(admin, null, null, null, null, null, null, 1, 10, "ux-and-product-design");
        var byOther = await Graph().Opportunities.SearchAsync(admin, null, null, null, null, null, null, 1, 10, "native-plant-propagation");

        bySkill.Value!.Items.Should().ContainSingle().Which.Title.Should().Be("Redesign the seed library");
        bySpecialty.Value!.Items.Should().ContainSingle("a specialty reaches the skills beneath it");
        byOther.Value!.Items.Should().BeEmpty();

        var required = created.Value.RequiredSkills.Select(skill => skill.Slug).ToList();
        var members = (await Graph().Skills.MatchMembersAsync(required, Dee, 0)).Value!;
        members.Select(member => (member.UserId, member.MatchedCount, member.RequestedCount)).Should().Equal((Ada, 2, 2), (Cy, 1, 2));

        var viaSpecialty = (await Graph().Skills.MatchMembersAsync(["ux-and-product-design"], null, 0)).Value!;
        viaSpecialty.Select(member => member.UserId).Should().Equal(Ada, Cy);
    }

    [PostgresFact]
    public async Task MergingACustomSkill_MovesMembersAndOpportunities_AndItsOldNameStillResolves()
    {
        var graph = Graph();
        await graph.Skills.AddCustomAsync(Cy, new AddCustomSkillDto { Label = "Figma Prototyping" });
        await graph.UserSkills.CreateAsync(new CreateUserSkillDto { UserId = Cy, Skill = "Figma Prototyping", SkillSlug = "figma-prototyping", Level = 3 });
        await graph.UserSkills.CreateAsync(new CreateUserSkillDto { UserId = Cy, Skill = "Figma", SkillSlug = "figma", Level = 9 });
        await graph.Opportunities.CreateAsync(new CreateOpportunityDto
        {
            PosterId = Dee,
            Title = "Prototype a booking flow",
            Description = "Clickable prototype.",
            Type = OpportunityType.FREELANCE,
            ExperienceLevel = ExperienceLevel.MID,
            IsOpenForApplications = true,
            SkillSlugs = ["figma-prototyping"],
        });

        var merged = await Graph().Skills.MergeAsync("figma-prototyping", new MergeSkillDto { IntoSlug = "figma" });
        var searched = (await Graph().Skills.SearchAsync("prototyping", null, 0)).Value!;
        var typedAgain = await Graph().Skills.AddCustomAsync(Ada, new AddCustomSkillDto { Label = "figma prototyping" });

        merged.Value!.Slug.Should().Be("figma");
        searched.Should().BeEmpty("a merged skill is no longer offered");
        typedAgain.Value!.Slug.Should().Be("figma", "the old name leads to its target");

        await using var context = NewContext();
        var cys = await context.UserSkills.Where(skill => skill.userId == Cy).Include(skill => skill.SkillNode).ToListAsync();
        cys.Should().ContainSingle("Cy held both; one row survives with the higher level").Which.level.Should().Be(9);
        var links = await context.OpportunitySkills.Include(link => link.SkillNode).ToListAsync();
        links.Select(link => link.SkillNode!.slug).Should().Equal("figma");
    }

    [PostgresFact]
    public async Task ACustomSkillAddedWhileEditing_BelongsToTheEditor_NotThePoster()
    {
        var created = await Graph().Opportunities.CreateAsync(new CreateOpportunityDto
        {
            PosterId = Dee,
            Title = "Mend the greenhouse",
            Description = "Glazing and framing for the community greenhouse.",
            Type = OpportunityType.FREELANCE,
            ExperienceLevel = ExperienceLevel.MID,
            IsOpenForApplications = true,
            SkillSlugs = ["figma"],
        });

        var edited = await Graph().Opportunities.UpdateAsync(created.Value!.Id, new UpdateOpportunityDto { Skills = "Figma, Greenhouse Glazing", EditorId = Ada });

        edited.IsSuccess.Should().BeTrue(edited.Error);
        await using var context = NewContext();
        var node = await context.SkillNodes.SingleAsync(n => n.slug == "greenhouse-glazing");
        node.createdByUserId.Should().Be(Ada);
    }

    private sealed record ServiceGraph(
        SkillService Skills, UserSkillService UserSkills, OpportunityService Opportunities);

    private ServiceGraph Graph()
    {
        var context = NewContext();
        var unitOfWork = new UnitOfWorkOverContext(context);
        var skills = new SkillService(
            new Repository<SkillNode>(context),
            new Repository<UserSkill>(context),
            new Repository<OpportunitySkill>(context),
            new Repository<User>(context),
            unitOfWork,
            DirectoryOptions.None);
        var opportunities = new OpportunityService(
            new Repository<Opportunity>(context),
            new Repository<OpportunityApplication>(context),
            new Repository<OpportunityUpdate>(context),
            new Repository<OpportunityComment>(context),
            new Repository<User>(context),
            new Repository<Guild>(context),
            new Repository<Project>(context),
            new Repository<ProjectTask>(context),
            new Repository<ProjectMember>(context),
            unitOfWork,
            Mapper,
            new Repository<OpportunitySkill>(context),
            skills);
        return new ServiceGraph(skills, new UserSkillService(new Repository<UserSkill>(context), unitOfWork, Mapper, skills), opportunities);
    }

    private ArdaNovaDbContext NewContext() => new(_options!);

    /// <summary>A small tree: two categories, two specialties, four skills (Figma answers to "figjam").</summary>
    private static async Task SeedAsync(ArdaNovaDbContext context)
    {
        var now = DateTime.UtcNow;
        foreach (var (id, name) in new[] { (Ada, "Ada"), (Cy, "Cy"), (Dee, "Dee") })
            context.Users.Add(new User { id = id, email = $"{id}@example.test", name = name, createdAt = now, updatedAt = now });

        SkillNode Node(string slug, string label, SkillTier tier, string? parent, int order, string? aliases = null) => new()
        {
            id = "skill_" + slug,
            slug = slug,
            label = label,
            tier = tier,
            parentId = parent is null ? null : "skill_" + parent,
            sortOrder = order,
            aliases = aliases,
            status = SkillStatus.CURATED,
            isActive = true,
            createdAt = now,
            updatedAt = now,
        };

        context.SkillNodes.AddRange(
            Node("design-and-creative", "Design & Creative", SkillTier.CATEGORY, null, 10),
            Node("land-and-ecology", "Land & Ecology", SkillTier.CATEGORY, null, 20));
        await context.SaveChangesAsync();
        context.SkillNodes.AddRange(
            Node("ux-and-product-design", "UX & Product Design", SkillTier.SPECIALTY, "design-and-creative", 10),
            Node("ecological-restoration", "Ecological Restoration", SkillTier.SPECIALTY, "land-and-ecology", 10));
        await context.SaveChangesAsync();
        context.SkillNodes.AddRange(
            Node("figma", "Figma", SkillTier.SKILL, "ux-and-product-design", 10, "figjam"),
            Node("design-systems", "Design Systems", SkillTier.SKILL, "ux-and-product-design", 20),
            Node("native-plant-propagation", "Native Plant Propagation", SkillTier.SKILL, "ecological-restoration", 10),
            Node("wetland-restoration", "Wetland Restoration", SkillTier.SKILL, "ecological-restoration", 20));
        await context.SaveChangesAsync();
    }
}
