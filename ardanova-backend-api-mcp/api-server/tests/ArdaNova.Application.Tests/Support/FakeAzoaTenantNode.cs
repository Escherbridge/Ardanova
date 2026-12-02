namespace ArdaNova.Application.Tests.Support;

using System.Net;
using System.Text;
using System.Text.Json;

/// <summary>
/// The AZOA node's tenant routes as documented (docs/TENANT-CUSTODIAL-ONBOARDING.md): custodial status with
/// <c>verification</c>, business verification, handoff begin/read and member-link confirm. Fakes only the HTTP edge.
/// </summary>
public sealed class FakeAzoaTenantNode : HttpMessageHandler
{
    public const string TenantId = "11111111-2222-3333-4444-555555555555";

    /// <summary>The live staging shape of GET /api/tenant/business-verification for the ArdaNova tenant (2026-12-01).</summary>
    public const string LiveBusinessVerification =
        """{"status":"APPROVED","verified":true,"expiresAt":"2027-12-01T00:00:00+00:00","reviewedAt":"2026-12-01T09:00:00+00:00","source":"operator-attested","attestedInTestPosture":true}""";

    public sealed class Account
    {
        public required string Subject { get; init; }
        public string ChildId { get; } = Guid.NewGuid().ToString();
        public string? PersonId { get; set; }
        public string KycStatus { get; set; } = "Pending";
        public bool KycReady { get; set; }
        public bool Ready { get; set; }
        public string? VerificationJson { get; set; }
    }

    public sealed record Call(HttpMethod Method, string Path, string? Body, string Subject);

    private readonly Dictionary<string, Account> _accounts = [];
    private readonly Dictionary<string, (string Subject, string PersonId)> _pendingLinks = [];
    private readonly HashSet<string> _spentCodes = [];

    public List<Call> Calls { get; } = [];
    public string? BusinessJson { get; set; }
    public bool Down { get; set; }

    /// <summary>Status reads fail while the subject is linked (the window between the node linking and ArdaNova binding).</summary>
    public bool FailStatusWhenLinked { get; set; }
    public bool BusinessDown { get; set; }
    public bool ForceConfirm { get; set; }
    public string? ForcedConfirmCode { get; set; }
    public HttpStatusCode ForcedConfirmStatus { get; set; } = HttpStatusCode.Conflict;
    public string ForcedConfirmMessage { get; set; } = "node-secret-detail";

    public IEnumerable<Call> Confirms => Calls.Where(call => call.Path.EndsWith("/link/confirm", StringComparison.Ordinal));

    public Account Add(string subject) => _accounts[subject] = new Account { Subject = subject };

    public Account this[string subject] => _accounts[subject];

    /// <summary>The person signs in on the node page and approves: the node mints a code bound to the handoff's subject.</summary>
    public string PersonApproves(string subject, string personId)
    {
        var code = "LINKCODE-" + Guid.NewGuid().ToString("N");
        _pendingLinks[code] = (subject, personId);
        return code;
    }

    /// <summary>A vendor-approved identity: ready for value.</summary>
    public Account Approve(string subject, string? verificationJson)
    {
        var account = _accounts[subject];
        account.KycStatus = "Approved";
        account.KycReady = true;
        account.Ready = true;
        account.VerificationJson = verificationJson;
        return account;
    }

    public static string Verdict(string status = "APPROVED", string source = "vendor", bool attestedInTestPosture = false)
        => $$"""{"status":"{{status}}","level":"identity","source":"{{source}}","verifiedAt":"2026-12-01T09:00:00+00:00","expiresAt":"2027-12-01T00:00:00+00:00","attestedInTestPosture":{{(attestedInTestPosture ? "true" : "false")}}}""";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var segments = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        var subject = segments.Length > 3 && segments[2] == "custodial-accounts" ? Uri.UnescapeDataString(segments[3]) : "";
        Calls.Add(new Call(request.Method, request.RequestUri.AbsolutePath, body, subject));

        if (segments is ["api", "tenant", "business-verification"])
            return BusinessDown || BusinessJson is null ? Plain(HttpStatusCode.InternalServerError) : Ok(BusinessJson);
        if (Down)
            return Plain(HttpStatusCode.ServiceUnavailable);
        if (segments.Length < 4 || segments[2] != "custodial-accounts")
            return Plain(HttpStatusCode.NotFound);

        var tail = segments[4..];
        if (request.Method == HttpMethod.Put && tail.Length == 0)
        {
            if (!_accounts.ContainsKey(subject)) Add(subject);
            return Ok(Status(_accounts[subject]));
        }

        if (!_accounts.TryGetValue(subject, out var account))
            return Error(HttpStatusCode.NotFound, null, "TENANT_NOT_FOUND: No child user for that external user id.");
        if (request.Method == HttpMethod.Get && tail.Length == 0)
            return FailStatusWhenLinked && account.PersonId is not null ? Plain(HttpStatusCode.InternalServerError) : Ok(Status(account));
        if (request.Method == HttpMethod.Post && tail is ["handoff"])
            return Ok(Handoff(account, Guid.NewGuid().ToString()));
        if (request.Method == HttpMethod.Get && tail is ["handoff", var requestId])
            return Ok(Handoff(account, requestId));
        if (request.Method == HttpMethod.Post && tail is ["link", "confirm"])
            return Confirm(account, body);
        return Plain(HttpStatusCode.NotFound);
    }

    private HttpResponseMessage Confirm(Account account, string? body)
    {
        if (ForceConfirm)
            return Error(ForcedConfirmStatus, ForcedConfirmCode, ForcedConfirmMessage);
        var code = JsonDocument.Parse(body ?? "{}").RootElement.TryGetProperty("code", out var element) ? element.GetString() : null;
        // The code is bound to the subject the handoff was minted for; any other subject, a spent code or a wrong code is the same refusal.
        if (code is null || _spentCodes.Contains(code) || !_pendingLinks.TryGetValue(code, out var pending) || pending.Subject != account.Subject)
            return Error(HttpStatusCode.Conflict, "LINK_CODE_INVALID", $"That link code is not valid: {code}.");
        if (account.PersonId is not null)
            return Error(HttpStatusCode.Conflict, "SUBJECT_ALREADY_LINKED", "This subject is already linked.");
        if (_accounts.Values.Any(other => other.PersonId == pending.PersonId))
            return Error(HttpStatusCode.Conflict, "ACCOUNT_ALREADY_LINKED", "That account is already linked.");
        _spentCodes.Add(code);
        account.PersonId = pending.PersonId;
        return Ok("true");
    }

    private static string Status(Account account)
    {
        var claimed = account.PersonId is not null;
        var scopes = claimed
            ? "[\"kyc:read\",\"kyc:submit\",\"transfer:sign\",\"swap:sign\",\"units:issue\"]"
            : "[\"units:issue\",\"swap:sign\"]";
        var verification = account.VerificationJson is null ? "" : ",\"verification\":" + account.VerificationJson;
        var owner = claimed ? account.PersonId : account.ChildId;
        return $$"""
            {"tenantId":"{{TenantId}}","externalSubject":"{{account.Subject}}","ardanovaUserId":"{{account.Subject}}","userId":"{{owner}}",
            "walletId":"wallet-{{owner}}","walletAddress":"ADDR-{{owner}}","kycStatus":"{{account.KycStatus}}","identityReady":true,
            "kycReady":{{(account.KycReady ? "true" : "false")}},"walletReady":true,"ready":{{(account.Ready ? "true" : "false")}},
            "ownership":"{{(claimed ? "claimed" : "custodial")}}","consent":"granted","consentScopes":{{scopes}}{{verification}}}
            """;
    }

    private static string Handoff(Account account, string requestId)
        => $$"""{"requestId":"{{requestId}}","targetUserId":"{{account.ChildId}}","ownership":"custodial","status":"pending","expiresAt":"{{DateTimeOffset.UtcNow.AddHours(1):O}}","delivery":"operator_stub"}""";

    private static HttpResponseMessage Ok(string result) => new(HttpStatusCode.OK)
    {
        Content = new StringContent("{\"isError\":false,\"result\":" + result + "}", Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Error(HttpStatusCode status, string? code, string message) => new(status)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(new { isError = true, code, message }), Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Plain(HttpStatusCode status) => new(status);
}

/// <summary>A tiny IHttpClientFactory so the gateway's custody-transport reads (business verification) reach the fake node.</summary>
public sealed class FakeNodeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name)
        => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://node.example") };
}
