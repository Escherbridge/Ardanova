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
public class ProjectsController : ControllerBase
{
    private const int DefaultPageSize = 10;
    private const int MaximumPageSize = 100;

    private readonly IProjectService _projectService;
    private readonly IProjectVisibility _projectVisibility;
    private readonly IProjectResourceService _resourceService;
    private readonly IProjectMilestoneService _milestoneService;
    private readonly IProjectMemberService _memberService;
    private readonly IProjectApplicationService _applicationService;
    private readonly IProjectCommentService _commentService;
    private readonly IProjectUpdateService _updateService;
    private readonly IProjectSupportService _supportService;
    private readonly IGovernanceService _governanceService;
    private readonly IProposalVoteClosing _voteClosing;
    private readonly IProjectInvitationService _invitationService;
    private readonly IHierarchyAuthorizationService _hierarchyAuthorization;
    private readonly IMembershipCredentialService _membershipCredentialService;
    private readonly IProjectFollowService _followService;

    public ProjectsController(
        IProjectService projectService,
        IProjectVisibility projectVisibility,
        IProjectResourceService resourceService,
        IProjectMilestoneService milestoneService,
        IProjectMemberService memberService,
        IProjectApplicationService applicationService,
        IProjectCommentService commentService,
        IProjectUpdateService updateService,
        IProjectSupportService supportService,
        IGovernanceService governanceService,
        IProposalVoteClosing voteClosing,
        IProjectInvitationService invitationService,
        IHierarchyAuthorizationService hierarchyAuthorization,
        IMembershipCredentialService membershipCredentialService,
        IProjectFollowService followService)
    {
        _projectService = projectService;
        _projectVisibility = projectVisibility;
        _resourceService = resourceService;
        _milestoneService = milestoneService;
        _memberService = memberService;
        _applicationService = applicationService;
        _commentService = commentService;
        _updateService = updateService;
        _supportService = supportService;
        _governanceService = governanceService;
        _voteClosing = voteClosing;
        _invitationService = invitationService;
        _hierarchyAuthorization = hierarchyAuthorization;
        _membershipCredentialService = membershipCredentialService;
        _followService = followService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        var result = await _projectVisibility.GetAllVisibleAsync(Viewer, ct);
        return ToActionResult(result);
    }

    [HttpGet("paged")]
    public async Task<IActionResult> GetPaged([FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default)
    {
        var result = await _projectVisibility.GetPagedVisibleAsync(
            Viewer,
            NormalizePage(page),
            NormalizePageSize(pageSize),
            ct);
        return ToActionResult(result);
    }

    [HttpGet("search")]
    public async Task<IActionResult> Search(
        [FromQuery] string? searchTerm,
        [FromQuery] ProjectStatus? status,
        [FromQuery] string? category,
        [FromQuery] ProjectType? projectType,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default,
        [FromQuery] double? lat = null,
        [FromQuery] double? lng = null,
        [FromQuery] double? radiusKm = null,
        [FromQuery] bool includeRemote = true,
        [FromQuery] WorkMode? workMode = null)
    {
        var result = await _projectVisibility.SearchVisibleAsync(
            Viewer,
            searchTerm,
            status,
            category,
            projectType,
            NormalizePage(page),
            NormalizePageSize(pageSize),
            ct,
            GeoQuery.From(lat, lng, radiusKm, includeRemote),
            workMode);
        return ToActionResult(result);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id, CancellationToken ct)
    {
        var result = await _projectVisibility.GetVisibleByIdAsync(Viewer, id, ct);
        return ToActionResult(result);
    }

    [HttpGet("slug/{slug}")]
    public async Task<IActionResult> GetBySlug(string slug, CancellationToken ct)
    {
        var result = await _projectVisibility.GetVisibleBySlugAsync(Viewer, slug, ct);
        return ToActionResult(result);
    }

    [HttpGet("user/{userId}")]
    public async Task<IActionResult> GetByUserId(string userId, CancellationToken ct)
    {
        var result = await _projectVisibility.GetVisibleByUserIdAsync(Viewer, userId, ct);
        return ToActionResult(result);
    }

    /// <summary>The signed actor's own projects (created or a member of); there is no route that takes another userId.</summary>
    [HttpGet("mine")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetMine(CancellationToken ct)
        => ToActionResult(await _projectVisibility.GetMembershipsAsync(Viewer, ct));

    [HttpGet("status/{status}")]
    public async Task<IActionResult> GetByStatus(ProjectStatus status, CancellationToken ct)
    {
        var result = await _projectVisibility.GetVisibleByStatusAsync(Viewer, status, ct);
        return ToActionResult(result);
    }

    [HttpGet("category/{category}")]
    public async Task<IActionResult> GetByCategory(string category, CancellationToken ct)
    {
        var result = await _projectVisibility.GetVisibleByCategoryAsync(Viewer, category, ct);
        return ToActionResult(result);
    }

    [HttpGet("type/{projectType}")]
    public async Task<IActionResult> GetByProjectType(ProjectType projectType, CancellationToken ct)
    {
        var result = await _projectVisibility.GetVisibleByProjectTypeAsync(Viewer, projectType, ct);
        return ToActionResult(result);
    }

    [HttpGet("featured")]
    public async Task<IActionResult> GetFeatured(CancellationToken ct)
    {
        var result = await _projectVisibility.GetFeaturedVisibleAsync(Viewer, ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Create([FromBody] CreateProjectDto dto, CancellationToken ct)
    {
        var result = await _projectService.CreateAsync(dto with { CreatedById = ActorId }, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpPut("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateProjectDto dto, CancellationToken ct)
    {
        var project = await _projectService.GetByIdAsync(id, ct);
        if (!project.IsSuccess)
            return ToActionResult(project);
        if (!await CanManageProjectAsync(project.Value!.Id, ct))
            return await HiddenOrRefusedAsync(project.Value.Id, Forbid(), ct);

        var result = await _projectService.UpdateAsync(id, dto, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        var project = await _projectService.GetByIdAsync(id, ct);
        if (!project.IsSuccess)
            return ToActionResult(project);
        var standing = await ActorStandingAsync(project.Value!, ct);
        if (ProjectMemberRolePolicy.RefuseProjectDelete(IsAdmin, standing) is { } refusal)
            return await HiddenOrRefusedAsync(id, MemberAuthorityRefused(refusal), ct);

        var result = await _projectService.DeleteAsync(id, ct);
        if (result.Type == ResultType.Conflict)
            return Conflict(new ProjectDeletionBlockedDto
            {
                Error = result.Error!,
                BlockedBy = await _projectService.GetDeletionBlockersAsync(id, ct),
            });
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    /// <summary>Publishing is idempotent: a second call returns the project without moving its publish date.</summary>
    [HttpPost("{id}/publish")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Publish(string id, CancellationToken ct)
    {
        // Deliberately the unscoped lookup: a manager must be able to reach their own unpublished draft.
        var project = await _projectService.GetByIdAsync(id, ct);
        if (!project.IsSuccess)
            return ToActionResult(project);
        if (!await CanManageProjectAsync(project.Value!.Id, ct))
            return await HiddenOrRefusedAsync(project.Value.Id, Forbid(), ct);

        var result = await _projectService.PublishAsync(id, ct);
        return ToActionResult(result);
    }

    [HttpPost("{id}/featured")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> SetFeatured(string id, [FromQuery] bool featured, CancellationToken ct)
    {
        if (!IsAdmin)
            return Forbid();

        var result = await _projectService.SetFeaturedAsync(id, featured, ct);
        return ToActionResult(result);
    }

    // ===== PROJECT FOLLOW (SR-03 Phase 3 §8-6) =====
    // Visibility (hidden/draft -> 404) and idempotency live in ProjectFollowService itself, not
    // here, so the invariant holds for every caller of the service - not just this controller.

    [HttpPost("{id}/follow")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Follow(string id, CancellationToken ct)
    {
        var result = await _followService.FollowAsync(id, Viewer, ct);
        return ToActionResult(result);
    }

    /// <summary>200, not 204: unfollowing a project the viewer never followed is still success, and the body says so.</summary>
    [HttpDelete("{id}/follow")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Unfollow(string id, CancellationToken ct)
    {
        var result = await _followService.UnfollowAsync(id, Viewer, ct);
        return result.IsSuccess ? Ok(new ProjectFollowStatusDto { Following = false }) : ToActionResult(result);
    }

    /// <summary>The signed-in viewer's own state only; there is no route that takes another userId.</summary>
    [HttpGet("{id}/follow")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetFollowStatus(string id, CancellationToken ct)
    {
        var result = await _followService.GetMyFollowStatusAsync(id, Viewer, ct);
        return ToActionResult(result);
    }

    // ===== PROJECT RESOURCES =====
    [HttpGet("{projectId}/resources")]
    public async Task<IActionResult> GetResources(string projectId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _resourceService.GetByProjectIdAsync(projectId, ct);
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/resources/{resourceId}")]
    public async Task<IActionResult> GetResourceById(string projectId, string resourceId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _resourceService.GetByIdAsync(resourceId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/resources")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateResource(string projectId, [FromBody] CreateProjectResourceDto dto, CancellationToken ct)
    {
        if (!await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var dtoWithProject = dto with { ProjectId = projectId };
        var result = await _resourceService.CreateAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetResourceById), new { projectId, resourceId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpPut("{projectId}/resources/{resourceId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> UpdateResource(string projectId, string resourceId, [FromBody] UpdateProjectResourceDto dto, CancellationToken ct)
    {
        var resource = await _resourceService.GetByIdAsync(resourceId, ct);
        if (!resource.IsSuccess)
            return ToActionResult(resource);
        if (!string.Equals(resource.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Resource not found in the routed project" });
        if (!await CanManageProjectAsync(projectId, ct))
            return await HiddenOrRefusedAsync(projectId, Forbid(), ct);

        var result = await _resourceService.UpdateAsync(resourceId, dto, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{projectId}/resources/{resourceId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteResource(string projectId, string resourceId, CancellationToken ct)
    {
        var resource = await _resourceService.GetByIdAsync(resourceId, ct);
        if (!resource.IsSuccess)
            return ToActionResult(resource);
        if (!string.Equals(resource.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Resource not found in the routed project" });
        if (!await CanManageProjectAsync(projectId, ct))
            return await HiddenOrRefusedAsync(projectId, Forbid(), ct);

        var result = await _resourceService.DeleteAsync(resourceId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    [HttpPost("{projectId}/resources/{resourceId}/obtained")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> MarkResourceObtained(string projectId, string resourceId, [FromQuery] bool obtained, CancellationToken ct)
    {
        var resource = await _resourceService.GetByIdAsync(resourceId, ct);
        if (!resource.IsSuccess)
            return ToActionResult(resource);
        if (!string.Equals(resource.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Resource not found in the routed project" });
        if (!await CanManageProjectAsync(projectId, ct))
            return await HiddenOrRefusedAsync(projectId, Forbid(), ct);

        var result = await _resourceService.MarkObtainedAsync(resourceId, obtained, ct);
        return ToActionResult(result);
    }

    // ===== PROJECT MILESTONES =====
    [HttpGet("{projectId}/milestones")]
    public async Task<IActionResult> GetMilestones(string projectId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _milestoneService.GetByProjectIdAsync(projectId, ct);
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/milestones/{milestoneId}")]
    public async Task<IActionResult> GetMilestoneById(string projectId, string milestoneId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _milestoneService.GetByIdAsync(milestoneId, ct);
        if (result.IsSuccess &&
            !string.Equals(result.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Milestone not found in the routed project" });
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/milestones")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateMilestone(string projectId, [FromBody] CreateProjectMilestoneDto dto, CancellationToken ct)
    {
        if (!await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var dtoWithProject = dto with { ProjectId = projectId };
        var result = await _milestoneService.CreateAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetMilestoneById), new { projectId, milestoneId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpPut("{projectId}/milestones/{milestoneId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> UpdateMilestone(string projectId, string milestoneId, [FromBody] UpdateProjectMilestoneDto dto, CancellationToken ct)
    {
        if (!await MayManageMilestoneAsync(projectId, milestoneId, ct))
            return Forbid();
        var result = await _milestoneService.UpdateAsync(milestoneId, dto, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{projectId}/milestones/{milestoneId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteMilestone(string projectId, string milestoneId, CancellationToken ct)
    {
        if (!await MayManageMilestoneAsync(projectId, milestoneId, ct))
            return Forbid();
        var result = await _milestoneService.DeleteAsync(milestoneId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    [HttpPost("{projectId}/milestones/{milestoneId}/complete")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CompleteMilestone(string projectId, string milestoneId, CancellationToken ct)
    {
        if (!await MayManageMilestoneAsync(projectId, milestoneId, ct))
            return Forbid();
        var result = await _milestoneService.CompleteAsync(milestoneId, ct);
        return ToActionResult(result);
    }

    // ===== PROJECT MEMBERS =====
    [HttpGet("{projectId}/members")]
    public async Task<IActionResult> GetMembers(string projectId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _memberService.GetByProjectIdAsync(projectId, ct);
        if (result.IsSuccess && !await ViewerManagesProjectAsync(projectId, ct))
            return Ok(result.Value!.Select(WithoutOthersEmail).ToList());
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/members/{memberId}")]
    public async Task<IActionResult> GetMemberById(string projectId, string memberId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _memberService.GetByIdAsync(memberId, ct);
        if (result.IsSuccess && !string.Equals(result.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = $"Member with id {memberId} not found" });
        if (result.IsSuccess && !await ViewerManagesProjectAsync(projectId, ct))
            return Ok(WithoutOthersEmail(result.Value!));
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/members")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> AddMember(string projectId, [FromBody] CreateProjectMemberDto dto, CancellationToken ct)
    {
        var project = await _projectService.GetByIdAsync(projectId, ct);
        if (!project.IsSuccess)
            return ToActionResult(project);
        if (ProjectMemberRolePolicy.RefuseAdd(ActorId, IsAdmin, project.Value!.CreatedById, dto.UserId, dto.Role) is { } refusal)
            return await HiddenOrRefusedAsync(projectId, MemberAuthorityRefused(refusal), ct);

        var dtoWithProject = dto with { ProjectId = projectId, InvitedById = ActorId };
        var result = await _memberService.CreateAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetMemberById), new { projectId, memberId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpPut("{projectId}/members/{memberId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> UpdateMember(string projectId, string memberId, [FromBody] UpdateProjectMemberDto dto, CancellationToken ct)
    {
        // Votes are one per confirmed member; there is no per-member voting power to set. See GovernanceService.OneMemberOneVote.
        if (dto.VotingPower.HasValue)
            return BadRequest(new { error = "Every confirmed member of a project gets one vote, so there is nothing to set here." });

        if (dto.ShareBalance.HasValue)
        {
            return Problem(
                statusCode: 501,
                title: "Project-unit allocation is unavailable",
                detail: "Provider-verified account eligibility, durable settlement, and auditable allocation are required before project-unit changes can be enabled.");
        }

        var member = await _memberService.GetByIdAsync(memberId, ct);
        if (!member.IsSuccess)
            return ToActionResult(member);
        if (!string.Equals(member.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Member not found in the routed project" });
        if (!await CanManageProjectAsync(projectId, ct))
            return await HiddenOrRefusedAsync(projectId, Forbid(), ct);
        if (dto.Role is { } requestedRole)
        {
            var project = await _projectService.GetByIdAsync(projectId, ct);
            if (!project.IsSuccess)
                return ToActionResult(project);
            var standing = await ActorStandingAsync(project.Value!, ct);
            if (ProjectMemberRolePolicy.RefuseRoleChange(
                    ActorId, IsAdmin, standing, member.Value.UserId, member.Value.Role, requestedRole) is { } refusal)
                return MemberAuthorityRefused(refusal);
        }

        var result = await _memberService.UpdateAsync(memberId, dto, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{projectId}/members/{memberId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> RemoveMember(string projectId, string memberId, CancellationToken ct)
    {
        var member = await _memberService.GetByIdAsync(memberId, ct);
        if (!member.IsSuccess)
            return ToActionResult(member);
        if (!string.Equals(member.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Member not found in the routed project" });
        var leaving = string.Equals(member.Value.UserId, ActorId, StringComparison.Ordinal);
        if (!leaving && !await CanManageProjectAsync(projectId, ct))
            return await HiddenOrRefusedAsync(projectId, Forbid(), ct);
        var project = await _projectService.GetByIdAsync(projectId, ct);
        if (!project.IsSuccess)
            return ToActionResult(project);
        var standing = await ActorStandingAsync(project.Value!, ct);
        if (ProjectMemberRolePolicy.RefuseRemoval(ActorId, IsAdmin, standing, member.Value.UserId, member.Value.Role) is { } refusal)
            return MemberAuthorityRefused(refusal);

        var result = await _memberService.DeleteAsync(memberId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    // ===== PROJECT APPLICATIONS =====
    [HttpGet("{projectId}/applications")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetApplications(string projectId, CancellationToken ct)
    {
        if (!await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _applicationService.GetByProjectIdAsync(projectId, ct);
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/applications/{applicationId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetApplicationById(string projectId, string applicationId, CancellationToken ct)
    {
        var result = await _applicationService.GetByIdAsync(applicationId, ct);
        if (!result.IsSuccess)
            return ToActionResult(result);
        if (!string.Equals(result.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Application not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(result.Value.UserId, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        return ToActionResult(result);
    }

    [HttpPost("{projectId}/applications")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> SubmitApplication(string projectId, [FromBody] CreateProjectApplicationDto dto, CancellationToken ct)
    {
        if (!string.Equals(
                await _hierarchyAuthorization.ResolveCommentTargetProjectAsync(
                    CommentTargetType.PROJECT,
                    projectId,
                    ct),
                projectId,
                StringComparison.Ordinal))
            return NotFound(new { error = "Project not found" });

        var dtoWithProject = dto with { ProjectId = projectId, UserId = ActorId };
        var result = await _applicationService.CreateAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetApplicationById), new { projectId, applicationId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpPost("{projectId}/applications/{applicationId}/accept")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> AcceptApplication(string projectId, string applicationId, [FromBody] ReviewProjectApplicationDto? dto, CancellationToken ct)
    {
        var application = await _applicationService.GetByIdAsync(applicationId, ct);
        if (!application.IsSuccess)
            return ToActionResult(application);
        if (!string.Equals(application.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Application not found in the routed project" });
        if (!await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _applicationService.AcceptAsync(applicationId, dto?.ReviewMessage, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/applications/{applicationId}/reject")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> RejectApplication(string projectId, string applicationId, [FromBody] ReviewProjectApplicationDto? dto, CancellationToken ct)
    {
        var application = await _applicationService.GetByIdAsync(applicationId, ct);
        if (!application.IsSuccess)
            return ToActionResult(application);
        if (!string.Equals(application.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Application not found in the routed project" });
        if (!await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _applicationService.RejectAsync(applicationId, dto?.ReviewMessage, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/applications/{applicationId}/withdraw")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> WithdrawApplication(string projectId, string applicationId, CancellationToken ct)
    {
        var application = await _applicationService.GetByIdAsync(applicationId, ct);
        if (!application.IsSuccess)
            return ToActionResult(application);
        if (!string.Equals(application.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Application not found in the routed project" });
        // Withdrawing is the applicant's own decision; a manager's answer is accept or reject.
        if (!IsAdmin &&
            !string.Equals(application.Value.UserId, ActorId, StringComparison.Ordinal))
            return Forbid();

        var result = await _applicationService.WithdrawAsync(applicationId, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{projectId}/applications/{applicationId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteApplication(string projectId, string applicationId, CancellationToken ct)
    {
        var application = await _applicationService.GetByIdAsync(applicationId, ct);
        if (!application.IsSuccess)
            return ToActionResult(application);
        if (!string.Equals(application.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Application not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(application.Value.UserId, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _applicationService.DeleteAsync(applicationId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    // ===== PROJECT COMMENTS =====
    [HttpGet("{projectId}/comments")]
    public async Task<IActionResult> GetComments(string projectId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _commentService.GetByProjectIdAsync(projectId, ct);
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/comments/{commentId}")]
    public async Task<IActionResult> GetCommentById(string projectId, string commentId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _commentService.GetByIdAsync(commentId, ct);
        if (result.IsSuccess &&
            !string.Equals(result.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Comment not found in the routed project" });
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/comments")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateComment(string projectId, [FromBody] CreateProjectCommentDto dto, CancellationToken ct)
    {
        var targetId = dto.TargetId ?? projectId;
        var targetProjectId = await _hierarchyAuthorization.ResolveCommentTargetProjectAsync(
            dto.TargetType,
            targetId,
            ct);
        if (!string.Equals(targetProjectId, projectId, StringComparison.Ordinal))
            return BadRequest(new { error = "Comment target does not belong to the routed project" });

        if (dto.ParentId is not null)
        {
            var parent = await _commentService.GetByIdAsync(dto.ParentId, ct);
            if (!parent.IsSuccess ||
                !string.Equals(parent.Value!.ProjectId, projectId, StringComparison.Ordinal) ||
                parent.Value.TargetType != dto.TargetType ||
                !string.Equals(parent.Value.TargetId, targetId, StringComparison.Ordinal))
                return BadRequest(new { error = "Reply parent does not match this comment target" });
        }

        var dtoWithProject = dto with
        {
            ProjectId = projectId,
            UserId = ActorId,
            TargetId = targetId
        };
        var result = await _commentService.CreateAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetCommentById), new { projectId, commentId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpPut("{projectId}/comments/{commentId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> UpdateComment(string projectId, string commentId, [FromBody] UpdateCommentRequest request, CancellationToken ct)
    {
        var comment = await _commentService.GetByIdAsync(commentId, ct);
        if (!comment.IsSuccess)
            return ToActionResult(comment);
        if (!await MayModifyCommentAsync(comment.Value!, projectId, ct))
            return Forbid();

        var result = await _commentService.UpdateAsync(commentId, request.Content, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{projectId}/comments/{commentId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteComment(string projectId, string commentId, CancellationToken ct)
    {
        var comment = await _commentService.GetByIdAsync(commentId, ct);
        if (!comment.IsSuccess)
            return ToActionResult(comment);
        if (!await MayModifyCommentAsync(comment.Value!, projectId, ct))
            return Forbid();

        var result = await _commentService.DeleteAsync(commentId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    [HttpGet("comments/target/{targetType}/{targetId}")]
    public async Task<IActionResult> GetCommentsByTarget(string targetType, string targetId, CancellationToken ct)
    {
        if (!Enum.TryParse<CommentTargetType>(targetType, true, out var parsedType))
            return BadRequest(new { error = $"Invalid target type: {targetType}" });

        // A PROJECT target is the same door as {projectId}/comments, reached without the route parameter.
        if (parsedType == CommentTargetType.PROJECT
            && await ProjectNotVisibleAsync(targetId, ct) is { } hidden)
            return hidden;

        var result = await _commentService.GetByTargetAsync(parsedType, targetId, ct);
        return ToActionResult(result);
    }

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private bool IsAdmin => User.IsInRole(UserRole.ADMIN.ToString());

    /// <summary>Only a verified single-use actor assertion names a viewer; every other request reads as the public.</summary>
    private ProjectViewer Viewer => ActorAssertionMiddleware.TryGetActorId(User, out var actorId)
        ? new ProjectViewer(actorId, IsAdmin)
        : ProjectViewer.Anonymous;

    /// <summary>NotFound when this viewer may not see the project, because its existence is private too.</summary>
    /// <remarks>
    /// Every anonymous-readable sub-resource under <c>{projectId}/</c> opens with this, so a DRAFT's
    /// resources, milestones, members, updates, comments, support and proposals are as private as the
    /// draft itself. Forbidden would confirm the project exists, which is the leak.
    /// </remarks>
    private async Task<IActionResult?> ProjectNotVisibleAsync(string projectId, CancellationToken ct)
    {
        var project = await _projectVisibility.GetVisibleByIdAsync(Viewer, projectId, ct);
        return project.IsSuccess
            ? null
            : NotFound(new { error = $"Project with id {projectId} not found" });
    }

    /// <summary>NotFound unless the project is visible and the proposal is visible to this viewer and filed under it; same policy as /api/Governance reads.</summary>
    private async Task<IActionResult?> ProposalNotVisibleAsync(string projectId, string proposalId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var proposal = await _governanceService.GetVisibleProposalByIdAsync(Viewer, proposalId, ct);
        if (!proposal.IsSuccess)
            return ToActionResult(proposal);
        return string.Equals(proposal.Value!.ProjectId, projectId, StringComparison.Ordinal)
            ? null
            : ProposalNotInProject();
    }

    /// <summary>The refusal, unless the project is hidden from this viewer: then the same 404 a missing project gets.</summary>
    private async Task<IActionResult> HiddenOrRefusedAsync(string projectId, IActionResult refusal, CancellationToken ct)
        => await ProjectNotVisibleAsync(projectId, ct) ?? refusal;

    /// <summary>True for an admin or a project manager; anonymous and plain viewers are not.</summary>
    private async Task<bool> ViewerManagesProjectAsync(string projectId, CancellationToken ct)
        => Viewer.UserId is not null && await CanManageProjectAsync(projectId, ct);

    /// <summary>The single member-email rule for non-managers: only the member's own row keeps its email. See Controllers/AGENTS.md §Member disclosure.</summary>
    private ProjectMemberDto WithoutOthersEmail(ProjectMemberDto member)
        => member.User is null || (Viewer.UserId is { } self && string.Equals(member.UserId, self, StringComparison.Ordinal))
            ? member
            : member with { User = member.User with { Email = null } };

    private NotFoundObjectResult ProposalNotInProject() =>
        NotFound(new { error = "Proposal not found in the routed project" });

    private static int NormalizePage(int page) => page < 1 ? 1 : page;

    private static int NormalizePageSize(int pageSize) => pageSize switch
    {
        < 1 => DefaultPageSize,
        > MaximumPageSize => MaximumPageSize,
        _ => pageSize
    };

    /// <summary>The actor's effective project role (creator counts as founder), or null for a non-member.</summary>
    private async Task<ProjectRole?> ActorStandingAsync(ProjectDto project, CancellationToken ct)
    {
        var members = await _memberService.GetByProjectIdAsync(project.Id, ct);
        var row = members.IsSuccess
            ? members.Value!.FirstOrDefault(m => string.Equals(m.UserId, ActorId, StringComparison.Ordinal))
            : null;
        return ProjectMemberRolePolicy.EffectiveRole(ActorId, project.CreatedById, row?.Role);
    }

    /// <summary>An explicit 403 body naming the member-authority rule that refused the change.</summary>
    private ObjectResult MemberAuthorityRefused(string refusal)
        => StatusCode(StatusCodes.Status403Forbidden, new { error = refusal });

    private Task<bool> CanManageProjectAsync(string projectId, CancellationToken ct)
        => IsAdmin
            ? Task.FromResult(true)
            : _hierarchyAuthorization.CanManageProjectAsync(ActorId, projectId, ct);

    private async Task<bool> MayManageMilestoneAsync(
        string projectId,
        string milestoneId,
        CancellationToken ct)
    {
        var milestone = await _milestoneService.GetByIdAsync(milestoneId, ct);
        return milestone.IsSuccess &&
               string.Equals(milestone.Value!.ProjectId, projectId, StringComparison.Ordinal) &&
               await CanManageProjectAsync(projectId, ct);
    }

    private async Task<bool> MayModifyCommentAsync(
        ProjectCommentDto comment,
        string routedProjectId,
        CancellationToken ct)
    {
        if (!string.Equals(comment.ProjectId, routedProjectId, StringComparison.Ordinal))
            return false;
        if (IsAdmin || string.Equals(comment.UserId, ActorId, StringComparison.Ordinal))
            return true;
        return await _hierarchyAuthorization.CanManageProjectAsync(
            ActorId,
            comment.ProjectId,
            ct);
    }

    // ===== PROJECT UPDATES =====
    [HttpGet("{projectId}/updates")]
    public async Task<IActionResult> GetUpdates(string projectId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _updateService.GetByProjectIdAsync(projectId, ct);
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/updates/{updateId}")]
    public async Task<IActionResult> GetUpdateById(string projectId, string updateId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _updateService.GetByIdAsync(updateId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/updates")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateUpdate(string projectId, [FromBody] CreateProjectUpdateDto dto, CancellationToken ct)
    {
        if (!IsAdmin &&
            !await _hierarchyAuthorization.IsProjectMemberAsync(ActorId, projectId, ct))
            return Forbid();

        var dtoWithProject = dto with { ProjectId = projectId, UserId = ActorId };
        var result = await _updateService.CreateAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetUpdateById), new { projectId, updateId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpDelete("{projectId}/updates/{updateId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteUpdate(string projectId, string updateId, CancellationToken ct)
    {
        var update = await _updateService.GetByIdAsync(updateId, ct);
        if (!update.IsSuccess)
            return ToActionResult(update);
        if (!string.Equals(update.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Update not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(update.Value.UserId, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _updateService.DeleteAsync(updateId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    // ===== PROJECT SUPPORT =====
    [HttpGet("{projectId}/support")]
    public async Task<IActionResult> GetSupport(string projectId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _supportService.GetByProjectIdAsync(projectId, ct);
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/support/{supportId}")]
    public async Task<IActionResult> GetSupportById(string projectId, string supportId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _supportService.GetByIdAsync(supportId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/support")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateSupport(string projectId, [FromBody] CreateProjectSupportDto dto, CancellationToken ct)
    {
        if (!string.Equals(
                await _hierarchyAuthorization.ResolveCommentTargetProjectAsync(
                    CommentTargetType.PROJECT,
                    projectId,
                    ct),
                projectId,
                StringComparison.Ordinal))
            return NotFound(new { error = "Project not found" });

        var dtoWithProject = dto with { ProjectId = projectId, UserId = ActorId };
        var result = await _supportService.CreateAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetSupportById), new { projectId, supportId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpPost("{projectId}/support/{supportId}/toggle")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> ToggleSupport(string projectId, string supportId, CancellationToken ct)
    {
        var support = await _supportService.GetByIdAsync(supportId, ct);
        if (!support.IsSuccess)
            return ToActionResult(support);
        if (!string.Equals(support.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Support record not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(support.Value.UserId, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _supportService.ToggleActiveAsync(supportId, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{projectId}/support/{supportId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteSupport(string projectId, string supportId, CancellationToken ct)
    {
        var support = await _supportService.GetByIdAsync(supportId, ct);
        if (!support.IsSuccess)
            return ToActionResult(support);
        if (!string.Equals(support.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Support record not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(support.Value.UserId, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _supportService.DeleteAsync(supportId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    // ===== PROJECT PROPOSALS =====
    [HttpGet("{projectId}/proposals")]
    public async Task<IActionResult> GetProposals(string projectId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _governanceService.SearchVisibleProposalsAsync(Viewer, null, null, null, projectId, page, pageSize, ct);
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/proposals/{proposalId}")]
    public async Task<IActionResult> GetProposalById(string projectId, string proposalId, CancellationToken ct)
    {
        if (await ProjectNotVisibleAsync(projectId, ct) is { } hidden)
            return hidden;

        var result = await _governanceService.GetVisibleProposalByIdAsync(Viewer, proposalId, ct);
        if (result.IsSuccess && !string.Equals(result.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return ProposalNotInProject();
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/proposals")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateProposal(string projectId, [FromBody] CreateProposalDto dto, CancellationToken ct)
    {
        if (!IsAdmin &&
            !await _hierarchyAuthorization.IsProjectMemberAsync(ActorId, projectId, ct))
            return Forbid();

        var dtoWithProject = dto with { ProjectId = projectId, CreatorId = ActorId };
        var result = await _governanceService.CreateProposalAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetProposalById), new { projectId, proposalId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    /// <summary>Carries out a decision the members passed; the service resolves an over-due vote first, so PASSED is reachable without a scheduler.</summary>
    [HttpPost("{projectId}/proposals/{proposalId}/execute")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> ExecuteProposal(string projectId, string proposalId, CancellationToken ct)
    {
        var proposal = await _governanceService.GetProposalByIdAsync(proposalId, ct);
        if (!proposal.IsSuccess)
            return ToActionResult(proposal);
        if (!string.Equals(proposal.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Proposal not found in the routed project" });
        if (!await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _governanceService.ExecuteProposalAsync(proposalId, ct);
        return ToActionResult(result);
    }

    /// <summary>Ends the voting window now. The author of a proposal may never do this, and closing does not declare the outcome - that is read off the ballots on file. This is not a withdrawal - see CancelProposal.</summary>
    [HttpPost("{projectId}/proposals/{proposalId}/close")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CloseProposal(string projectId, string proposalId, CancellationToken ct)
    {
        var proposal = await _governanceService.GetProposalByIdAsync(proposalId, ct);
        if (!proposal.IsSuccess)
            return ToActionResult(proposal);
        if (!string.Equals(proposal.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Proposal not found in the routed project" });
        if (!IsAdmin && !await CanManageProjectAsync(projectId, ct))
            return NotAuthorized("Only the people who run this project can close a vote");

        // The author test itself lives at the counter, in CloseActiveProposalAsync, so the other
        // close route inherits it; this door only proves who is asking.
        var result = await _voteClosing.CloseVoteAsync(
            proposalId,
            ProposalCloseAuthority.ProjectAuthority(ActorId),
            ct);
        return ToActionResult(result);
    }

    /// <summary>Withdraws a proposal entirely. The service refuses once a ballot exists, so a vote of record can only be closed, never discarded.</summary>
    [HttpPost("{projectId}/proposals/{proposalId}/cancel")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CancelProposal(string projectId, string proposalId, CancellationToken ct)
    {
        var proposal = await _governanceService.GetProposalByIdAsync(proposalId, ct);
        if (!proposal.IsSuccess)
            return ToActionResult(proposal);
        if (!string.Equals(proposal.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Proposal not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(proposal.Value.CreatorId, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _governanceService.CancelProposalAsync(proposalId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/proposals/{proposalId}/publish")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> PublishProposal(string projectId, string proposalId, CancellationToken ct)
    {
        var proposal = await _governanceService.GetProposalByIdAsync(proposalId, ct);
        if (!proposal.IsSuccess)
            return ToActionResult(proposal);
        if (!string.Equals(proposal.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Proposal not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(proposal.Value.CreatorId, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _governanceService.PublishProposalAsync(proposalId, ct);
        return ToActionResult(result);
    }

    [HttpPut("{projectId}/proposals/{proposalId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> UpdateProposal(string projectId, string proposalId, [FromBody] UpdateProposalDto dto, CancellationToken ct)
    {
        var proposal = await _governanceService.GetProposalByIdAsync(proposalId, ct);
        if (!proposal.IsSuccess)
            return ToActionResult(proposal);
        if (!string.Equals(proposal.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Proposal not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(proposal.Value.CreatorId, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _governanceService.UpdateProposalAsync(proposalId, dto, ct);
        return ToActionResult(result);
    }

    [HttpGet("{projectId}/proposals/{proposalId}/comments")]
    public async Task<IActionResult> GetProposalComments(string projectId, string proposalId, CancellationToken ct)
    {
        if (await ProposalNotVisibleAsync(projectId, proposalId, ct) is { } hidden)
            return hidden;

        var result = await _governanceService.GetProposalCommentsAsync(proposalId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/proposals/{proposalId}/comments")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateProposalComment(string projectId, string proposalId, [FromBody] CreateProposalCommentDto dto, CancellationToken ct)
    {
        var proposal = await _governanceService.GetProposalByIdAsync(proposalId, ct);
        if (!proposal.IsSuccess)
            return ToActionResult(proposal);
        if (!string.Equals(proposal.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Proposal not found in the routed project" });

        var dtoWithProposal = dto with { ProposalId = proposalId, UserId = ActorId };
        var result = await _governanceService.CreateProposalCommentAsync(dtoWithProposal, ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : ToActionResult(result);
    }

    [HttpGet("{projectId}/proposals/{proposalId}/summary")]
    public async Task<IActionResult> GetProposalVoteSummary(string projectId, string proposalId, CancellationToken ct)
    {
        if (await ProposalNotVisibleAsync(projectId, proposalId, ct) is { } hidden)
            return hidden;

        var result = await _governanceService.GetVoteSummaryAsync(proposalId, ct);
        return ToActionResult(result);
    }

    // ===== PROJECT VOTES =====
    [HttpGet("{projectId}/proposals/{proposalId}/votes")]
    public async Task<IActionResult> GetVotes(string projectId, string proposalId, CancellationToken ct)
    {
        if (await ProposalNotVisibleAsync(projectId, proposalId, ct) is { } hidden)
            return hidden;

        var result = await _governanceService.GetVotesAsync(proposalId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/proposals/{proposalId}/votes")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CastVote(string projectId, string proposalId, [FromBody] CastVoteDto dto, CancellationToken ct)
    {
        var proposal = await _governanceService.GetProposalByIdAsync(proposalId, ct);
        if (!proposal.IsSuccess)
            return ToActionResult(proposal);
        if (!string.Equals(proposal.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Proposal not found in the routed project" });
        if (!IsAdmin &&
            !await _hierarchyAuthorization.IsProjectMemberAsync(ActorId, projectId, ct))
            return NotAuthorized("Only members of this project can vote on it");

        var credential = await _membershipCredentialService.GetByProjectAndUserAsync(
            projectId,
            ActorId,
            ct);
        if (!IsAdmin &&
            (!credential.IsSuccess ||
             !string.Equals(credential.Value!.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase)))
            return NotAuthorized("You can vote once a project organiser confirms your membership");

        // The voter is the authenticated actor and the weight is the service's, never the body's.
        var result = await _governanceService.CastVoteAsync(
            proposalId,
            dto with { VoterId = ActorId, Weight = null },
            ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : ToActionResult(result);
    }

    // ===== PROJECT INVITATIONS =====
    [HttpGet("{projectId}/invitations")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetInvitations(string projectId, CancellationToken ct)
    {
        if (!await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _invitationService.GetByProjectIdAsync(projectId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/invitations")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> CreateInvitation(string projectId, [FromBody] CreateProjectInvitationDto dto, CancellationToken ct)
    {
        if (!await CanManageProjectAsync(projectId, ct))
            return Forbid();
        if (!Enum.TryParse<ProjectRole>(dto.Role, ignoreCase: false, out var invitedRole) ||
            !Enum.IsDefined(invitedRole))
            return BadRequest(new { error = $"'{dto.Role}' is not a project role." });

        var project = await _projectService.GetByIdAsync(projectId, ct);
        if (!project.IsSuccess)
            return ToActionResult(project);
        var standing = await ActorStandingAsync(project.Value!, ct);
        if (ProjectMemberRolePolicy.RefuseRoleOffer(IsAdmin, standing, invitedRole) is { } refusal)
            return MemberAuthorityRefused(refusal);

        var dtoWithProject = dto with { ProjectId = projectId, InvitedById = ActorId, Role = invitedRole.ToString() };
        var result = await _invitationService.CreateAsync(dtoWithProject, ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetInvitationById), new { projectId, invitationId = result.Value!.Id }, result.Value)
            : ToActionResult(result);
    }

    [HttpGet("{projectId}/invitations/{invitationId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetInvitationById(string projectId, string invitationId, CancellationToken ct)
    {
        var result = await _invitationService.GetByIdAsync(invitationId, ct);
        if (!result.IsSuccess)
            return ToActionResult(result);
        if (!string.Equals(result.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Invitation not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(result.Value.InvitedUserId, ActorId, StringComparison.Ordinal) &&
            !string.Equals(result.Value.InvitedById, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        return ToActionResult(result);
    }

    [HttpPost("{projectId}/invitations/{invitationId}/accept")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> AcceptInvitation(string projectId, string invitationId, CancellationToken ct)
    {
        var invitation = await _invitationService.GetByIdAsync(invitationId, ct);
        if (!invitation.IsSuccess)
            return ToActionResult(invitation);
        if (!string.Equals(invitation.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Invitation not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(invitation.Value.InvitedUserId, ActorId, StringComparison.Ordinal))
            return Forbid();

        var result = await _invitationService.AcceptAsync(invitationId, ct);
        return ToActionResult(result);
    }

    [HttpPost("{projectId}/invitations/{invitationId}/reject")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> RejectInvitation(string projectId, string invitationId, CancellationToken ct)
    {
        var invitation = await _invitationService.GetByIdAsync(invitationId, ct);
        if (!invitation.IsSuccess)
            return ToActionResult(invitation);
        if (!string.Equals(invitation.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Invitation not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(invitation.Value.InvitedUserId, ActorId, StringComparison.Ordinal))
            return Forbid();

        var result = await _invitationService.RejectAsync(invitationId, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{projectId}/invitations/{invitationId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> DeleteInvitation(string projectId, string invitationId, CancellationToken ct)
    {
        var invitation = await _invitationService.GetByIdAsync(invitationId, ct);
        if (!invitation.IsSuccess)
            return ToActionResult(invitation);
        if (!string.Equals(invitation.Value!.ProjectId, projectId, StringComparison.Ordinal))
            return NotFound(new { error = "Invitation not found in the routed project" });
        if (!IsAdmin &&
            !string.Equals(invitation.Value.InvitedById, ActorId, StringComparison.Ordinal) &&
            !await CanManageProjectAsync(projectId, ct))
            return Forbid();

        var result = await _invitationService.DeleteAsync(invitationId, ct);
        return result.IsSuccess ? NoContent() : ToActionResult(result);
    }

    // ===== USER INVITATIONS (cross-project) =====
    [HttpGet("/api/project-invitations/user/{userId}")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetUserInvitations(string userId, CancellationToken ct)
    {
        if (!IsAdmin && !string.Equals(userId, ActorId, StringComparison.Ordinal))
            return Forbid();

        var result = await _invitationService.GetByUserIdAsync(userId, ct);
        return ToActionResult(result);
    }

    /// <summary>A refusal the reader can act on: 403 with the reason in the body, rather than an empty Forbid.</summary>
    private IActionResult NotAuthorized(string reason)
        => StatusCode(StatusCodes.Status403Forbidden, new { error = reason });

    private IActionResult ToActionResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
            return Ok(result.Value);

        return result.Type switch
        {
            ResultType.NotFound => NotFound(new { error = result.Error }),
            ResultType.ValidationError => BadRequest(new { error = result.Error }),
            ResultType.Unauthorized => Unauthorized(new { error = result.Error }),
            ResultType.Forbidden => NotAuthorized(result.Error ?? "Not permitted"),
            _ => BadRequest(new { error = result.Error })
        };
    }
}

public record UpdateCommentRequest
{
    public required string Content { get; init; }
}
