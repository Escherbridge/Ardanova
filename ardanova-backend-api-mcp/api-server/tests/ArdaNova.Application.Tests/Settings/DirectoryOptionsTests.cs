namespace ArdaNova.Application.Tests.Settings;

using ArdaNova.Application.Settings;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

public sealed class DirectoryOptionsTests
{
    private static DirectoryOptions Read(params (string Key, string Value)[] settings)
        => DirectoryOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build());

    [Fact]
    public void NothingConfigured_HidesNothing_AndAppliesNoFilter()
    {
        var options = Read();

        options.AnyHidden.Should().BeFalse();
        options.Hides("qa-ana").Should().BeFalse();
        options.VisibleTo<string>(id => id).Should().BeNull("no filter means behaviour is unchanged");
    }

    [Theory]
    [InlineData("qa-", new[] { "qa-ana" }, new[] { "user-bea", "xqa-1", "QA-upper" })]
    [InlineData("qa-, demo-", new[] { "qa-ana", "demo-7" }, new[] { "user-bea" })]
    [InlineData("qa-;demo-", new[] { "qa-ana", "demo-7" }, new[] { "user-bea" })]
    public void AccountsUnderAListedPrefix_AreHidden_ByPrefixOnly(string configured, string[] hidden, string[] shown)
    {
        var options = Read(("Directory:HiddenAccountIdPrefixes", configured));

        hidden.Should().OnlyContain(id => options.Hides(id));
        shown.Should().OnlyContain(id => !options.Hides(id));
    }

    [Fact]
    public void AListOfPrefixes_IsAccepted()
    {
        var options = Read(("Directory:HiddenAccountIdPrefixes:0", "qa-"), ("Directory:HiddenAccountIdPrefixes:1", "demo-"));

        options.HiddenAccountIdPrefixes.Should().BeEquivalentTo("qa-", "demo-");
    }

    [Theory]
    [InlineData("q")]
    [InlineData("qa")]
    [InlineData("  ")]
    [InlineData(",,")]
    public void APrefixUnderThreeCharacters_IsNeverApplied_SoNobodyIsHiddenByAccident(string configured)
    {
        var options = Read(("Directory:HiddenAccountIdPrefixes", configured));

        options.AnyHidden.Should().BeFalse();
        options.Hides("qa-ana").Should().BeFalse();
        options.Hides("user-bea").Should().BeFalse();
    }

    [Fact]
    public void AShortEntryBesideAValidOne_IsDropped_AndReportedOnce()
    {
        var options = Read(("Directory:HiddenAccountIdPrefixes", "qa-,u"));

        options.HiddenAccountIdPrefixes.Should().BeEquivalentTo("qa-");
        options.Rejected.Should().BeEquivalentTo("u");
        options.Hides("user-bea").Should().BeFalse();
    }
}
