using StreamWall.Core.Vpn;

namespace StreamWall.Platform.Tests;

/// <summary>The expressvpnctl wrapper, without ever running the real one (it would change the user's VPN).</summary>
public sealed class ExpressVpnClientTests : TempFolderTest
{
    [Theory]
    [InlineData("Connected", VpnReading.Connected)]
    [InlineData(" Connected\r", VpnReading.Connected)]
    [InlineData("Connecting", VpnReading.Connecting)]
    [InlineData("Interrupted", VpnReading.Connecting)]
    [InlineData("Reconnecting", VpnReading.Connecting)]
    [InlineData("DisconnectingToReconnect", VpnReading.Connecting)]
    [InlineData("Disconnecting", VpnReading.Disconnecting)]
    [InlineData("Disconnected", VpnReading.Disconnected)]
    [InlineData("SomethingNew", VpnReading.Unknown)]
    [InlineData("Not Connected", VpnReading.Unknown)]
    public void ItReadsEveryState(string line, VpnReading expected) => ExpressVpnClient.Parse(line).Should().Be(expected);

    [Theory]
    [InlineData("Not logged in. Please login first", VpnProblem.NotSignedIn)]
    [InlineData("This command requires a logged in account", VpnProblem.NotSignedIn)]
    [InlineData("Cannot connect - start the client", VpnProblem.ConnectFailed)]
    [InlineData("", VpnProblem.ConnectFailed)]
    public void ItTellsSignedOutFromOtherFailures(string output, VpnProblem expected) =>
        ExpressVpnClient.ProblemFrom(output).Should().Be(expected);

    [Fact]
    public async Task WithoutExpressVpnItIsNotInstalledAndFailsCleanly()
    {
        var client = new ExpressVpnClient([Folder, Path.Combine(Folder, "missing")]);
        client.IsInstalled.Should().BeFalse();
        await client.Invoking(c => c.ConnectAsync(TestContext.Current.CancellationToken)).Should().ThrowAsync<VpnClientException>();
        await client.Invoking(c => c.EnsureRunningAsync(TestContext.Current.CancellationToken)).Should().ThrowAsync<VpnClientException>();
    }

    [Fact]
    public async Task ABrokenInstallFailsCleanly()
    {
        await File.WriteAllTextAsync(Path.Combine(Folder, "expressvpnctl.exe"), "not a program", TestContext.Current.CancellationToken);
        var client = new ExpressVpnClient([Folder]);
        client.IsInstalled.Should().BeTrue();
        (await client.Invoking(c => c.ConnectAsync(TestContext.Current.CancellationToken)).Should().ThrowAsync<VpnClientException>())
            .Which.Problem.Should().Be(VpnProblem.NotResponding);
    }
}
