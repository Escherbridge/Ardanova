using System.Text.Json.Serialization;

namespace ArdaNova.Application.DTOs;

/// <summary>
/// Canonical deferral reason codes logged when vendor or transport credentials are pending.
/// </summary>
public static class AzoaDeferralReasons
{
    public const string AzoaNodeTransportUnconfigured = "AZOA_NODE_TRANSPORT_UNCONFIGURED";
    public const string IdentomatVendorCredentialsPending = "IDENTOMAT_VENDOR_CREDENTIALS_PENDING";
    public const string IdentomatClientNotImplemented = "IDENTOMAT_CLIENT_NOT_IMPLEMENTED";
    public const string LiveBankPayoutCredentialsPending = "LIVE_BANK_PAYOUT_CREDENTIALS_PENDING";
    public const string CommercialLinkSigningKeyFallback = "COMMERCIAL_LINK_SIGNING_KEY_FALLBACK";
}

/// <summary>
/// Supported scoped signed access link purposes matching commercial-primitives.v1.json.
/// </summary>
public static class CommercialAccessLinkScopes
{
    public const string Kyc = "kyc";
    public const string Consent = "consent";
    public const string AddFunds = "add_funds";
    public const string CashOut = "cash_out";
    public const string InvoicePay = "invoice_pay";
    public const string ReceiptView = "receipt_view";
    public const string StatementView = "statement_view";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Kyc,
        Consent,
        AddFunds,
        CashOut,
        InvoicePay,
        ReceiptView,
        StatementView
    };
}

/// <summary>
/// Commercial invoice lifecycle states.
/// </summary>
public static class CommercialInvoiceStatuses
{
    public const string Draft = "draft";
    public const string Open = "open";
    public const string Paid = "paid";
    public const string Void = "void";
    public const string Expired = "expired";
}

/// <summary>
/// Ownership receipt verification statuses.
/// </summary>
public static class OwnershipReceiptVerificationStatuses
{
    public const string Verified = "verified";
    public const string RecordedPendingChain = "recorded_pending_chain";
    public const string SandboxSimulated = "sandbox_simulated";
}

/// <summary>
/// Account document report types matching commercial-primitives.v1.json.
/// </summary>
public static class AccountDocumentTypes
{
    public const string MonthlyStatement = "monthly_statement";
    public const string PayoutLedgerReport = "payout_ledger_report";
    public const string OwnershipCertificate = "ownership_certificate";
    public const string KycConsentAttestation = "kyc_consent_attestation";
    public const string TaxActivitySummary = "tax_activity_summary";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        MonthlyStatement,
        PayoutLedgerReport,
        OwnershipCertificate,
        KycConsentAttestation,
        TaxActivitySummary
    };
}

public sealed record ProviderDeferralEntryDto(
    string Id,
    string Provider,
    string Capability,
    string ReasonCode,
    string Message,
    IReadOnlyList<string> MissingConfigurationKeys,
    DateTime LoggedAt,
    string Status);

public sealed record MintSignedAccessLinkRequest(
    string Scope,
    string? TargetResourceId = null,
    string? ReturnUrl = null,
    int? ExpiresInMinutes = null);

public sealed record VerifySignedAccessLinkRequest(
    string ExternalSubject,
    string Scope,
    string? TargetResourceId,
    string RideAlongToken,
    DateTime ExpiresAt,
    string Signature,
    string? ReturnUrl = null);

public sealed record VerifySignedAccessLinkResponse(
    bool Valid,
    string ExternalSubject,
    string Scope);

public sealed record SignedAccessLinkDto(
    string LinkId,
    string ExternalSubject,
    string Scope,
    string? TargetResourceId,
    string? ReturnUrl,
    string SignedUrl,
    string Signature,
    string RideAlongToken,
    DateTime ExpiresAt,
    DateTime CreatedAt,
    string Provider,
    string DeferralStatus,
    string? DeferredReason);

public sealed record StartIdentomatSessionRequest(
    string? ReturnUrl = null,
    string? Locale = null);

public sealed record IdentomatSessionStatusDto(
    string Provider,
    string Status,
    string? SessionId,
    string? VerificationUrl,
    string? SignedAccessUrl,
    bool DeferralLogged,
    string? DeferredReason,
    DateTime? DeferralLoggedAt,
    DateTime? ExpiresAt);

public sealed record InvoiceLineItemDto(
    string Description,
    int Quantity,
    long UnitPriceMinorUnits,
    long AmountMinorUnits);

public sealed record CreateCommercialInvoiceRequest(
    string Title,
    string? ProjectId = null,
    string? CurrencyCode = "USD",
    IReadOnlyList<InvoiceLineItemDto>? LineItems = null,
    long? FeeMinorUnits = null,
    DateTime? DueAt = null,
    string? ReturnUrl = null);

public sealed record CommercialInvoiceDto(
    string Id,
    string InvoiceNumber,
    string Title,
    string IssuerSubject,
    string PayerSubject,
    string? ProjectId,
    string CurrencyCode,
    long SubtotalMinorUnits,
    long FeeMinorUnits,
    long TotalMinorUnits,
    string? TokenEquivalentUnits,
    IReadOnlyList<InvoiceLineItemDto> LineItems,
    string Status,
    DateTime? DueAt,
    string? PaymentLinkUrl,
    DateTime CreatedAt,
    DateTime? PaidAt,
    DateTime? VoidedAt);

public sealed record CreatePaymentRequestInput(
    string Title,
    long AmountMinorUnits,
    string? ProjectId = null,
    string? CurrencyCode = "USD",
    string? Memo = null,
    DateTime? DueAt = null,
    string? ReturnUrl = null);

public sealed record PaymentRequestRecordDto(
    string Id,
    string RequestNumber,
    string Title,
    string RequesterSubject,
    string PayerSubject,
    string CurrencyCode,
    long AmountMinorUnits,
    string? TokenEquivalentUnits,
    string? Memo,
    string Status,
    DateTime? DueAt,
    string? PaymentLinkUrl,
    DateTime CreatedAt,
    DateTime? PaidAt);

public sealed record IssueOwnershipReceiptRequest(
    string AllocationOrSaleId,
    string? ProjectId = null,
    string? ProjectTokenConfigId = null,
    string? HolderClass = null,
    string? AssetSymbol = null,
    string? UnitsFormatted = null,
    long? FiatMinorUnits = null,
    string? CurrencyCode = "USD",
    string? ChainTxHash = null,
    string? AzoaReceiptId = null);

public sealed record OwnershipReceiptDocumentDto(
    string ReceiptId,
    string ReceiptNumber,
    string AllocationOrSaleId,
    string HolderSubject,
    string HolderClass,
    string? ProjectId,
    string? ProjectTokenConfigId,
    string AssetSymbol,
    string? AssetResourceId,
    string UnitsFormatted,
    long FiatMinorUnits,
    string CurrencyCode,
    string? ChainTxHash,
    string? AzoaReceiptId,
    string ContentHash,
    DateTime IssuedAt,
    string VerificationStatus);

public sealed record GenerateAccountDocumentRequest(
    string DocumentType,
    string? Title = null,
    DateTime? PeriodStart = null,
    DateTime? PeriodEnd = null);

public sealed record AccountDocumentReportDto(
    string DocumentId,
    string Subject,
    string DocumentType,
    string Title,
    DateTime? PeriodStart,
    DateTime? PeriodEnd,
    IReadOnlyDictionary<string, string> SummaryMetrics,
    string ContentHash,
    string? DownloadUrl,
    DateTime GeneratedAt);
