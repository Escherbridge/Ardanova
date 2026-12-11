namespace ArdaNova.Application.Tests.Notifications;

using System.Buffers.Binary;
using System.Linq.Expressions;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Notifications;
using FluentAssertions;
using MapsterMapper;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

public sealed class NotificationExternalDeliveryTests
{
    private const string TestMasterSecret = "0123456789abcdef0123456789abcdef_secret_key";

    [Fact]
    public void WebhookSecretProtector_RoundTripAndTamperRejection()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WEBHOOK_SECRET_KEY"] = TestMasterSecret,
            })
            .Build();

        var protector = new WebhookSecretProtector(config);
        protector.IsConfigured.Should().BeTrue();

        var iv = Enumerable.Range(0, 12).Select(i => (byte)i).ToArray();
        var envelope = protector.Protect("whsec_example_secret_value", "user-123", "scope-456", iv);
        envelope.Should().StartWith("v1.");
        envelope.Split('.').Should().HaveCount(4);

        protector.Unprotect(envelope, "user-123", "scope-456").Should().Be("whsec_example_secret_value");

        // Bound AAD must prevent moving encrypted blobs between scopes or users
        Assert.ThrowsAny<CryptographicException>(() =>
            protector.Unprotect(envelope, "user-999", "scope-456"));
        Assert.ThrowsAny<CryptographicException>(() =>
            protector.Unprotect(envelope, "user-123", "scope-999"));
    }

    [Fact]
    public void WebhookSecretProtector_MatchesNodeHkdfAndHmacContract()
    {
        // Golden check against Node crypto HMAC-SHA256("whsec_test", "1700000000.{\"ok\":true}")
        var sig = WebhookSecretProtector.SignPayload("whsec_test", "{\"ok\":true}", 1700000000);
        sig.Should().Be("t=1700000000,v1=85876387ad9d6be57a04653bc0729da757049f58afb10ba6cac3bedaecf4fda3");

        // Cross-language Node -> .NET decryption vector encrypted in ardanova-client
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WEBHOOK_SECRET_KEY"] = TestMasterSecret,
            })
            .Build();
        var protector = new WebhookSecretProtector(config);
        var decrypted = protector.Unprotect(
            "v1.BwcHBwcHBwcHBwcH.In5OEeeJ4qEnB2mw5Bh4knQ.Zwzrh0P5f46TEVIlwZDZGQ",
            "user-42",
            "proj-9");
        decrypted.Should().Be("whsec_node_secret");
    }

    [Theory]
    [InlineData("http://example.com/hook", false)]
    [InlineData("https://localhost/hook", false)]
    [InlineData("https://127.0.0.1/hook", false)]
    [InlineData("https://169.254.169.254/latest/meta-data", false)]
    [InlineData("https://10.20.30.40/hook", false)]
    [InlineData("https://100.64.0.5/hook", false)]
    [InlineData("https://[::1]/hook", false)]
    [InlineData("https://[::ffff:127.0.0.1]/hook", false)]
    [InlineData("https://[64:ff9b::10.0.0.1]/hook", false)]
    [InlineData("https://user:pass@example.com/hook", false)]
    [InlineData("https://example.com/hook#frag", false)]
    [InlineData("https://api.localhost/hook", false)]
    [InlineData("https://internal.local/hook", false)]
    [InlineData("https://db.internal/hook", false)]
    [InlineData("https://[fe80::1%eth0]/hook", false)]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc", true)]
    [InlineData("https://fake-push.apple.com/3/device/abc", true)]
    [InlineData("https://evil.example.com/wpush/v1", true)]
    public async Task SsrfGuard_RejectsUnsafeOrUnlistedDestinations(string url, bool pushAllowlist)
    {
        Task<IPAddress[]> PublicDns(string _, CancellationToken __)
            => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            NotificationSsrfGuard.ValidateDestinationAsync(url, pushAllowlist, PublicDns));
    }

    [Fact]
    public async Task SsrfGuard_AcceptsPublicDnsAndPushAllowlistHosts()
    {
        Task<IPAddress[]> PublicDns(string _, CancellationToken __)
            => Task.FromResult(new[] { IPAddress.Parse("142.250.190.78") });

        var (uri, ips) = await NotificationSsrfGuard.ValidateDestinationAsync(
            "https://fcm.googleapis.com/fcm/send/abc",
            enforcePushAllowlist: true,
            PublicDns);

        uri.Host.Should().Be("fcm.googleapis.com");
        ips.Should().ContainSingle().Which.Should().Be(IPAddress.Parse("142.250.190.78"));
    }

    [Fact]
    public async Task SsrfGuard_RejectsPrivateDnsResolutionRebinding()
    {
        Task<IPAddress[]> MixedDns(string _, CancellationToken __)
            => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34"), IPAddress.Parse("10.0.0.12") });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            NotificationSsrfGuard.ValidateDestinationAsync("https://hooks.example.com/ingest", false, MixedDns));
    }

    [Fact]
    public async Task WebPushDeliveryService_EncryptsSignsAndDetectsGoneSubscription()
    {
        // Generate ephemeral VAPID keypair + UA keypair cleanly using .NET P-256
        using var vapidEc = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var vapidParams = vapidEc.ExportParameters(true);
        var vapidPubBytes = BuildUncompressedPoint(vapidParams.Q);
        var vapidPubB64 = ToBase64Url(vapidPubBytes);
        var vapidPrivB64 = ToBase64Url(vapidParams.D!);

        using var uaEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var uaPubB64 = ToBase64Url(BuildUncompressedPoint(uaEcdh.ExportParameters(false).Q));
        var authB64 = ToBase64Url(RandomNumberGenerator.GetBytes(16));

        var encrypted = WebPushDeliveryService.EncryptPayload("{\"title\":\"Hi\"}", uaPubB64, authB64);
        encrypted.Length.Should().BeGreaterThan(86);
        encrypted[20].Should().Be(65);
        encrypted[21].Should().Be(0x04);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WEB_PUSH_VAPID_PUBLIC_KEY"] = vapidPubB64,
                ["WEB_PUSH_VAPID_PRIVATE_KEY"] = vapidPrivB64,
                ["WEB_PUSH_VAPID_SUBJECT"] = "mailto:support@ardanova.com",
            })
            .Build();

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Gone));
        var service = new WebPushDeliveryService(new HttpClient(handler), config, TimeProvider.System);
        service.IsConfigured.Should().BeTrue();

        var result = await service.SendAsync(
            "https://fcm.googleapis.com/fcm/send/device-token",
            uaPubB64,
            authB64,
            new WebPushPayload("Test Title", "Test Body", "/notifications", "tag-1"),
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("142.250.190.78") }));

        result.Succeeded.Should().BeFalse();
        result.StatusCode.Should().Be(410);
        result.Expired.Should().BeTrue();
        handler.LastRequest.Should().NotBeNull();
        var vapidHeader = handler.LastRequest!.Headers.GetValues("Authorization").Single();
        vapidHeader.Should().StartWith("vapid t=");
        handler.LastRequest.Content!.Headers.ContentEncoding.Should().Contain("aes128gcm");

        // Cryptographically verify the ES256 VAPID JWT signature using the VAPID public key
        var jwt = vapidHeader["vapid t=".Length..].Split(',')[0].Trim();
        var jwtParts = jwt.Split('.');
        jwtParts.Should().HaveCount(3);
        using var verifyEc = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = vapidParams.Q,
        });
        var sigValid = verifyEc.VerifyData(
            Encoding.UTF8.GetBytes($"{jwtParts[0]}.{jwtParts[1]}"),
            DecodeBase64Url(jwtParts[2]),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        sigValid.Should().BeTrue();

        // Cryptographically decrypt the captured aes128gcm HTTP body with UA private key & auth secret
        var wireBytes = handler.LastBody!;
        DecryptRfc8291(wireBytes, uaEcdh, DecodeBase64Url(authB64))
            .Should().Contain("Test Title").And.Contain("/notifications");

        // Verify 201 Created succeeds and 500 InternalServerError does not mark Expired
        var okHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Created));
        var okService = new WebPushDeliveryService(new HttpClient(okHandler), config, TimeProvider.System);
        var okResult = await okService.SendAsync(
            "https://fcm.googleapis.com/fcm/send/device-token",
            uaPubB64,
            authB64,
            new WebPushPayload("OK", "Body"),
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("142.250.190.78") }));
        okResult.Succeeded.Should().BeTrue();
        okResult.Expired.Should().BeFalse();

        var errHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var errService = new WebPushDeliveryService(new HttpClient(errHandler), config, TimeProvider.System);
        var errResult = await errService.SendAsync(
            "https://fcm.googleapis.com/fcm/send/device-token",
            uaPubB64,
            authB64,
            new WebPushPayload("Err", "Body"),
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("142.250.190.78") }));
        errResult.Succeeded.Should().BeFalse();
        errResult.Expired.Should().BeFalse();

        // Corrupted subscription p256dh/auth must mark Expired=true so permanent bad subscriptions stop retrying
        var corruptedResult = await okService.SendAsync(
            "https://fcm.googleapis.com/fcm/send/device-token",
            "not_valid_key",
            authB64,
            new WebPushPayload("Corrupt", "Body"),
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("142.250.190.78") }));
        corruptedResult.Succeeded.Should().BeFalse();
        corruptedResult.Expired.Should().BeTrue();

        // Transient DNS resolution failure / empty DNS must NOT mark Expired=true
        var dnsErrResult = await okService.SendAsync(
            "https://fcm.googleapis.com/fcm/send/device-token",
            uaPubB64,
            authB64,
            new WebPushPayload("DNS", "Body"),
            (_, _) => Task.FromException<IPAddress[]>(new InvalidOperationException("Temporary DNS timeout")));
        dnsErrResult.Succeeded.Should().BeFalse();
        dnsErrResult.Expired.Should().BeFalse();

        var emptyDnsResult = await okService.SendAsync(
            "https://fcm.googleapis.com/fcm/send/device-token",
            uaPubB64,
            authB64,
            new WebPushPayload("EmptyDNS", "Body"),
            (_, _) => Task.FromResult(Array.Empty<IPAddress>()));
        emptyDnsResult.Succeeded.Should().BeFalse();
        emptyDnsResult.Expired.Should().BeFalse();
    }

    [Fact]
    public async Task SsrfGuard_AndWebPush_RedactRawDnsAndCryptoExceptionMessages()
    {
        var rawDnsException = new InvalidOperationException("internal-resolver.corp:53 SERVFAIL secret-host");
        Task<IPAddress[]> ThrowingDns(string _, CancellationToken __)
            => Task.FromException<IPAddress[]>(rawDnsException);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            NotificationSsrfGuard.ValidateDestinationAsync(
                "https://hooks.example.com/ingest",
                enforcePushAllowlist: false,
                ThrowingDns));

        thrown.Message.Should().Be("Destination host DNS lookup failed.");
        thrown.Message.Should().NotContain("internal-resolver.corp");
        thrown.Message.Should().NotContain("SERVFAIL");
        thrown.InnerException.Should().BeSameAs(rawDnsException);

        using var vapidEc = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var vapidParams = vapidEc.ExportParameters(true);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WEB_PUSH_VAPID_PUBLIC_KEY"] = ToBase64Url(BuildUncompressedPoint(vapidParams.Q)),
                ["WEB_PUSH_VAPID_PRIVATE_KEY"] = ToBase64Url(vapidParams.D!),
                ["WEB_PUSH_VAPID_SUBJECT"] = "mailto:support@ardanova.com",
            })
            .Build();

        using var uaEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var uaPubB64 = ToBase64Url(BuildUncompressedPoint(uaEcdh.ExportParameters(false).Q));
        var authB64 = ToBase64Url(RandomNumberGenerator.GetBytes(16));

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Created));
        var service = new WebPushDeliveryService(new HttpClient(handler), config, TimeProvider.System);

        var dnsResult = await service.SendAsync(
            "https://fcm.googleapis.com/fcm/send/device-token",
            uaPubB64,
            authB64,
            new WebPushPayload("DNS", "Body"),
            ThrowingDns);
        dnsResult.Succeeded.Should().BeFalse();
        dnsResult.Expired.Should().BeFalse();
        dnsResult.Error.Should().Be("Destination host DNS lookup failed.");

        var corruptedResult = await service.SendAsync(
            "https://fcm.googleapis.com/fcm/send/device-token",
            "not_valid_key",
            authB64,
            new WebPushPayload("Corrupt", "Body"),
            (_, _) => Task.FromResult(new[] { IPAddress.Parse("142.250.190.78") }));
        corruptedResult.Succeeded.Should().BeFalse();
        corruptedResult.Expired.Should().BeTrue();
        corruptedResult.Error.Should().Be("Subscription push encryption keys are invalid.");
    }

    [Fact]
    public async Task ResendNotificationEmailService_UnconfiguredNoOpsAndConfiguredPostsExpectedPayload()
    {
        var unconfiguredHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var unconfigured = new ResendNotificationEmailService(
            new HttpClient(unconfiguredHandler),
            new ConfigurationBuilder().Build(),
            NullLogger<ResendNotificationEmailService>.Instance);
        unconfigured.IsConfigured.Should().BeFalse();
        (await unconfigured.SendAsync("user@example.com", "Hello", "Body")).Should().BeFalse();
        unconfiguredHandler.LastRequest.Should().BeNull();

        var configuredHandler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":\"re_123\"}") });
        var configuredConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Resend:ApiKey"] = "re_test_key",
                ["Resend:From"] = "ArdaNova <notifications@ardanova.com>",
            })
            .Build();
        var configured = new ResendNotificationEmailService(
            new HttpClient(configuredHandler),
            configuredConfig,
            NullLogger<ResendNotificationEmailService>.Instance);

        configured.IsConfigured.Should().BeTrue();
        (await configured.SendAsync("  member@example.com  ", "Line1\nLine2", "Body text", "key-1")).Should().BeTrue();
        configuredHandler.LastRequest!.RequestUri!.ToString().Should().Be("https://api.resend.com/emails");
        configuredHandler.LastRequest.Headers.GetValues("Idempotency-Key").Should().Contain("key-1");
        var sentJson = Encoding.UTF8.GetString(configuredHandler.LastBody!);
        using var doc = JsonDocument.Parse(sentJson);
        doc.RootElement.GetProperty("subject").GetString().Should().Be("Line1 Line2");
        doc.RootElement.GetProperty("to")[0].GetString().Should().Be("member@example.com");

        // Long subject truncated safely to 200 chars & control-char idempotency key dropped safely
        var longSubject = new string('A', 260);
        (await configured.SendAsync("member@example.com", longSubject, "Body", "bad\r\nkey")).Should().BeTrue();
        configuredHandler.LastRequest.Headers.Contains("Idempotency-Key").Should().BeFalse();
        using var longDoc = JsonDocument.Parse(Encoding.UTF8.GetString(configuredHandler.LastBody!));
        longDoc.RootElement.GetProperty("subject").GetString()!.Length.Should().Be(200);
    }

    [Theory]
    [InlineData("22:00", "07:00", "UTC", "2026-12-11T23:30:00Z", true)]
    [InlineData("22:00", "07:00", "UTC", "2026-12-11T06:59:00Z", true)]
    [InlineData("22:00", "07:00", "UTC", "2026-12-11T07:00:00Z", false)]
    [InlineData("09:00", "17:00", "America/New_York", "2026-12-11T15:00:00Z", true)] // 10:00 EST
    [InlineData("09:00", "17:00", "America/New_York", "2026-12-11T23:00:00Z", false)] // 18:00 EST
    [InlineData("08:00", "08:00", "UTC", "2026-12-11T08:00:00Z", false)]
    [InlineData("invalid", "12:00", "UTC", "2026-12-11T10:00:00Z", false)]
    public void QuietHoursEvaluator_RespectsWrapAroundAndTimezones(
        string quietStart,
        string quietEnd,
        string timezone,
        string utcIso,
        bool expected)
    {
        var utcNow = DateTimeOffset.Parse(utcIso);
        QuietHoursEvaluator.IsWithinQuietHours(quietStart, quietEnd, timezone, utcNow).Should().Be(expected);
    }

    [Fact]
    public async Task NotificationService_CreateAsync_IsolatesExternalDispatcherFailures()
    {
        var repoMock = new Mock<IRepository<Notification>>();
        var uowMock = new Mock<IUnitOfWork>();
        var mapperMock = new Mock<IMapper>();
        var dispatcherMock = new Mock<INotificationExternalDispatcher>();

        dispatcherMock
            .Setup(d => d.EnqueueCommitted(It.IsAny<NotificationDispatchWorkItem>()))
            .Throws(new InvalidOperationException("Simulated queue error"));

        uowMock
            .Setup(u => u.RunAfterCommit(It.IsAny<Action>()))
            .Callback<Action>(cb => cb());

        mapperMock
            .Setup(m => m.Map<NotificationDto>(It.IsAny<Notification>()))
            .Returns((Notification n) => new NotificationDto { Id = n.id, UserId = n.userId, Title = n.title, Message = n.message });

        var sut = new NotificationService(
            repoMock.Object,
            uowMock.Object,
            mapperMock.Object,
            new Mock<IRepository<Post>>().Object,
            new Mock<IRepository<ProjectTask>>().Object,
            new Mock<IRepository<User>>().Object,
            new Mock<IRepository<Project>>().Object,
            dispatcherMock.Object);

        var result = await sut.CreateAsync(new CreateNotificationDto
        {
            UserId = "user-1",
            Type = NotificationType.PROPOSAL_CREATED,
            Title = "Proposal",
            Message = "New proposal created",
        });

        result.IsSuccess.Should().BeTrue();
        uowMock.Verify(u => u.RunAfterCommit(It.IsAny<Action>()), Times.Once);
        uowMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        dispatcherMock.Verify(d => d.EnqueueCommitted(It.Is<NotificationDispatchWorkItem>(w =>
            w.DomainEventType == "proposal.created" && w.IncludeWebhooks)), Times.Once);
    }

    [Fact]
    public async Task NotificationService_StageAskPickedUpAndReply_RegistersPostCommitCallbacksSafely()
    {
        var postRepo = new Mock<IRepository<Post>>();
        var taskRepo = new Mock<IRepository<ProjectTask>>();
        var userRepo = new Mock<IRepository<User>>();
        var projRepo = new Mock<IRepository<Project>>();
        var notifRepo = new Mock<IRepository<Notification>>();
        var uowMock = new Mock<IUnitOfWork>();
        using var queue = new NotificationDispatchQueue();
        var dispatcher = new NotificationExternalDispatcher(queue);

        var callbacks = new List<Action>();
        uowMock.Setup(u => u.RunAfterCommit(It.IsAny<Action>()))
            .Callback<Action>(cb => callbacks.Add(cb));

        var askPost = new Post
        {
            id = "post-1",
            authorId = "asker-1",
            projectId = "proj-1",
            taskId = "task-1",
            type = PostType.HELP_WANTED,
            visibility = PostVisibility.PUBLIC,
        };
        postRepo.Setup(p => p.Query())
            .Returns(new TestAsyncEnumerable<Post>([askPost]));
        postRepo.Setup(p => p.FindAsync(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([askPost]);
        postRepo.Setup(p => p.GetByIdAsync("post-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(askPost);
        taskRepo.Setup(t => t.GetByIdAsync("task-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectTask { id = "task-1", title = "Fix build", projectId = "proj-1" });
        userRepo.Setup(u => u.GetByIdAsync("claimer-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { id = "claimer-1", name = "Ada" });

        var sut = new NotificationService(
            notifRepo.Object,
            uowMock.Object,
            new Mock<IMapper>().Object,
            postRepo.Object,
            taskRepo.Object,
            userRepo.Object,
            projRepo.Object,
            dispatcher);

        await sut.StageAskPickedUpAsync("task-1", "claimer-1");

        // Nothing queued before transaction commits!
        queue.Notifications.TryRead(out _).Should().BeFalse();
        callbacks.Should().ContainSingle();

        // Simulate transaction commit flushing callbacks
        callbacks.ForEach(cb => cb());
        queue.Notifications.TryRead(out var item).Should().BeTrue();
        item!.DomainEventType.Should().Be("task.claimed");
        item.ProjectId.Should().Be("proj-1");
        item.IncludeWebhooks.Should().BeTrue();

        // Host worker separation check: MCP uses AddInfrastructure without notification background pollers
        var mcpServices = new ServiceCollection();
        ArdaNova.Infrastructure.DependencyInjection.AddInfrastructure(
            mcpServices,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=test;Username=test;Password=test",
                ["Azoa:Mode"] = "Simulated",
                ["Algorand:Provider"] = "Simulated",
            }).Build(),
            "Development");

        mcpServices.Any(d => d.ServiceType == typeof(IHostedService)
            && (d.ImplementationType == typeof(NotificationDispatchBackgroundService)
                || d.ImplementationType == typeof(WebhookDeliveryBackgroundService)))
            .Should().BeFalse();

        ArdaNova.Infrastructure.DependencyInjection.AddNotificationDeliveryWorkers(mcpServices);
        mcpServices.Any(d => d.ServiceType == typeof(IHostedService)
            && d.ImplementationType == typeof(NotificationDispatchBackgroundService))
            .Should().BeTrue();
        mcpServices.Any(d => d.ServiceType == typeof(IHostedService)
            && d.ImplementationType == typeof(WebhookDeliveryBackgroundService))
            .Should().BeTrue();
    }

    private static byte[] BuildUncompressedPoint(ECPoint q)
    {
        var buf = new byte[65];
        buf[0] = 0x04;
        q.X!.CopyTo(buf, 1 + (32 - q.X.Length));
        q.Y!.CopyTo(buf, 33 + (32 - q.Y.Length));
        return buf;
    }

    private static string ToBase64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] DecodeBase64Url(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        s += (s.Length % 4) switch { 2 => "==", 3 => "=", _ => "" };
        return Convert.FromBase64String(s);
    }

    private static string DecryptRfc8291(byte[] wire, ECDiffieHellman uaEcdh, byte[] authSecret)
    {
        var salt = wire.AsSpan(0, 16);
        var keyLen = wire[20];
        var asPub = wire.AsSpan(21, keyLen);
        var ciphertextWithTag = wire.AsSpan(21 + keyLen);
        var ciphertext = ciphertextWithTag[..^16];
        var tag = ciphertextWithTag[^16..];

        var uaPub = BuildUncompressedPoint(uaEcdh.ExportParameters(false).Q);
        using var asEc = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = asPub[1..33].ToArray(), Y = asPub[33..65].ToArray() },
        });
        var shared = uaEcdh.DeriveRawSecretAgreement(asEc.PublicKey);
        var keyInfo = "WebPush: info\0"u8.ToArray().Concat(uaPub).Concat(asPub.ToArray()).ToArray();
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, authSecret, keyInfo);
        var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt.ToArray(), "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt.ToArray(), "Content-Encoding: nonce\0"u8.ToArray());

        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(cek, 16);
        aes.Decrypt(nonce, ciphertext, tag, plaintext);
        plaintext[^1].Should().Be(0x02);
        return Encoding.UTF8.GetString(plaintext[..^1]);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public byte[]? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            return responder(request);
        }
    }

    private sealed class TestAsyncEnumerable<T>(IEnumerable<T> items)
        : EnumerableQuery<T>(items), IAsyncEnumerable<T>, IQueryable<T>
    {
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => new TestAsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());

        IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(this);
    }

    private sealed class TestAsyncEnumerator<T>(IEnumerator<T> inner) : IAsyncEnumerator<T>
    {
        public T Current => inner.Current;
        public ValueTask DisposeAsync() { inner.Dispose(); return ValueTask.CompletedTask; }
        public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(inner.MoveNext());
    }

    private sealed class TestAsyncQueryProvider<TEntity>(IQueryProvider inner) : IAsyncQueryProvider
    {
        public IQueryable CreateQuery(Expression expression) => new TestAsyncEnumerable<TEntity>(inner.CreateQuery<TEntity>(expression));
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new TestAsyncEnumerable<TElement>(inner.CreateQuery<TElement>(expression));
        public object? Execute(Expression expression) => inner.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => inner.Execute<TResult>(expression);

        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
        {
            var resultType = typeof(TResult).GetGenericArguments().FirstOrDefault();
            var executed = typeof(IQueryProvider)
                .GetMethods()
                .Single(m => m.Name == nameof(Execute) && m.IsGenericMethod)
                .MakeGenericMethod(resultType!)
                .Invoke(inner, [expression]);

            return (TResult)typeof(Task)
                .GetMethod(nameof(Task.FromResult))!
                .MakeGenericMethod(resultType!)
                .Invoke(null, [executed])!;
        }
    }
}
