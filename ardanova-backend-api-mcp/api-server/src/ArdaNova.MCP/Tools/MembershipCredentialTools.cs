namespace ArdaNova.MCP.Tools;

using System.ComponentModel;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ModelContextProtocol.Server;

[McpServerToolType]
public class MembershipCredentialTools
{
    private readonly IMembershipCredentialService _membershipCredentialService;

    public MembershipCredentialTools(IMembershipCredentialService membershipCredentialService)
    {
        _membershipCredentialService = membershipCredentialService;
    }

    [McpServerTool(Name = "membership_credential_get_by_id", ReadOnly = true)]
    [Description("Retrieves a membership credential by its unique identifier")]
    public async Task<MembershipCredentialDto?> GetCredentialById(
        [Description("The membership credential ID")] string id,
        CancellationToken ct = default)
    {
        var result = await _membershipCredentialService.GetByIdAsync(id, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "membership_credential_get_by_project", ReadOnly = true)]
    [Description("Retrieves all membership credentials for a project")]
    public async Task<IReadOnlyList<MembershipCredentialDto>?> GetCredentialsByProject(
        [Description("The project ID")] string projectId,
        CancellationToken ct = default)
    {
        var result = await _membershipCredentialService.GetByProjectIdAsync(projectId, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "membership_credential_get_active_by_project", ReadOnly = true)]
    [Description("Retrieves all active membership credentials for a project (members with voting rights)")]
    public async Task<IReadOnlyList<MembershipCredentialDto>?> GetActiveCredentialsByProject(
        [Description("The project ID")] string projectId,
        CancellationToken ct = default)
    {
        var result = await _membershipCredentialService.GetActiveByProjectIdAsync(projectId, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "membership_credential_get_by_user", ReadOnly = true)]
    [Description("Retrieves all membership credentials for a user across all projects")]
    public async Task<IReadOnlyList<MembershipCredentialDto>?> GetCredentialsByUser(
        [Description("The user ID")] string userId,
        CancellationToken ct = default)
    {
        var result = await _membershipCredentialService.GetByUserIdAsync(userId, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "membership_credential_check", ReadOnly = true)]
    [Description("Checks if a user has an active membership credential for a project")]
    public async Task<MembershipCredentialDto?> CheckCredential(
        [Description("The project ID")] string projectId,
        [Description("The user ID")] string userId,
        CancellationToken ct = default)
    {
        var result = await _membershipCredentialService.GetByProjectAndUserAsync(projectId, userId, ct);
        return result.IsSuccess ? result.Value : null;
    }

}
