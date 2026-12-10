namespace ArdaNova.Infrastructure.Azoa;

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// The ONE adapter every ArdaNova caller uses for exchange operations against the node.
/// </summary>
/// <remarks>
/// It owns the exchange wire shape so no service assembles a node request of its own, and it
/// carries the scoped value credential to <c>/api/exchange</c> only - the same route-family
/// restriction the other typed clients apply (see this directory's AGENTS.md).
/// <para>
/// <b>Amounts are opaque strings on the wire.</b> ArdaNova has already decided them in base
/// units; the node derives no economics (AZOA contract sections 1 and 3). The declared rate
/// travels as an exact decimal string because the node REFUSES a price it cannot represent
/// exactly rather than rounding it.
/// </para>
/// <para>
/// <b>STUB - balance reads.</b> <see cref="IAzoaProjectTreasuryReadModel"/> and
/// <see cref="IAzoaHoldingsReadModel"/> are implemented here as fail-closed refusals because
/// the node exposes no balance read an API-key principal can reach:
/// <c>GET /api/admin/project-treasuries</c> is behind the Operator policy (JWT plus an operator
/// capability - an API key can never reach it) and <c>GET /api/wallet/{id}/portfolio</c> scopes
/// to the calling principal's own wallets, not a tenant child user's. Both refuse with a named
/// reason; NEITHER returns a fabricated or database-sourced number. Unblocked by an
/// API-key-reachable consumer read on AZOA - see <see cref="UnblockedBy"/>.
/// </para>
/// </remarks>
public sealed class AzoaExchangeClient
    : IAzoaExchangeNode, IAzoaProjectTreasuryReadModel, IAzoaHoldingsReadModel, IAzoaPlatformUnitReadModel
{
    private const string ExchangePrefix = "/api/exchange/";
    private const string ReceiptPrefix = "/api/exchange/receipt/";
    private const string PlatformUnitPath = "/api/exchange/platform-unit";
    private const string TreasuriesPrefix = "/api/exchange/treasuries/";
    private const string HoldingsPrefix = "/api/exchange/holdings/";
    private const int MaxIdempotencyKeyLength = 128;
    private const int MaxSegmentLength = 128;

    private readonly HttpClient _http;
    private readonly ILogger<AzoaExchangeClient> _logger;
    private readonly AzoaSettings _settings;

    public AzoaExchangeClient(
        HttpClient http,
        ILogger<AzoaExchangeClient> logger,
        IOptions<AzoaSettings> settings)
    {
        _http = http;
        _logger = logger;
        _settings = settings.Value;
    }

    /// <inheritdoc />
    public Task<Result<ArdaNovaExchangeReceipt>> ExchangeAsync(
        Guid avatarId,
        ArdaNovaExchangeCommand command,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        if (avatarId == Guid.Empty)
            return Task.FromResult(Result<ArdaNovaExchangeReceipt>.ValidationError(
                "An exchange needs the recipient's avatar; it is the route value, never a body field."));

        if (!IsAcceptableIdempotencyKey(idempotencyKey))
            return Task.FromResult(Result<ArdaNovaExchangeReceipt>.ValidationError(
                "A stable Idempotency-Key of 1-" + MaxIdempotencyKeyLength
                + " characters is required for every exchange."));

        if (command.PlatformAmountBaseUnits <= 0 || command.ProjectUnitAmountBaseUnits <= 0)
            return Task.FromResult(Result<ArdaNovaExchangeReceipt>.ValidationError(
                "Both legs of an exchange must carry a positive amount."));

        if (string.IsNullOrWhiteSpace(command.ProjectReference)
            || string.IsNullOrWhiteSpace(command.ProjectAssetId)
            || string.IsNullOrWhiteSpace(command.ReservePartition))
        {
            return Task.FromResult(Result<ArdaNovaExchangeReceipt>.ValidationError(
                "An exchange needs the project, its asset and the reserve partition it draws from."));
        }

        var path = ExchangePrefix + avatarId.ToString("D");
        var message = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(ToWire(command)),
        };
        message.Headers.Add("Idempotency-Key", idempotencyKey.Trim());
        // A header, not a body field: the node hashes the body for its key, and every attempt re-stamps this.
        if (command.AdmitBefore is { } admitBefore)
            message.Headers.Add(ExchangeAdmissionPolicy.AdmitBeforeHeader, ExchangeAdmissionPolicy.FormatAdmitBefore(admitBefore));

        return SendAsync(message, IsExchangePath(path), ct);
    }

    /// <inheritdoc />
    /// <remarks>NotFound only for the node's own NOT_FOUND envelope; any other 404 is an ambiguous failure.</remarks>
    public Task<Result<ArdaNovaExchangeReceipt>> GetReceiptAsync(
        string idempotencyKey,
        CancellationToken ct = default)
    {
        if (!IsAcceptableIdempotencyKey(idempotencyKey))
            return Task.FromResult(Result<ArdaNovaExchangeReceipt>.ValidationError(
                "A receipt is read by the idempotency key the exchange was submitted with."));

        var path = ReceiptPrefix + idempotencyKey.Trim();
        var message = new HttpRequestMessage(HttpMethod.Get, path);

        return SendAsync(message, IsReceiptPath(path), ct, notFoundNeedsNodeCode: true);
    }

    /// <inheritdoc />
    public async Task<Result<ProjectTreasuryBalance>> GetBalanceAsync(
        string chainType,
        string projectReference,
        string? assetId,
        CancellationToken ct = default)
    {
        var effectiveChain = string.IsNullOrWhiteSpace(chainType) ? _settings.ChainType : chainType;
        if (!TryNormalizeSegment(effectiveChain, out var chain)
            || !TryNormalizeSegment(projectReference, out var projectRef))
        {
            return Result<ProjectTreasuryBalance>.Forbidden(
                "The AZOA value credential is restricted to safe exchange treasury paths.")
                .WithCode(UpstreamFailureCodes.RouteNotAllowed);
        }

        string? normalizedAsset = null;
        if (!string.IsNullOrWhiteSpace(assetId))
        {
            if (!TryNormalizeSegment(assetId, out normalizedAsset))
            {
                return Result<ProjectTreasuryBalance>.Forbidden(
                    "The AZOA value credential is restricted to safe exchange asset paths.")
                    .WithCode(UpstreamFailureCodes.RouteNotAllowed);
            }
        }

        var path = normalizedAsset is null
            ? $"{TreasuriesPrefix}{chain}/{projectRef}/balance"
            : $"{TreasuriesPrefix}{chain}/{projectRef}/balance/{normalizedAsset}";

        if (!IsTreasuryBalancePath(path))
        {
            return Result<ProjectTreasuryBalance>.Forbidden(
                "The AZOA value credential is restricted to exchange endpoints.")
                .WithCode(UpstreamFailureCodes.RouteNotAllowed);
        }

        var message = new HttpRequestMessage(HttpMethod.Get, path);
        var wire = await AzoaNodeClient.SendAsync<AzoaProjectTreasuryBalanceWire>(
            _http, _logger, message, ct, notFoundNeedsNodeCode: true);
        if (wire.IsFailure)
            return CopyFailure<ProjectTreasuryBalance, AzoaProjectTreasuryBalanceWire>(wire);

        if (!long.TryParse(
                wire.Value!.BalanceBaseUnits?.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var balanceBaseUnits))
        {
            return Result<ProjectTreasuryBalance>.Failure(
                "AZOA node returned an invalid project treasury balance.");
        }

        return Result<ProjectTreasuryBalance>.Success(new ProjectTreasuryBalance(
            ProjectReference: wire.Value.ProjectReference ?? projectRef,
            ChainType: wire.Value.ChainType ?? chain,
            Address: wire.Value.Address,
            AssetId: wire.Value.AssetId ?? normalizedAsset,
            BalanceBaseUnits: balanceBaseUnits,
            ObservedAt: wire.Value.ObservedAt ?? DateTimeOffset.UtcNow));
    }

    /// <inheritdoc />
    public async Task<Result<AvatarHolding>> GetHoldingAsync(
        Guid avatarId,
        string assetId,
        CancellationToken ct = default)
    {
        if (avatarId == Guid.Empty)
        {
            return Result<AvatarHolding>.ValidationError(
                "A valid participant avatar id is required.");
        }

        var chain = string.IsNullOrWhiteSpace(_settings.ChainType) ? "Algorand" : _settings.ChainType;
        if (!TryNormalizeSegment(chain, out var normalizedChain)
            || !TryNormalizeSegment(assetId, out var normalizedAsset))
        {
            return Result<AvatarHolding>.Forbidden(
                "The AZOA value credential is restricted to safe exchange holding paths.")
                .WithCode(UpstreamFailureCodes.RouteNotAllowed);
        }

        var path = $"{HoldingsPrefix}{avatarId:D}/{normalizedChain}/{normalizedAsset}";
        if (!IsHoldingPath(path))
        {
            return Result<AvatarHolding>.Forbidden(
                "The AZOA value credential is restricted to exchange endpoints.")
                .WithCode(UpstreamFailureCodes.RouteNotAllowed);
        }

        var message = new HttpRequestMessage(HttpMethod.Get, path);
        var wire = await AzoaNodeClient.SendAsync<AzoaAvatarHoldingWire>(
            _http, _logger, message, ct, notFoundNeedsNodeCode: true);
        if (wire.IsFailure)
            return CopyFailure<AvatarHolding, AzoaAvatarHoldingWire>(wire);

        if (!long.TryParse(
                wire.Value!.BalanceBaseUnits?.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var balanceBaseUnits))
        {
            return Result<AvatarHolding>.Failure(
                "AZOA node returned an invalid holding balance.");
        }

        return Result<AvatarHolding>.Success(new AvatarHolding(
            AssetId: wire.Value.AssetId ?? normalizedAsset,
            WalletAddress: wire.Value.WalletAddress,
            BalanceBaseUnits: balanceBaseUnits,
            ObservedAt: wire.Value.ObservedAt ?? DateTimeOffset.UtcNow));
    }

    /// <inheritdoc />
    public async Task<Result<PlatformUnitDescriptor>> GetPlatformUnitAsync(CancellationToken ct = default)
    {
        if (!IsPlatformUnitPath(PlatformUnitPath))
        {
            return Result<PlatformUnitDescriptor>.Forbidden(
                "The AZOA value credential is restricted to exchange endpoints.")
                .WithCode(UpstreamFailureCodes.RouteNotAllowed);
        }

        var message = new HttpRequestMessage(HttpMethod.Get, PlatformUnitPath);
        var wire = await AzoaNodeClient.SendAsync<AzoaPlatformUnitWire>(
            _http, _logger, message, ct, notFoundNeedsNodeCode: true);
        if (wire.IsFailure)
            return CopyFailure<PlatformUnitDescriptor, AzoaPlatformUnitWire>(wire);

        if (string.IsNullOrWhiteSpace(wire.Value!.AssetId))
        {
            return Result<PlatformUnitDescriptor>.Failure(
                "AZOA node returned a platform unit with no asset id.");
        }

        return Result<PlatformUnitDescriptor>.Success(new PlatformUnitDescriptor(
            AssetId: wire.Value.AssetId.Trim(),
            UnitName: wire.Value.UnitName ?? string.Empty,
            Decimals: wire.Value.Decimals,
            ChainType: wire.Value.ChainType ?? string.Empty,
            Network: wire.Value.Network ?? string.Empty,
            ActivatedAt: wire.Value.ActivatedAt));
    }

    /// <summary>Sends an exchange call, refusing any path outside the exchange route family.</summary>
    private async Task<Result<ArdaNovaExchangeReceipt>> SendAsync(
        HttpRequestMessage message,
        bool pathAllowed,
        CancellationToken ct,
        bool notFoundNeedsNodeCode = false)
    {
        if (!pathAllowed)
        {
            message.Dispose();
            return Result<ArdaNovaExchangeReceipt>.Forbidden(
                "The AZOA value credential is restricted to exchange endpoints.");
        }

        var wire = await AzoaNodeClient.SendAsync<AzoaExchangeWireReceipt>(_http, _logger, message, ct, notFoundNeedsNodeCode);
        if (wire.IsFailure)
            return MapFailure(wire);

        return Result<ArdaNovaExchangeReceipt>.Success(FromWire(wire.Value!));
    }

    /// <summary>Projects an Application command onto the node's exchange body.</summary>
    private AzoaExchangeWireRequest ToWire(ArdaNovaExchangeCommand command) =>
        new()
        {
            ChainType = string.IsNullOrWhiteSpace(command.ChainType) ? _settings.ChainType : command.ChainType,
            Direction = command.IsBuy ? "Buy" : "Sell",
            ProjectReference = command.ProjectReference,
            ProjectAssetId = command.ProjectAssetId,
            PlatformAmount = command.PlatformAmountBaseUnits.ToString(CultureInfo.InvariantCulture),
            ProjectUnitAmount = command.ProjectUnitAmountBaseUnits.ToString(CultureInfo.InvariantCulture),
            ReservePartition = command.ReservePartition,
            ReleaseNotBefore = command.ReleaseNotBefore,
            Purpose = command.Purpose,
            PreviewOnly = command.PreviewOnly,
            DeclaredRate = new AzoaDeclaredRateWire
            {
                CurrencyCode = "USD",
                MajorUnitsPerWholeUnit = command.Rate.UsdMajorUnitsPerWholeProjectUnit,
                AssetDecimals = command.Rate.ProjectUnitDecimals,
                CurrencyMinorUnitDigits = 2,
                DeclaredAt = command.Rate.DeclaredAt,
                Source = command.Rate.Source,
                Version = command.Rate.Version,
            },
        };

    /// <summary>Projects the node's receipt onto the Application-owned shape.</summary>
    private static ArdaNovaExchangeReceipt FromWire(AzoaExchangeWireReceipt wire) =>
        new(
            ReceiptReference: wire.ReceiptReference ?? string.Empty,
            OperationId: wire.OperationId,
            State: wire.State ?? "AwaitingReconciliation",
            IsTerminal: wire.IsTerminal,
            RequiresReconciliation: wire.RequiresReconciliation,
            Replayed: wire.Replayed,
            AmountSpentBaseUnits: wire.AmountSpent,
            AmountReceivedBaseUnits: wire.AmountReceived,
            ProjectCreditBaseUnits: wire.ProjectCreditAmount,
            SettlementReference: wire.SettlementReference,
            HoldReference: wire.HoldReference,
            HoldReleasesAt: wire.HoldReleasesAt,
            FailureCode: wire.FailureCode);

    /// <summary>Re-wraps a transport failure, keeping the result type (including KYC_FORBIDDEN) and the node's machine code.</summary>
    private static Result<ArdaNovaExchangeReceipt> MapFailure(Result<AzoaExchangeWireReceipt> source)
        => CopyFailure<ArdaNovaExchangeReceipt, AzoaExchangeWireReceipt>(source);

    private static Result<TTarget> CopyFailure<TTarget, TSource>(Result<TSource> source)
    {
        var error = source.Error ?? "AZOA exchange failed.";
        return (source.Type switch
        {
            ResultType.NotFound => Result<TTarget>.NotFound(error),
            ResultType.Forbidden => Result<TTarget>.Forbidden(error),
            ResultType.Unauthorized => Result<TTarget>.Unauthorized(error),
            ResultType.Conflict => Result<TTarget>.Conflict(error),
            ResultType.ValidationError => Result<TTarget>.ValidationError(error),
            ResultType.BadRequest => Result<TTarget>.BadRequest(error),
            _ => Result<TTarget>.Failure(error),
        }).WithCode(source.Code);
    }

    /// <summary>POST target: the exchange route for exactly one avatar.</summary>
    private static bool IsExchangePath(string? path)
        => AzoaNodePathPolicy.IsSafeApiPath(path)
            && path!.StartsWith(ExchangePrefix, StringComparison.Ordinal)
            && Guid.TryParseExact(path[ExchangePrefix.Length..], "D", out _);

    /// <summary>GET target: the receipt route for exactly one idempotency key.</summary>
    private static bool IsReceiptPath(string? path)
        => AzoaNodePathPolicy.IsSafeApiPath(path)
            && path!.StartsWith(ReceiptPrefix, StringComparison.Ordinal)
            && IsAcceptableIdempotencyKey(path[ReceiptPrefix.Length..]);

    private static bool IsPlatformUnitPath(string? path)
        => AzoaNodePathPolicy.IsSafeApiPath(path)
            && string.Equals(path, PlatformUnitPath, StringComparison.Ordinal);

    private static bool IsTreasuryBalancePath(string? path)
    {
        if (!AzoaNodePathPolicy.IsSafeApiPath(path)
            || !path!.StartsWith(TreasuriesPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var tail = path[TreasuriesPrefix.Length..].Split('/');
        return tail.Length switch
        {
            3 => TryNormalizeSegment(tail[0], out _)
                && TryNormalizeSegment(tail[1], out _)
                && tail[2] == "balance",
            4 => TryNormalizeSegment(tail[0], out _)
                && TryNormalizeSegment(tail[1], out _)
                && tail[2] == "balance"
                && TryNormalizeSegment(tail[3], out _),
            _ => false,
        };
    }

    private static bool IsHoldingPath(string? path)
    {
        if (!AzoaNodePathPolicy.IsSafeApiPath(path)
            || !path!.StartsWith(HoldingsPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var tail = path[HoldingsPrefix.Length..].Split('/');
        return tail.Length == 3
            && Guid.TryParseExact(tail[0], "D", out _)
            && TryNormalizeSegment(tail[1], out _)
            && TryNormalizeSegment(tail[2], out _);
    }

    private static bool TryNormalizeSegment(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var trimmed = raw.Trim();
        if (trimmed.Length > MaxSegmentLength || trimmed is "." or "..")
            return false;

        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch) || ch is '/' or '\\' or '?' or '#' or '%')
                return false;
        }

        normalized = trimmed;
        return true;
    }

    /// <summary>The node's own key alphabet, applied before the key can reach a URL.</summary>
    private static bool IsAcceptableIdempotencyKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        var trimmed = key.Trim();
        if (trimmed.Length > MaxIdempotencyKeyLength)
            return false;

        foreach (var character in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or ':' or '.'))
                return false;
        }

        return true;
    }
}

/// <summary>Wire shape of the node's declared rate. Exact decimal strings, never floats.</summary>
internal sealed class AzoaDeclaredRateWire
{
    [JsonPropertyName("currencyCode")] public string? CurrencyCode { get; set; }
    [JsonPropertyName("majorUnitsPerWholeUnit")] public string? MajorUnitsPerWholeUnit { get; set; }
    [JsonPropertyName("minorUnitsPerBaseUnit")] public string? MinorUnitsPerBaseUnit { get; set; }
    [JsonPropertyName("assetDecimals")] public int? AssetDecimals { get; set; }
    [JsonPropertyName("currencyMinorUnitDigits")] public int CurrencyMinorUnitDigits { get; set; } = 2;
    [JsonPropertyName("declaredAt")] public DateTimeOffset? DeclaredAt { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
}

/// <summary>Wire shape of one exchange. The recipient is the route value, never a field here.</summary>
internal sealed class AzoaExchangeWireRequest
{
    [JsonPropertyName("chainType")] public string ChainType { get; set; } = string.Empty;
    [JsonPropertyName("direction")] public string Direction { get; set; } = "Buy";
    [JsonPropertyName("projectReference")] public string ProjectReference { get; set; } = string.Empty;
    [JsonPropertyName("projectAssetId")] public string ProjectAssetId { get; set; } = string.Empty;

    /// <summary>Base units of the platform unit, as a whole decimal string.</summary>
    [JsonPropertyName("platformAmount")] public string PlatformAmount { get; set; } = string.Empty;

    /// <summary>Base units of the project unit, as a whole decimal string.</summary>
    [JsonPropertyName("projectUnitAmount")] public string ProjectUnitAmount { get; set; } = string.Empty;

    [JsonPropertyName("reservePartition")] public string ReservePartition { get; set; } = string.Empty;
    [JsonPropertyName("declaredRate")] public AzoaDeclaredRateWire? DeclaredRate { get; set; }
    [JsonPropertyName("releaseNotBefore")] public DateTimeOffset? ReleaseNotBefore { get; set; }
    [JsonPropertyName("holdReference")] public string? HoldReference { get; set; }
    [JsonPropertyName("purpose")] public string? Purpose { get; set; }
    [JsonPropertyName("previewOnly")] public bool PreviewOnly { get; set; }
}

/// <summary>Wire shape of the node's exchange receipt.</summary>
internal sealed class AzoaExchangeWireReceipt
{
    [JsonPropertyName("receiptReference")] public string? ReceiptReference { get; set; }
    [JsonPropertyName("operationId")] public Guid? OperationId { get; set; }
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("isTerminal")] public bool IsTerminal { get; set; }
    [JsonPropertyName("requiresReconciliation")] public bool RequiresReconciliation { get; set; }
    [JsonPropertyName("replayed")] public bool Replayed { get; set; }
    [JsonPropertyName("amountSpent")] public string? AmountSpent { get; set; }
    [JsonPropertyName("amountSpentAssetId")] public string? AmountSpentAssetId { get; set; }
    [JsonPropertyName("amountReceived")] public string? AmountReceived { get; set; }
    [JsonPropertyName("amountReceivedAssetId")] public string? AmountReceivedAssetId { get; set; }
    [JsonPropertyName("projectCreditAmount")] public string? ProjectCreditAmount { get; set; }
    [JsonPropertyName("settlementReference")] public string? SettlementReference { get; set; }
    [JsonPropertyName("holdReference")] public string? HoldReference { get; set; }
    [JsonPropertyName("holdReleasesAt")] public DateTimeOffset? HoldReleasesAt { get; set; }
    [JsonPropertyName("failureCode")] public string? FailureCode { get; set; }
}

internal sealed class AzoaProjectTreasuryBalanceWire
{
    [JsonPropertyName("projectReference")] public string? ProjectReference { get; set; }
    [JsonPropertyName("chainType")] public string? ChainType { get; set; }
    [JsonPropertyName("address")] public string? Address { get; set; }
    [JsonPropertyName("assetId")] public string? AssetId { get; set; }
    [JsonPropertyName("balanceBaseUnits")] public string? BalanceBaseUnits { get; set; }
    [JsonPropertyName("observedAt")] public DateTimeOffset? ObservedAt { get; set; }
}

internal sealed class AzoaAvatarHoldingWire
{
    [JsonPropertyName("userId")] public Guid? UserId { get; set; }
    [JsonPropertyName("chainType")] public string? ChainType { get; set; }
    [JsonPropertyName("assetId")] public string? AssetId { get; set; }
    [JsonPropertyName("walletAddress")] public string? WalletAddress { get; set; }
    [JsonPropertyName("balanceBaseUnits")] public string? BalanceBaseUnits { get; set; }
    [JsonPropertyName("observedAt")] public DateTimeOffset? ObservedAt { get; set; }
}

internal sealed class AzoaPlatformUnitWire
{
    [JsonPropertyName("assetId")] public string? AssetId { get; set; }
    [JsonPropertyName("unitName")] public string? UnitName { get; set; }
    [JsonPropertyName("decimals")] public int Decimals { get; set; }
    [JsonPropertyName("chainType")] public string? ChainType { get; set; }
    [JsonPropertyName("network")] public string? Network { get; set; }
    [JsonPropertyName("activatedAt")] public DateTimeOffset? ActivatedAt { get; set; }
}

/// <summary>
/// Registration for the exchange adapter, kept here so wiring it costs exactly one call in
/// <c>Infrastructure.DependencyInjection</c> - the same arrangement AZOA uses for its own
/// per-subsystem registration files.
/// </summary>
public static class AzoaExchangeClientRegistration
{
    /// <summary>
    /// Registers the exchange transport and the four ports it satisfies. Redirect following
    /// stays off so a scoped key cannot cross origins.
    /// </summary>
    public static IServiceCollection AddAzoaExchangeClient(
        this IServiceCollection services,
        IConfiguration configuration,
        string? environmentName = null)
    {
        var settings = configuration.GetSection(AzoaSettings.SectionName).Get<AzoaSettings>()
            ?? new AzoaSettings();
        var isProduction = string.Equals(environmentName, "Production", StringComparison.OrdinalIgnoreCase);
        var valueApiKey = AzoaCredentialSelection.ResolveValueKey(settings, isProduction);

        services.AddHttpClient<AzoaExchangeClient>(client =>
        {
            if (Uri.TryCreate(settings.BaseUrl, UriKind.Absolute, out var baseUri))
                client.BaseAddress = baseUri;
            if (!string.IsNullOrWhiteSpace(valueApiKey))
                client.DefaultRequestHeaders.Add("X-Api-Key", valueApiKey);
            client.Timeout = TimeSpan.FromSeconds(
                settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : 30);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false,
        });

        // One instance behind all four ports: every exchange caller shares one adapter.
        services.AddScoped<IAzoaExchangeNode>(provider => provider.GetRequiredService<AzoaExchangeClient>());
        services.AddScoped<IAzoaProjectTreasuryReadModel>(provider => provider.GetRequiredService<AzoaExchangeClient>());
        services.AddScoped<IAzoaHoldingsReadModel>(provider => provider.GetRequiredService<AzoaExchangeClient>());
        services.AddScoped<IAzoaPlatformUnitReadModel>(provider => provider.GetRequiredService<AzoaExchangeClient>());

        return services;
    }
}
