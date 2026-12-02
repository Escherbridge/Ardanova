namespace ArdaNova.Application.Common.Results;

/// <summary>
/// Values <see cref="Result{T}.Code"/> may carry: the AZOA node's own machine codes this BFF acts on,
/// and the BFF transport's own codes for failures no node ever saw. See <c>Common/AGENTS.md</c> §Failure codes.
/// </summary>
public static class UpstreamFailureCodes
{
    // -- The node's own codes (oasis-sleek), carried verbatim from its envelope --------------------

    /// <summary>The tenant's business verification is missing or lapsed (oasis-sleek <c>KybGate.RequiredCode</c>).</summary>
    public const string KybRequired = "KYB_REQUIRED";

    /// <summary>The intent behind this request key reached a terminal state - which may be PAID. Never proof of "nothing paid".</summary>
    public const string IntentFinished = "INTENT_FINISHED";

    /// <summary>A fresh provider read proved nothing was paid under this key and nothing can be.</summary>
    public const string IntentExpired = "INTENT_EXPIRED";

    /// <summary>This key already covers a DIFFERENT request, which itself may have been paid.</summary>
    public const string RequestKeyInUse = "REQUEST_KEY_IN_USE";

    /// <summary>The intent behind this request key is held for a human decision; its outcome is still open.</summary>
    public const string IntentNeedsReview = "INTENT_NEEDS_REVIEW";

    /// <summary>This key was voided: nothing was, or ever can be, paid under it (oasis-sleek <c>FiatConsumerErrors.RequestVoidedCode</c>).</summary>
    public const string RequestVoided = "REQUEST_VOIDED";

    /// <summary>The rail refused AFTER the node claimed the key, so the claim (and a later replay) still stands.</summary>
    public const string RailRefused = "RAIL_REFUSED";

    /// <summary>The deployment has no payment rail configured at all (oasis-sleek <c>FiatConsumerErrors.PaymentsNotConfiguredCode</c>).</summary>
    public const string PaymentsNotConfigured = "PAYMENTS_NOT_CONFIGURED";

    /// <summary>The node's own not-found envelope code: the node ANSWERED that the thing does not exist (a proxy 404 carries none).</summary>
    public const string NotFound = "NOT_FOUND";

    /// <summary>The node has no account for this external subject yet (live: a 404 whose message starts <c>TENANT_NOT_FOUND:</c>).</summary>
    public const string TenantNotFound = "TENANT_NOT_FOUND";

    /// <summary>The caller's consent for this subject is missing or lapsed.</summary>
    public const string ConsentRequired = "CONSENT_REQUIRED";

    /// <summary>The node refuses a partner acting for a person (payout setup is the account holder's own act).</summary>
    public const string AccountHolderRequired = "ACCOUNT_HOLDER_REQUIRED";

    /// <summary>The operation needs an approval that has not been given. Meaning beyond the name is unverified.</summary>
    public const string CounselApprovalRequired = "COUNSEL_APPROVAL_REQUIRED";

    /// <summary>The node read the request, found it invalid, and raised this BEFORE claiming any key.</summary>
    public const string InvalidRequest = "INVALID_REQUEST";

    /// <summary>The node's 422 decline: it read the request, said no, and created nothing.</summary>
    public const string RequestDeclined = "REQUEST_DECLINED";

    /// <summary>
    /// 409 on an exchange: this attempt arrived after its <c>Admit-Before</c>, so THIS attempt admitted nothing.
    /// Not proof the key is unused while another attempt may be in flight (Implementations/AGENTS.md §Node proof).
    /// </summary>
    public const string AdmissionDeadlinePassed = "ADMISSION_DEADLINE_PASSED";

    // -- The BFF transport's own codes: these failures never reached a node ----------------------

    /// <summary>A typed client refused to send: the path is outside its credential's route family. A configuration fault.</summary>
    public const string RouteNotAllowed = "ARDANOVA_ROUTE_NOT_ALLOWED";

    /// <summary>The member has not finished the ArdaNova-side setup a handoff needs (verified email, bound account). Raised locally before any node call.</summary>
    public const string SetupRequired = "ARDANOVA_SETUP_REQUIRED";

    /// <summary>The node refused a handoff the BFF built itself (INVALID_REQUEST): the deployment's return origin or delivery setup is wrong, not the member's input.</summary>
    public const string HandoffNotConfigured = "ARDANOVA_HANDOFF_NOT_CONFIGURED";

    /// <summary>The node answered HTTP 429. The only failure this BFF calls "busy".</summary>
    public const string UpstreamRateLimited = "ARDANOVA_UPSTREAM_RATE_LIMITED";

    /// <summary>No transport to the node is configured on this deployment, so nothing was sent.</summary>
    public const string TransportNotConfigured = "ARDANOVA_TRANSPORT_NOT_CONFIGURED";

    /// <summary>The member's (or the tenant's) verdict is an operator attestation and this economy is not practice-only. Raised locally; see Azoa/AGENTS.md section Verification provenance.</summary>
    public const string TestVerification = "TEST_VERIFICATION";

    /// <summary>
    /// A unit sale was refused before any node call because the units are held or not sellable.
    /// Not an account-setup failure, and not proof a later attempt is impossible.
    /// </summary>
    public const string UnitsNotSellable = "ARDANOVA_UNITS_NOT_SELLABLE";
}
