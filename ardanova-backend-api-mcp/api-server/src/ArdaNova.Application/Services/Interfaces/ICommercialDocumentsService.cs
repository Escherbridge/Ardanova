using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;

namespace ArdaNova.Application.Services.Interfaces;

/// <summary>
/// Application service backing commercial invoices, payment requests,
/// HMAC-signed scoped access links, Identomat KYC deferral status,
/// ownership receipts, and downloadable account statement reports.
/// </summary>
public interface ICommercialDocumentsService
{
    /// <summary>Member-facing mint: allow-listed scopes only, with ownership of any target. Server flows mint internally.</summary>
    Task<Result<SignedAccessLinkDto>> MintSignedAccessLinkAsync(
        string actorUserId,
        MintSignedAccessLinkRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> VerifySignedAccessLinkAsync(
        string externalSubject,
        string scope,
        string? targetResourceId,
        string rideAlongToken,
        DateTime expiresAtUtc,
        string signature,
        string? returnUrl = null,
        CancellationToken cancellationToken = default);

    Task<Result<IdentomatSessionStatusDto>> StartOrGetIdentomatSessionAsync(
        string actorUserId,
        StartIdentomatSessionRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<Result<CommercialInvoiceDto>> CreateInvoiceAsync(
        string actorUserId,
        CreateCommercialInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<CommercialInvoiceDto>>> ListInvoicesAsync(
        string actorUserId,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<Result<CommercialInvoiceDto>> GetInvoiceAsync(
        string actorUserId,
        string invoiceId,
        CancellationToken cancellationToken = default);

    Task<Result<CommercialInvoiceDto>> MarkInvoicePaidAsync(
        string actorUserId,
        string invoiceId,
        CancellationToken cancellationToken = default);

    Task<Result<CommercialInvoiceDto>> VoidInvoiceAsync(
        string actorUserId,
        string invoiceId,
        CancellationToken cancellationToken = default);

    Task<Result<PaymentRequestRecordDto>> CreatePaymentRequestAsync(
        string actorUserId,
        CreatePaymentRequestInput request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<PaymentRequestRecordDto>>> ListPaymentRequestsAsync(
        string actorUserId,
        CancellationToken cancellationToken = default);

    Task<Result<OwnershipReceiptDocumentDto>> IssueOwnershipReceiptAsync(
        string actorUserId,
        IssueOwnershipReceiptRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<OwnershipReceiptDocumentDto>>> ListOwnershipReceiptsAsync(
        string actorUserId,
        CancellationToken cancellationToken = default);

    Task<Result<OwnershipReceiptDocumentDto>> VerifyOwnershipReceiptAsync(
        string actorUserId,
        string receiptIdOrNumber,
        CancellationToken cancellationToken = default);

    Task<Result<AccountDocumentReportDto>> GenerateAccountDocumentAsync(
        string actorUserId,
        GenerateAccountDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<AccountDocumentReportDto>>> ListAccountDocumentsAsync(
        string actorUserId,
        string? documentType = null,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ProviderDeferralEntryDto>>> GetDeferralLedgerAsync(
        CancellationToken cancellationToken = default);
}
