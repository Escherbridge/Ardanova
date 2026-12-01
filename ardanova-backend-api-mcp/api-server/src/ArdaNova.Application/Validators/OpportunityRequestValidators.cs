namespace ArdaNova.Application.Validators;

using ArdaNova.Application.DTOs;

/// <summary>Link fields only: the rest of the opportunity rules live in the service.</summary>
public sealed class CreateOpportunityValidator : RequestValidator<CreateOpportunityDto>
{
    protected override void Check(CreateOpportunityDto request, ValidationErrors errors)
        => errors.WebUrlOrPath(nameof(request.CoverImage), request.CoverImage);
}

public sealed class UpdateOpportunityValidator : RequestValidator<UpdateOpportunityDto>
{
    protected override void Check(UpdateOpportunityDto request, ValidationErrors errors)
        => errors.WebUrlOrPath(nameof(request.CoverImage), request.CoverImage);
}

/// <summary>The applicant's portfolio is rendered as a link on the applications tab.</summary>
public sealed class ApplyToOpportunityValidator : RequestValidator<ApplyToOpportunityDto>
{
    protected override void Check(ApplyToOpportunityDto request, ValidationErrors errors)
        => errors.WebUrl(nameof(request.Portfolio), request.Portfolio);
}
