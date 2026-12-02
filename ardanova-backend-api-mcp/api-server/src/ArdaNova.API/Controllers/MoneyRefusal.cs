namespace ArdaNova.API.Controllers;

using ArdaNova.Application.Common.Results;

/// <summary>
/// Stable, machine-readable refusal codes for money endpoints (SR-05 P3a). A caller classifies on
/// <see cref="MoneyRefusalBody.Code"/>, never on the HTTP status or the prose. The mapping table and
/// the key-release contract live in <c>Controllers/AGENTS.md</c> §Money refusal codes.
/// </summary>
public static class MoneyRefusalCodes
{
    public const string SetupRequired = "setup_required";
    public const string UnderReview = "under_review";
    public const string ConsentRevoked = "consent_revoked";
    public const string AccountHolderRequired = "account_holder_required";
    public const string KybRequired = "kyb_required";

    /// <summary>The verdict is an operator attestation made for testing and this economy is not practice-only; nothing was moved.</summary>
    public const string TestVerification = "test_verification";
    public const string PaymentsNotConfigured = "payments_not_configured";
    public const string RailBusy = "rail_busy";

    /// <summary>The operation needs an approval that has not been given. Keeps a saved key (it proves nothing was admitted).</summary>
    public const string CounselApprovalRequired = "counsel_approval_required";

    /// <summary>
    /// AZOA answered with a refusal this table does not know. Never releases a key, never says
    /// consent was revoked; <see cref="MoneyRefusalBody.UpstreamCode"/> carries AZOA's own code.
    /// </summary>
    public const string Refused = "refused";

    /// <summary>
    /// The ONLY code a caller may release its saved request key on: nothing was, or ever will be,
    /// admitted under that key for this request.
    /// </summary>
    public const string Definite = "definite";

    /// <summary>
    /// The request behind the key reached a final state that MAY include a payment. Never releases a
    /// key: the caller reads the admitted record, or asks the void route, and decides by state.
    /// </summary>
    public const string Finished = "finished";

    /// <summary>
    /// The payment behind the key is held for a manual check (node INTENT_NEEDS_REVIEW). Never releases
    /// a key and never invites a resend: the body's <see cref="MoneyRefusalBody.IntentId"/> names it.
    /// </summary>
    public const string NeedsReview = "needs_review";

    public const string Unconfirmed = "unconfirmed";
    public const string Unauthenticated = "unauthenticated";

    /// <summary>
    /// The units cannot be sold on this attempt (held, or not sellable). Nothing was sent to the
    /// node. This is not account setup, and it does not release a saved payment key.
    /// </summary>
    public const string NotSellable = "not_sellable";
}

/// <summary>Why a refusal carries the code it does, when the code alone does not say.</summary>
public static class MoneyRefusalReasons
{
    /// <summary>The intent behind the key reached a terminal state, paid or not.</summary>
    public const string Finished = "finished";

    /// <summary>The intent behind the key expired, and a fresh provider read proved it unpaid.</summary>
    public const string Expired = "expired";

    /// <summary>The key covers a different request, which may itself have been paid.</summary>
    public const string KeyInUse = "key_in_use";

    /// <summary>The intent behind the key is held for a human decision; its outcome is still open.</summary>
    public const string NeedsReview = "needs_review";

    /// <summary>The key was voided; nothing was or can be paid under it.</summary>
    public const string Voided = "voided";

    /// <summary>The rail refused after the key was claimed; the claim stands and may still be replayed.</summary>
    public const string RailRefused = "rail_refused";
}

/// <summary>The error body every money endpoint carries, alongside whatever route-specific fields already exist.</summary>
/// <param name="Code">One of <see cref="MoneyRefusalCodes"/>, stable across releases.</param>
/// <param name="Message">The existing human-readable sentence; unchanged wording, now also machine-labelled.</param>
/// <param name="RetryAfterSeconds">Set only when the BFF actually knows a wait is warranted (rail busy); null otherwise - never guessed.</param>
/// <param name="Reason">One of <see cref="MoneyRefusalReasons"/> when an upstream code named the outcome; null otherwise.</param>
/// <param name="IntentId">The held payment's id, set exactly when <paramref name="Code"/> is <c>needs_review</c> and the node named it.</param>
/// <param name="UpstreamCode">AZOA's own code, set exactly when <paramref name="Code"/> is <c>refused</c> and AZOA sent a printable one.</param>
public sealed record MoneyRefusalBody(
    string Code, string Message, int? RetryAfterSeconds = null, string? Reason = null, string? IntentId = null,
    string? UpstreamCode = null);

/// <summary>
/// Narrows which of several plausible node-side refusals a generic <see cref="ResultType.Forbidden"/>
/// maps to, by call site - the fallback used only when no upstream code named it.
/// </summary>
public enum MoneyRefusalContext
{
    /// <summary>No call-specific knowledge beyond the plain <see cref="ResultType"/> defaults.</summary>
    General,

    /// <summary>The add-funds checkout call (units:issue consent probe). Consent revocation is the dominant cause.</summary>
    TenantConsentProbe,

    /// <summary>Custodial account / KYC lifecycle calls, gated by KybCapability.CustodialAccess.</summary>
    CustodialAccountLifecycle,

    /// <summary>Payout destination SETUP (POST /payouts/{id}/account), where F-H8 is the only documented 403 cause.</summary>
    PayoutDestinationSetup,

    /// <summary>Any other cash-out call (quote, sellable units, withdraw, destination read, history) whose canned refusal text is generic.</summary>
    CashOutGeneral,
}

/// <summary>Resolves a <see cref="Result{T}"/> (or a local, non-Result branch) to a <see cref="MoneyRefusalBody"/>.</summary>
public static class MoneyRefusal
{
    private const string KybRequiredPrefix = "KYB_REQUIRED:";
    private const string KycForbiddenPrefix = "KYC_FORBIDDEN:";
    private const string ReviewTeamMarker = "review team is finishing one last check";
    private const string RateLimitMarker = "rate limit exceeded";
    private const string SwitchedOnMarker = "switched on";
    private const string TransportNotConfiguredMarker = "transport is not configured";

    private const string AccountHolderRequiredMessage = "Only the account holder can do this, signed in to their own AZOA account.";
    private const string CounselApprovalRequiredMessage = "This needs an approval that has not been given yet.";
    private const string RefusedMessage = "AZOA refused this request.";
    private const int MaxUpstreamCodeLength = 64;

    /// <summary>Fixed hint for a busy rail; AZOA's 429 carries no Retry-After through this transport today.</summary>
    private const int RailBusyRetryAfterSeconds = 30;

    /// <summary>Maps a failed <see cref="Result{T}"/> to a refusal body. Never call this on success.</summary>
    public static MoneyRefusalBody From<T>(
        Result<T> result, MoneyRefusalContext context = MoneyRefusalContext.General, string? fallbackMessage = null)
    {
        var message = result.Error ?? fallbackMessage ?? "The request could not be completed.";
        var upstreamCode = NormaliseCode(result.Code);
        string code;
        string? reason = null;
        string? carriedCode = null;
        if (FromUpstreamCode(upstreamCode, result.Type) is { } known)
        {
            (code, reason) = known;
            // The node's own code, not a call-site guess: our wording replaces the collapsed (or reworded) sentence.
            if (code == MoneyRefusalCodes.AccountHolderRequired)
                message = AccountHolderRequiredMessage;
        }
        else if (IsUnrecognisedRefusal(result.Type, upstreamCode))
        {
            // AZOA said no in words this table does not know: say so, and carry its code.
            code = MoneyRefusalCodes.Refused;
            carriedCode = PrintableCode(result.Code);
        }
        else
        {
            code = ResolveByType(result.Type, upstreamCode, message, context);
        }

        var intentId = code == MoneyRefusalCodes.NeedsReview ? result.Reference : null;
        return new MoneyRefusalBody(
            code, MessageFor(code, message), RetryAfterFor(code), reason, intentId, carriedCode);
    }

    /// <summary>Our own wording where the node's collapsed sentence would be wrong or empty for the code.</summary>
    private static string MessageFor(string code, string message) => code switch
    {
        MoneyRefusalCodes.CounselApprovalRequired => CounselApprovalRequiredMessage,
        MoneyRefusalCodes.Refused => RefusedMessage,
        _ => message,
    };

    /// <summary>Builds a refusal body directly for a local branch that never produced a <see cref="Result{T}"/>.</summary>
    public static MoneyRefusalBody For(string code, string message) => new(code, message, RetryAfterFor(code));

    /// <summary>
    /// A failed VOID: it proved nothing, so a final-looking code becomes <c>unconfirmed</c>. Only a
    /// 200 <c>voided</c> outcome may release a key; see Controllers/AGENTS.md §Request-key void.
    /// </summary>
    public static MoneyRefusalBody ForFailedVoid<T>(
        Result<T> result, MoneyRefusalContext context = MoneyRefusalContext.General, string? fallbackMessage = null)
    {
        var refusal = From(result, context, fallbackMessage);
        return refusal.Code is MoneyRefusalCodes.Definite or MoneyRefusalCodes.Finished
            ? refusal with { Code = MoneyRefusalCodes.Unconfirmed }
            : refusal;
    }

    /// <summary>
    /// The wire shape every money-endpoint error carries: the pre-existing <c>error</c> field
    /// (so <c>readApiError</c> in the Next.js client keeps working unmodified) plus the
    /// <c>code</c>/<c>message</c>/<c>retryAfterSeconds</c>/<c>reason</c> fields callers classify on.
    /// </summary>
    public static object ToErrorBody(MoneyRefusalBody refusal) => new
    {
        error = refusal.Message,
        code = refusal.Code,
        message = refusal.Message,
        retryAfterSeconds = refusal.RetryAfterSeconds,
        reason = refusal.Reason,
        intentId = refusal.IntentId,
        upstreamCode = refusal.UpstreamCode,
    };

    private static int? RetryAfterFor(string code) =>
        code == MoneyRefusalCodes.RailBusy ? RailBusyRetryAfterSeconds : null;

    /// <summary>A real upstream code outranks every inference below; null when it names nothing this table knows.</summary>
    /// <remarks>
    /// Only an emitter that PROVED nothing was or can be paid earns <c>definite</c>: the node's
    /// REQUEST_VOIDED (a voided key) and INTENT_EXPIRED (sent only after a fresh Stripe read). A
    /// terminal intent (INTENT_FINISHED - paid ones included) and a key bound to another request are
    /// <c>finished</c>; a post-claim rail refusal is <c>unconfirmed</c>; a payment held for a manual
    /// check is <c>needs_review</c> (keep the key, stop resending). See AGENTS.md §Money refusal codes.
    /// </remarks>
    private static (string Code, string? Reason)? FromUpstreamCode(string? upstreamCode, ResultType type) => upstreamCode switch
    {
        UpstreamFailureCodes.ConsentRequired => (MoneyRefusalCodes.ConsentRevoked, null),
        UpstreamFailureCodes.SetupRequired => (MoneyRefusalCodes.SetupRequired, null),
        UpstreamFailureCodes.AccountHolderRequired => (MoneyRefusalCodes.AccountHolderRequired, null),
        UpstreamFailureCodes.CounselApprovalRequired => (MoneyRefusalCodes.CounselApprovalRequired, null),
        // Raised before the node claims any key: the two 400s the doctrine already calls final.
        // `definite` is the only key-release code, so it needs the status family the node raises it with:
        // a 5xx/404/409 carrying these words may follow an admitted request and falls through to the type.
        UpstreamFailureCodes.InvalidRequest or UpstreamFailureCodes.RequestDeclined
            when type is ResultType.BadRequest or ResultType.ValidationError => (MoneyRefusalCodes.Definite, null),
        UpstreamFailureCodes.KybRequired => (MoneyRefusalCodes.KybRequired, null),
        UpstreamFailureCodes.TestVerification => (MoneyRefusalCodes.TestVerification, null),
        // Both are sent only as a 409 (node) or a local Conflict (FundingIntent/PayoutService sale admission).
        UpstreamFailureCodes.RequestVoided when type is ResultType.Conflict => (MoneyRefusalCodes.Definite, MoneyRefusalReasons.Voided),
        UpstreamFailureCodes.IntentExpired when type is ResultType.Conflict => (MoneyRefusalCodes.Definite, MoneyRefusalReasons.Expired),
        UpstreamFailureCodes.IntentFinished => (MoneyRefusalCodes.Finished, MoneyRefusalReasons.Finished),
        UpstreamFailureCodes.RequestKeyInUse => (MoneyRefusalCodes.Finished, MoneyRefusalReasons.KeyInUse),
        UpstreamFailureCodes.RailRefused => (MoneyRefusalCodes.Unconfirmed, MoneyRefusalReasons.RailRefused),
        UpstreamFailureCodes.IntentNeedsReview => (MoneyRefusalCodes.NeedsReview, MoneyRefusalReasons.NeedsReview),
        UpstreamFailureCodes.PaymentsNotConfigured
            or UpstreamFailureCodes.RouteNotAllowed
            or UpstreamFailureCodes.TransportNotConfigured
            or UpstreamFailureCodes.HandoffNotConfigured => (MoneyRefusalCodes.PaymentsNotConfigured, null),
        UpstreamFailureCodes.UpstreamRateLimited => (MoneyRefusalCodes.RailBusy, null),
        UpstreamFailureCodes.UnitsNotSellable => (MoneyRefusalCodes.NotSellable, null),
        _ => null,
    };

    /// <summary>Upper-cased and trimmed, so <c>account_holder_required</c> and <c>ACCOUNT_HOLDER_REQUIRED</c> are one code; null when blank.</summary>
    private static string? NormaliseCode(string? code)
        => string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    /// <summary>
    /// A 403 or 400 that names a code no table here knows. A bare <c>FORBIDDEN</c> names nothing, and a
    /// code-less 400 is a local input check (see Controllers/AGENTS.md); neither is "unrecognised".
    /// </summary>
    private static bool IsUnrecognisedRefusal(ResultType type, string? upstreamCode) => upstreamCode switch
    {
        null => false,
        "FORBIDDEN" => false,
        _ => type is ResultType.Forbidden or ResultType.BadRequest or ResultType.ValidationError,
    };

    /// <summary>The code as AZOA wrote it when it is short and printable, else null (it reaches a log or a screen).</summary>
    private static string? PrintableCode(string? code)
    {
        var trimmed = code?.Trim();
        return !string.IsNullOrEmpty(trimmed)
            && trimmed.Length <= MaxUpstreamCodeLength
            && trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or ':')
            ? trimmed
            : null;
    }

    private static string ResolveByType(ResultType type, string? upstreamCode, string message, MoneyRefusalContext context)
        => type switch
        {
            ResultType.Unauthorized => MoneyRefusalCodes.Unauthenticated,
            // Absence is not an answer: an unread payment or intent may still exist.
            ResultType.NotFound => MoneyRefusalCodes.Unconfirmed,
            ResultType.Conflict => MoneyRefusalCodes.Unconfirmed,
            ResultType.ValidationError => MoneyRefusalCodes.Definite,
            ResultType.BadRequest => MoneyRefusalCodes.Definite,
            ResultType.Forbidden => ResolveForbidden(upstreamCode, message, context),
            ResultType.Failure => ResolveFailure(message),
            _ => MoneyRefusalCodes.Unconfirmed,
        };

    private static string ResolveForbidden(string? upstreamCode, string message, MoneyRefusalContext context)
    {
        if (message.Contains(KybRequiredPrefix, StringComparison.Ordinal))
            return MoneyRefusalCodes.KybRequired;

        // Finished KYC waiting on a reviewer is the only "under review"; KYC_FORBIDDEN also fires for
        // KYC that was never finished, so it is setup the person still has to do.
        if (message.Contains(ReviewTeamMarker, StringComparison.Ordinal))
            return MoneyRefusalCodes.UnderReview;

        if (message.Contains(KycForbiddenPrefix, StringComparison.Ordinal))
            return MoneyRefusalCodes.SetupRequired;

        return context switch
        {
            // Consent is named by the node's code or sentence (the transport turns the sentence into
            // CONSENT_REQUIRED before it gets here), so a bare 403 on this route is NOT assumed to be it.
            MoneyRefusalContext.TenantConsentProbe => MoneyRefusalCodes.Refused,
            // The node codes its custodial KYB gate (KYB_REQUIRED, handled above), so a coded 403
            // that is NOT it is the tenant's own authorization - operator configuration. Only an
            // uncoded 403 (an older node, a proxy) still falls back to the KYB inference.
            MoneyRefusalContext.CustodialAccountLifecycle => upstreamCode is null
                ? MoneyRefusalCodes.KybRequired
                : MoneyRefusalCodes.PaymentsNotConfigured,
            MoneyRefusalContext.PayoutDestinationSetup => MoneyRefusalCodes.AccountHolderRequired,
            _ => MoneyRefusalCodes.SetupRequired,
        };
    }

    private static string ResolveFailure(string message)
    {
        // Fallbacks for a Failure that reached here without its code; the code table above wins.
        if (message.Contains(RateLimitMarker, StringComparison.OrdinalIgnoreCase))
            return MoneyRefusalCodes.RailBusy;

        if (message.Contains(SwitchedOnMarker, StringComparison.OrdinalIgnoreCase)
            || message.Contains(TransportNotConfiguredMarker, StringComparison.OrdinalIgnoreCase))
        {
            return MoneyRefusalCodes.PaymentsNotConfigured;
        }

        // Timeouts, an empty/unparseable/no-payload 2xx, a dropped connection: the request may
        // have been admitted, so this is never "busy" and never final.
        return MoneyRefusalCodes.Unconfirmed;
    }
}
