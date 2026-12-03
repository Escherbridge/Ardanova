namespace ArdaNova.Application.Services.Interfaces;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;

/// <summary>What the member's link attempt did. <paramref name="Status"/> is the refreshed account status when it could be read.</summary>
public sealed record AccountLinkOutcome(bool Linked, bool AlreadyLinked, AzoaCustodialAccountStatusDto? Status);

/// <summary>Finishes connecting a member to an AZOA account they already own (Services/Implementations/AGENTS.md section Connect an existing AZOA account).</summary>
public interface IAzoaAccountLinkService
{
    /// <summary>Confirms the one-time code for the SIGNED-IN member only; there is no parameter for any other member.</summary>
    Task<Result<AccountLinkOutcome>> ConfirmAsync(string userId, string? code, CancellationToken ct = default);
}

/// <summary>The node's member-link confirm; the subject is always the signed-in member's id.</summary>
public interface IAzoaMemberLinkGateway
{
    Task<Result<bool>> ConfirmMemberLinkAsync(string externalSubject, string code, CancellationToken ct = default);
}

/// <summary>Stable codes the link route answers with; the client classifies on these, never on the sentence.</summary>
public static class AccountLinkCodes
{
    public const string CodeInvalid = "link_code_invalid";
    public const string CustodialStatePresent = "custodial_state_present";
    public const string OperatorNotLinkable = "operator_not_linkable";
    public const string SubjectAlreadyLinked = "subject_already_linked";
    public const string AccountAlreadyLinked = "account_already_linked";
    public const string AccountNotLinkable = "account_not_linkable";

    /// <summary>The member is already tied to a different AZOA account; changing it is an admin rebind.</summary>
    public const string BindingMismatch = "link_binding_mismatch";

    /// <summary>The node refused with a code this table does not know.</summary>
    public const string Refused = "link_refused";

    /// <summary>The handoff expired, was spent, was too old, needs a fresh sign-in, or the account changed under the link (LINK_CONFLICT).</summary>
    public const string Expired = "link_expired";

    public const string Busy = "link_busy";
    public const string Unavailable = "link_unavailable";

    /// <summary>Nothing was changed, or the node linked and ArdaNova could not finish; sending the same code again completes it.</summary>
    public const string Unconfirmed = "unconfirmed";

    public const string SetupRequired = "setup_required";
    public const string Unauthenticated = "unauthenticated";

    /// <summary>Plain sentence for a code; the node's own words never reach a member.</summary>
    public static string SentenceFor(string code) => code switch
    {
        CodeInvalid => "This link has expired or was already used. Start again from the beginning.",
        CustodialStatePresent => "Your ArdaNova account already holds funds or activity, so it cannot be connected to another AZOA account. Contact support.",
        OperatorNotLinkable => "This kind of account cannot be connected to an AZOA account.",
        SubjectAlreadyLinked => "Your ArdaNova account is already connected to an AZOA account.",
        AccountAlreadyLinked => "That AZOA account is already connected to another ArdaNova member.",
        AccountNotLinkable => "That AZOA account cannot be connected here.",
        BindingMismatch => "Your ArdaNova account is already tied to a different AZOA account. Contact support to change it.",
        Expired => "This link took too long or the account changed. Start again from the beginning.",
        Busy => "AZOA is busy. Try again in a moment.",
        Unavailable => "Connecting an AZOA account is not available right now.",
        SetupRequired => "Your email address isn't verified, and this site can't send a verification email yet.",
        Unconfirmed => "We could not finish connecting your account just now. Try again shortly.",
        _ => "AZOA could not connect this account.",
    };
}
