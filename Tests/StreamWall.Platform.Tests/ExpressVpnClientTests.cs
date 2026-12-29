using System.Diagnostics;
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

    /// <summary>
    /// The 0.3.0 update bug: the monitor ran in StreamWall's install folder and outlived it, so no
    /// update could replace that folder. The consumer here never resumes, as when the app is quitting.
    /// </summary>
    [Fact]
    public async Task TheMonitorRunsInItsOwnFolderAndEndsWithTheCancelItself()
    {
        BuildStandIn();
        var client = new ExpressVpnClient([Folder]);
        using var stop = new CancellationTokenSource();
        IAsyncEnumerator<VpnReading> readings = client.WatchAsync(stop.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await readings.MoveNextAsync()).Should().BeTrue();
        readings.Current.Should().Be(VpnReading.Connected);

        string[] facts = await File.ReadAllLinesAsync(Path.Combine(Folder, "facts.txt"), TestContext.Current.CancellationToken);
        facts[1].Should().BeEquivalentTo(Folder, "it must not hold StreamWall's folder");
        using Process monitor = Process.GetProcessById(int.Parse(facts[0], System.Globalization.CultureInfo.InvariantCulture));
        monitor.HasExited.Should().BeFalse();

        await stop.CancelAsync();
        monitor.WaitForExit(5000).Should().BeTrue("canceling ends it, without waiting for the reader");
        await readings.DisposeAsync();
    }

    /// <summary>A pretend expressvpnctl (built with Windows' own C# compiler): notes its id and folder, reports Connected, waits.</summary>
    private void BuildStandIn()
    {
        string source = Path.Combine(Folder, "standin.cs");
        File.WriteAllText(source, """
            class P { static void Main() {
              System.IO.File.WriteAllLines(System.AppDomain.CurrentDomain.BaseDirectory + "facts.txt",
                new[] { System.Diagnostics.Process.GetCurrentProcess().Id.ToString(), System.Environment.CurrentDirectory });
              System.Console.WriteLine("Connected");
              System.Threading.Thread.Sleep(30000);
            } }
            """);
        string compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        var info = new ProcessStartInfo(compiler, ["/nologo", "/out:" + Path.Combine(Folder, "expressvpnctl.exe"), source]) { CreateNoWindow = true };
        using Process build = Process.Start(info)!;
        build.WaitForExit();
        build.ExitCode.Should().Be(0);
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
