using System.Security.Claims;
using ArdaNova.API.Middleware;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ArdaNova.API.Controllers;

/// <summary>
/// Exposes commercial primitives (invoices, payment requests, HMAC-signed scoped
/// access links, Identomat KYC deferral status, ownership receipts, account
/// statement documents, and active AZOA/vendor deferral ledger entries).
/// </summary>
[ApiController]
[Route("api/commercial-documents")]
[Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
public class CommercialDocumentsController : ControllerBase
{
    private readonly ICommercialDocumentsService _service;

    public CommercialDocumentsController(ICommercialDocumentsService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
    }

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet("deferrals")]
    public async Task<IActionResult> GetDeferrals(CancellationToken cancellationToken)
    {
        var result = await _service.GetDeferralLedgerAsync(cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpPost("access-links")]
    public async Task<IActionResult> MintAccessLink(
        [FromBody] MintSignedAccessLinkRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _service.MintSignedAccessLinkAsync(ActorId, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("access-links/verify")]
    public async Task<IActionResult> VerifyAccessLink([FromBody] VerifySignedAccessLinkRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return BadRequest(new { message = "Verification payload is required." });
        }

        if (!string.Equals(request.ExternalSubject, ActorId, StringComparison.Ordinal))
        {
            return Forbid();
        }

        var valid = await _service.VerifySignedAccessLinkAsync(
            ActorId,
            request.Scope,
            request.TargetResourceId,
            request.RideAlongToken,
            request.ExpiresAt,
            request.Signature,
            request.ReturnUrl,
            cancellationToken);

        return Ok(new VerifySignedAccessLinkResponse(valid, ActorId, request.Scope));
    }

    [HttpGet("identomat/session")]
    public async Task<IActionResult> GetIdentomatSession(
        [FromQuery] string? returnUrl,
        [FromQuery] string? locale,
        CancellationToken cancellationToken)
    {
        var result = await _service.StartOrGetIdentomatSessionAsync(
            ActorId,
            new StartIdentomatSessionRequest(returnUrl, locale),
            cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpPost("identomat/session")]
    public async Task<IActionResult> StartIdentomatSession(
        [FromBody] StartIdentomatSessionRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await _service.StartOrGetIdentomatSessionAsync(ActorId, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpGet("invoices")]
    public async Task<IActionResult> ListInvoices(
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var result = await _service.ListInvoicesAsync(ActorId, status, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpPost("invoices")]
    public async Task<IActionResult> CreateInvoice(
        [FromBody] CreateCommercialInvoiceRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _service.CreateInvoiceAsync(ActorId, request, cancellationToken);
        if (!result.IsSuccess)
        {
            return BadRequest(new { message = result.Error });
        }

        return CreatedAtAction(nameof(GetInvoice), new { invoiceId = result.Value!.Id }, result.Value);
    }

    [HttpGet("invoices/{invoiceId}")]
    public async Task<IActionResult> GetInvoice(string invoiceId, CancellationToken cancellationToken)
    {
        var result = await _service.GetInvoiceAsync(ActorId, invoiceId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : NotFound(new { message = result.Error });
    }

    [HttpPost("invoices/{invoiceId}/pay")]
    public async Task<IActionResult> MarkInvoicePaid(string invoiceId, CancellationToken cancellationToken)
    {
        var result = await _service.MarkInvoicePaidAsync(ActorId, invoiceId, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("invoices/{invoiceId}/void")]
    public async Task<IActionResult> VoidInvoice(string invoiceId, CancellationToken cancellationToken)
    {
        var result = await _service.VoidInvoiceAsync(ActorId, invoiceId, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("payment-requests")]
    public async Task<IActionResult> ListPaymentRequests(CancellationToken cancellationToken)
    {
        var result = await _service.ListPaymentRequestsAsync(ActorId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpPost("payment-requests")]
    public async Task<IActionResult> CreatePaymentRequest(
        [FromBody] CreatePaymentRequestInput request,
        CancellationToken cancellationToken)
    {
        var result = await _service.CreatePaymentRequestAsync(ActorId, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpGet("receipts")]
    public async Task<IActionResult> ListOwnershipReceipts(CancellationToken cancellationToken)
    {
        var result = await _service.ListOwnershipReceiptsAsync(ActorId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpPost("receipts")]
    public async Task<IActionResult> IssueOwnershipReceipt(
        [FromBody] IssueOwnershipReceiptRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _service.IssueOwnershipReceiptAsync(ActorId, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpGet("receipts/{receiptIdOrNumber}/verify")]
    public async Task<IActionResult> VerifyOwnershipReceipt(
        string receiptIdOrNumber,
        CancellationToken cancellationToken)
    {
        var result = await _service.VerifyOwnershipReceiptAsync(ActorId, receiptIdOrNumber, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("documents")]
    public async Task<IActionResult> ListAccountDocuments(
        [FromQuery] string? documentType,
        CancellationToken cancellationToken)
    {
        var result = await _service.ListAccountDocumentsAsync(ActorId, documentType, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    [HttpPost("documents")]
    public async Task<IActionResult> GenerateAccountDocument(
        [FromBody] GenerateAccountDocumentRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _service.GenerateAccountDocumentAsync(ActorId, request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(new { message = result.Error });
    }

    private IActionResult ToActionResult<T>(ArdaNova.Application.Common.Results.Result<T> result)
    {
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        if (result.Type == ArdaNova.Application.Common.Results.ResultType.Forbidden)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = result.Error });
        }

        if (result.Error is not null && result.Error.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(new { message = result.Error });
        }

        return BadRequest(new { message = result.Error });
    }
}
