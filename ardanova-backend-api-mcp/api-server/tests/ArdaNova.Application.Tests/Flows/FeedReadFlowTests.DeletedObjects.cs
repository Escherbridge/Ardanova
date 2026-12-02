namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Feed;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

/// <summary>A card whose object was deleted is never served: it disappears on the next read, for every object kind that can be deleted.</summary>
public sealed partial class FeedReadFlowTests
{
    [PostgresFact]
    public async Task ACardWhoseObjectWasDeleted_IsNotServed_OnTheNextRead_ForEveryDeletableKind()
    {
        var at = DateTime.UtcNow.AddHours(-2);
        await EnsureProjectAsync("p-doomed", Fern);
        var taskId = await SeedTaskAsync(BarnId, "Frame the east wall");
        string opportunityId;
        await using (var context = NewContext())
        {
            opportunityId = Succeeded(await Opportunities(context).CreateAsync(new ArdaNova.Application.DTOs.CreateOpportunityDto
            {
                PosterId = Fern,
                Title = "Site carpenter",
                Description = "Frame the north wall.",
                Type = OpportunityType.PROJECT_ROLE,
                ExperienceLevel = ExperienceLevel.MID,
                ProjectId = BarnId,
                IsOpenForApplications = false,
            })).Id;
            context.Events.Add(new Event
            {
                id = "event-doomed", title = "Open day", slug = "open-day", type = EventType.SOCIAL, visibility = EventVisibility.PUBLIC,
                status = EventStatus.SCHEDULED, timezone = "UTC", startDate = at.AddDays(2), endDate = at.AddDays(2).AddHours(2),
                organizerId = Fern, createdAt = at, updatedAt = at,
            });
            context.Guilds.Add(new Guild
            {
                id = "guild-doomed", name = "Doomed guild", slug = "doomed-guild", ownerId = Fern, description = "Empty.",
                email = "doomed@guild.example", createdAt = at, updatedAt = at,
            });
            await context.SaveChangesAsync();
        }

        var subjects = new (FeedSubjectKind Kind, string Id, PostType Type, Func<ArdaNova.Infrastructure.Data.ArdaNovaDbContext, Task> Delete)[]
        {
            (FeedSubjectKind.PROJECT, "p-doomed", PostType.PROJECT_LAUNCHED, c => c.Projects.Where(row => row.id == "p-doomed").ExecuteDeleteAsync()),
            (FeedSubjectKind.TASK, taskId, PostType.TASK_COMPLETED, c => c.ProjectTasks.Where(row => row.id == taskId).ExecuteDeleteAsync()),
            (FeedSubjectKind.OPPORTUNITY, opportunityId, PostType.OPPORTUNITY_OPENED, c => c.Opportunities.Where(row => row.id == opportunityId).ExecuteDeleteAsync()),
            (FeedSubjectKind.EVENT, "event-doomed", PostType.EVENT_SCHEDULED, c => c.Events.Where(row => row.id == "event-doomed").ExecuteDeleteAsync()),
            (FeedSubjectKind.GUILD, "guild-doomed", PostType.GUILD_FOUNDED, c => c.Guilds.Where(row => row.id == "guild-doomed").ExecuteDeleteAsync()),
        };
        var cards = new Dictionary<FeedSubjectKind, string>();
        foreach (var subject in subjects)
            cards[subject.Kind] = await SeedCardAsync($"card-doomed-{subject.Kind}", Fern, null, at, subject.Kind, subject.Id, type: subject.Type);
        var survivor = await SeedCardAsync("card-survivor", Fern, BarnId, at.AddMinutes(-5), FeedSubjectKind.PROJECT, BarnId, type: PostType.PROJECT_LAUNCHED);

        var before = await WalkAsync(Sol);
        before.Should().Contain(cards.Values, "the walk is not vacuous: every card is served while its object exists");

        foreach (var subject in subjects)
        {
            await using (var context = NewContext())
                await subject.Delete(context);

            (await WalkAsync(Sol)).Should().NotContain(cards[subject.Kind], $"the {subject.Kind} was deleted");
            (await WalkAsync(Fern)).Should().NotContain(cards[subject.Kind], $"not even its own author is served the card of a deleted {subject.Kind}");
        }

        var after = await WalkAsync(Sol);
        after.Should().Contain(survivor, "a card whose object still exists is untouched");
        Succeeded(await Feed().CountNewSinceAsync(new FeedNewSinceRequest(Sol, at.AddHours(-1)))).Count
            .Should().Be(1, "the new-since pill counts only what a page would serve");
    }
}
