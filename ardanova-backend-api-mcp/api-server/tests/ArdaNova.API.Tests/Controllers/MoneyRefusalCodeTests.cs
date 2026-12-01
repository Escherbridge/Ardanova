namespace ArdaNova.API.Tests.Controllers;

using System.Net;
using System.Security.Claims;
using System.Text;
using ArdaNova.API.Controllers;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Infrastructure.Azoa;
using MapsterMapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// SR-05 P3a / P3-17: every money refusal carries a stable <c>code</c>. Driven through the
/// controller action with the REAL node clients (<c>AzoaNodeClient.MapError</c> and the typed
/// gateway) - only the node's HTTP answer is faked - so a code the transport dropped would fail here.
/// </summary>
public sealed class MoneyRefusalCodeTests
{
    [Fact]
    public void A_sale_restriction_is_not_account_setup()
    {
        var result = Result<string>.Forbidden("These units are yours, held until 14 March 2027.")
            .WithCode(UpstreamFailureCodes.UnitsNotSellable);

        var body = MoneyRefusal.From(result);

        body.Code.Should().Be(MoneyRefusalCodes.NotSellable);
        body.Message.Should().Contain("held until");
    }

    private const string UserId = "user-1";
    private static readonly Guid AvatarId = Guid.Parse("6f27b1a4-6d34-4f6b-9d6c-a3d2f9c9c111");

    // -- Add funds: what the node answers at checkout --------------------------------------------

    /// <summary>Node status, node code, node message -> BFF status, money code, reason.</summary>
    public static TheoryData<int, string, string, int, string, string?> CheckoutAnswers => new()
    {
        { 403, "KYB_REQUIRED", "Forbidden: business verification is required.", 403, MoneyRefusalCodes.KybRequired, null },
        { 403, "FORBIDDEN", "Consent for this subject is not in force.", 403, MoneyRefusalCodes.ConsentRevoked, null },
        // L-4: the node's checkout KYC refusal shares consent's FORBIDDEN code; its sentence tells them apart.
        { 403, "FORBIDDEN", "This account has to finish identity verification before adding funds.", 403, MoneyRefusalCodes.SetupRequired, null },
        { 401, "FORBIDDEN", "Invalid token.", 401, MoneyRefusalCodes.Unauthenticated, null },
        // C-1: INTENT_FINISHED is sent for PAID intents too, and a key in use covers a request that may
        // have been paid - neither may release a key; the caller decides by state.
        { 409, "INTENT_FINISHED", "This payment is already finished.", 409, MoneyRefusalCodes.Finished, MoneyRefusalReasons.Finished },
        { 409, "REQUEST_KEY_IN_USE", "That request key is already in use.", 409, MoneyRefusalCodes.Finished, MoneyRefusalReasons.KeyInUse },
        // Only an emitter that proved nothing was or can be paid earns `definite`.
        { 409, "INTENT_EXPIRED", "This payment page has expired. Start a new payment.", 409, MoneyRefusalCodes.Definite, MoneyRefusalReasons.Expired },
        { 409, "REQUEST_VOIDED", "This payment request was cancelled and nothing can be paid under it.", 409, MoneyRefusalCodes.Definite, MoneyRefusalReasons.Voided },
        // A held payment is its own non-releasing code: unlike `unconfirmed`, a resend cannot help it.
        { 409, "INTENT_NEEDS_REVIEW", "That payment is held for review.", 409, MoneyRefusalCodes.NeedsReview, MoneyRefusalReasons.NeedsReview },
        // The node's in-flight same-key 409 names no outcome, so the caller must keep its key.
        { 409, "CONFLICT", "This payment request is still being processed.", 409, MoneyRefusalCodes.Unconfirmed, null },
        // L-5: a 400 raised AFTER the node claimed the key - the claim stands and may be replayed.
        { 400, "RAIL_REFUSED", "This payment could not be started. Nothing was charged.", 400, MoneyRefusalCodes.Unconfirmed, MoneyRefusalReasons.RailRefused },
        // A node 503 is not a 429: unreadable or contended is never "busy" and never final.
        { 503, "DEPENDENCY_UNAVAILABLE", "Your payment status could not be confirmed right now.", 503, MoneyRefusalCodes.Unconfirmed, null },
        { 503, "RAIL_BUSY", "The payment service is busy.", 503, MoneyRefusalCodes.Unconfirmed, null },
        { 422, "REQUEST_DECLINED", "Declined.", 400, MoneyRefusalCodes.Definite, null },
    };

    [Theory]
    [MemberData(nameof(CheckoutAnswers))]
    public async Task Begin_NodeAnswer_IsLabelledByTheNodesOwnCode(
        int nodeStatus, string nodeCode, string nodeMessage, int bffStatus, string moneyCode, string? reason)
    {
        var controller = CreateAddFundsController(RealFiatRail(_ => NodeError(nodeStatus, nodeCode, nodeMessage)));

        var response = await Begin(controller);

        response.StatusCode.Should().Be(bffStatus);
        var body = AsBody(response);
        body.Code.Should().Be(moneyCode);
        body.Reason.Should().Be(reason);
    }

    [Fact]
    public void ClaimedGrantScopeRefusalNamesConsentAndNeverConfiguration()
    {
        var refusal = MoneyRefusal.From(Result<object>.Forbidden("Permission is needed.").WithCode("CONSENT_REQUIRED"));
        refusal.Code.Should().Be(MoneyRefusalCodes.ConsentRevoked);
    }

    [Fact]
    public async Task Begin_NodeRateLimited_IsRailBusyWithARetryHint()
    {
        var controller = CreateAddFundsController(RealFiatRail(_ => new HttpResponseMessage((HttpStatusCode)429)));

        var response = await Begin(controller);

        response.StatusCode.Should().Be(503);
        var body = AsBody(response);
        body.Code.Should().Be(MoneyRefusalCodes.RailBusy);
        body.RetryAfterSeconds.Should().Be(30);
    }

    [Fact]
    public async Task Begin_EmptySuccessAnswer_IsUnconfirmedNeverBusy()
    {
        // A 2xx with no body may still be an admitted payment: never "busy", never final.
        var controller = CreateAddFundsController(RealFiatRail(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        var response = await Begin(controller);

        response.StatusCode.Should().Be(503);
        var body = AsBody(response);
        body.Code.Should().Be(MoneyRefusalCodes.Unconfirmed);
        body.RetryAfterSeconds.Should().BeNull();
    }

    [Fact]
    public async Task Begin_OnRampSwitchedOff_MapsToPaymentsNotConfigured()
    {
        // A REAL collaborator: DisabledFiatRailGateway is what AddApplication wires when the on-ramp is off.
        var controller = CreateAddFundsController(new DisabledFiatRailGateway());

        var response = await Begin(controller);

        response.StatusCode.Should().Be(503);
        AsBody(response).Code.Should().Be(MoneyRefusalCodes.PaymentsNotConfigured);
    }

    [Fact]
    public async Task Begin_ReadinessGateUnderReview_MapsToUnderReview()
    {
        var controller = CreateAddFundsController(
            new DisabledFiatRailGateway(),
            Result<AzoaCustodialAccountStatusDto>.Forbidden(ValueEligibilityMessages.UnderReview(reviewDueAt: null)));

        var response = await Begin(controller);

        response.StatusCode.Should().Be(403);
        AsBody(response).Code.Should().Be(MoneyRefusalCodes.UnderReview);
    }

    [Fact]
    public async Task Begin_ReadinessGateSetupIncomplete_MapsToSetupRequired()
    {
        var controller = CreateAddFundsController(
            new DisabledFiatRailGateway(),
            Result<AzoaCustodialAccountStatusDto>.Forbidden(ValueEligibilityMessages.SetupIncomplete("add funds")));

        var response = await Begin(controller);

        response.StatusCode.Should().Be(403);
        AsBody(response).Code.Should().Be(MoneyRefusalCodes.SetupRequired);
    }

    [Fact]
    public async Task Begin_ReadinessGateCouldNotConfirm_MapsToUnconfirmed()
    {
        var controller = CreateAddFundsController(
            new DisabledFiatRailGateway(),
            Result<AzoaCustodialAccountStatusDto>.Conflict(ValueEligibilityMessages.ServiceUnavailable));

        var response = await Begin(controller);

        response.StatusCode.Should().Be(409);
        AsBody(response).Code.Should().Be(MoneyRefusalCodes.Unconfirmed);
    }

    // -- Add funds: voiding a saved request key (the node's void-or-reveal primitive) ------------

    [Fact]
    public async Task VoidRequest_NodeProvesNothingCanBePaid_AnswersVoidedOnTheCallersOwnAccount()
    {
        // An open, unpaid page: the node expires it at Stripe, then answers voided.
        HttpRequestMessage? sent = null;
        var controller = CreateAddFundsController(
            RealFiatRail(request =>
            {
                sent = request;
                return Json(HttpStatusCode.OK, """
                    {"isError":false,"message":"Nothing can be paid under this request key.",
                     "result":{"outcome":"voided","intentId":"0f8fad5b-d9cb-469f-a165-70867728950e"},"detail":null}
                    """);
            }),
            accountAvatarId: AvatarId);

        var result = await controller.VoidRequest("9e68f25a-589c-472a-ab2d-0b4161c5ab89", CancellationToken.None);

        var answer = result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<AddFundsVoidDto>().Subject;
        answer.Outcome.Should().Be("voided");
        answer.Payment.Should().BeNull();
        // Actor-scoped: the account in the path is the signed actor's own, the key one segment, no body.
        sent!.Method.Should().Be(HttpMethod.Post);
        sent.RequestUri!.AbsolutePath.Should().Be(
            $"/api/fiat/checkout/{AvatarId:D}/requests/9e68f25a-589c-472a-ab2d-0b4161c5ab89/void");
        sent.Content.Should().BeNull();
    }

    [Fact]
    public async Task VoidRequest_NodeRevealsAPaidPayment_AnswersRevealedWithThatPayment()
    {
        var controller = CreateAddFundsController(
            RealFiatRail(_ => Json(HttpStatusCode.OK, """
                {"isError":false,"message":"A payment under this request key may already have been made.",
                 "result":{"outcome":"revealed","intentId":"0f8fad5b-d9cb-469f-a165-70867728950e",
                  "intent":{"intentId":"0f8fad5b-d9cb-469f-a165-70867728950e","admissionKey":"k","status":"processing",
                   "settlementState":"payment_received","paymentUrl":null,"resumed":true,"amountPaidMinorUnits":2500,
                   "currency":"usd","expiresAt":null}},"detail":null}
                """)),
            accountAvatarId: AvatarId);

        var result = await controller.VoidRequest("9e68f25a-589c-472a-ab2d-0b4161c5ab89", CancellationToken.None);

        var answer = result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<AddFundsVoidDto>().Subject;
        answer.Outcome.Should().Be("revealed");
        answer.Payment!.PaymentId.Should().Be("0f8fad5bd9cb469fa16570867728950e");
        answer.Payment.SettlementState.Should().Be("payment_received");
        answer.Payment.AmountPaidMinorUnits.Should().Be(2500);
    }

    /// <summary>A void that did not answer 200 voided proved nothing: never a final-looking code.</summary>
    public static TheoryData<int, string, int, string> FailedVoidAnswers => new()
    {
        { 503, """{"isError":true,"code":"DEPENDENCY_UNAVAILABLE","message":"Your payment status could not be confirmed right now."}""", 503, MoneyRefusalCodes.Unconfirmed },
        { 503, """{"isError":true,"code":"RAIL_BUSY","message":"This request could not be checked right now."}""", 503, MoneyRefusalCodes.Unconfirmed },
        // Held for a manual check: never final-looking, and never `unconfirmed` (which invites a resend).
        { 409, """{"isError":true,"code":"INTENT_NEEDS_REVIEW","message":"This payment needs a manual check."}""", 409, MoneyRefusalCodes.NeedsReview },
        { 409, """{"isError":true,"code":"REQUEST_KEY_IN_USE","message":"That request key is already in use."}""", 409, MoneyRefusalCodes.Unconfirmed },
        { 400, """{"isError":true,"code":"INVALID_REQUEST","message":"A request key is required."}""", 400, MoneyRefusalCodes.Unconfirmed },
        { 503, """{"isError":true,"code":"PAYMENTS_NOT_CONFIGURED","message":"Adding funds is not configured on this node."}""", 503, MoneyRefusalCodes.PaymentsNotConfigured },
        // A 200 whose outcome word this BFF does not know is never read as "voided".
        { 200, """{"isError":false,"result":{"outcome":"cancelled","intentId":null}}""", 409, MoneyRefusalCodes.Unconfirmed },
    };

    [Theory]
    [MemberData(nameof(FailedVoidAnswers))]
    public async Task VoidRequest_AnythingButVoidedOrRevealed_KeepsTheKey(int nodeStatus, string nodeBody, int bffStatus, string moneyCode)
    {
        var controller = CreateAddFundsController(
            RealFiatRail(_ => Json((HttpStatusCode)nodeStatus, nodeBody)), accountAvatarId: AvatarId);

        var result = await controller.VoidRequest("9e68f25a-589c-472a-ab2d-0b4161c5ab89", CancellationToken.None);

        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        response.Should().NotBeOfType<OkObjectResult>();
        response.StatusCode.Should().Be(bffStatus);
        AsBody(response).Code.Should().Be(moneyCode);
    }

    private const string HeldIntentDashed = "0f8fad5b-d9cb-469f-a165-70867728950e";
    private const string HeldIntentCompact = "0f8fad5bd9cb469fa16570867728950e";

    /// <summary>
    /// Round-4 #3: the node's 409 INTENT_NEEDS_REVIEW carries the held intent in <c>result</c> (begin: the
    /// projection; void: <c>{outcome, intentId, intent}</c>). The page can only lock Continue and quote
    /// the payment if the BFF keeps that id; any other code's <c>result</c> is not surfaced.
    /// </summary>
    public static TheoryData<string, string, string?> HeldPaymentAnswers => new()
    {
        {
            "begin",
            $$$"""{"isError":true,"code":"INTENT_NEEDS_REVIEW","message":"This payment needs a manual check.","result":{"intentId":"{{{HeldIntentDashed}}}","status":"open","settlementState":"","resumed":true}}""",
            HeldIntentCompact
        },
        {
            "void",
            $$$$"""{"isError":true,"code":"INTENT_NEEDS_REVIEW","message":"This payment needs a manual check.","result":{"outcome":"revealed","intentId":"{{{{HeldIntentDashed}}}}","intent":{"intentId":"{{{{HeldIntentDashed}}}}","status":"open"}}}""",
            HeldIntentCompact
        },
        {
            "begin",
            $$$"""{"isError":true,"code":"INTENT_FINISHED","message":"This payment is already finished.","result":{"intentId":"{{{HeldIntentDashed}}}","status":"complete","settlementState":"settled","resumed":true}}""",
            null
        },
    };

    [Theory]
    [MemberData(nameof(HeldPaymentAnswers))]
    public async Task AHeldPayment_CarriesTheNodesIntentIdOnTheNeedsReviewCodeOnly(string call, string nodeBody, string? intentId)
    {
        var controller = CreateAddFundsController(
            RealFiatRail(_ => Json(HttpStatusCode.Conflict, nodeBody)), accountAvatarId: AvatarId);

        var response = call == "begin"
            ? await Begin(controller)
            : (await controller.VoidRequest("9e68f25a-589c-472a-ab2d-0b4161c5ab89", CancellationToken.None))
                .Should().BeAssignableTo<ObjectResult>().Subject;

        response.StatusCode.Should().Be(409);
        AsBody(response).IntentId.Should().Be(intentId);
    }

    // -- Custodial account: through the controller, the real service, gateway and node client ----

    /// <summary>Node code and message on a 403 -> money code.</summary>
    public static TheoryData<string, string, string> CustodialForbiddenAnswers => new()
    {
        { "KYB_REQUIRED", "Forbidden: business verification is required.", MoneyRefusalCodes.KybRequired },
        // KYC_FORBIDDEN also fires for KYC that was never finished: setup the person still has to do.
        { "FORBIDDEN", "KYC_FORBIDDEN: identity verification is not complete.", MoneyRefusalCodes.SetupRequired },
        // A coded 403 that is not the KYB gate is the tenant's own authorization: configuration.
        { "FORBIDDEN", "Caller lacks the 'tenant:provision' scope.", MoneyRefusalCodes.PaymentsNotConfigured },
    };

    [Theory]
    [MemberData(nameof(CustodialForbiddenAnswers))]
    public async Task BeginKyc_NodeForbidden_IsNamedByTheNodesOwnCode(string nodeCode, string nodeMessage, string moneyCode)
    {
        var controller = CreateCustodialController(_ => NodeError(403, nodeCode, nodeMessage));

        var result = await controller.BeginKyc(CancellationToken.None);

        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        response.StatusCode.Should().Be(403);
        AsBody(response).Code.Should().Be(moneyCode);
    }

    [Fact]
    public async Task RevokeConsent_NoCustodyTransportConfigured_IsAConfigurationFaultNotKyb()
    {
        // The gateway is built without an IHttpClientFactory, exactly as an unconfigured deployment is.
        var controller = CreateCustodialController(_ => throw new InvalidOperationException("no node call expected"));

        var result = await controller.RevokeConsent(CancellationToken.None);

        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        response.StatusCode.Should().Be(503);
        AsBody(response).Code.Should().Be(MoneyRefusalCodes.PaymentsNotConfigured);
    }

    // -- Account status READ: "no account yet" is an answer, not an unknown payment ------------------

    [Fact]
    public async Task Status_NodeSaysNoSuchAccount_IsADefiniteSetupNeededStateNotAFailure()
    {
        var controller = CreateCustodialController(_ => NodeError(404, "NOT_FOUND", "No such account."));

        var result = await controller.Status(CancellationToken.None);

        var status = result.Should().BeOfType<OkObjectResult>().Subject.Value
            .Should().BeOfType<AzoaCustodialAccountStatusDto>().Subject;
        status.Ready.Should().BeFalse();
        status.KycStatus.Should().Be(AzoaKycStatus.Unknown);
        status.UnavailableReason.Should().BeNull("nothing is broken: the member just has not set up yet");
    }

    [Theory]
    [InlineData("NOT_FOUND", "No such account.")]
    [InlineData("TENANT_NOT_FOUND", "No child user for that external user id.")]
    [InlineData(null, "TENANT_NOT_FOUND: No child user for that external user id.")]
    public async Task Status_NoAccountYet_IsSetupNeededWhicheverWayTheNodeNamesIt(string? nodeCode, string nodeMessage)
    {
        // The live node sends the identifier as a message prefix with a null code field.
        var body = nodeCode is null
            ? $$"""{ "isError": true, "code": null, "message": "{{nodeMessage}}" }"""
            : $$"""{ "isError": true, "code": "{{nodeCode}}", "message": "{{nodeMessage}}" }""";
        var controller = CreateCustodialController(_ => Json(HttpStatusCode.NotFound, body));

        var result = await controller.Status(CancellationToken.None);

        result.Should().BeOfType<OkObjectResult>().Subject.Value
            .Should().BeOfType<AzoaCustodialAccountStatusDto>().Which.Ready.Should().BeFalse();
    }

    [Fact]
    public async Task Status_404WithAnUnrelatedMessage_StaysAFailure()
    {
        var controller = CreateCustodialController(_ => Json(
            HttpStatusCode.NotFound, """{ "isError": true, "code": null, "message": "Route not found." }"""));

        var result = await controller.Status(CancellationToken.None);

        result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Theory]
    [InlineData(404, "")]
    [InlineData(500, "")]
    [InlineData(503, "DEPENDENCY_UNAVAILABLE")]
    public async Task Status_UnanswerableRead_StaysAFailureTheClientShowsAsUnavailable(int nodeStatus, string nodeCode)
    {
        // A route/proxy 404 carries no node code, so it must NOT be read as "no account".
        var controller = CreateCustodialController(_ => string.IsNullOrEmpty(nodeCode)
            ? new HttpResponseMessage((HttpStatusCode)nodeStatus)
            : NodeError(nodeStatus, nodeCode, "Unavailable."));

        var result = await controller.Status(CancellationToken.None);

        result.Should().BeAssignableTo<ObjectResult>().Which.Should().NotBeOfType<OkObjectResult>();
    }

    // -- Payouts: through the controller, the real PayoutService and the real cash-out client -----

    [Fact]
    public async Task BeginWithdrawDestinationSetup_IsRefusedAsAccountHolderOnlyWithoutCallingTheNode()
    {
        // F-H8: the tenant principal can never open payout setup, so the controller refuses it
        // itself. The node answers are a tripwire: any call here means the refusal went upstream.
        var nodeCalls = new List<string>();
        var controller = CreatePayoutsController(request =>
        {
            nodeCalls.Add($"{request.Method} {request.RequestUri}");
            return NodeError(403, "FORBIDDEN", "Payout account setup can only be done by the account holder.");
        });

        var result = await controller.BeginWithdrawDestinationSetup(CancellationToken.None);

        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        response.StatusCode.Should().Be(403);
        AsBody(response).Code.Should().Be(MoneyRefusalCodes.AccountHolderRequired);
        nodeCalls.Should().BeEmpty("the controller never calls the node for destination setup");
    }

    [Fact]
    public async Task Withdraw_NodeRateLimited_IsRailBusyAnd503()
    {
        // AzoaCashOutClient re-words every refusal, so only the preserved code can still say "429".
        var controller = CreatePayoutsController(_ => new HttpResponseMessage((HttpStatusCode)429));

        var result = await controller.Withdraw(
            new WithdrawRequestDto { RequestKey = "key-1", AmountMinorUnits = 500 }, CancellationToken.None);

        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        response.StatusCode.Should().Be(503);
        var body = AsBody(response);
        body.Code.Should().Be(MoneyRefusalCodes.RailBusy);
        body.RetryAfterSeconds.Should().Be(30);
    }

    [Fact]
    public async Task Withdraw_NodeAnswersWithNoPayload_IsUnconfirmedNeverBusy()
    {
        var controller = CreatePayoutsController(_ => Json(HttpStatusCode.OK, """{ "isError": false }"""));

        var result = await controller.Withdraw(
            new WithdrawRequestDto { RequestKey = "key-1", AmountMinorUnits = 500 }, CancellationToken.None);

        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        response.StatusCode.Should().Be(503);
        AsBody(response).Code.Should().Be(MoneyRefusalCodes.Unconfirmed);
    }

    // -- P5-30: an ambiguous cash-out is UNKNOWN, never "nothing was sent" -------------------------

    private const string StartedCashOut =
        """{"isError":false,"result":{"id":"c1","status":"requested","statusMessage":"On its way.","amountMinorUnits":500,"currencyCode":"USD","requestedAt":"2026-01-01T00:00:00Z"}}""";

    private static WithdrawRequestDto Cash(string key) => new() { RequestKey = key, AmountMinorUnits = 500 };

    /// <summary>Answers where AZOA may already have admitted the payout: no definite "no" was received.</summary>
    public static TheoryData<string> AmbiguousCashOutAnswers => new()
    {
        "timeout", "dropped", "500-no-body", "502-html", "200-empty",
    };

    private static HttpResponseMessage Ambiguous(string kind) => kind switch
    {
        "timeout" => throw new TaskCanceledException("AZOA did not answer in time."),
        "dropped" => throw new HttpRequestException("Connection reset."),
        "500-no-body" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
        "502-html" => Json(HttpStatusCode.BadGateway, "<html>Bad gateway</html>"),
        _ => new HttpResponseMessage(HttpStatusCode.OK),
    };

    [Theory]
    [MemberData(nameof(AmbiguousCashOutAnswers))]
    public async Task Withdraw_AmbiguousAnswer_IsUnknownAndNeverSaysNothingWasSent(string kind)
    {
        var controller = CreatePayoutsController(_ => Ambiguous(kind));

        var result = await controller.Withdraw(Cash("key-1"), CancellationToken.None);

        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        response.StatusCode.Should().Be(503);
        var body = AsBody(response);
        body.Code.Should().Be(MoneyRefusalCodes.Unconfirmed);
        body.Message.Should().NotContainEquivalentOf("nothing was sent");
        body.Message.Should().Contain("could not confirm whether this withdrawal was sent");
    }

    [Fact]
    public async Task Withdraw_TimesOutAfterAdmission_RetryUnderTheSameKeyResumesAndNeverPaysTwice()
    {
        // AZOA admits the payout, then the answer is lost. It dedupes on requestKey, as the real node does.
        var keysSeen = new List<string>();
        var payouts = new HashSet<string>();
        var controller = CreatePayoutsController(request =>
        {
            var key = System.Text.Json.JsonDocument.Parse(
                request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())
                .RootElement.GetProperty("requestKey").GetString()!;
            keysSeen.Add(key);
            payouts.Add(key);
            return keysSeen.Count == 1
                ? throw new TaskCanceledException("AZOA did not answer in time.")
                : Json(HttpStatusCode.OK, StartedCashOut);
        });

        var lost = await controller.Withdraw(Cash("key-1"), CancellationToken.None);
        var retried = await controller.Withdraw(Cash("key-1"), CancellationToken.None);

        AsBody(lost.Should().BeAssignableTo<ObjectResult>().Subject).Code.Should().Be(MoneyRefusalCodes.Unconfirmed);
        retried.Should().BeOfType<OkObjectResult>();
        keysSeen.Should().Equal("key-1", "key-1");
        payouts.Should().HaveCount(1, "the retry resumed the admitted request instead of opening a second one");
    }

    /// <summary>A response AZOA actually sent saying no: only these are "nothing was sent".</summary>
    public static TheoryData<int, string, string, string> DefiniteCashOutRefusals => new()
    {
        { 422, "REQUEST_DECLINED", "Declined.", MoneyRefusalCodes.Definite },
        { 400, "INVALID_REQUEST", "Amount is below the minimum.", MoneyRefusalCodes.Definite },
    };

    [Theory]
    [MemberData(nameof(DefiniteCashOutRefusals))]
    public async Task Withdraw_DefiniteRefusalFromAzoa_IsReportedAsNotSent(
        int status, string nodeCode, string nodeMessage, string moneyCode)
    {
        var controller = CreatePayoutsController(_ => NodeError(status, nodeCode, nodeMessage));

        var result = await controller.Withdraw(Cash("key-1"), CancellationToken.None);

        var body = AsBody(result.Should().BeAssignableTo<ObjectResult>().Subject);
        body.Code.Should().Be(moneyCode);
        body.Message.Should().Contain("nothing was sent");
    }

    // -- Refusal mapping: known codes explicit, unrecognised 403/400 neither consent nor final ---

    /// <summary>Node status, node code, node message -> money code, AZOA code carried through, key may be treated as final.</summary>
    public static TheoryData<int, string, string, string, string?, bool> RefusalMapping => new()
    {
        { 403, "FORBIDDEN", "Consent for this subject is not in force.", MoneyRefusalCodes.ConsentRevoked, null, false },
        { 403, "FORBIDDEN", "Payout account setup can only be done by the account holder.", MoneyRefusalCodes.AccountHolderRequired, null, false },
        { 403, "account_holder_required", "Not allowed.", MoneyRefusalCodes.AccountHolderRequired, null, false },
        { 403, "ACCOUNT_HOLDER_REQUIRED", "Not allowed.", MoneyRefusalCodes.AccountHolderRequired, null, false },
        { 403, "COUNSEL_APPROVAL_REQUIRED", "Needs sign-off.", MoneyRefusalCodes.CounselApprovalRequired, null, false },
        { 403, "counsel_approval_required", "Needs sign-off.", MoneyRefusalCodes.CounselApprovalRequired, null, false },
        // Unrecognised: not consent, carries AZOA's code, never final.
        { 403, "FORBIDDEN", "Something this app has never heard of.", MoneyRefusalCodes.Refused, null, false },
        { 403, "BROKER_MODE_MISMATCH", "Wrong sub-product.", MoneyRefusalCodes.Refused, "BROKER_MODE_MISMATCH", false },
        { 400, "BRAND_NOT_ALLOWED", "Brand refused.", MoneyRefusalCodes.Refused, "BRAND_NOT_ALLOWED", false },
        // 400s the doctrine already knows are raised before any claim stay final.
        { 400, "INVALID_REQUEST", "A request key is required.", MoneyRefusalCodes.Definite, null, true },
        { 422, "REQUEST_DECLINED", "Declined.", MoneyRefusalCodes.Definite, null, true },
    };

    [Theory]
    [MemberData(nameof(RefusalMapping))]
    public async Task Begin_Refusal_IsMappedByCodeAndOnlyKnownFinalRefusalsMayDropTheKey(
        int nodeStatus, string nodeCode, string nodeMessage, string moneyCode, string? upstreamCode, bool final)
    {
        var controller = CreateAddFundsController(RealFiatRail(_ => NodeError(nodeStatus, nodeCode, nodeMessage)));

        var body = AsBody(await Begin(controller));

        body.Code.Should().Be(moneyCode);
        body.UpstreamCode.Should().Be(upstreamCode);
        (body.Code is MoneyRefusalCodes.Definite).Should().Be(final);
        if (moneyCode == MoneyRefusalCodes.Refused)
            body.Message.Should().NotContainEquivalentOf("consent");
    }

    /// <summary>A code that is final on its own status family must NOT release a key when it rides any other status.</summary>
    public static TheoryData<int, string> FinalCodeOnTheWrongStatus
    {
        get
        {
            var data = new TheoryData<int, string>();
            foreach (var code in new[] { "INVALID_REQUEST", "REQUEST_DECLINED", "REQUEST_VOIDED", "INTENT_EXPIRED" })
                foreach (var status in new[] { 500, 502, 404, 409 })
                    if (!((code is "REQUEST_VOIDED" or "INTENT_EXPIRED") && status == 409))
                        data.Add(status, code);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(FinalCodeOnTheWrongStatus))]
    public async Task Begin_FinalCodeOnANonFinalStatus_KeepsTheKey(int nodeStatus, string nodeCode)
    {
        var controller = CreateAddFundsController(RealFiatRail(_ => NodeError(nodeStatus, nodeCode, "Words only.")));

        var body = AsBody(await Begin(controller));

        body.Code.Should().NotBe(MoneyRefusalCodes.Definite);
        body.Code.Should().Be(MoneyRefusalCodes.Unconfirmed);
    }

    [Fact]
    public async Task Withdraw_UnfamiliarCodedRefusal_IsRefusedByAzoaNotAccountSetup()
    {
        var controller = CreatePayoutsController(_ => NodeError(403, "BROKER_MODE_MISMATCH", "Wrong sub-product."));

        var result = await controller.Withdraw(Cash("key-1"), CancellationToken.None);

        var body = AsBody(result.Should().BeAssignableTo<ObjectResult>().Subject);
        body.Code.Should().Be(MoneyRefusalCodes.Unconfirmed, "an unrecognised 403 may follow an admitted request");
    }

    [Fact]
    public async Task GetWithdrawAvailability_CashOutNotWired_MapsToPaymentsNotConfigured()
    {
        var controller = new PayoutsController(new Mock<IPayoutService>().Object, cashOut: null, switches: new ArdaNova.Infrastructure.Azoa.MoneySwitches(true, true, true, true, true))
        {
            ControllerContext = new ControllerContext { HttpContext = HttpContextFor(UserId) },
        };

        var result = await controller.GetWithdrawAvailability(CancellationToken.None);

        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        response.StatusCode.Should().Be(503);
        AsBody(response).Code.Should().Be(MoneyRefusalCodes.PaymentsNotConfigured);
    }

    // -- AN-1: payout-account status arrives full (member) or reduced (partner) ------------------

    private const string AccountOnlyAvailable = """{"isError":false,"result":{"available":true,"accountOpened":true,"readyToReceive":true,"statusMessage":"Ready."}}""";

    public static TheoryData<string, bool, bool, bool, string> DestinationAnswers => new()
    {
        // Full shape (today): extra fields are ignored, the node's own sentence survives.
        { """{"isError":false,"result":{"available":true,"accountOpened":true,"readyToReceive":true,"detailsSubmitted":true,"outstandingRequirementCount":0,"setupUrl":null,"setupUrlExpiresAt":null,"statusMessage":"Ready."}}""", true, true, true, "Ready." },
        { """{"isError":false,"result":{"available":true,"accountOpened":true,"readyToReceive":false,"detailsSubmitted":false,"outstandingRequirementCount":2,"setupUrl":"https://x.example/s","setupUrlExpiresAt":null,"statusMessage":"Two items to go."}}""", true, true, false, "Two items to go." },
        // Reduced shape: four fields.
        { AccountOnlyAvailable, true, true, true, "Ready." },
        { """{"isError":false,"result":{"available":true,"accountOpened":false,"readyToReceive":false,"statusMessage":"Not set up."}}""", true, false, false, "Not set up." },
        // Rail switched off is not "finish setup".
        { """{"isError":false,"result":{"available":false,"accountOpened":true,"readyToReceive":false,"statusMessage":"Paused."}}""", false, true, false, "Paused." },
        { """{"isError":false,"result":{"available":false,"accountOpened":true,"readyToReceive":false}}""", false, true, false, "Cashing out is not available right now." },
        // Tolerance: no available / statusMessage -> available, ArdaNova's own words.
        { """{"isError":false,"result":{"accountOpened":true,"readyToReceive":false}}""", true, true, false, "Finish payout setup in AZOA. ArdaNova cannot do it for you." },
        { """{"isError":false,"result":{"accountOpened":true,"readyToReceive":true}}""", true, true, true, "Your payout account is ready to receive money." },
    };

    [Theory]
    [MemberData(nameof(DestinationAnswers))]
    public async Task GetWithdrawDestination_AcceptsBothShapes(
        string answer, bool available, bool opened, bool ready, string message)
    {
        var controller = CreatePayoutsController(_ => Json(HttpStatusCode.OK, answer));

        var result = await controller.GetWithdrawDestination(CancellationToken.None);

        var destination = result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<CashOutDestination>().Subject;
        destination.Available.Should().Be(available);
        destination.Opened.Should().Be(opened);
        destination.ReadyToReceive.Should().Be(ready);
        destination.StatusMessage.Should().Be(message);
    }

    [Fact]
    public async Task Withdraw_ReducedShapeReady_IsAllowed()
    {
        var posts = 0;
        var controller = CreatePayoutsController(request =>
        {
            if (request.Method != HttpMethod.Post)
                return Json(HttpStatusCode.OK, AccountOnlyAvailable);
            posts++;
            return Json(HttpStatusCode.OK,
                """{"isError":false,"result":{"id":"c1","status":"requested","statusMessage":"On its way.","amountMinorUnits":500,"currencyCode":"USD","requestedAt":"2026-01-01T00:00:00Z"}}""");
        });

        var ready = (await controller.GetWithdrawDestination(CancellationToken.None))
            .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<CashOutDestination>().Subject;
        ready.ReadyToReceive.Should().BeTrue();
        var sent = await controller.Withdraw(new WithdrawRequestDto { RequestKey = "key-1", AmountMinorUnits = 500 }, CancellationToken.None);

        sent.Should().BeOfType<OkObjectResult>();
        posts.Should().Be(1);
    }

    [Fact]
    public async Task Withdraw_ReducedShapeNotReady_IsRefusedWithFinishSetupAndNothingIsRecorded()
    {
        var controller = CreatePayoutsController(request => request.Method != HttpMethod.Post
            ? Json(HttpStatusCode.OK, """{"isError":false,"result":{"available":true,"accountOpened":true,"readyToReceive":false,"statusMessage":"Finish setup."}}""")
            : NodeError(403, "FORBIDDEN", "Payout account is not ready."));

        var status = (await controller.GetWithdrawDestination(CancellationToken.None))
            .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<CashOutDestination>().Subject;
        status.ReadyToReceive.Should().BeFalse();
        var sent = await controller.Withdraw(new WithdrawRequestDto { RequestKey = "key-1", AmountMinorUnits = 500 }, CancellationToken.None);

        // The node's plain FORBIDDEN on the first send is a gate refusal issued before any key lookup: nothing was sent.
        var response = sent.Should().BeAssignableTo<ObjectResult>().Subject;
        response.StatusCode.Should().Be(403);
        AsBody(response).Message.Should().Contain("verification step");
    }

    // -- helpers ------------------------------------------------------------------------------

    private static async Task<ObjectResult> Begin(AddFundsController controller)
    {
        controller.Request.Headers["X-Idempotency-Key"] = "stable-key-1";
        var result = await controller.Begin(
            new AddFundsRequestDto { AmountMinorUnits = 500 }, CancellationToken.None);
        return result.Should().BeAssignableTo<ObjectResult>().Subject;
    }

    private static MoneyRefusalBody AsBody(ObjectResult response)
    {
        var value = response.Value!;
        var type = value.GetType();
        return new MoneyRefusalBody(
            (string)type.GetProperty("code")!.GetValue(value)!,
            (string)type.GetProperty("message")!.GetValue(value)!,
            (int?)type.GetProperty("retryAfterSeconds")!.GetValue(value),
            (string?)type.GetProperty("reason")!.GetValue(value),
            (string?)type.GetProperty("intentId")!.GetValue(value),
            (string?)type.GetProperty("upstreamCode")!.GetValue(value));
    }

    private static HttpResponseMessage NodeError(int status, string code, string message)
        => Json(
            (HttpStatusCode)status,
            $$"""{ "isError": true, "code": "{{code}}", "message": "{{message}}" }""");

    private static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpClient NodeTransport(Func<HttpRequestMessage, HttpResponseMessage> answer)
        => new(new StubHandler(answer)) { BaseAddress = new Uri("https://azoa.example") };

    private static AzoaFiatRailGateway RealFiatRail(Func<HttpRequestMessage, HttpResponseMessage> answer)
        => new(NodeTransport(answer), NullLogger<AzoaFiatRailGateway>.Instance, new ArdaOnRampOptions());

    private static AddFundsController CreateAddFundsController(
        IFiatRailGateway fiatRail,
        Result<AzoaCustodialAccountStatusDto>? readiness = null,
        Guid? accountAvatarId = null)
    {
        var accounts = new Mock<IAzoaCustodialAccountService>();
        if (accountAvatarId is { } avatar)
        {
            accounts.Setup(service => service.GetStatusAsync(UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<AzoaCustodialAccountStatusDto>.Success(
                    new AzoaCustodialAccountStatusDto { AvatarId = avatar.ToString() }));
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AddFundsController.ClientBaseUrlConfigurationKey] = "https://app.example.test",
            })
            .Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Testing");

        return new AddFundsController(
            fiatRail,
            ReadyEligibility(readiness).Object,
            accounts.Object,
            configuration,
            environment.Object,
            NullLogger<AddFundsController>.Instance,
            new ArdaNova.Infrastructure.Azoa.MoneySwitches(true, true, true, true, true),
            new FundingAuthorizationOptions(false),
            Mock.Of<IFundingAuthorizationFacts>())
        {
            ControllerContext = new ControllerContext { HttpContext = HttpContextFor(UserId) },
        };
    }

    private static AzoaCustodialAccountController CreateCustodialController(
        Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var node = new AzoaCustodialNodeClient(NodeTransport(answer), NullLogger<AzoaCustodialNodeClient>.Instance);
        var gateway = new AzoaCustodialAccountGateway(node);
        var users = new Mock<IRepository<User>>();
        users.Setup(repository => repository.GetByIdAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { id = UserId });
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Azoa:TenantId"] = Guid.NewGuid().ToString() })
            .Build();
        var accounts = new AzoaCustodialAccountService(
            users.Object, new Mock<IUnitOfWork>().Object, gateway, configuration);

        return new AzoaCustodialAccountController(accounts, gateway)
        {
            ControllerContext = new ControllerContext { HttpContext = HttpContextFor(UserId) },
        };
    }

    /// <summary>A list-backed intent repository: these tests have no database, only a store that exists.</summary>
    private static IRepository<CashOutIntent> IntentRepository()
    {
        var rows = new List<CashOutIntent>();
        var repository = new Mock<IRepository<CashOutIntent>>();
        repository.Setup(r => r.AddAsync(It.IsAny<CashOutIntent>(), It.IsAny<CancellationToken>()))
            .Callback<CashOutIntent, CancellationToken>((row, _) => rows.Add(row))
            .ReturnsAsync((CashOutIntent row, CancellationToken _) => row);
        repository.Setup(r => r.FindOneAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CashOutIntent, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<CashOutIntent, bool>> predicate, CancellationToken _) => rows.FirstOrDefault(predicate.Compile()));
        return repository.Object;
    }

    private static PayoutsController CreatePayoutsController(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var cashOutNode = new AzoaCashOutClient(NodeTransport(answer), NullLogger<AzoaCashOutClient>.Instance);
        var users = new Mock<IRepository<User>>();
        users.Setup(repository => repository.GetByIdAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { id = UserId, azoaAvatarId = AvatarId.ToString() });
        var payouts = new PayoutService(
            new Mock<IRepository<PayoutRequest>>().Object,
            new Mock<IRepository<ProjectTokenConfig>>().Object,
            new Mock<IUnitOfWork>().Object,
            new Mock<IMapper>().Object,
            new Mock<ITokenBalanceService>().Object,
            new Mock<IExchangeService>().Object,
            ReadyEligibility(Result<AzoaCustodialAccountStatusDto>.Success(new()
            {
                AvatarId = AvatarId.ToString(), Ready = true, Ownership = "claimed", Consent = "granted",
                ConsentScopes = ["transfer:sign"], ConsentExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
            })).Object,
            valueKeyGuard: Mock.Of<IPayoutValueKeyGuard>(),
            cashOutNode: cashOutNode,
            userRepository: users.Object,
            cashOutIntents: new CashOutIntentStore(IntentRepository(), new Mock<IUnitOfWork>().Object,
                new Mock<ICashOutIntentLock>().Object, TimeProvider.System, NullLogger<CashOutIntentStore>.Instance));

        return new PayoutsController(payouts, payouts, new ArdaNova.Infrastructure.Azoa.MoneySwitches(true, true, true, true, true))
        {
            ControllerContext = new ControllerContext { HttpContext = HttpContextFor(UserId) },
        };
    }

    private static Mock<IAzoaValueEligibilityService> ReadyEligibility(
        Result<AzoaCustodialAccountStatusDto>? readiness = null)
    {
        var eligibility = new Mock<IAzoaValueEligibilityService>();
        eligibility
            .Setup(v => v.RequireReadyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(readiness ?? Result<AzoaCustodialAccountStatusDto>.Success(
                new AzoaCustodialAccountStatusDto { AvatarId = AvatarId.ToString(), Ready = true }));
        return eligibility;
    }

    private static DefaultHttpContext HttpContextFor(string userId) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId)],
            "test")),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request));
    }
}
