namespace ArdaNova.API.Controllers;

using System.Security.Claims;
using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Geo;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/[controller]")]
public class OpportunitiesController : ControllerBase
{
    private readonly IOpportunityService _opportunityService;
    private readonly IHierarchyAuthorizationService _hierarchyAuthorization;
    private readonly IGuildService _guildService;
    private readonly IGuildMemberService _guildMemberService;
    private readonly IAzoaValueEligibilityService _valueEligibility;

    public OpportunitiesController(
        IOpportunityService opportunityService,
        IHierarchyAuthorizationService hierarchyAuthorization,
        IGuildService guildService,
        IGuildMemberService guildMemberService,
        IAzoaValueEligibilityService valueEligibility)
    {
        _opportunityService = opportunityService;
        _hierarchyAuthorization = hierarchyAuthorization;
        _guildService = guildService;
        _guildMemberService = guildMemberService;
        _valueEligibility = valueEligibility;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var result = await _opportunityService.GetAllAsync(Viewer, ct);
        return ToActionResult(result);
    }

    [HttpGet("paged")]
    public async Task<IActionResult> GetPaged([FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default)
    {
        var result = await _opportunityService.GetPagedAsync(Viewer, page, pageSize, ct);
        return ToActionResult(result);
    }

    [HttpGet("search")]
    public async Task<IActionResult> Search(
        [FromQuery] string? searchTerm,
        [FromQuery] OpportunityType? type,
        [FromQuery] OpportunityStatus? status,
        [FromQuery] ExperienceLevel? experienceLevel,
        [FromQuery] string? skills,
        [FromQuery] string? sourceType,
        [FromQuery] string? skillSlug,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default,
        [FromQuery] double? lat = null,
        [FromQuery] double? lng = null,
        [FromQuery] double? radiusKm = null,
        [FromQuery] bool includeRemote = true,
        [FromQuery] WorkMode? workMode = null)
    {
        var result = await _opportunityService.SearchAsync(
            Viewer, searchTerm, type, status, experienceLevel, skills, sourceType, page, pageSize, skillSlug, ct,
            GeoQuery.From(lat, lng, radiusKm, includeRemote), workMode);
        return ToActionResult(result);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id, CancellationToken ct)
    {
        var result = await _opportunityService.GetVisibleByIdAsync(Viewer, id, ct);
        return ToActionResult(result);
    }

    [HttpGet("slug/{slug}")]
    public async Task<IActionResult> GetBySlug(string slug, CancellationToken ct)
    {
        var result = await _opportunityService.GetBySlugAsync(Viewer, slug, ct);
        return ToActionResult(result);
    }

    [HttpGet("poster/{posterId}")]
    public async Task<IActionResult> GetByPosterId(string posterId, CancellationToken ct)
    {
        var result = await _opportunityService.GetByPosterIdAsync(Viewer, posterId, ct);
        return ToActionResult(result);
    }

    [HttpGet("guild/{guildId}")]
    public async Task<IActionResult> GetByGuildId(string guildId, CancellationToken ct)
    {
        var result = await _opportunityService.GetByGuildIdAsync(Viewer, guildId, ct);
        return ToActionResult(result);
    }

    [HttpGet("project/{projectId}")]
    public async Task<IActionResult> GetByProjectId(string projectId, CancellationToken ct)
    {
        var result = await _opportunityService.GetByProjectIdAsync(Viewer, projectId, ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Create([FromBody] CreateOpportunityDto dto, CancellationToken ct)
    {
        var hasProject = !string.IsNullOrWhiteSpace(dto.ProjectId);
        var hasGuild = !string.IsNullOrWhiteSpace(dto.GuildId);
        if (hasProject == hasGuild)
        {
            return BadRequest(new
            {
                error = "An opportunity must be associated with exactly one project or guild."
            });
        }

        var canCreate = hasProject
            ? await CanManageProjectAsync(dto.ProjectId!, ct)
            : await CanManageGuildAsync(dto.GuildId!, ct);
        if (!canCreate)
            return Forbid();

        var readinessFailure = await RequireValueListingAccountSetupAsync(
            dto.Compensation,
            dto.EquityPercent,
            "publish a paid or project-unit opportunity",
            ct);
        if (readinessFailure is not null)
            return readinessFailure;
        if (hasProject && await RoleOfferRefusedAsync(dto.ProjectId!, dto.ProjectRole, ct) is { } refused)
            return refused;

        var result = await _opportunityService.CreateAsync(dto with { PosterId = ActorId }, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateOpportunityDto dto, CancellationToken ct)
    {
        var opportunity = await GetManagedOpportunityAsync(id, ct);
        if (!opportunity.IsSuccess)
            return ToActionResult(opportunity);

        var currentOpportunity = opportunity.Value!;
        // Only a re-role seats a different rank; the edit form resends the unchanged role, which a co-manager may keep.
        if (dto.ProjectRole.HasValue &&
            dto.ProjectRole != currentOpportunity.ProjectRole &&
            !string.IsNullOrWhiteSpace(currentOpportunity.ProjectId) &&
            await RoleOfferRefusedAsync(currentOpportunity.ProjectId, dto.ProjectRole, ct) is { } refused)
            return refused;

        var readinessFailure = await RequireValueListingAccountSetupAsync(
            dto.Compensation ?? currentOpportunity.Compensation,
            currentOpportunity.EquityPercent,
            "update a paid or project-unit opportunity",
            ct);
        if (readinessFailure is not null)
            return readinessFailure;

        var result = await _opportunityService.UpdateAsync(id, dto with { EditorId = ActorId }, ct);
        return ToActionResult(result);
    }

    [HttpPatch("{id}/close")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Close(string id, CancellationToken ct)
    {
        var opportunity = await GetManagedOpportunityAsync(id, ct);
        if (!opportunity.IsSuccess)
            return ToActionResult(opportunity);

        var result = await _opportunityService.CloseAsync(id, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var opportunity = await GetManagedOpportunityAsync(id, ct);
        if (!opportunity.IsSuccess)
            return ToActionResult(opportunity);

        var result = await _opportunityService.DeleteAsync(id, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    [HttpPost("{id}/apply")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Apply(string id, [FromBody] ApplyToOpportunityDto dto, CancellationToken ct)
    {
        var opportunity = await _opportunityService.GetVisibleByIdAsync(Viewer, id, ct);
        if (!opportunity.IsSuccess)
            return ToActionResult(opportunity);
        if (string.Equals(opportunity.Value!.PosterId, ActorId, StringComparison.Ordinal))
            return BadRequest(new { error = "You cannot apply to your own opportunity." });

        var result = await _opportunityService.ApplyAsync(
            id,
            dto with { ApplicantId = ActorId },
            ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id }, result.Value)
            : ToActionResult(result);
    }

    [HttpGet("{id}/applications")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetApplications(string id, CancellationToken ct)
    {
        var opportunity = await GetManagedOpportunityAsync(id, ct);
        if (!opportunity.IsSuccess)
            return ToActionResult(opportunity);

        var result = await _opportunityService.GetApplicationsAsync(id, ct);
        return ToActionResult(result);
    }

    /// <summary>Whether the signed viewer manages this opportunity (any project manager, not only its poster); 404 when hidden.</summary>
    [HttpGet("{id}/management")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetViewerManagement(string id, CancellationToken ct)
    {
        var visible = await _opportunityService.GetVisibleByIdAsync(Viewer, id, ct);
        if (!visible.IsSuccess)
            return ToActionResult(visible);

        var managed = await GetManagedOpportunityAsync(id, ct);
        return Ok(new OpportunityViewerManagementDto(managed.IsSuccess));
    }

    [HttpPatch("applications/{applicationId}/status")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> UpdateApplicationStatus(string applicationId, [FromBody] UpdateApplicationStatusDto dto, CancellationToken ct)
    {
        var application = await _opportunityService.GetApplicationByIdAsync(applicationId, ct);
        if (!application.IsSuccess)
            return ToActionResult(application);

        var opportunity = await GetManagedOpportunityAsync(application.Value!.OpportunityId, ct);
        if (!opportunity.IsSuccess)
            return ToActionResult(opportunity);
        // Accepting seats the role, so the reviewer must outrank it even when a higher-ranked member posted it.
        if (dto.Status == ApplicationStatus.ACCEPTED &&
            !string.IsNullOrWhiteSpace(opportunity.Value!.ProjectId) &&
            await RoleOfferRefusedAsync(opportunity.Value.ProjectId, opportunity.Value.ProjectRole, ct) is { } refused)
            return refused;

        var result = await _opportunityService.UpdateApplicationStatusAsync(applicationId, dto, ct);
        return ToActionResult(result);
    }

    // ===== Updates =====

    [HttpGet("{opportunityId}/updates")]
    public async Task<IActionResult> GetUpdates(string opportunityId, CancellationToken ct)
    {
        var visible = await _opportunityService.GetVisibleByIdAsync(Viewer, opportunityId, ct);
        if (!visible.IsSuccess)
            return ToActionResult(visible);

        var result = await _opportunityService.GetUpdatesAsync(opportunityId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{opportunityId}/updates")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateUpdate(string opportunityId, [FromBody] CreateOpportunityUpdateDto dto, CancellationToken ct)
    {
        var opportunity = await GetManagedOpportunityAsync(opportunityId, ct);
        if (!opportunity.IsSuccess)
            return ToActionResult(opportunity);

        var dtoWithId = dto with { OpportunityId = opportunityId, UserId = ActorId };
        var result = await _opportunityService.CreateUpdateAsync(dtoWithId, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = opportunityId }, result.Value)
            : ToActionResult(result);
    }

    [HttpDelete("updates/{updateId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteUpdate(string updateId, CancellationToken ct)
    {
        var update = await _opportunityService.GetUpdateByIdAsync(updateId, ct);
        if (!update.IsSuccess)
            return ToActionResult(update);

        var opportunity = await GetManagedOpportunityAsync(update.Value!.OpportunityId, ct);
        if (!opportunity.IsSuccess)
            return ToActionResult(opportunity);

        var result = await _opportunityService.DeleteUpdateAsync(updateId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    // ===== Comments =====

    [HttpGet("{opportunityId}/comments")]
    public async Task<IActionResult> GetComments(string opportunityId, CancellationToken ct)
    {
        var visible = await _opportunityService.GetVisibleByIdAsync(Viewer, opportunityId, ct);
        if (!visible.IsSuccess)
            return ToActionResult(visible);

        var result = await _opportunityService.GetCommentsAsync(opportunityId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{opportunityId}/comments")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> AddComment(string opportunityId, [FromBody] CreateOpportunityCommentDto dto, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(dto.ParentId))
        {
            var parent = await _opportunityService.GetCommentByIdAsync(dto.ParentId, ct);
            if (!parent.IsSuccess ||
                !string.Equals(parent.Value!.OpportunityId, opportunityId, StringComparison.Ordinal))
            {
                return BadRequest(new { error = "Parent comment must belong to this opportunity." });
            }
        }

        var dtoWithId = dto with { OpportunityId = opportunityId, UserId = ActorId };
        var result = await _opportunityService.AddCommentAsync(dtoWithId, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = opportunityId }, result.Value)
            : ToActionResult(result);
    }

    [HttpDelete("comments/{commentId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteComment(string commentId, CancellationToken ct)
    {
        var comment = await _opportunityService.GetCommentByIdAsync(commentId, ct);
        if (!comment.IsSuccess)
            return ToActionResult(comment);

        if (!string.Equals(comment.Value!.UserId, ActorId, StringComparison.Ordinal))
        {
            var opportunity = await GetManagedOpportunityAsync(comment.Value.OpportunityId, ct);
            if (!opportunity.IsSuccess)
                return ToActionResult(opportunity);
        }

        var result = await _opportunityService.DeleteCommentAsync(commentId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private bool IsAdmin => User.IsInRole(UserRole.ADMIN.ToString());

    /// <summary>Only a verified actor assertion names a viewer; every other read is the public's.</summary>
    private ProjectViewer Viewer => ActorAssertionMiddleware.TryGetActorId(User, out var actorId)
        ? new ProjectViewer(actorId, IsAdmin)
        : ProjectViewer.Anonymous;

    /// <summary>An explicit 403 when the actor may not offer this team role; see ProjectMemberRolePolicy.RefuseRoleOffer.</summary>
    private async Task<IActionResult?> RoleOfferRefusedAsync(string projectId, ProjectRole? offeredRole, CancellationToken ct)
    {
        // Same identity the manager gate uses (these routes all require an actor assertion).
        var refusal = await _opportunityService.RefuseRoleOfferAsync(new ProjectViewer(ActorId, IsAdmin), projectId, offeredRole, ct);
        return refusal is null ? null : StatusCode(StatusCodes.Status403Forbidden, new { error = refusal });
    }

    private Task<bool> CanManageProjectAsync(string projectId, CancellationToken ct)
        => IsAdmin
            ? Task.FromResult(true)
            : _hierarchyAuthorization.CanManageProjectAsync(ActorId, projectId, ct);

    private async Task<bool> CanManageGuildAsync(string guildId, CancellationToken ct)
    {
        if (IsAdmin)
            return true;

        var guild = await _guildService.GetByIdAsync(guildId, ct);
        if (!guild.IsSuccess)
            return false;
        if (string.Equals(guild.Value!.OwnerId, ActorId, StringComparison.Ordinal))
            return true;

        var members = await _guildMemberService.GetByGuildIdAsync(guildId, ct);
        return members.IsSuccess && members.Value!.Any(member =>
            string.Equals(member.UserId, ActorId, StringComparison.Ordinal) &&
            member.Role is GuildMemberRole.OWNER or GuildMemberRole.ADMIN or GuildMemberRole.MANAGER);
    }

    private async Task<Result<OpportunityDto>> GetManagedOpportunityAsync(
        string opportunityId,
        CancellationToken ct)
    {
        var opportunity = await _opportunityService.GetByIdAsync(opportunityId, ct);
        if (!opportunity.IsSuccess)
            return opportunity;

        if (IsAdmin)
            return opportunity;

        var hasProject = !string.IsNullOrWhiteSpace(opportunity.Value!.ProjectId);
        var hasGuild = !string.IsNullOrWhiteSpace(opportunity.Value.GuildId);
        var canManage = hasProject == hasGuild
            ? !hasProject && string.Equals(opportunity.Value.PosterId, ActorId, StringComparison.Ordinal)
            : hasProject
                ? await CanManageProjectAsync(opportunity.Value.ProjectId!, ct)
                : await CanManageGuildAsync(opportunity.Value.GuildId!, ct);

        return canManage
            ? opportunity
            : Result<OpportunityDto>.Forbidden("You do not manage this opportunity.");
    }

    private async Task<IActionResult?> RequireValueListingAccountSetupAsync(
        decimal? compensation,
        decimal? equityPercent,
        string action,
        CancellationToken ct)
    {
        if (!(compensation is > 0m || equityPercent is > 0m))
            return null;

        var readiness = await _valueEligibility.RequireReadyAsync(ActorId, action, ct);
        return readiness.IsSuccess
            ? null
            : ValueActionRefused(
                readiness,
                "Complete account setup before publishing or updating paid or project-unit opportunities.");
    }

    /// <summary>
    /// Refusal for a value-action readiness failure, at the status code the gate actually
    /// returned. A Conflict means the platform could not confirm readiness; answering that
    /// with 403 tells a person who HAS finished setup that they are not allowed, and points
    /// them back at a flow they already completed.
    /// </summary>
    private IActionResult ValueActionRefused<T>(Result<T> readiness, string? fallback = null)
        => StatusCode(
            ValueEligibilityFailure.StatusCode(readiness),
            new { error = readiness.Error ?? fallback, code = readiness.Code });

    private IActionResult ToActionResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
            return Ok(result.Value);

        return result.Type switch
        {
            ResultType.NotFound => NotFound(new { error = result.Error }),
            ResultType.ValidationError => BadRequest(new { error = result.Error }),
            ResultType.Unauthorized => Unauthorized(new { error = result.Error }),
            ResultType.Forbidden => Forbid(),
            _ => BadRequest(new { error = result.Error })
        };
    }
}
