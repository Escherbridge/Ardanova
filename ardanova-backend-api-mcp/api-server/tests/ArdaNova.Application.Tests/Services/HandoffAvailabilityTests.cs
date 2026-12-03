namespace ArdaNova.Application.Tests.Services;

using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Moq;

/// <summary>The handoff is offered only where the node delivers it; otherwise the eligibility read says so and begin refuses before calling the node.</summary>
public sealed class HandoffAvailabilityTests
{
    private static (AzoaAccountHandoffService Service, Mock<IAzoaAccountHandoffGateway> Node) Rig(string? delivery)
    {
        var target = Guid.NewGuid().ToString();
        var user = new User { id = "u", email = "u@example.test", emailVerified = DateTime.UtcNow, azoaAvatarId = target };
        var users = new Mock<IRepository<User>>();
        users.Setup(repository => repository.GetByIdAsync("u", It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var gateway = new Mock<IAzoaCustodialAccountGateway>();
        var node = gateway.As<IAzoaAccountHandoffGateway>();
        node.Setup(g => g.BeginHandoffAsync("u", user.email, "https://app.example/portfolio/withdraw", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AccountHandoff>.Success(new(Guid.NewGuid().ToString(), target, "custodial", "pending", DateTimeOffset.UtcNow.AddHours(1), "email")));
        var values = new Dictionary<string, string?>
            { ["Azoa:ClaimInvites:Enabled"] = "true", ["Azoa:ClaimInvites:Delivery"] = delivery, ["NEXTJS_URL"] = "https://app.example" };
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return (new AzoaAccountHandoffService(users.Object, gateway.Object, config), node);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("operator_stub", false)]
    [InlineData("email", true)]
    [InlineData("signed_link", true)]
    public async Task TheEligibilityReadAndBeginAgreeOnWhetherThePathCanComplete(string? delivery, bool available)
    {
        var (service, node) = Rig(delivery);

        var eligibility = (await service.GetEligibilityAsync("u")).Value!;
        var begin = await service.BeginAsync("u", null);

        eligibility.Available.Should().Be(available);
        eligibility.Eligible.Should().Be(available);
        begin.IsSuccess.Should().Be(available);
        node.Verify(g => g.BeginHandoffAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            available ? Times.Once() : Times.Never());
    }
}
