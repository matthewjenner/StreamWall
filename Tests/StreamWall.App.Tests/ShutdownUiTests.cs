using StreamWall.App.Services;
using StreamWall.App.ViewModels;
using StreamWall.App.Views;
using StreamWall.Core.Config;
using StreamWall.Core.Updates;
using StreamWall.Core.Vpn;

namespace StreamWall.App.Tests;

/// <summary>Quitting: walls stay marked open, and the last change is saved (both broke in the first real run).</summary>
public sealed class ShutdownUiTests
{
    [Fact]
    public Task ClosingTheControlPanelKeepsWallsOpenAndSavesTheLastChange() => TestApp.Run(() =>
    {
        // Walls with no streams: headless has no WebView2, and empty cells create none.
        var seed = new AppConfig { Walls = [new WallConfig { Name = "Wall 1" }, new WallConfig { Name = "Wall 2", Rows = 1, Columns = 1 }] };
        using UiHarness ui = UiHarness.Start(seed);
        var walls = new WallManager(ui.Host);
        ui.WaitUntil(() => walls.OpenWindows.Count == 2, "both walls to open");
        Shutdown.Wire(ui.Window, walls, ui.Host);

        ui.Host.Update(c => c with { MasterVolume = 37 });   // pending: saved 400 ms later, unless we quit first
        bool closed = false;
        ui.Window.Closed += (_, _) => closed = true;
        ui.Window.Close();
        ui.WaitUntil(() => closed, "the control panel to close");

        walls.OpenWindows.Should().BeEmpty();
        string json = ((MemoryConfigStore)ui.Host.Store).Json!;
        ConfigDocument.TryParse(json, out AppConfig saved, out _).Should().BeTrue();
        saved.MasterVolume.Should().Be(37, "the pending change is flushed before the window closes");
        saved.Walls.Should().HaveCount(2).And.AllSatisfy(w => w.IsOpen.Should().BeTrue("quitting is not closing a wall"));
        ui.LogText.Should().NotContain("closed", "no wall was closed by the user");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AnUpdateInstallsOnlyAfterTheSaveAndTheVpnAreDone(bool restart) => TestApp.Run(() =>
    {
        var vpn = new DemoVpnClient();
        var updater = new ReadyUpdater(vpn);
        using UiHarness ui = UiHarness.Start(new AppConfig { Vpn = new VpnConfig { AutoConnect = true } }, vpn, updater);
        ui.WaitUntil(() => ui.Host.Vpn.State.Status == VpnStatus.Connected, "the VPN to connect");
        Shutdown.Wire(ui.Window, new WallManager(ui.Host), ui.Host);
        _ = ui.Host.Updates.CheckAsync();
        ui.WaitUntil(() => ui.Host.Updates.IsDownloaded, "the update to download");

        ui.Host.Update(c => c with { MasterVolume = 37 });
        bool closed = false;
        ui.Window.Closed += (_, _) => closed = true;
        if (restart)
            ui.ViewModel.InstallUpdateCommand.Execute(null);
        else
            ui.Window.Close();
        ui.WaitUntil(() => closed, "the control panel to close");

        updater.Applied.Should().Equal((restart, 1));
        ConfigDocument.TryParse(((MemoryConfigStore)ui.Host.Store).Json!, out AppConfig saved, out _).Should().BeTrue();
        saved.MasterVolume.Should().Be(37);
    });

    /// <summary>Has an update at once; notes the restart choice and the VPN disconnects made before it was applied.</summary>
    private sealed class ReadyUpdater(DemoVpnClient vpn) : IUpdater
    {
        public List<(bool Restart, int Disconnects)> Applied { get; } = [];

        public bool IsInstalled => true;

        public Task<string?> CheckAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("9.9.9");

        public Task DownloadAsync(Action<int> progress, CancellationToken cancellationToken) => Task.CompletedTask;

        public void ApplyOnExit(bool restart) => Applied.Add((restart, vpn.Disconnects));
    }

    [Fact]
    public Task ClosingAWallWindowYourselfMarksItClosed() => TestApp.Run(() =>
    {
        var seed = new AppConfig { Walls = [new WallConfig { Name = "Wall 1", Rows = 1, Columns = 1 }] };
        using UiHarness ui = UiHarness.Start(seed);
        var walls = new WallManager(ui.Host);
        ui.WaitUntil(() => walls.OpenWindows.Count == 1, "the wall to open");

        walls.OpenWindows.Single().Close();
        ui.Settle();

        ui.Host.Config.Walls[0].IsOpen.Should().BeFalse();
        ui.LogText.Should().Contain("wall 1 closed");
    });
}
