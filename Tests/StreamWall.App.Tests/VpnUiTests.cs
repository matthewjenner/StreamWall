using Avalonia;
using Avalonia.Controls;
using StreamWall.App.Services;
using StreamWall.App.ViewModels;
using StreamWall.Core.Config;
using StreamWall.Core.Vpn;

namespace StreamWall.App.Tests;

/// <summary>ExpressVPN on the control panel: the rail's status, the banner and the settings (a pretend VPN).</summary>
public sealed class VpnUiTests
{
    private static readonly AppConfig On = new() { Vpn = new VpnConfig { AutoConnect = true } };

    [Fact]
    public Task OffIsGrayedOutInTheRailWithNoBanner() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start(null, new DemoVpnClient());
        ui.TextNamed("VpnStatusText").Text.Should().Be("VPN off");
        ui.Named<Button>("VpnStatus").Classes.Should().Contain("off");
        ui.FindAll<Border>(b => b.Name == "VpnBanner").Should().BeEmpty();
        ui.Host.Web.Held.Should().BeFalse();

        ui.ViewModel.Settings.VpnAutoConnect = true;
        ui.WaitUntil(() => ui.Host.Vpn.State.Status == VpnStatus.Connected, "the VPN to connect");
        ui.Settle();
        ui.Named<Button>("VpnStatus").Classes.Should().NotContain("off");
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task ClickingItOpensTheVpnSettingInView(bool on, bool collapsed) => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start(new AppConfig { RailCollapsed = collapsed, Vpn = new VpnConfig { AutoConnect = on } }, new DemoVpnClient());
        ui.Click(ui.Named<Button>("VpnStatus"));
        ui.Settle();

        ui.ViewModel.IsSettingsTab.Should().BeTrue();
        ui.Host.Config.Vpn.AutoConnect.Should().Be(on, "it opens the setting, it does not change it");
        var toggle = ui.Named<ToggleSwitch>("VpnAutoConnectSwitch");
        toggle.IsFocused.Should().BeTrue();
        double top = toggle.TranslatePoint(default, ui.Window)!.Value.Y;
        top.Should().BeInRange(0, ui.Window.ClientSize.Height - toggle.Bounds.Height, "the page scrolled to it");
    });

    [Fact]
    public Task ConnectedShowsInTheRailWithNoBanner() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start(On, new DemoVpnClient());
        ui.WaitUntil(() => ui.Host.Vpn.State.Status == VpnStatus.Connected, "the VPN to connect");
        ui.Settle();
        ui.TextNamed("VpnStatusText").Text.Should().Be("VPN connected");
        ui.FindAll<Border>(b => b.Name == "VpnBanner").Should().BeEmpty();
        ui.Host.Web.Held.Should().BeFalse();
    });

    [Fact]
    public Task NotInstalledExplainsAndRetryWorksOnceItIs() => TestApp.Run(() =>
    {
        var vpn = new DemoVpnClient { IsInstalled = false };
        using UiHarness ui = UiHarness.Start(On, vpn);
        ui.TextNamed("VpnStatusText").Text.Should().Be("VPN not installed");
        ui.TextNamed("VpnBannerText").Text.Should().Contain("not found on this PC");
        ui.Host.Web.Held.Should().BeTrue();

        vpn.IsInstalled = true;
        ui.Click(ui.Named<Button>("VpnRetryButton"));
        ui.WaitUntil(() => ui.Host.Vpn.State.Status == VpnStatus.Connected, "the VPN to connect");
        ui.Host.Web.Held.Should().BeFalse();
    });

    [Fact]
    public Task ADropHoldsPagesUntilLoadWithoutVpn() => TestApp.Run(() =>
    {
        var vpn = new DemoVpnClient();
        using UiHarness ui = UiHarness.Start(On, vpn);
        ui.WaitUntil(() => ui.Host.Vpn.State.Status == VpnStatus.Connected, "the VPN to connect");
        vpn.Report(VpnReading.Disconnected);
        ui.WaitUntil(() => ui.Host.Web.Held, "pages to be held");
        ui.Settle();
        ui.Click(ui.Named<Button>("VpnLoadAnywayButton"));
        ui.Host.Web.Held.Should().BeFalse();
        ui.TextNamed("VpnStatusText").Text.Should().Be("VPN disconnected", "it still says so");
    });

    [Fact]
    public Task TheSettingsSaveAndApply() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start(null, new DemoVpnClient { ConnectsAtOnce = false });
        SettingsPageViewModel settings = ui.ViewModel.Settings;
        settings.VpnAutoConnect.Should().BeFalse();

        settings.VpnAutoConnect = true;
        ui.WaitUntil(() => ui.Host.Vpn.State.Status == VpnStatus.Connecting, "connecting to start");
        ui.Host.Web.Held.Should().BeTrue();
        settings.VpnHoldPages = false;
        ui.Host.Web.Held.Should().BeFalse();
        settings.VpnDisconnectOnExit = false;
        ui.Host.Config.Vpn.Should().Be(new VpnConfig { AutoConnect = true, HoldPages = false, DisconnectOnExit = false });

        settings.VpnAutoConnect = false;
        ui.Host.Vpn.State.Status.Should().Be(VpnStatus.Off);
    });

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public Task QuittingDisconnectsPerTheSetting(bool disconnect, int expected) => TestApp.Run(() =>
    {
        var vpn = new DemoVpnClient();
        using UiHarness ui = UiHarness.Start(new AppConfig { Vpn = new VpnConfig { AutoConnect = true, DisconnectOnExit = disconnect } }, vpn);
        ui.WaitUntil(() => ui.Host.Vpn.State.Status == VpnStatus.Connected, "the VPN to connect");
        Shutdown.Wire(ui.Window, new WallManager(ui.Host), ui.Host);
        bool closed = false;
        ui.Window.Closed += (_, _) => closed = true;
        ui.Window.Close();
        ui.WaitUntil(() => closed, "the control panel to close");
        vpn.Disconnects.Should().Be(expected);
    });
}
