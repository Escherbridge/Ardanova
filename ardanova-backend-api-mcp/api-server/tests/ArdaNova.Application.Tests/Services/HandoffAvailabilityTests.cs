namespace ArdaNova.Application.Tests.Services;

using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Moq;

/// <summary>The handoff is offered only where it can reach the member: the operator declares email delivery and the node actually delivers.</summary>
public sealed class HandoffAvailabilityTests
{
    private const string Tenant = "11111111-1111-1111-1111-111111111111";
    private static readonly string Target = Guid.NewGuid().ToString();

    private sealed record Rig(
        AzoaAccountHandoffService Handoff,
        AzoaAccountLinkService Link,
        Mock<IAzoaAccountHandoffGateway> Node,
        Mock<IAzoaMemberLinkGateway> Members,
        string UserId);

    // The node answers with `nodeDelivery`, the value a real node returns; `claimedLapsed` makes the member a claimed account with no permission.
    private static Rig NewRig(string? configuredDelivery, string nodeDelivery = "email", string userId = "u",
        string? stubPrefix = null, bool claimedLapsed = false)
    {
        var user = new User { id = userId, email = "u@example.test", emailVerified = DateTime.UtcNow, azoaAvatarId = Target };
        var users = new Mock<IRepository<User>>();
        users.Setup(repository => repository.GetByIdAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var gateway = new Mock<IAzoaCustodialAccountGateway>();
        var node = gateway.As<IAzoaAccountHandoffGateway>();
        var members = gateway.As<IAzoaMemberLinkGateway>();
        var delivered = Result<AccountHandoff>.Success(new(Guid.NewGuid().ToString(), Target, "custodial", "pending", DateTimeOffset.UtcNow.AddHours(1), nodeDelivery));
        node.Setup(g => g.BeginHandoffAsync(userId, user.email, "https://app.example/portfolio/withdraw", null, It.IsAny<CancellationToken>())).ReturnsAsync(delivered);
        node.Setup(g => g.ReadHandoffAsync(userId, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(delivered);
        gateway.Setup(g => g.GetStatusAsync(It.IsAny<AzoaCustodialAccountBinding>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AzoaCustodialAccountStatus>.Success(new(Tenant, userId, Target, null, null, AzoaKycStatus.Unknown,
                false, false, false, false, Ownership: claimedLapsed ? "claimed" : "custodial", Consent: claimedLapsed ? "none" : "granted")));
        var values = new Dictionary<string, string?>
        {
            ["Azoa:ClaimInvites:Enabled"] = "true",
            ["Azoa:ClaimInvites:Delivery"] = configuredDelivery,
            ["Azoa:ClaimInvites:OperatorStubSubjectPrefixes:0"] = stubPrefix,
            ["Azoa:TenantId"] = Tenant,
            ["NEXTJS_URL"] = "https://app.example",
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var handoff = new AzoaAccountHandoffService(users.Object, gateway.Object, config);
        var link = new AzoaAccountLinkService(users.Object, new Mock<IUnitOfWork>().Object, gateway.Object,
            new Mock<IAzoaCustodialAccountService>().Object, config);
        return new Rig(handoff, link, node, members, userId);
    }

    [Theory]
    [InlineData("email", "email", true, true)]
    [InlineData("email", "operator_stub", true, false)]
    [InlineData(null, "email", false, false)]
    [InlineData("signed_link", "email", false, false)]
    [InlineData("operator_stub", "email", false, false)]
    public async Task OfferedOnlyWhenDeclaredAndOnlyCompletedWhenTheNodeReallyDelivers(
        string? configured, string nodeDelivery, bool offered, bool begins)
    {
        var rig = NewRig(configured, nodeDelivery);

        (await rig.Handoff.GetEligibilityAsync(rig.UserId)).Value!.Available.Should().Be(offered);
        var begin = await rig.Handoff.BeginAsync(rig.UserId, null);

        begin.IsSuccess.Should().Be(begins);
        if (!begins) begin.Value.Should().BeNull();
    }

    [Fact]
    public async Task ResendAndReadFollowTheSameRule()
    {
        var undeclared = NewRig(null);
        var stubbed = NewRig("email", "operator_stub");
        var requestId = Guid.NewGuid().ToString();

        (await undeclared.Handoff.BeginAsync("u", requestId)).Type.Should().Be(ResultType.Conflict);
        (await undeclared.Handoff.ReadAsync("u", requestId)).Type.Should().Be(ResultType.Conflict);
        undeclared.Node.Verify(g => g.ReadHandoffAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never());
        (await stubbed.Handoff.ReadAsync("u", requestId)).Type.Should().Be(ResultType.Conflict);
    }

    [Fact]
    public async Task OnlyAListedQaSubjectMayUseTheOperatorStubDelivery()
    {
        var qa = NewRig(null, "operator_stub", userId: "qa-amara", stubPrefix: "qa-");
        var member = NewRig(null, "operator_stub", userId: "ada", stubPrefix: "qa-");

        (await qa.Handoff.GetEligibilityAsync("qa-amara")).Value!.Available.Should().BeTrue();
        (await qa.Handoff.BeginAsync("qa-amara", null)).IsSuccess.Should().BeTrue();
        (await member.Handoff.GetEligibilityAsync("ada")).Value!.Available.Should().BeFalse();
        (await member.Handoff.BeginAsync("ada", null)).Type.Should().Be(ResultType.Conflict);
    }

    [Fact]
    public async Task AClaimedMemberWhosePermissionLapsedCanAlwaysTryToRenew()
    {
        var lapsed = NewRig(null, claimedLapsed: true);
        var custodial = NewRig(null);

        (await lapsed.Handoff.GetEligibilityAsync("u")).Value!.Available.Should().BeTrue();
        (await lapsed.Handoff.BeginAsync("u", null)).IsSuccess.Should().BeTrue();
        (await custodial.Handoff.GetEligibilityAsync("u")).Value!.Available.Should().BeFalse();
    }

    [Fact]
    public async Task ALinkCodeReturningWhileTheHandoffIsUnavailableEndsWithATruthfulRefusalAndNothingIsSent()
    {
        var rig = NewRig(null);

        var result = await rig.Link.ConfirmAsync("u", "one-time-code");

        result.IsSuccess.Should().BeFalse();
        result.Code.Should().Be(AccountLinkCodes.Unavailable);
        rig.Members.Verify(g => g.ConfirmMemberLinkAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never());
    }
}
