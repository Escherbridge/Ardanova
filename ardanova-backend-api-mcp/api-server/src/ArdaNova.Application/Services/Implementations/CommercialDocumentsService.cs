using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArdaNova.Application.Common;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using Microsoft.Extensions.Configuration;

namespace ArdaNova.Application.Services.Implementations;

/// <summary>
/// Implements ArdaNova commercial primitives (invoices, payment requests, HMAC-signed
/// access links, Identomat KYC vendor deferral tracking, ownership receipts, and
/// account document reports) backed by Prisma-aligned repositories and the deferral ledger.
/// </summary>
public sealed class CommercialDocumentsService : ICommercialDocumentsService
{
    private const string PaymentRequestNumberPrefix = "REQ-";
    private const int DefaultLinkExpiryMinutes = 15;
    private const int MaxLinkExpiryMinutes = 120;
    // Keys mirror MoneySwitches.CashOutKey / OnRampKey; a test pins them together.
    public const string CashOutSwitchKey = "Azoa:EnableCashOut";
    public const string OnRampSwitchKey = "Azoa:OnRamp:Enabled";
    public const string AccessLinkScopeRefusal = "This kind of access link cannot be created from here.";
    public const string AccessLinkTargetRefusal = "That access link cannot be created for this resource.";
    public const string AccessLinkSwitchRefusal = "That access link is switched off on this deployment.";

    // Scopes a member may ask for; kyc and add_funds are server-minted only (no member flow asks for them).
    private static readonly IReadOnlySet<string> MemberMintableScopes = new HashSet<string>(StringComparer.Ordinal)
    {
        CommercialAccessLinkScopes.Consent,
        CommercialAccessLinkScopes.CashOut,
        CommercialAccessLinkScopes.InvoicePay,
        CommercialAccessLinkScopes.ReceiptView,
        CommercialAccessLinkScopes.StatementView
    };

    // Same-origin path prefixes (segment boundary) a link may return to; each is a real app route.
    private static readonly string[] AllowedReturnPathPrefixes = ["/portfolio", "/settings", "/swap"];

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly IReadOnlySet<string> NonProductionEnvironments =
        new HashSet<string>(["Development", "Test", "Testing"], StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlySet<string> AllowedHolderClasses = new HashSet<string>(StringComparer.Ordinal)
    {
        "CONTRIBUTOR",
        "INVESTOR",
        "FOUNDER",
        "MEMBER"
    };

    private static readonly IReadOnlyDictionary<string, string> DefaultDocumentTitles =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AccountDocumentTypes.MonthlyStatement] = "Monthly Account Activity Statement",
            [AccountDocumentTypes.PayoutLedgerReport] = "Payout & Cash-Out Ledger Report",
            [AccountDocumentTypes.OwnershipCertificate] = "Account Ownership Receipt Certificate",
            [AccountDocumentTypes.KycConsentAttestation] = "KYC & Custody Consent Attestation",
            [AccountDocumentTypes.TaxActivitySummary] = "Commercial & Payout Activity Summary"
        };

    private readonly IRepository<CommercialInvoice> _invoiceRepository;
    private readonly IRepository<OwnershipReceiptRecord> _receiptRepository;
    private readonly IRepository<AccountDocumentRecord> _documentRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IConfiguration _configuration;
    private readonly IAzoaDeferralLedger? _deferralLedger;
    private readonly IRepository<TokenAllocation>? _allocationRepository;
    private readonly IRepository<PayoutRequest>? _payoutRepository;
    private readonly IAzoaCustodialAccountService? _custodialAccountService;
    private readonly IRepository<ProjectTokenConfig>? _tokenConfigRepository;

    public CommercialDocumentsService(
        IRepository<CommercialInvoice> invoiceRepository,
        IRepository<OwnershipReceiptRecord> receiptRepository,
        IRepository<AccountDocumentRecord> documentRepository,
        IUnitOfWork unitOfWork,
        IConfiguration configuration,
        IAzoaDeferralLedger? deferralLedger = null,
        IRepository<TokenAllocation>? allocationRepository = null,
        IRepository<PayoutRequest>? payoutRepository = null,
        IAzoaCustodialAccountService? custodialAccountService = null,
        IRepository<ProjectTokenConfig>? tokenConfigRepository = null)
    {
        _tokenConfigRepository = tokenConfigRepository;
        _invoiceRepository = invoiceRepository ?? throw new ArgumentNullException(nameof(invoiceRepository));
        _receiptRepository = receiptRepository ?? throw new ArgumentNullException(nameof(receiptRepository));
        _documentRepository = documentRepository ?? throw new ArgumentNullException(nameof(documentRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _deferralLedger = deferralLedger;
        _allocationRepository = allocationRepository;
        _payoutRepository = payoutRepository;
        _custodialAccountService = custodialAccountService;
    }

    // Member-facing mint: scope allow-list, no free-text targets, ownership of any target. See Implementations/AGENTS.md §Access links.
    public async Task<Result<SignedAccessLinkDto>> MintSignedAccessLinkAsync(
        string actorUserId,
        MintSignedAccessLinkRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<SignedAccessLinkDto>.Failure("Authenticated actor ID is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Scope))
        {
            return Result<SignedAccessLinkDto>.Failure("Access link scope is required.");
        }

        var scope = request.Scope.Trim().ToLowerInvariant();
        if (!MemberMintableScopes.Contains(scope))
        {
            return Result<SignedAccessLinkDto>.Forbidden(AccessLinkScopeRefusal);
        }

        if (!await OwnsTargetAsync(actorUserId.Trim(), scope, request.TargetResourceId, cancellationToken))
        {
            return Result<SignedAccessLinkDto>.Forbidden(AccessLinkTargetRefusal);
        }

        return await MintCoreAsync(actorUserId, request, cancellationToken);
    }

    // Trusted mint for server-chosen scope/target (kyc, invoice, statement flows); still checks switches, return URL and key.
    private Task<Result<SignedAccessLinkDto>> MintCoreAsync(
        string actorUserId,
        MintSignedAccessLinkRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Task.FromResult(Result<SignedAccessLinkDto>.Failure("Authenticated actor ID is required."));
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Scope))
        {
            return Task.FromResult(Result<SignedAccessLinkDto>.Failure("Access link scope is required."));
        }

        var normalizedScope = request.Scope.Trim().ToLowerInvariant();
        if (!CommercialAccessLinkScopes.All.Contains(normalizedScope))
        {
            return Task.FromResult(Result<SignedAccessLinkDto>.Failure($"Unsupported access link scope '{request.Scope}'."));
        }

        if (ScopeSwitchOff(normalizedScope))
        {
            return Task.FromResult(Result<SignedAccessLinkDto>.Forbidden(AccessLinkSwitchRefusal));
        }

        if (!IsSafeTargetResourceId(request.TargetResourceId))
        {
            return Task.FromResult(Result<SignedAccessLinkDto>.Failure("Access link target is invalid."));
        }

        if (!IsAllowedReturnUrl(request.ReturnUrl))
        {
            return Task.FromResult(Result<SignedAccessLinkDto>.Failure("Access link return address must stay on this site."));
        }

        if (!TryResolveSigningKey(out var signingKey, out var usingFallbackKey, out var keyError))
        {
            return Task.FromResult(Result<SignedAccessLinkDto>.Failure(keyError!));
        }

        var entries = _deferralLedger?.EvaluateAndRecordConfiguredGaps() ?? Array.Empty<ProviderDeferralEntryDto>();
        var ttlMinutes = Math.Clamp(request.ExpiresInMinutes ?? DefaultLinkExpiryMinutes, 1, MaxLinkExpiryMinutes);
        var createdAt = DateTime.UtcNow;
        // Whole seconds: the SDK ride-along URL carries `exp` as Unix seconds, and the signature covers this instant, so a
        // sub-second tick would make every round-tripped link fail verification.
        var expiresAt = createdAt.AddMinutes(ttlMinutes);
        expiresAt = new DateTime(expiresAt.Ticks - (expiresAt.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        var linkId = $"lnk_{Guid.NewGuid():N}"[..20];
        var rideAlongToken = ToBase64Url(RandomNumberGenerator.GetBytes(24));
        var signature = ComputeAccessLinkSignature(
            signingKey,
            actorUserId.Trim(),
            normalizedScope,
            request.TargetResourceId?.Trim(),
            request.ReturnUrl?.Trim(),
            rideAlongToken,
            expiresAt);

        var baseUrl = ResolveAccessLinkBaseUrl();
        if (baseUrl is null)
        {
            return Task.FromResult(Result<SignedAccessLinkDto>.Failure(AccessLinkBaseUrlRequiredError));
        }

        var signedUrl = BuildSignedAccessUrl(
            baseUrl,
            normalizedScope,
            actorUserId.Trim(),
            request.TargetResourceId?.Trim(),
            request.ReturnUrl?.Trim(),
            rideAlongToken,
            expiresAt,
            signature);

        var hasTransportDeferral = entries.Any(e =>
            string.Equals(e.Status, "deferred", StringComparison.OrdinalIgnoreCase)
            && (string.Equals(e.ReasonCode, AzoaDeferralReasons.AzoaNodeTransportUnconfigured, StringComparison.Ordinal)
                || (normalizedScope == CommercialAccessLinkScopes.Kyc
                    && string.Equals(e.ReasonCode, AzoaDeferralReasons.IdentomatVendorCredentialsPending, StringComparison.Ordinal))
                || (normalizedScope == CommercialAccessLinkScopes.CashOut
                    && string.Equals(e.ReasonCode, AzoaDeferralReasons.LiveBankPayoutCredentialsPending, StringComparison.Ordinal))));

        var relevantDeferral = entries.FirstOrDefault(e =>
            string.Equals(e.Status, "deferred", StringComparison.OrdinalIgnoreCase)
            && ((normalizedScope == CommercialAccessLinkScopes.Kyc && e.ReasonCode == AzoaDeferralReasons.IdentomatVendorCredentialsPending)
                || (normalizedScope == CommercialAccessLinkScopes.CashOut && e.ReasonCode == AzoaDeferralReasons.LiveBankPayoutCredentialsPending)
                || e.ReasonCode == AzoaDeferralReasons.AzoaNodeTransportUnconfigured));

        var deferralStatus = hasTransportDeferral
            ? "deferred_credentials"
            : usingFallbackKey ? "sandbox_preview" : "active";

        var dto = new SignedAccessLinkDto(
            LinkId: linkId,
            ExternalSubject: actorUserId.Trim(),
            Scope: normalizedScope,
            TargetResourceId: request.TargetResourceId?.Trim(),
            ReturnUrl: request.ReturnUrl?.Trim(),
            SignedUrl: signedUrl,
            Signature: signature,
            RideAlongToken: rideAlongToken,
            ExpiresAt: expiresAt,
            CreatedAt: createdAt,
            Provider: normalizedScope == CommercialAccessLinkScopes.Kyc ? "Identomat" : "ArdaNovaCommercialLinks",
            DeferralStatus: deferralStatus,
            DeferredReason: relevantDeferral?.ReasonCode ?? (usingFallbackKey ? AzoaDeferralReasons.CommercialLinkSigningKeyFallback : null));

        return Task.FromResult(Result<SignedAccessLinkDto>.Success(dto));
    }

    public async Task<bool> VerifySignedAccessLinkAsync(
        string externalSubject,
        string scope,
        string? targetResourceId,
        string rideAlongToken,
        DateTime expiresAtUtc,
        string signature,
        string? returnUrl = null,
        CancellationToken cancellationToken = default)
    {
        // The return address is part of what was signed, so a swapped one fails; the allow-list re-runs too.
        if (!IsAllowedReturnUrl(returnUrl))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(externalSubject)
            || string.IsNullOrWhiteSpace(scope)
            || string.IsNullOrWhiteSpace(rideAlongToken)
            || string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        if (expiresAtUtc.ToUniversalTime() < DateTime.UtcNow)
        {
            return false;
        }

        if (!TryResolveSigningKey(out var signingKey, out _, out _))
        {
            return false;
        }

        var normalizedScope = scope.Trim().ToLowerInvariant();
        var expected = ComputeAccessLinkSignature(
            signingKey,
            externalSubject.Trim(),
            normalizedScope,
            targetResourceId?.Trim(),
            returnUrl?.Trim(),
            rideAlongToken.Trim(),
            expiresAtUtc.ToUniversalTime());

        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(signature.Trim());
        if (expectedBytes.Length != actualBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            return false;
        }

        // Signed is not enough: the verifier must still own the target, and a switched-off rail grants nothing.
        return !ScopeSwitchOff(normalizedScope)
            && await OwnsTargetAsync(externalSubject.Trim(), normalizedScope, targetResourceId, cancellationToken);
    }

    // True when the actor owns the target the scope points at; target-less scopes must carry none; unknown scopes own nothing.
    private async Task<bool> OwnsTargetAsync(
        string actorUserId,
        string scope,
        string? targetResourceId,
        CancellationToken cancellationToken)
    {
        var target = targetResourceId?.Trim();
        switch (scope)
        {
            case CommercialAccessLinkScopes.Consent:
            case CommercialAccessLinkScopes.CashOut:
            case CommercialAccessLinkScopes.AddFunds:
                return string.IsNullOrEmpty(target);
            case CommercialAccessLinkScopes.Kyc:
                return target == $"kyc_{actorUserId}";
            case CommercialAccessLinkScopes.InvoicePay:
                {
                    if (string.IsNullOrEmpty(target)) return false;
                    var invoice = await _invoiceRepository.GetByIdAsync(target, cancellationToken);
                    return invoice is not null && string.Equals(invoice.userId, actorUserId, StringComparison.Ordinal);
                }
            case CommercialAccessLinkScopes.StatementView:
                {
                    if (string.IsNullOrEmpty(target)) return false;
                    var document = await _documentRepository.GetByIdAsync(target, cancellationToken);
                    return document is not null && string.Equals(document.userId, actorUserId, StringComparison.Ordinal);
                }
            case CommercialAccessLinkScopes.ReceiptView:
                {
                    if (string.IsNullOrEmpty(target)) return false;
                    var receipt = await _receiptRepository.FindOneAsync(
                        r => r.userId == actorUserId && (r.id == target || r.receiptNumber == target),
                        cancellationToken);
                    return receipt is not null;
                }
            default:
                return false;
        }
    }

    // Same fail-closed parse as MoneySwitches (Infrastructure, not referenced from here): only a literal true is on.
    private bool ScopeSwitchOff(string scope)
        => scope switch
        {
            CommercialAccessLinkScopes.CashOut => !SwitchIsOn(CashOutSwitchKey),
            CommercialAccessLinkScopes.AddFunds => !SwitchIsOn(OnRampSwitchKey),
            _ => false
        };

    private bool SwitchIsOn(string key) => bool.TryParse(_configuration[key], out var on) && on;

    public async Task<Result<IdentomatSessionStatusDto>> StartOrGetIdentomatSessionAsync(
        string actorUserId,
        StartIdentomatSessionRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<IdentomatSessionStatusDto>.Failure("Authenticated actor ID is required.");
        }

        var entries = _deferralLedger?.EvaluateAndRecordConfiguredGaps() ?? Array.Empty<ProviderDeferralEntryDto>();
        var identomatDeferral = entries.FirstOrDefault(e =>
            string.Equals(e.ReasonCode, AzoaDeferralReasons.IdentomatVendorCredentialsPending, StringComparison.Ordinal)
            && string.Equals(e.Status, "deferred", StringComparison.OrdinalIgnoreCase));

        var linkResult = await MintCoreAsync(
            actorUserId,
            new MintSignedAccessLinkRequest(
                Scope: CommercialAccessLinkScopes.Kyc,
                TargetResourceId: $"kyc_{actorUserId}",
                ReturnUrl: request?.ReturnUrl,
                ExpiresInMinutes: 30),
            cancellationToken);

        var signedAccessUrl = linkResult.IsSuccess ? linkResult.Value?.SignedUrl : null;
        var sessionId = $"identomat_def_{ShortHash($"{actorUserId}:{DateTime.UtcNow:yyyyMMdd}")[..12]}";

        return Result<IdentomatSessionStatusDto>.Success(new IdentomatSessionStatusDto(
            Provider: "Identomat",
            Status: "PendingVendorCredentials",
            SessionId: sessionId,
            VerificationUrl: null,
            SignedAccessUrl: signedAccessUrl,
            DeferralLogged: true,
            // No Identomat client exists yet (KYC itself is AZOA-owned, contract 1.1): even with credentials set, never
            // present a vendor session or URL that was not created at the vendor.
            DeferredReason: identomatDeferral?.ReasonCode ?? AzoaDeferralReasons.IdentomatClientNotImplemented,
            DeferralLoggedAt: identomatDeferral?.LoggedAt ?? DateTime.UtcNow,
            ExpiresAt: linkResult.Value?.ExpiresAt));
    }

    public async Task<Result<CommercialInvoiceDto>> CreateInvoiceAsync(
        string actorUserId,
        CreateCommercialInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<CommercialInvoiceDto>.Failure("Authenticated actor ID is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Title))
        {
            return Result<CommercialInvoiceDto>.Failure("Invoice title is required.");
        }

        if (request.LineItems is null || request.LineItems.Count == 0)
        {
            return Result<CommercialInvoiceDto>.Failure("At least one invoice line item is required.");
        }

        // The fee is the platform's to set, never the caller's; no fee is levied until a rail exists.
        const long feeMinorUnits = 0;

        var normalizedLineItems = new List<InvoiceLineItemDto>(request.LineItems.Count);
        long subtotal = 0;
        foreach (var item in request.LineItems)
        {
            if (string.IsNullOrWhiteSpace(item.Description))
            {
                return Result<CommercialInvoiceDto>.Failure("Each line item must include a description.");
            }

            if (item.Quantity < 1 || item.UnitPriceMinorUnits < 0)
            {
                return Result<CommercialInvoiceDto>.Failure("Line item quantity must be >= 1 and unit price >= 0.");
            }

            var lineAmount = checked((long)item.Quantity * item.UnitPriceMinorUnits);
            subtotal = checked(subtotal + lineAmount);
            normalizedLineItems.Add(new InvoiceLineItemDto(
                item.Description.Trim(),
                item.Quantity,
                item.UnitPriceMinorUnits,
                lineAmount));
        }

        var total = checked(subtotal + feeMinorUnits);
        var currency = SupportedCurrency;
        var now = DateTime.UtcNow;
        var invoiceId = $"inv_{Guid.NewGuid():N}";
        var invoiceNumber = $"INV-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        var linkResult = await MintCoreAsync(
            actorUserId,
            new MintSignedAccessLinkRequest(
                Scope: CommercialAccessLinkScopes.InvoicePay,
                TargetResourceId: invoiceId,
                ReturnUrl: request.ReturnUrl,
                ExpiresInMinutes: 60),
            cancellationToken);

        var entity = new CommercialInvoice
        {
            id = invoiceId,
            userId = actorUserId.Trim(),
            projectId = string.IsNullOrWhiteSpace(request.ProjectId) ? null : request.ProjectId.Trim(),
            invoiceNumber = invoiceNumber,
            title = request.Title.Trim(),
            currencyCode = currency,
            subtotalMinorUnits = subtotal,
            feeMinorUnits = feeMinorUnits,
            totalMinorUnits = total,
            status = CommercialInvoiceStatuses.Open,
            dueAt = request.DueAt?.ToUniversalTime(),
            signedPaymentLink = linkResult.IsSuccess ? linkResult.Value?.SignedUrl : null,
            lineItemsJson = JsonSerializer.Serialize(normalizedLineItems, JsonOptions),
            createdAt = now
        };

        await _invoiceRepository.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<CommercialInvoiceDto>.Success(MapInvoiceDto(entity));
    }

    public async Task<Result<IReadOnlyList<CommercialInvoiceDto>>> ListInvoicesAsync(
        string actorUserId,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<IReadOnlyList<CommercialInvoiceDto>>.Failure("Authenticated actor ID is required.");
        }

        var trimmedUserId = actorUserId.Trim();
        var trimmedStatus = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToLowerInvariant();

        var records = await _invoiceRepository.FindAsync(
            inv => inv.userId == trimmedUserId
                   && (trimmedStatus == null || inv.status == trimmedStatus),
            cancellationToken);

        var dtos = records
            .OrderByDescending(inv => inv.createdAt)
            .Select(MapInvoiceDto)
            .ToArray();

        return Result<IReadOnlyList<CommercialInvoiceDto>>.Success(dtos);
    }

    public async Task<Result<CommercialInvoiceDto>> GetInvoiceAsync(
        string actorUserId,
        string invoiceId,
        CancellationToken cancellationToken = default)
    {
        var ownershipCheck = await LoadOwnedInvoiceAsync(actorUserId, invoiceId, cancellationToken);
        if (!ownershipCheck.IsSuccess)
        {
            return Result<CommercialInvoiceDto>.Failure(ownershipCheck.Error ?? "Invoice not found.");
        }

        return Result<CommercialInvoiceDto>.Success(MapInvoiceDto(ownershipCheck.Value!));
    }

    public async Task<Result<CommercialInvoiceDto>> MarkInvoicePaidAsync(
        string actorUserId,
        string invoiceId,
        CancellationToken cancellationToken = default)
    {
        var ownershipCheck = await LoadOwnedInvoiceAsync(actorUserId, invoiceId, cancellationToken);
        if (!ownershipCheck.IsSuccess)
        {
            return Result<CommercialInvoiceDto>.Failure(ownershipCheck.Error ?? "Invoice not found.");
        }

        // The caller is always the issuer; only an attestation switch lets them stand in for the payer.
        if (!AdminMoneySwitches.IsOn(_configuration, AdminMoneySwitches.IssuerAttestedPayKey))
        {
            return Result<CommercialInvoiceDto>.Forbidden(AdminMoneySwitches.IssuerAttestedPayRefusal);
        }

        var entity = ownershipCheck.Value!;
        if (string.Equals(entity.status, CommercialInvoiceStatuses.Void, StringComparison.OrdinalIgnoreCase)
            || string.Equals(entity.status, CommercialInvoiceStatuses.Expired, StringComparison.OrdinalIgnoreCase))
        {
            return Result<CommercialInvoiceDto>.Failure($"Cannot pay invoice in '{entity.status}' status.");
        }

        if (!string.Equals(entity.status, CommercialInvoiceStatuses.Paid, StringComparison.OrdinalIgnoreCase))
        {
            entity.status = CommercialInvoiceStatuses.Paid;
            entity.paidAt = DateTime.UtcNow;
            await _invoiceRepository.UpdateAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result<CommercialInvoiceDto>.Success(MapInvoiceDto(entity));
    }

    public async Task<Result<CommercialInvoiceDto>> VoidInvoiceAsync(
        string actorUserId,
        string invoiceId,
        CancellationToken cancellationToken = default)
    {
        var ownershipCheck = await LoadOwnedInvoiceAsync(actorUserId, invoiceId, cancellationToken);
        if (!ownershipCheck.IsSuccess)
        {
            return Result<CommercialInvoiceDto>.Failure(ownershipCheck.Error ?? "Invoice not found.");
        }

        var entity = ownershipCheck.Value!;
        if (string.Equals(entity.status, CommercialInvoiceStatuses.Paid, StringComparison.OrdinalIgnoreCase))
        {
            return Result<CommercialInvoiceDto>.Failure("Cannot void an invoice that has already been paid.");
        }

        if (!string.Equals(entity.status, CommercialInvoiceStatuses.Void, StringComparison.OrdinalIgnoreCase))
        {
            entity.status = CommercialInvoiceStatuses.Void;
            entity.voidedAt = DateTime.UtcNow;
            await _invoiceRepository.UpdateAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result<CommercialInvoiceDto>.Success(MapInvoiceDto(entity));
    }

    public async Task<Result<PaymentRequestRecordDto>> CreatePaymentRequestAsync(
        string actorUserId,
        CreatePaymentRequestInput request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<PaymentRequestRecordDto>.Failure("Authenticated actor ID is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Title))
        {
            return Result<PaymentRequestRecordDto>.Failure("Payment request title is required.");
        }

        if (request.AmountMinorUnits < 1)
        {
            return Result<PaymentRequestRecordDto>.Failure("Payment request amount must be at least 1 minor unit.");
        }

        var now = DateTime.UtcNow;
        var requestId = $"req_{Guid.NewGuid():N}";
        var requestNumber = $"{PaymentRequestNumberPrefix}{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var currency = SupportedCurrency;

        var linkResult = await MintCoreAsync(
            actorUserId,
            new MintSignedAccessLinkRequest(
                Scope: CommercialAccessLinkScopes.InvoicePay,
                TargetResourceId: requestId,
                ReturnUrl: request.ReturnUrl,
                ExpiresInMinutes: 60),
            cancellationToken);

        var lineItems = new[]
        {
            new InvoiceLineItemDto(
                string.IsNullOrWhiteSpace(request.Memo) ? request.Title.Trim() : request.Memo.Trim(),
                1,
                request.AmountMinorUnits,
                request.AmountMinorUnits)
        };

        var entity = new CommercialInvoice
        {
            id = requestId,
            userId = actorUserId.Trim(),
            projectId = string.IsNullOrWhiteSpace(request.ProjectId) ? null : request.ProjectId.Trim(),
            invoiceNumber = requestNumber,
            title = request.Title.Trim(),
            currencyCode = currency,
            subtotalMinorUnits = request.AmountMinorUnits,
            feeMinorUnits = 0,
            totalMinorUnits = request.AmountMinorUnits,
            status = CommercialInvoiceStatuses.Open,
            dueAt = request.DueAt?.ToUniversalTime(),
            signedPaymentLink = linkResult.IsSuccess ? linkResult.Value?.SignedUrl : null,
            lineItemsJson = JsonSerializer.Serialize(lineItems, JsonOptions),
            createdAt = now
        };

        await _invoiceRepository.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<PaymentRequestRecordDto>.Success(MapPaymentRequestDto(entity));
    }

    public async Task<Result<IReadOnlyList<PaymentRequestRecordDto>>> ListPaymentRequestsAsync(
        string actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<IReadOnlyList<PaymentRequestRecordDto>>.Failure("Authenticated actor ID is required.");
        }

        var trimmedUserId = actorUserId.Trim();
        var records = await _invoiceRepository.FindAsync(
            inv => inv.userId == trimmedUserId && inv.invoiceNumber.StartsWith(PaymentRequestNumberPrefix),
            cancellationToken);

        var dtos = records
            .OrderByDescending(inv => inv.createdAt)
            .Select(MapPaymentRequestDto)
            .ToArray();

        return Result<IReadOnlyList<PaymentRequestRecordDto>>.Success(dtos);
    }

    public async Task<Result<OwnershipReceiptDocumentDto>> IssueOwnershipReceiptAsync(
        string actorUserId,
        IssueOwnershipReceiptRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<OwnershipReceiptDocumentDto>.Failure("Authenticated actor ID is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.AllocationOrSaleId))
        {
            return Result<OwnershipReceiptDocumentDto>.Failure("Allocation or sale ID is required.");
        }

        var trimmedActor = actorUserId.Trim();
        var targetRef = request.AllocationOrSaleId.Trim();

        // A receipt attests ownership, so every attested field comes from the member's own allocation or completed sale
        // row. Units, class, project, chain proof and fiat value in the request are claims and are never copied in.
        var facts = await ResolveReceiptFactsAsync(trimmedActor, targetRef, cancellationToken);
        if (facts is null)
        {
            // One answer for "absent" and "someone else's", so a record id cannot be probed across accounts.
            return Result<OwnershipReceiptDocumentDto>.Failure("Allocation or completed sale not found for this account.");
        }

        var fiatMinorUnits = facts.FiatMinorUnits;
        var holderClass = facts.HolderClass;
        if (!AllowedHolderClasses.Contains(holderClass))
        {
            return Result<OwnershipReceiptDocumentDto>.Failure($"Holder class '{holderClass}' cannot be receipted.");
        }

        var unitsFormatted = facts.Units;
        // Server-derived: sale and allocation values are stored in USD reference units, never in a caller-named currency.
        const string currency = "USD";
        var now = DateTime.UtcNow;
        var receiptId = $"rcpt_{Guid.NewGuid():N}";
        var receiptNumber = $"RCPT-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        var projectId = facts.ProjectId;
        var projectTokenConfigId = facts.ProjectTokenConfigId;
        var chainTxHash = facts.ChainTxHash;

        var verificationStatus = !string.IsNullOrWhiteSpace(chainTxHash)
            ? OwnershipReceiptVerificationStatuses.Verified
            : OwnershipReceiptVerificationStatuses.RecordedPendingChain;

        var contentHash = ComputeReceiptContentHash(
            receiptNumber,
            trimmedActor,
            targetRef,
            holderClass,
            unitsFormatted,
            fiatMinorUnits,
            currency,
            now);

        var entity = new OwnershipReceiptRecord
        {
            id = receiptId,
            userId = trimmedActor,
            projectId = projectId,
            projectTokenConfigId = projectTokenConfigId,
            holderClass = holderClass,
            receiptNumber = receiptNumber,
            allocationOrSaleId = targetRef,
            unitsAmount = unitsFormatted,
            fiatMinorUnits = fiatMinorUnits,
            currencyCode = currency,
            contentHash = contentHash,
            azoaReceiptId = null,
            verificationStatus = verificationStatus,
            issuedAt = now
        };

        await _receiptRepository.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<OwnershipReceiptDocumentDto>.Success(MapReceiptDto(
            entity,
            facts.AssetSymbol,
            chainTxHash));
    }

    private sealed record ReceiptFacts(
        string Units, string HolderClass, long FiatMinorUnits, string? ProjectId, string? ProjectTokenConfigId, string? ChainTxHash, string AssetSymbol);

    // GetByIdAsync is a bare FindAsync: navigation properties are not loaded, so the config is read explicitly.
    private async Task<ProjectTokenConfig?> LoadTokenConfigAsync(string? configId, CancellationToken cancellationToken)
        => _tokenConfigRepository is null || string.IsNullOrWhiteSpace(configId)
            ? null
            : await _tokenConfigRepository.GetByIdAsync(configId, cancellationToken);

    private static string SymbolOf(ProjectTokenConfig? config)
        => string.IsNullOrWhiteSpace(config?.unitName) ? "UNIT" : config.unitName;

    private async Task<ReceiptFacts?> ResolveReceiptFactsAsync(string actorUserId, string recordId, CancellationToken cancellationToken)
    {
        if (_allocationRepository is not null)
        {
            var allocation = await _allocationRepository.GetByIdAsync(recordId, cancellationToken);
            // Only a distributed allocation is ownership; RESERVED, REVOKED and BURNED rows never receipt.
            if (allocation is not null
                && allocation.status == AllocationStatus.DISTRIBUTED
                && string.Equals(allocation.recipientUserId, actorUserId, StringComparison.Ordinal))
            {
                var config = await LoadTokenConfigAsync(allocation.projectTokenConfigId, cancellationToken);
                return new ReceiptFacts(
                    allocation.tokenAmount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    allocation.holderClass.ToString().ToUpperInvariant(),
                    0,
                    config?.projectId,
                    allocation.projectTokenConfigId,
                    allocation.distributionTxHash,
                    SymbolOf(config));
            }
        }

        if (_payoutRepository is not null)
        {
            var sale = await _payoutRepository.GetByIdAsync(recordId, cancellationToken);
            if (sale is not null
                && sale.status == PayoutStatus.COMPLETED
                && string.Equals(sale.userId, actorUserId, StringComparison.Ordinal))
            {
                var saleConfig = await LoadTokenConfigAsync(sale.sourceProjectTokenConfigId, cancellationToken);
                return new ReceiptFacts(
                    sale.sourceTokenAmount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    sale.holderClass.ToString().ToUpperInvariant(),
                    sale.usdReferenceMinorUnits ?? 0,
                    saleConfig?.projectId,
                    sale.sourceProjectTokenConfigId,
                    sale.conversionTxHash,
                    SymbolOf(saleConfig));
            }
        }

        return null;
    }

    public async Task<Result<IReadOnlyList<OwnershipReceiptDocumentDto>>> ListOwnershipReceiptsAsync(
        string actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<IReadOnlyList<OwnershipReceiptDocumentDto>>.Failure("Authenticated actor ID is required.");
        }

        var trimmedUserId = actorUserId.Trim();
        var records = await _receiptRepository.FindAsync(r => r.userId == trimmedUserId, cancellationToken);

        var dtos = records
            .OrderByDescending(r => r.issuedAt)
            .Select(r => MapReceiptDto(r))
            .ToArray();

        return Result<IReadOnlyList<OwnershipReceiptDocumentDto>>.Success(dtos);
    }

    public async Task<Result<OwnershipReceiptDocumentDto>> VerifyOwnershipReceiptAsync(
        string actorUserId,
        string receiptIdOrNumber,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId) || string.IsNullOrWhiteSpace(receiptIdOrNumber))
        {
            return Result<OwnershipReceiptDocumentDto>.Failure("Actor ID and receipt identifier are required.");
        }

        var trimmedUserId = actorUserId.Trim();
        var lookup = receiptIdOrNumber.Trim();
        var record = await _receiptRepository.FindOneAsync(
            r => r.userId == trimmedUserId && (r.id == lookup || r.receiptNumber == lookup),
            cancellationToken);

        if (record is null)
        {
            return Result<OwnershipReceiptDocumentDto>.Failure("Ownership receipt not found.");
        }

        var expectedHash = ComputeReceiptContentHash(
            record.receiptNumber,
            record.userId,
            record.allocationOrSaleId,
            record.holderClass,
            record.unitsAmount,
            record.fiatMinorUnits,
            record.currencyCode,
            record.issuedAt);

        if (!string.Equals(expectedHash, record.contentHash, StringComparison.Ordinal))
        {
            return Result<OwnershipReceiptDocumentDto>.Failure("Ownership receipt content hash verification failed.");
        }

        return Result<OwnershipReceiptDocumentDto>.Success(MapReceiptDto(record));
    }

    public async Task<Result<AccountDocumentReportDto>> GenerateAccountDocumentAsync(
        string actorUserId,
        GenerateAccountDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<AccountDocumentReportDto>.Failure("Authenticated actor ID is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.DocumentType))
        {
            return Result<AccountDocumentReportDto>.Failure("Document type is required.");
        }

        var normalizedType = request.DocumentType.Trim().ToLowerInvariant();
        if (!AccountDocumentTypes.All.Contains(normalizedType))
        {
            return Result<AccountDocumentReportDto>.Failure($"Unsupported account document type '{request.DocumentType}'.");
        }

        var trimmedActor = actorUserId.Trim();
        var periodStart = request.PeriodStart?.ToUniversalTime();
        var periodEnd = request.PeriodEnd?.ToUniversalTime();
        if (periodStart.HasValue && periodEnd.HasValue && periodEnd.Value < periodStart.Value)
        {
            return Result<AccountDocumentReportDto>.Failure("periodEnd cannot precede periodStart.");
        }

        var invoices = await _invoiceRepository.FindAsync(
            i => i.userId == trimmedActor
                 && (!periodStart.HasValue || i.createdAt >= periodStart.Value)
                 && (!periodEnd.HasValue || i.createdAt <= periodEnd.Value),
            cancellationToken);

        var receipts = await _receiptRepository.FindAsync(
            r => r.userId == trimmedActor
                 && (!periodStart.HasValue || r.issuedAt >= periodStart.Value)
                 && (!periodEnd.HasValue || r.issuedAt <= periodEnd.Value),
            cancellationToken);

        var payouts = _payoutRepository is not null
            ? await _payoutRepository.FindAsync(
                p => p.userId == trimmedActor
                     && (!periodStart.HasValue || p.requestedAt >= periodStart.Value)
                     && (!periodEnd.HasValue || p.requestedAt <= periodEnd.Value),
                cancellationToken)
            : Array.Empty<PayoutRequest>();

        var allocations = _allocationRepository is not null
            ? await _allocationRepository.FindAsync(a => a.recipientUserId == trimmedActor, cancellationToken)
            : Array.Empty<TokenAllocation>();

        var deferrals = _deferralLedger?.EvaluateAndRecordConfiguredGaps() ?? Array.Empty<ProviderDeferralEntryDto>();

        var metrics = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["invoiceCount"] = invoices.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["openInvoiceCount"] = invoices.Count(i => i.status == CommercialInvoiceStatuses.Open).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["paidInvoiceMinorUnits"] = invoices.Where(i => i.status == CommercialInvoiceStatuses.Paid).Sum(i => i.totalMinorUnits).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["ownershipReceiptCount"] = receipts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["receiptTotalMinorUnits"] = receipts.Sum(r => r.fiatMinorUnits).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["payoutRequestCount"] = payouts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["allocationCount"] = allocations.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["unresolvedDeferralCount"] = deferrals.Count(d => d.Status == "deferred").ToString(System.Globalization.CultureInfo.InvariantCulture)
        };

        var docId = $"doc_{Guid.NewGuid():N}";
        var generatedAt = DateTime.UtcNow;
        var summaryJson = JsonSerializer.Serialize(metrics, JsonOptions);
        var contentHash = $"sha256:{ShortHash($"{docId}|{trimmedActor}|{normalizedType}|{summaryJson}|{generatedAt:O}")}";

        var downloadLinkResult = await MintCoreAsync(
            trimmedActor,
            new MintSignedAccessLinkRequest(
                Scope: CommercialAccessLinkScopes.StatementView,
                TargetResourceId: docId,
                ExpiresInMinutes: 60),
            cancellationToken);

        var title = string.IsNullOrWhiteSpace(request.Title)
            ? DefaultDocumentTitles[normalizedType]
            : request.Title.Trim();

        var entity = new AccountDocumentRecord
        {
            id = docId,
            userId = trimmedActor,
            documentType = normalizedType,
            title = title,
            periodStart = periodStart,
            periodEnd = periodEnd,
            summaryJson = summaryJson,
            contentHash = contentHash,
            downloadUrl = downloadLinkResult.IsSuccess ? downloadLinkResult.Value?.SignedUrl : null,
            generatedAt = generatedAt
        };

        await _documentRepository.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<AccountDocumentReportDto>.Success(MapDocumentDto(entity, metrics));
    }

    public async Task<Result<IReadOnlyList<AccountDocumentReportDto>>> ListAccountDocumentsAsync(
        string actorUserId,
        string? documentType = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Result<IReadOnlyList<AccountDocumentReportDto>>.Failure("Authenticated actor ID is required.");
        }

        var trimmedActor = actorUserId.Trim();
        var trimmedType = string.IsNullOrWhiteSpace(documentType) ? null : documentType.Trim().ToLowerInvariant();
        var records = await _documentRepository.FindAsync(
            d => d.userId == trimmedActor && (trimmedType == null || d.documentType == trimmedType),
            cancellationToken);

        var dtos = records
            .OrderByDescending(d => d.generatedAt)
            .Select(d => MapDocumentDto(d, DeserializeMetrics(d.summaryJson)))
            .ToArray();

        return Result<IReadOnlyList<AccountDocumentReportDto>>.Success(dtos);
    }

    public Task<Result<IReadOnlyList<ProviderDeferralEntryDto>>> GetDeferralLedgerAsync(
        CancellationToken cancellationToken = default)
    {
        var entries = _deferralLedger?.EvaluateAndRecordConfiguredGaps()
            ?? Array.Empty<ProviderDeferralEntryDto>();
        return Task.FromResult(Result<IReadOnlyList<ProviderDeferralEntryDto>>.Success(entries));
    }

    private async Task<Result<CommercialInvoice>> LoadOwnedInvoiceAsync(
        string actorUserId,
        string invoiceId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(actorUserId) || string.IsNullOrWhiteSpace(invoiceId))
        {
            return Result<CommercialInvoice>.Failure("Actor ID and invoice ID are required.");
        }

        var record = await _invoiceRepository.GetByIdAsync(invoiceId.Trim(), cancellationToken);
        if (record is null || !string.Equals(record.userId, actorUserId.Trim(), StringComparison.Ordinal))
        {
            return Result<CommercialInvoice>.Failure("Invoice not found.");
        }

        return Result<CommercialInvoice>.Success(record);
    }

    private bool TryResolveSigningKey(out byte[] keyBytes, out bool usingFallback, out string? error)
    {
        var configuredKey = FirstNonEmpty(
            "CommercialLinks:HmacKey",
            "Azoa:CommercialLinks:HmacKey");

        if (!string.IsNullOrWhiteSpace(configuredKey))
        {
            keyBytes = DeriveLinkKey(Encoding.UTF8.GetBytes(configuredKey));
            usingFallback = false;
            error = null;
            return true;
        }

        // Fail closed: a fallback key (shared actor key or the public one) is allowed only when the environment is NAMED non-production.
        // An unset name is how a real deployment looks, so it must not select a key that is in the source.
        var environmentName = FirstNonEmpty("ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT");
        if (!NonProductionEnvironments.Contains(environmentName ?? string.Empty))
        {
            keyBytes = Array.Empty<byte>();
            usingFallback = false;
            error = "COMMERCIAL_LINK_SIGNING_KEY_REQUIRED: CommercialLinks:HmacKey must be configured outside Development and Test.";
            return false;
        }

        var sharedActorKey = FirstNonEmpty("ACTOR_ASSERTION_HMAC_KEY");
        if (!string.IsNullOrWhiteSpace(sharedActorKey))
        {
            keyBytes = DeriveLinkKey(Encoding.UTF8.GetBytes(sharedActorKey));
            usingFallback = true;
            error = null;
            return true;
        }

        keyBytes = DeriveLinkKey(Encoding.UTF8.GetBytes("ArdaNova:NonProd:CommercialLinkFallbackKey:v1"));
        usingFallback = true;
        error = null;
        return true;
    }

    // Domain separation: a link key is never the raw secret, so a shared ACTOR_ASSERTION_HMAC_KEY never signs link bytes directly.
    private static byte[] DeriveLinkKey(byte[] secret)
        => HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes("ardanova:commercial-link:v2"));

    private static bool IsSafeTargetResourceId(string? target)
        => target is null || (target.Length <= 128 && target.All(c => !char.IsControl(c) && c != '|'));

    // Same-origin paths under an explicit prefix allow-list, judged after percent-decoding; see Implementations/AGENTS.md §Access links.
    private bool IsAllowedReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return true;
        }

        var candidate = returnUrl.Trim();
        if (candidate.Length > 512 || candidate.Any(c => char.IsControl(c) || c == '|'))
        {
            return false;
        }

        string pathAndQuery;
        if (candidate.StartsWith('/'))
        {
            pathAndQuery = candidate;
        }
        else if (Uri.TryCreate(candidate, UriKind.Absolute, out var target)
            && ResolveAccessLinkBaseUrl() is { } configuredBase
            && Uri.TryCreate(configuredBase, UriKind.Absolute, out var origin)
            && target.Scheme == origin.Scheme
            && string.Equals(target.Authority, origin.Authority, StringComparison.OrdinalIgnoreCase))
        {
            pathAndQuery = target.PathAndQuery;
        }
        else
        {
            return false;
        }

        // Encoded slashes and backslashes are refused outright; everything else is judged after decoding.
        if (pathAndQuery.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || pathAndQuery.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var decoded = Uri.UnescapeDataString(pathAndQuery);

        // A '%' left after one decode is layered encoding; refuse it rather than guess how many rounds a browser applies.
        if (decoded.Contains('%')
            || decoded.Any(c => char.IsControl(c) || c == '\\' || c == '|')
            || !decoded.StartsWith('/')
            || decoded.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        var path = decoded.Split('?', '#')[0];
        if (path.Split('/').Any(segment => segment is ".." or "."))
        {
            return false;
        }

        return AllowedReturnPathPrefixes.Any(prefix =>
            path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal));
    }

    private const string AccessLinkBaseUrlRequiredError =
        "COMMERCIAL_LINK_BASE_URL_REQUIRED: CommercialLinks:BaseUrl (or Frontend:BaseUrl) must be configured to mint access links.";

    // Configured address only; null when none is set, so no link is ever minted for an invented host.
    private string? ResolveAccessLinkBaseUrl()
    {
        var configured = FirstNonEmpty(
            "CommercialLinks:BaseUrl",
            "Azoa:CommercialLinks:BaseUrl",
            "Frontend:BaseUrl",
            "FRONTEND_URL",
            "NEXT_PUBLIC_APP_URL");

        if (!string.IsNullOrWhiteSpace(configured) && Uri.TryCreate(configured, UriKind.Absolute, out var uri))
        {
            return uri.ToString().TrimEnd('/');
        }

        return null;
    }

    private string? FirstNonEmpty(params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = _configuration[key];
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static string ComputeAccessLinkSignature(
        byte[] signingKey,
        string externalSubject,
        string scope,
        string? targetResourceId,
        string? returnUrl,
        string rideAlongToken,
        DateTime expiresAtUtc)
    {
        // returnUrl is signed ("" when absent); IsAllowedReturnUrl refuses '|' so the fields cannot shift.
        var canonical = $"{externalSubject}|{scope}|{targetResourceId ?? string.Empty}|{returnUrl ?? string.Empty}|{rideAlongToken}|{expiresAtUtc:O}";
        var hash = HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(canonical));
        return ToBase64Url(hash);
    }

    private static string BuildSignedAccessUrl(
        string baseUrl,
        string scope,
        string externalSubject,
        string? targetResourceId,
        string? returnUrl,
        string rideAlongToken,
        DateTime expiresAtUtc,
        string signature)
    {
        var query = new List<string>
        {
            $"subject={Uri.EscapeDataString(externalSubject)}",
            $"token={Uri.EscapeDataString(rideAlongToken)}",
            $"expiresAt={Uri.EscapeDataString(expiresAtUtc.ToString("O"))}",
            $"sig={Uri.EscapeDataString(signature)}"
        };

        if (!string.IsNullOrWhiteSpace(targetResourceId))
        {
            query.Add($"resource={Uri.EscapeDataString(targetResourceId)}");
        }

        if (!string.IsNullOrWhiteSpace(returnUrl))
        {
            query.Add($"returnUrl={Uri.EscapeDataString(returnUrl)}");
        }

        return $"{baseUrl}/access/{Uri.EscapeDataString(scope)}?{string.Join("&", query)}";
    }

    private static string ComputeReceiptContentHash(
        string receiptNumber,
        string userId,
        string allocationOrSaleId,
        string holderClass,
        string unitsAmount,
        long fiatMinorUnits,
        string currencyCode,
        DateTime issuedAtUtc)
    {
        var canonical = string.Join("|",
            receiptNumber,
            userId,
            allocationOrSaleId,
            holderClass,
            unitsAmount,
            fiatMinorUnits.ToString(System.Globalization.CultureInfo.InvariantCulture),
            currencyCode,
            issuedAtUtc.ToUniversalTime().ToString("O"));
        return $"sha256:{ShortHash(canonical)}";
    }

    private static string ShortHash(string payload)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string ToBase64Url(byte[] data)
        => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The only currency the platform issues documents in; callers never name one.</summary>
    private const string SupportedCurrency = "USD";

    private static CommercialInvoiceDto MapInvoiceDto(CommercialInvoice entity)
    {
        var items = DeserializeLineItems(entity.lineItemsJson);
        return new CommercialInvoiceDto(
            Id: entity.id,
            InvoiceNumber: entity.invoiceNumber,
            Title: entity.title,
            IssuerSubject: entity.userId,
            PayerSubject: entity.userId,
            ProjectId: entity.projectId,
            CurrencyCode: entity.currencyCode,
            SubtotalMinorUnits: entity.subtotalMinorUnits,
            FeeMinorUnits: entity.feeMinorUnits,
            TotalMinorUnits: entity.totalMinorUnits,
            TokenEquivalentUnits: null,
            LineItems: items,
            Status: entity.status,
            DueAt: entity.dueAt,
            PaymentLinkUrl: entity.signedPaymentLink,
            CreatedAt: entity.createdAt,
            PaidAt: entity.paidAt,
            VoidedAt: entity.voidedAt);
    }

    private static PaymentRequestRecordDto MapPaymentRequestDto(CommercialInvoice entity)
    {
        var items = DeserializeLineItems(entity.lineItemsJson);
        return new PaymentRequestRecordDto(
            Id: entity.id,
            RequestNumber: entity.invoiceNumber,
            Title: entity.title,
            RequesterSubject: entity.userId,
            PayerSubject: entity.userId,
            CurrencyCode: entity.currencyCode,
            AmountMinorUnits: entity.totalMinorUnits,
            TokenEquivalentUnits: null,
            Memo: items.FirstOrDefault()?.Description,
            Status: entity.status,
            DueAt: entity.dueAt,
            PaymentLinkUrl: entity.signedPaymentLink,
            CreatedAt: entity.createdAt,
            PaidAt: entity.paidAt);
    }

    private static OwnershipReceiptDocumentDto MapReceiptDto(
        OwnershipReceiptRecord entity,
        string assetSymbol = "UNIT",
        string? chainTxHash = null)
        => new(
            ReceiptId: entity.id,
            ReceiptNumber: entity.receiptNumber,
            AllocationOrSaleId: entity.allocationOrSaleId,
            HolderSubject: entity.userId,
            HolderClass: entity.holderClass,
            ProjectId: entity.projectId,
            ProjectTokenConfigId: entity.projectTokenConfigId,
            AssetSymbol: assetSymbol,
            AssetResourceId: entity.projectTokenConfigId,
            UnitsFormatted: entity.unitsAmount,
            FiatMinorUnits: entity.fiatMinorUnits,
            CurrencyCode: entity.currencyCode,
            ChainTxHash: chainTxHash,
            AzoaReceiptId: entity.azoaReceiptId,
            ContentHash: entity.contentHash,
            IssuedAt: entity.issuedAt,
            VerificationStatus: entity.verificationStatus);

    private static AccountDocumentReportDto MapDocumentDto(
        AccountDocumentRecord entity,
        IReadOnlyDictionary<string, string> metrics)
        => new(
            DocumentId: entity.id,
            Subject: entity.userId,
            DocumentType: entity.documentType,
            Title: entity.title,
            PeriodStart: entity.periodStart,
            PeriodEnd: entity.periodEnd,
            SummaryMetrics: metrics,
            ContentHash: entity.contentHash,
            DownloadUrl: entity.downloadUrl,
            GeneratedAt: entity.generatedAt);

    private static IReadOnlyList<InvoiceLineItemDto> DeserializeLineItems(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<InvoiceLineItemDto>();
        }

        return JsonSerializer.Deserialize<InvoiceLineItemDto[]>(json, JsonOptions)
            ?? Array.Empty<InvoiceLineItemDto>();
    }

    private static IReadOnlyDictionary<string, string> DeserializeMetrics(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>();
        }

        return JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions)
            ?? new Dictionary<string, string>();
    }
}
