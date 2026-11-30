namespace ArdaNova.MCP.Tools;

using System.ComponentModel;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ModelContextProtocol.Server;

[McpServerToolType]
public class WalletTools
{
    private readonly IWalletService _walletService;

    public WalletTools(IWalletService walletService)
    {
        _walletService = walletService;
    }

    [McpServerTool(Name = "wallet_get_by_id", ReadOnly = true)]
    [Description("Retrieves a wallet by its unique identifier")]
    public async Task<WalletDto?> GetWalletById(
        [Description("The unique identifier of the wallet")] string id,
        CancellationToken ct = default)
    {
        var result = await _walletService.GetByIdAsync(id, ct);
        return result.IsSuccess ? result.Value : null;
    }

    [McpServerTool(Name = "wallet_get_by_address", ReadOnly = true)]
    [Description("Retrieves a wallet by its blockchain address")]
    public async Task<WalletDto?> GetWalletByAddress(
        [Description("The blockchain wallet address")] string address,
        CancellationToken ct = default)
    {
        var result = await _walletService.GetByAddressAsync(address, ct);
        return result.IsSuccess ? result.Value : null;
    }
}
