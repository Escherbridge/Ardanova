namespace ArdaNova.Application.Services.Implementations;

using System.Text.Json;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Geo;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using MapsterMapper;

public class OpportunityService : IOpportunityService
{
    private const string RoleCompensationPrefix = "ardanova-role:v1:";
    private readonly IRepository<Opportunity> _repository;
    private readonly IRepository<OpportunityApplication> _applicationRepository;
    private readonly IRepository<OpportunityUpdate> _updateRepository;
    private readonly IRepository<OpportunityComment> _commentRepository;
    private readonly IRepository<User> _userRepository;
    private readonly IRepository<Guild> _guildRepository;
    private readonly IRepository<Project> _projectRepository;
    private readonly IRepository<ProjectTask> _taskRepository;
    private readonly IRepository<ProjectMember> _memberRepository;
    private readonly IRepository<OpportunitySkill>? _opportunitySkills;
    private readonly ISkillService? _skills;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly PlaceCatalog? _places;

    public OpportunityService(
        IRepository<Opportunity> repository,
        IRepository<OpportunityApplication> applicationRepository,
        IRepository<OpportunityUpdate> updateRepository,
        IRepository<OpportunityComment> commentRepository,
        IRepository<User> userRepository,
        IRepository<Guild> guildRepository,
        IRepository<Project> projectRepository,
        IRepository<ProjectTask> taskRepository,
        IRepository<ProjectMember> memberRepository,
        IUnitOfWork unitOfWork,
        IMapper mapper,
        IRepository<OpportunitySkill>? opportunitySkills = null,
        ISkillService? skills = null,
        PlaceCatalog? places = null)
    {
        _places = places;
        _repository = repository;
        _applicationRepository = applicationRepository;
        _updateRepository = updateRepository;
        _commentRepository = commentRepository;
        _userRepository = userRepository;
        _guildRepository = guildRepository;
        _projectRepository = projectRepository;
        _taskRepository = taskRepository;
        _memberRepository = memberRepository;
        _opportunitySkills = opportunitySkills;
        _skills = skills;
        _unitOfWork = unitOfWork;
        _mapper = mapper;
    }

    /// <summary>Why a review was refused: the application already has an outcome.</summary>
    public const string ApplicationNoLongerPending = "Only a pending application can be reviewed.";

    /// <summary>Why a review was refused: withdrawing belongs to the applicant, and PENDING is not a decision.</summary>
    public const string ReviewerMayOnlyAcceptOrReject =
        "A reviewer can accept or reject an application; only the applicant can withdraw it.";

    /// <summary>Why an apply or accept was refused: the applicant already holds the offered rank, or a higher one, on this project.</summary>
    public const string ApplicantAlreadyHoldsRole =
        "The applicant already holds this role, or a higher one, on this project.";

    /// <summary>Refuses a project-role hire the applicant would gain nothing from; see Services/Implementations/AGENTS.md §Hiring an existing member.</summary>
    private async Task<string?> RefuseHireOfHeldRankAsync(Opportunity opportunity, string applicantId, CancellationToken ct)
    {
        if (opportunity.projectId is not { } projectId)
            return null;

        var project = await _projectRepository.GetByIdAsync(projectId, ct);
        var membership = await _memberRepository.FindOneAsync(
            member => member.projectId == projectId && member.userId == applicantId, ct);
        var held = ProjectMemberRolePolicy.EffectiveRole(applicantId, project?.createdById ?? string.Empty, membership?.role);
        return held is { } heldRole &&
               ProjectMemberRolePolicy.Rank(heldRole) >= ProjectMemberRolePolicy.Rank(ProjectMemberRolePolicy.SeatedRole(opportunity.projectRole))
            ? ApplicantAlreadyHoldsRole
            : null;
    }

    /// <summary>Hiring finishes here: an accepted project-role applicant is seated, or promoted to the offered role, in the same save.</summary>
    private async Task SeatAcceptedApplicantAsync(Opportunity opportunity, OpportunityApplication application, CancellationToken ct)
    {
        if (opportunity.projectId is not { } projectId)
            return;

        var seatedRole = ProjectMemberRolePolicy.SeatedRole(opportunity.projectRole);
        var existing = await _memberRepository.FindOneAsync(
            member => member.projectId == projectId && member.userId == application.applicantId, ct);
        if (existing is not null)
        {
            // RefuseHireOfHeldRankAsync ran first, so an existing row here always ranks below the offer.
            existing.role = seatedRole;
            await _memberRepository.UpdateAsync(existing, ct);
            return;
        }

        await _memberRepository.AddAsync(new ProjectMember
        {
            id = Guid.NewGuid().ToString(),
            projectId = projectId,
            userId = application.applicantId,
            role = seatedRole,
            shareBalance = 0,
            votingPower = 0,
            joinedAt = DateTime.UtcNow,
            invitedById = opportunity.posterId
        }, ct);
    }

    public async Task<string?> RefuseRoleOfferAsync(
        ProjectViewer actor,
        string projectId,
        ProjectRole? offeredRole,
        CancellationToken ct = default)
    {
        if (actor.IsAdmin || string.IsNullOrEmpty(actor.UserId))
            return ProjectMemberRolePolicy.RefuseRoleOffer(actor.IsAdmin, null, offeredRole);

        var project = await _projectRepository.GetByIdAsync(projectId, ct);
        if (project is null)
            return ProjectMemberRolePolicy.RefuseRoleOffer(false, null, offeredRole);

        var actorId = actor.UserId;
        var membership = await _memberRepository.FindOneAsync(
            member => member.projectId == projectId && member.userId == actorId, ct);
        var standing = ProjectMemberRolePolicy.EffectiveRole(actorId, project.createdById, membership?.role);
        return ProjectMemberRolePolicy.RefuseRoleOffer(false, standing, offeredRole);
    }

    /// <summary>Opportunities this viewer may see; see Services/Implementations/AGENTS.md section Opportunity visibility.</summary>
    private IQueryable<Opportunity> VisibleOpportunities(ProjectViewer viewer)
    {
        if (viewer.IsAdmin)
            return _repository.Query();

        var visibleProjectIds = _projectRepository.Query()
            .Where(ProjectQueryFilters.VisibleTo(viewer))
            .Select(project => project.id);
        var viewerId = viewer.UserId;
        if (string.IsNullOrEmpty(viewerId))
        {
            return _repository.Query().Where(o =>
                o.status != OpportunityStatus.DRAFT &&
                (o.projectId == null || visibleProjectIds.Contains(o.projectId)));
        }

        var teamProjectIds = _projectRepository.Query()
            .Where(project => project.createdById == viewerId ||
                              project.ProjectMembers.Any(member => member.userId == viewerId))
            .Select(project => project.id);
        return _repository.Query().Where(o =>
            (o.projectId == null || visibleProjectIds.Contains(o.projectId)) &&
            (o.status != OpportunityStatus.DRAFT ||
             o.posterId == viewerId ||
             (o.projectId != null && teamProjectIds.Contains(o.projectId))));
    }

    private static string GenerateSlug(string title)
    {
        return title.ToLowerInvariant()
            .Replace(" ", "-")
            .Replace("--", "-")
            + "-" + Guid.NewGuid().ToString("N")[..8];
    }

    public async Task<Result<OpportunityDto>> GetByIdAsync(string id, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(id, ct);
        if (opportunity is null)
            return Result<OpportunityDto>.NotFound($"Opportunity with id {id} not found");

        var dto = await EnrichOpportunityDtoAsync(opportunity, ct);
        return Result<OpportunityDto>.Success(dto);
    }

    public async Task<Result<OpportunityDto>> GetVisibleByIdAsync(ProjectViewer viewer, string id, CancellationToken ct = default)
    {
        var opportunity = VisibleOpportunities(viewer).FirstOrDefault(o => o.id == id);
        if (opportunity is null)
            return Result<OpportunityDto>.NotFound($"Opportunity with id {id} not found");

        var dto = await EnrichOpportunityDtoAsync(opportunity, ct);
        return Result<OpportunityDto>.Success(dto);
    }

    public async Task<Result<OpportunityDto>> GetBySlugAsync(ProjectViewer viewer, string slug, CancellationToken ct = default)
    {
        var opportunity = VisibleOpportunities(viewer).FirstOrDefault(o => o.slug == slug);
        if (opportunity is null)
            return Result<OpportunityDto>.NotFound($"Opportunity with slug {slug} not found");

        var dto = await EnrichOpportunityDtoAsync(opportunity, ct);
        return Result<OpportunityDto>.Success(dto);
    }

    public async Task<Result<IReadOnlyList<OpportunityDto>>> GetAllAsync(ProjectViewer viewer, CancellationToken ct = default)
    {
        var opportunities = VisibleOpportunities(viewer).ToList();
        var dtos = await EnrichOpportunityDtosAsync(opportunities, ct);
        return Result<IReadOnlyList<OpportunityDto>>.Success(dtos);
    }

    public async Task<Result<PagedResult<OpportunityDto>>> GetPagedAsync(ProjectViewer viewer, int page, int pageSize, CancellationToken ct = default)
    {
        var query = VisibleOpportunities(viewer).OrderByDescending(o => o.createdAt);
        var totalCount = query.Count();
        var items = query.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var dtos = await EnrichOpportunityDtosAsync(items, ct);
        return Result<PagedResult<OpportunityDto>>.Success(new PagedResult<OpportunityDto>(dtos.ToList(), totalCount, page, pageSize));
    }

    public async Task<Result<PagedResult<OpportunityDto>>> SearchAsync(
        ProjectViewer viewer,
        string? searchTerm,
        OpportunityType? type,
        OpportunityStatus? status,
        ExperienceLevel? experienceLevel,
        string? skills,
        string? sourceType,
        int page,
        int pageSize,
        string? skillSlug = null,
        CancellationToken ct = default,
        GeoQuery? near = null,
        WorkMode? workMode = null)
    {
        var query = VisibleOpportunities(viewer);

        if (near is not null && _places is not null)
        {
            var geo = await _places.ResolveAsync(near with { WorkMode = workMode ?? near.WorkMode }, ct);
            if (!geo.IsSuccess)
                return Result<PagedResult<OpportunityDto>>.ValidationError(geo.Error!);
            query = query.Where(geo.Value!.Where<Opportunity>(o => o.placeId, o => o.workMode));
        }
        else if (workMode.HasValue)
            query = query.Where(o => o.workMode == workMode.Value);

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.ToLower();
            query = query.Where(o => o.title.ToLower().Contains(term) ||
                o.description.ToLower().Contains(term));
        }

        if (type.HasValue)
            query = query.Where(o => o.type == type.Value);

        if (status.HasValue)
            query = query.Where(o => o.status == status.Value);

        if (experienceLevel.HasValue)
            query = query.Where(o => o.experienceLevel == experienceLevel.Value);

        if (!string.IsNullOrWhiteSpace(skills))
        {
            var skillTerm = skills.ToLower();
            query = query.Where(o => o.skills != null && o.skills.ToLower().Contains(skillTerm));
        }

        if (!string.IsNullOrWhiteSpace(skillSlug) && _skills is not null)
        {
            // A specialty or category also finds the skills beneath it; see Services/Implementations/AGENTS.md section Skills.
            var skillIds = await _skills.ExpandToIdsAsync([skillSlug], ct);
            query = query.Where(o => o.OpportunitySkills.Any(link => skillIds.Contains(link.skillNodeId)));
        }

        if (!string.IsNullOrWhiteSpace(sourceType))
        {
            var sourceTypeLower = sourceType.ToLower();
            query = sourceTypeLower switch
            {
                "guild" => query.Where(o => o.guildId != null),
                "project" => query.Where(o => o.projectId != null),
                _ => query
            };
        }

        query = query.OrderByDescending(o => o.createdAt);

        var totalCount = query.Count();
        var items = query.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var dtos = await EnrichOpportunityDtosAsync(items, ct);

        return Result<PagedResult<OpportunityDto>>.Success(new PagedResult<OpportunityDto>(dtos.ToList(), totalCount, page, pageSize));
    }

    public async Task<Result<IReadOnlyList<OpportunityDto>>> GetByPosterIdAsync(ProjectViewer viewer, string posterId, CancellationToken ct = default)
    {
        var opportunities = VisibleOpportunities(viewer).Where(o => o.posterId == posterId).ToList();
        var dtos = await EnrichOpportunityDtosAsync(opportunities, ct);
        return Result<IReadOnlyList<OpportunityDto>>.Success(dtos);
    }

    public async Task<Result<IReadOnlyList<OpportunityDto>>> GetByGuildIdAsync(ProjectViewer viewer, string guildId, CancellationToken ct = default)
    {
        var opportunities = VisibleOpportunities(viewer).Where(o => o.guildId == guildId).ToList();
        var dtos = await EnrichOpportunityDtosAsync(opportunities, ct);
        return Result<IReadOnlyList<OpportunityDto>>.Success(dtos);
    }

    public async Task<Result<IReadOnlyList<OpportunityDto>>> GetByProjectIdAsync(ProjectViewer viewer, string projectId, CancellationToken ct = default)
    {
        var opportunities = VisibleOpportunities(viewer).Where(o => o.projectId == projectId).ToList();
        var dtos = await EnrichOpportunityDtosAsync(opportunities, ct);
        return Result<IReadOnlyList<OpportunityDto>>.Success(dtos);
    }

    public async Task<Result<OpportunityDto>> CreateAsync(CreateOpportunityDto dto, CancellationToken ct = default)
    {
        if (dto.EquityPercent is < 0 or > 100)
            return Result<OpportunityDto>.ValidationError("Equity percent must be between 0 and 100.");

        var isTeamPosition = !string.IsNullOrEmpty(dto.ProjectId) && dto.Origin == OpportunityOrigin.TEAM_POSITION;
        var where = await ChoosePlaceAsync(dto.Place, dto.WorkMode, null, WorkMode.REMOTE, ct);
        if (!where.IsSuccess)
            return Result<OpportunityDto>.ValidationError(where.Error!);
        var opportunity = new Opportunity
        {
            id = Guid.NewGuid().ToString(),
            title = dto.Title,
            slug = GenerateSlug(dto.Title),
            description = dto.Description,
            type = isTeamPosition && dto.Type == OpportunityType.GUILD_POSITION ? OpportunityType.PROJECT_ROLE : dto.Type,
            status = dto.IsOpenForApplications ? OpportunityStatus.OPEN : OpportunityStatus.DRAFT,
            experienceLevel = dto.ExperienceLevel,
            requirements = dto.Requirements,
            skills = dto.Skills,
            benefits = dto.Benefits,
            location = dto.Location,
            // A caller that names a mode or a place decides remoteness through it; older callers keep sending IsRemote.
            isRemote = dto.WorkMode.HasValue || dto.Place is not null ? where.Value!.Mode == WorkMode.REMOTE : dto.IsRemote,
            workMode = where.Value!.Mode,
            placeId = where.Value.PlaceId,
            compensation = dto.Compensation,
            compensationDetails = EncodeCompensationDetails(dto.CompensationDetails, dto.EquityPercent),
            deadline = dto.Deadline,
            maxApplications = dto.MaxApplications,
            applicationsCount = 0,
            coverImage = dto.CoverImage,
            posterId = dto.PosterId,
            guildId = dto.GuildId,
            projectId = dto.ProjectId,
            taskId = dto.TaskId,
            origin = dto.Origin,
            // A team position always names the seat it fills; unnamed means the CONTRIBUTOR seat it would get anyway.
            projectRole = isTeamPosition ? ProjectMemberRolePolicy.SeatedRole(dto.ProjectRole) : dto.ProjectRole,
            createdAt = DateTime.UtcNow,
            updatedAt = DateTime.UtcNow
        };

        var skillError = await AttachRequiredSkillsAsync(opportunity, dto.PosterId, dto.SkillSlugs, dto.Skills, replace: false, ct);
        if (skillError is not null)
            return Result<OpportunityDto>.ValidationError(skillError);

        await _repository.AddAsync(opportunity, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        var resultDto = await EnrichOpportunityDtoAsync(opportunity, ct);
        return Result<OpportunityDto>.Success(resultDto);
    }

    /// <summary>
    /// Links the skills this opportunity asks for. Picked slugs win; free-text labels (older callers) become nodes too.
    /// Writes <c>skills</c> as the labels so text readers still work. Returns a refusal message, or null.
    /// </summary>
    private async Task<string?> AttachRequiredSkillsAsync(
        Opportunity opportunity, string actorUserId, IReadOnlyList<string>? slugs, string? labelsCsv, bool replace, CancellationToken ct)
    {
        // Built without the skill tree (older unit tests): the text column is all there is.
        if (_skills is null || _opportunitySkills is null)
            return null;

        var labels = (labelsCsv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (slugs is null && labels.Length == 0 && !(replace && labelsCsv is not null))
            return null;

        var wanted = slugs is not null
            ? slugs.Select(slug => (Slug: (string?)slug, Label: (string?)null)).ToList()
            : labels.Select(label => (Slug: (string?)null, Label: (string?)label)).ToList();
        if (wanted.Count > SkillService.MaxRequestedSkills)
            return $"Ask for at most {SkillService.MaxRequestedSkills} skills.";

        var nodes = new List<SkillNode>();
        foreach (var (slug, label) in wanted)
        {
            var resolved = await _skills.ResolveAsync(actorUserId, slug, label, ct);
            if (!resolved.IsSuccess)
                return resolved.Error ?? "Unknown skill.";
            if (nodes.All(node => node.id != resolved.Value!.id))
                nodes.Add(resolved.Value!);
        }

        if (replace)
        {
            var stale = await _opportunitySkills.FindAsync(link => link.opportunityId == opportunity.id, ct);
            if (stale.Count > 0)
                await _opportunitySkills.DeleteRangeAsync(stale, ct);
        }

        await _opportunitySkills.AddRangeAsync(nodes.Select(node => new OpportunitySkill
        {
            id = Guid.NewGuid().ToString(),
            opportunityId = opportunity.id,
            skillNodeId = node.id,
            createdAt = DateTime.UtcNow,
        }), ct);
        opportunity.skills = string.Join(",", nodes.Select(node => node.label));
        return null;
    }

    public async Task<Result<OpportunityDto>> UpdateAsync(string id, UpdateOpportunityDto dto, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(id, ct);
        if (opportunity is null)
            return Result<OpportunityDto>.NotFound($"Opportunity with id {id} not found");

        if (dto.Title is not null) opportunity.title = dto.Title;
        if (dto.Description is not null) opportunity.description = dto.Description;
        if (dto.Type.HasValue) opportunity.type = dto.Type.Value;
        if (dto.Status.HasValue) opportunity.status = dto.Status.Value;
        if (dto.ExperienceLevel.HasValue) opportunity.experienceLevel = dto.ExperienceLevel.Value;
        if (dto.Requirements is not null) opportunity.requirements = dto.Requirements;
        if (dto.Skills is not null) opportunity.skills = dto.Skills;
        if (dto.SkillSlugs is not null || dto.Skills is not null)
        {
            var skillError = await AttachRequiredSkillsAsync(opportunity, dto.EditorId ?? opportunity.posterId, dto.SkillSlugs, dto.Skills, replace: true, ct);
            if (skillError is not null)
                return Result<OpportunityDto>.ValidationError(skillError);
        }
        if (dto.Benefits is not null) opportunity.benefits = dto.Benefits;
        if (dto.Location is not null) opportunity.location = dto.Location;
        if (dto.IsRemote.HasValue) opportunity.isRemote = dto.IsRemote.Value;
        if (dto.Place is not null || dto.WorkMode.HasValue)
        {
            var where = await ChoosePlaceAsync(dto.Place, dto.WorkMode, opportunity.placeId, opportunity.workMode, ct);
            if (!where.IsSuccess)
                return Result<OpportunityDto>.ValidationError(where.Error!);
            opportunity.workMode = where.Value!.Mode;
            opportunity.placeId = where.Value.PlaceId;
            opportunity.isRemote = where.Value.Mode == WorkMode.REMOTE;
        }
        if (dto.Compensation.HasValue) opportunity.compensation = dto.Compensation;
        if (dto.CompensationDetails is not null)
        {
            var existingCompensation = DecodeCompensationDetails(opportunity.compensationDetails);
            opportunity.compensationDetails = EncodeCompensationDetails(
                dto.CompensationDetails,
                existingCompensation.EquityPercent);
        }
        if (dto.Deadline.HasValue) opportunity.deadline = dto.Deadline;
        if (dto.MaxApplications.HasValue) opportunity.maxApplications = dto.MaxApplications;
        if (dto.CoverImage is not null) opportunity.coverImage = dto.CoverImage;
        if (dto.ProjectRole.HasValue) opportunity.projectRole = dto.ProjectRole.Value;
        opportunity.updatedAt = DateTime.UtcNow;

        await _repository.UpdateAsync(opportunity, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        var resultDto = await EnrichOpportunityDtoAsync(opportunity, ct);
        return Result<OpportunityDto>.Success(resultDto);
    }

    public async Task<Result<OpportunityDto>> CloseAsync(string id, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(id, ct);
        if (opportunity is null)
            return Result<OpportunityDto>.NotFound($"Opportunity with id {id} not found");

        opportunity.status = OpportunityStatus.CLOSED;
        opportunity.closedAt = DateTime.UtcNow;
        opportunity.updatedAt = DateTime.UtcNow;

        await _repository.UpdateAsync(opportunity, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        var resultDto = await EnrichOpportunityDtoAsync(opportunity, ct);
        return Result<OpportunityDto>.Success(resultDto);
    }

    public async Task<Result<bool>> DeleteAsync(string id, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(id, ct);
        if (opportunity is null)
            return Result<bool>.NotFound($"Opportunity with id {id} not found");

        await _repository.DeleteAsync(opportunity, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    public async Task<Result<OpportunityApplicationDto>> ApplyAsync(string opportunityId, ApplyToOpportunityDto dto, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(opportunityId, ct);
        if (opportunity is null)
            return Result<OpportunityApplicationDto>.NotFound($"Opportunity with id {opportunityId} not found");

        if (opportunity.status != OpportunityStatus.OPEN)
            return Result<OpportunityApplicationDto>.ValidationError("Opportunity is not open for applications");

        var existingApplication = await _applicationRepository.FindOneAsync(
            a => a.opportunityId == opportunityId && a.applicantId == dto.ApplicantId, ct);
        if (existingApplication is not null)
            return Result<OpportunityApplicationDto>.ValidationError("User has already applied to this opportunity");

        if (await RefuseHireOfHeldRankAsync(opportunity, dto.ApplicantId, ct) is { } heldOnApply)
            return Result<OpportunityApplicationDto>.ValidationError(heldOnApply);

        if (opportunity.maxApplications.HasValue && opportunity.applicationsCount >= opportunity.maxApplications.Value)
            return Result<OpportunityApplicationDto>.ValidationError("Opportunity has reached maximum applications");

        var application = new OpportunityApplication
        {
            id = Guid.NewGuid().ToString(),
            opportunityId = opportunityId,
            applicantId = dto.ApplicantId,
            coverLetter = dto.CoverLetter,
            portfolio = dto.Portfolio,
            additionalInfo = dto.AdditionalInfo,
            status = ApplicationStatus.PENDING,
            appliedAt = DateTime.UtcNow
        };

        await _applicationRepository.AddAsync(application, ct);

        opportunity.applicationsCount++;
        await _repository.UpdateAsync(opportunity, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        var applicationDto = _mapper.Map<OpportunityApplicationDto>(application);
        var applicant = await _userRepository.GetByIdAsync(dto.ApplicantId, ct);
        if (applicant is not null)
            applicationDto = applicationDto with { Applicant = _mapper.Map<OpportunityApplicationApplicantDto>(applicant) };

        return Result<OpportunityApplicationDto>.Success(applicationDto);
    }

    public async Task<Result<OpportunityApplicationDto>> GetApplicationByIdAsync(
        string applicationId,
        CancellationToken ct = default)
    {
        var application = await _applicationRepository.GetByIdAsync(applicationId, ct);
        if (application is null)
            return Result<OpportunityApplicationDto>.NotFound($"Application with id {applicationId} not found");

        var dto = _mapper.Map<OpportunityApplicationDto>(application);
        var applicant = await _userRepository.GetByIdAsync(application.applicantId, ct);
        if (applicant is not null)
            dto = dto with { Applicant = _mapper.Map<OpportunityApplicationApplicantDto>(applicant) };

        return Result<OpportunityApplicationDto>.Success(dto);
    }

    public async Task<Result<IReadOnlyList<OpportunityApplicationDto>>> GetApplicationsAsync(string opportunityId, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(opportunityId, ct);
        if (opportunity is null)
            return Result<IReadOnlyList<OpportunityApplicationDto>>.NotFound($"Opportunity with id {opportunityId} not found");

        var applications = await _applicationRepository.FindAsync(a => a.opportunityId == opportunityId, ct);
        var dtos = new List<OpportunityApplicationDto>();

        foreach (var application in applications)
        {
            var dto = _mapper.Map<OpportunityApplicationDto>(application);
            var applicant = await _userRepository.GetByIdAsync(application.applicantId, ct);
            if (applicant is not null)
                dto = dto with { Applicant = _mapper.Map<OpportunityApplicationApplicantDto>(applicant) };
            dtos.Add(dto);
        }

        return Result<IReadOnlyList<OpportunityApplicationDto>>.Success(dtos);
    }

    public async Task<Result<OpportunityApplicationDto>> UpdateApplicationStatusAsync(string applicationId, UpdateApplicationStatusDto dto, CancellationToken ct = default)
    {
        var application = await _applicationRepository.GetByIdAsync(applicationId, ct);
        if (application is null)
            return Result<OpportunityApplicationDto>.NotFound($"Application with id {applicationId} not found");

        if (application.status != ApplicationStatus.PENDING)
            return Result<OpportunityApplicationDto>.ValidationError(ApplicationNoLongerPending);
        if (dto.Status is not (ApplicationStatus.ACCEPTED or ApplicationStatus.REJECTED))
            return Result<OpportunityApplicationDto>.ValidationError(ReviewerMayOnlyAcceptOrReject);

        var opportunity = await _repository.GetByIdAsync(application.opportunityId, ct);
        // Decided before the application is touched: ACCEPTED must always mean the role was seated.
        if (dto.Status == ApplicationStatus.ACCEPTED && opportunity is not null &&
            await RefuseHireOfHeldRankAsync(opportunity, application.applicantId, ct) is { } heldOnAccept)
            return Result<OpportunityApplicationDto>.ValidationError(heldOnAccept);

        application.status = dto.Status;
        application.reviewNotes = dto.ReviewNotes;
        application.reviewedAt = DateTime.UtcNow;

        await _applicationRepository.UpdateAsync(application, ct);
        if (dto.Status == ApplicationStatus.ACCEPTED && opportunity is not null)
            await SeatAcceptedApplicantAsync(opportunity, application, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        var applicationDto = _mapper.Map<OpportunityApplicationDto>(application);
        var applicant = await _userRepository.GetByIdAsync(application.applicantId, ct);
        if (applicant is not null)
            applicationDto = applicationDto with { Applicant = _mapper.Map<OpportunityApplicationApplicantDto>(applicant) };

        return Result<OpportunityApplicationDto>.Success(applicationDto);
    }

    // ===== Updates =====

    public async Task<Result<OpportunityUpdateDto>> GetUpdateByIdAsync(
        string updateId,
        CancellationToken ct = default)
    {
        var update = await _updateRepository.GetByIdAsync(updateId, ct);
        if (update is null)
            return Result<OpportunityUpdateDto>.NotFound($"Opportunity update with id {updateId} not found");

        var dto = _mapper.Map<OpportunityUpdateDto>(update);
        var user = await _userRepository.GetByIdAsync(update.userId, ct);
        if (user is not null)
            dto = dto with { User = _mapper.Map<OpportunityUpdateAuthorDto>(user) };

        return Result<OpportunityUpdateDto>.Success(dto);
    }

    public async Task<Result<IReadOnlyList<OpportunityUpdateDto>>> GetUpdatesAsync(string opportunityId, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(opportunityId, ct);
        if (opportunity is null)
            return Result<IReadOnlyList<OpportunityUpdateDto>>.NotFound($"Opportunity with id {opportunityId} not found");

        var updates = await _updateRepository.FindAsync(u => u.opportunityId == opportunityId, ct);
        var dtos = new List<OpportunityUpdateDto>();

        foreach (var update in updates.OrderByDescending(u => u.createdAt))
        {
            var dto = _mapper.Map<OpportunityUpdateDto>(update);
            var user = await _userRepository.GetByIdAsync(update.userId, ct);
            if (user is not null)
                dto = dto with { User = _mapper.Map<OpportunityUpdateAuthorDto>(user) };
            dtos.Add(dto);
        }

        return Result<IReadOnlyList<OpportunityUpdateDto>>.Success(dtos);
    }

    public async Task<Result<OpportunityUpdateDto>> CreateUpdateAsync(CreateOpportunityUpdateDto dto, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(dto.OpportunityId, ct);
        if (opportunity is null)
            return Result<OpportunityUpdateDto>.NotFound($"Opportunity with id {dto.OpportunityId} not found");

        var update = new OpportunityUpdate
        {
            id = Guid.NewGuid().ToString(),
            opportunityId = dto.OpportunityId,
            userId = dto.UserId,
            title = dto.Title,
            content = dto.Content,
            images = dto.Images,
            createdAt = DateTime.UtcNow
        };

        await _updateRepository.AddAsync(update, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        var resultDto = _mapper.Map<OpportunityUpdateDto>(update);
        var user = await _userRepository.GetByIdAsync(dto.UserId, ct);
        if (user is not null)
            resultDto = resultDto with { User = _mapper.Map<OpportunityUpdateAuthorDto>(user) };

        return Result<OpportunityUpdateDto>.Success(resultDto);
    }

    public async Task<Result<bool>> DeleteUpdateAsync(string updateId, CancellationToken ct = default)
    {
        var update = await _updateRepository.GetByIdAsync(updateId, ct);
        if (update is null)
            return Result<bool>.NotFound($"Update with id {updateId} not found");

        await _updateRepository.DeleteAsync(update, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    // ===== Comments =====

    public async Task<Result<OpportunityCommentDto>> GetCommentByIdAsync(
        string commentId,
        CancellationToken ct = default)
    {
        var comment = await _commentRepository.GetByIdAsync(commentId, ct);
        if (comment is null)
            return Result<OpportunityCommentDto>.NotFound($"Opportunity comment with id {commentId} not found");

        var dto = _mapper.Map<OpportunityCommentDto>(comment);
        var user = await _userRepository.GetByIdAsync(comment.userId, ct);
        if (user is not null)
            dto = dto with { Author = _mapper.Map<OpportunityCommentAuthorDto>(user) };

        return Result<OpportunityCommentDto>.Success(dto);
    }

    public async Task<Result<IReadOnlyList<OpportunityCommentDto>>> GetCommentsAsync(string opportunityId, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(opportunityId, ct);
        if (opportunity is null)
            return Result<IReadOnlyList<OpportunityCommentDto>>.NotFound($"Opportunity with id {opportunityId} not found");

        var comments = await _commentRepository.FindAsync(c => c.opportunityId == opportunityId, ct);
        var dtos = new List<OpportunityCommentDto>();

        foreach (var comment in comments.OrderBy(c => c.createdAt))
        {
            var dto = _mapper.Map<OpportunityCommentDto>(comment);
            var user = await _userRepository.GetByIdAsync(comment.userId, ct);
            if (user is not null)
                dto = dto with { Author = _mapper.Map<OpportunityCommentAuthorDto>(user) };
            dtos.Add(dto);
        }

        return Result<IReadOnlyList<OpportunityCommentDto>>.Success(dtos);
    }

    public async Task<Result<OpportunityCommentDto>> AddCommentAsync(CreateOpportunityCommentDto dto, CancellationToken ct = default)
    {
        var opportunity = await _repository.GetByIdAsync(dto.OpportunityId, ct);
        if (opportunity is null)
            return Result<OpportunityCommentDto>.NotFound($"Opportunity with id {dto.OpportunityId} not found");

        var comment = new OpportunityComment
        {
            id = Guid.NewGuid().ToString(),
            opportunityId = dto.OpportunityId,
            userId = dto.UserId,
            content = dto.Content,
            parentId = dto.ParentId,
            createdAt = DateTime.UtcNow,
            updatedAt = DateTime.UtcNow
        };

        await _commentRepository.AddAsync(comment, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        var resultDto = _mapper.Map<OpportunityCommentDto>(comment);
        var user = await _userRepository.GetByIdAsync(dto.UserId, ct);
        if (user is not null)
            resultDto = resultDto with { Author = _mapper.Map<OpportunityCommentAuthorDto>(user) };

        return Result<OpportunityCommentDto>.Success(resultDto);
    }

    public async Task<Result<bool>> DeleteCommentAsync(string commentId, CancellationToken ct = default)
    {
        var comment = await _commentRepository.GetByIdAsync(commentId, ct);
        if (comment is null)
            return Result<bool>.NotFound($"Comment with id {commentId} not found");

        await _commentRepository.DeleteAsync(comment, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }

    /// <summary>Resolves the requested place and mode; without a place catalog (tests that build the service by hand) the mode is taken as given and no place is stored.</summary>
    private async Task<Result<PlaceChoice>> ChoosePlaceAsync(
        PlaceInput? place, WorkMode? requested, string? currentPlaceId, WorkMode currentMode, CancellationToken ct)
        => _places is null
            ? Result<PlaceChoice>.Success(new PlaceChoice(currentPlaceId, requested ?? currentMode))
            : await _places.ChooseAsync(place, requested, currentPlaceId, currentMode, ct);

    private async Task<OpportunityDto> EnrichOpportunityDtoAsync(Opportunity opportunity, CancellationToken ct)
    {
        var dto = _mapper.Map<OpportunityDto>(opportunity);
        var compensation = DecodeCompensationDetails(opportunity.compensationDetails);
        dto = dto with
        {
            CompensationDetails = compensation.Details,
            EquityPercent = compensation.EquityPercent,
            IsOpenForApplications = opportunity.status == OpportunityStatus.OPEN,
            Place = _places is null ? null : await _places.GetAsync(opportunity.placeId, ct),
        };

        var poster = await _userRepository.GetByIdAsync(opportunity.posterId, ct);
        if (poster is not null)
            dto = dto with { Poster = _mapper.Map<OpportunityPosterDto>(poster) };

        if (_opportunitySkills is not null)
        {
            var requiredSkills = await _opportunitySkills.FindProjectedAsync(
                link => link.opportunityId == opportunity.id,
                link => new SkillRefDto { Slug = link.SkillNode!.slug, Label = link.SkillNode.label }, ct);
            dto = dto with { RequiredSkills = requiredSkills.OrderBy(skill => skill.Label, StringComparer.Ordinal).ToList() };
        }

        // Enrich Source property
        OpportunitySourceDto? source = null;

        if (!string.IsNullOrWhiteSpace(opportunity.guildId))
        {
            var guild = await _guildRepository.GetByIdAsync(opportunity.guildId, ct);
            if (guild is not null)
            {
                source = new OpportunitySourceDto
                {
                    Type = "guild",
                    Id = guild.id,
                    Name = guild.name,
                    Logo = guild.logo,
                    Slug = guild.slug
                };
            }
        }
        else if (!string.IsNullOrWhiteSpace(opportunity.projectId))
        {
            var project = await _projectRepository.GetByIdAsync(opportunity.projectId, ct);
            if (project is not null)
            {
                source = new OpportunitySourceDto
                {
                    Type = "project",
                    Id = project.id,
                    Name = project.title,
                    Logo = null, // Projects don't have a logo field
                    Slug = project.slug
                };
            }
        }
        if (source is not null)
            dto = dto with { Source = source };

        // Enrich linked task
        if (!string.IsNullOrWhiteSpace(opportunity.taskId))
        {
            var task = await _taskRepository.GetByIdAsync(opportunity.taskId, ct);
            if (task is not null)
            {
                dto = dto with
                {
                    Task = new OpportunityTaskDto
                    {
                        Id = task.id,
                        Title = task.title,
                        Status = task.status,
                        Priority = task.priority,
                        TaskType = task.taskType,
                        EstimatedHours = task.estimatedHours,
                        PbiId = task.pbiId
                    }
                };
            }
        }

        return dto;
    }

    private static string? EncodeCompensationDetails(string? details, decimal? equityPercent)
        => equityPercent.HasValue
            ? RoleCompensationPrefix + JsonSerializer.Serialize(new RoleCompensationEnvelope(details, equityPercent.Value))
            : details;

    private static RoleCompensationEnvelope DecodeCompensationDetails(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !value.StartsWith(RoleCompensationPrefix, StringComparison.Ordinal))
            return new RoleCompensationEnvelope(value, null);

        try
        {
            return JsonSerializer.Deserialize<RoleCompensationEnvelope>(
                    value[RoleCompensationPrefix.Length..])
                ?? new RoleCompensationEnvelope(value, null);
        }
        catch (JsonException)
        {
            return new RoleCompensationEnvelope(value, null);
        }
    }

    private sealed record RoleCompensationEnvelope(string? Details, decimal? EquityPercent);

    private async Task<IReadOnlyList<OpportunityDto>> EnrichOpportunityDtosAsync(IEnumerable<Opportunity> opportunities, CancellationToken ct)
    {
        var dtos = new List<OpportunityDto>();
        foreach (var opportunity in opportunities)
        {
            dtos.Add(await EnrichOpportunityDtoAsync(opportunity, ct));
        }
        return dtos;
    }
}
