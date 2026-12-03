namespace ArdaNova.API.Tests.Controllers;

using System.Security.Claims;
using ArdaNova.API.Controllers;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

public class TokenBalanceControllerSetupTests
{
    private static TokenBalanceController ControllerAnswering(Result<TokenBalanceDto> answer)
    {
        var balances = new Mock<ITokenBalanceService>();
        balances.Setup(service => service.GetArdaBalanceAsync("member-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(answer);
        var controller = new TokenBalanceController(balances.Object, new Mock<IExchangeService>().Object);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim(ClaimTypes.NameIdentifier, "member-1") }, "test")),
            },
        };
        return controller;
    }

    [Fact]
    public async Task ArdaBalance_ForMemberWithoutAnAccount_IsATypedConflictNotABadRequest()
    {
        var controller = ControllerAnswering(
            Result<TokenBalanceDto>.Failure("No custodial avatar yet.").WithCode(TokenBalanceService.SetupRequiredCode));

        var result = await controller.GetArdaBalance(CancellationToken.None);

        var conflict = result.Should().BeOfType<ConflictObjectResult>().Subject;
        conflict.Value!.GetType().GetProperty("code")!.GetValue(conflict.Value).Should().Be("setup_required");
    }

    [Fact]
    public async Task ArdaBalance_BeforeThePlatformUnitExists_IsATypedConflictTheClientCanWord()
    {
        var controller = ControllerAnswering(
            Result<TokenBalanceDto>.Failure("No platform unit yet.").WithCode(TokenBalanceService.PlatformUnitMissingCode));

        var result = await controller.GetArdaBalance(CancellationToken.None);

        var conflict = result.Should().BeOfType<ConflictObjectResult>().Subject;
        conflict.Value!.GetType().GetProperty("code")!.GetValue(conflict.Value).Should().Be("platform_unit_missing");
    }

    [Fact]
    public async Task ArdaBalance_OtherFailures_StayBadRequests()
    {
        var controller = ControllerAnswering(Result<TokenBalanceDto>.Failure("The node is unreachable."));

        var result = await controller.GetArdaBalance(CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
    }
}
