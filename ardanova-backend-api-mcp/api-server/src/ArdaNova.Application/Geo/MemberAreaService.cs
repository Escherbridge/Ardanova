namespace ArdaNova.Application.Geo;

using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Domain.Models.Entities;

/// <summary>A member's own coarse home area and travel radius. The only code that writes <c>User.homePlaceId</c>; see Geo/AGENTS.md.</summary>
public sealed class MemberAreaService
{
    private readonly IRepository<User> _users;
    private readonly PlaceCatalog _places;
    private readonly IUnitOfWork _unitOfWork;

    public MemberAreaService(IRepository<User> users, PlaceCatalog places, IUnitOfWork unitOfWork)
    {
        _users = users;
        _places = places;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<MemberAreaDto>> GetAsync(string userId, CancellationToken ct = default)
    {
        var user = await _users.GetByIdAsync(userId, ct);
        if (user is null)
            return Result<MemberAreaDto>.NotFound("Member not found.");
        return Result<MemberAreaDto>.Success(new MemberAreaDto(await _places.GetAsync(user.homePlaceId, ct), user.travelRadiusKm));
    }

    /// <summary>Replaces the area (null place clears it). Whatever point arrives is snapped to a ~4 km cell before anything is stored.</summary>
    public async Task<Result<MemberAreaDto>> SetAsync(string userId, PlaceInput? place, int? travelRadiusKm, CancellationToken ct = default)
    {
        if (travelRadiusKm is < 0 or > PlaceCatalog.MaxTravelRadiusKm)
            return Result<MemberAreaDto>.ValidationError($"Travel radius must be between 0 and {PlaceCatalog.MaxTravelRadiusKm} km.");

        var user = await _users.GetByIdAsync(userId, ct);
        if (user is null)
            return Result<MemberAreaDto>.NotFound("Member not found.");

        var area = await _places.CreateMemberAreaAsync(place, ct);
        if (!area.IsSuccess)
            return Result<MemberAreaDto>.ValidationError(area.Error!);

        user.homePlaceId = area.Value?.id;
        user.travelRadiusKm = travelRadiusKm;
        await _users.UpdateAsync(user, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return Result<MemberAreaDto>.Success(new MemberAreaDto(area.Value is null ? null : PlaceCatalog.ToDto(area.Value), user.travelRadiusKm));
    }
}
