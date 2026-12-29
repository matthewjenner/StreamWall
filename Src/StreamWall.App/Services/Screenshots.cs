using System.Globalization;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StreamWall.App.ViewModels;
using StreamWall.App.Views;
using StreamWall.Core.Config;
using StreamWall.Core.Vpn;

namespace StreamWall.App.Services;

/// <summary>
/// <c>--demo --screenshot &lt;folder&gt;</c>: drives the demo app through Send to wall and saves PNGs
/// of the Walls, Streams and Settings pages, the Browser page and every cell, then quits. How the UI is reviewed without
/// ever capturing the real wall (CLAUDE.md). Demo only.
/// </summary>
internal static class Screenshots
{
    public static async Task RunAsync(MainWindow window, MainWindowViewModel vm, AppHost host, DemoVpnClient vpn, WallManager walls, string folder, Action quit)
    {
        Directory.CreateDirectory(folder);
        var report = new List<string>();
        try
        {
            await Delay(1500);
            vm.SelectedTab = ControlPanelTab.Browser;
            // A second tab, as a link opened in the background would make.
            BrowserTabViewModel linkTab = vm.Browser.OpenTab($"https://{Web.WebEnvironment.DemoHost}/stream.html?n=2", focus: false);
            await Delay(2500);

            // Zoom per site, through the real controller: 130% on the demo site is reported and
            // saved, and a new tab on the same site opens at 130%.
            BrowserView? browserView = window.GetVisualDescendants().OfType<BrowserView>().FirstOrDefault();
            report.Add("audio: link tab loaded in the background, web view muted " + browserView?.IsWebViewMuted(linkTab));
            BrowserTabViewModel first = vm.Browser.SelectedTab!;
            vm.Browser.SelectedTab = linkTab;
            await Delay(300);
            report.Add("audio: visited, web view muted " + browserView?.IsWebViewMuted(linkTab));
            vm.Browser.SelectedTab = first;
            await Delay(300);
            report.Add("audio: left again, web view muted " + browserView?.IsWebViewMuted(linkTab));
            report.Add("zoom: controller before " + browserView?.CurrentZoomFactor);
            try
            {
                vm.Browser.SelectedTab!.RequestZoom(1.3);
            }
            catch (Exception ex)
            {
                report.Add("zoom: set failed " + ex.GetType().Name + " " + ex.Message);
            }
            await Delay(500);
            report.Add("zoom: controller after " + browserView?.CurrentZoomFactor);
            report.Add("zoom: tab reports " + vm.Browser.SelectedTab!.ZoomPercent + "%, saved sites " + host.Config.Browser.SiteZoom.Count);
            BrowserTabViewModel sameSite = vm.Browser.OpenTab($"https://{Web.WebEnvironment.DemoHost}/stream.html?n=3", focus: true);
            await Delay(2500);
            report.Add("zoom: new tab on the same site opens at " + sameSite.ZoomPercent + "%");
            vm.Browser.ZoomResetCommand.Execute(null);
            await Delay(300);
            report.Add("zoom: after reset " + sameSite.ZoomPercent + "%, saved sites " + host.Config.Browser.SiteZoom.Count);

            // The real Send to wall path: the next empty cell gets demo stream 5.
            if (WallLayout.NextEmpty(host.Config) is CellRef next)
            {
                host.SendToWall($"https://{Web.WebEnvironment.DemoHost}/stream.html?n=5", next);
                report.Add("sent demo stream 5 to wall " + host.WallNumber(next.WallId) + " cell " + (next.Index + 1));
            }
            await Delay(7000);

            // Late titles (stream.html sets its own 1.5 s after loading): tabs and labels follow.
            report.Add("titles: tabs " + string.Join(" | ", vm.Browser.Tabs.Select(t => t.Title)));
            report.Add("titles: labels " + string.Join(" | ", host.Config.Streams.Select(s => s.Label)));

            if (window.GetVisualDescendants().OfType<BrowserView>().FirstOrDefault() is { } browser)
                report.Add("browser: " + await Save(folder, "browser.png", browser.CaptureAsync));
            SaveRendered(window, Path.Combine(folder, "browser-tab.png"));
            report.Add("browser-tab.png: saved, " + vm.Browser.Tabs.Count + " tab(s)");

            await SaveCollapsed(window, vm, folder);
            report.Add("browser-collapsed.png: saved");

            foreach (WallWindow wall in walls.OpenWindows)
            {
                // The window itself shows the strips (the native web views render blank here).
                string wallShot = string.Create(CultureInfo.InvariantCulture, $"wall{wall.ViewModel.Number}-window.png");
                SaveRendered(wall, Path.Combine(folder, wallShot));
                report.Add(wallShot + ": saved");
                foreach (CellView cell in wall.CellViews)
                {
                    var data = (CellViewModel)cell.DataContext!;
                    string name = string.Create(CultureInfo.InvariantCulture, $"wall{data.WallNumber}-cell{data.Number}.png");
                    report.Add(name + ": " + data.Status + ", " + await Save(folder, name, cell.CaptureAsync));
                }
            }

            vm.SelectedTab = ControlPanelTab.Walls;
            await Delay(500);
            SaveRendered(window, Path.Combine(folder, "walls-tab.png"));
            report.Add("walls-tab.png: saved");
            vm.SelectedTab = ControlPanelTab.Streams;
            await Delay(500);
            SaveRendered(window, Path.Combine(folder, "streams-tab.png"));
            report.Add("streams-tab.png: saved");
            vm.SelectedTab = ControlPanelTab.Settings;
            await Delay(500);
            SaveRendered(window, Path.Combine(folder, "settings-tab.png"));
            report.Add("settings-tab.png: saved");

            Avalonia.Controls.ControlExtensions.BringIntoView(window.GetVisualDescendants().OfType<Avalonia.Controls.ToggleSwitch>().First(s => s.Name == "VpnDisconnectSwitch"));
            await Delay(500);
            SaveRendered(window, Path.Combine(folder, "settings-vpn.png"));
            report.Add("settings-vpn.png: saved");

            // The VPN drops: every page goes, and comes back once it reconnects.
            vm.SelectedTab = ControlPanelTab.Browser;
            await Delay(1000);
            vpn.Report(VpnReading.Disconnected);
            await Delay(700);
            report.Add("vpn: dropped, pages held " + host.Web.Held + ", web views left " + LiveWebViews(window, walls));
            SaveRendered(window, Path.Combine(folder, "vpn-dropped.png"));
            foreach (WallWindow wall in walls.OpenWindows)
                SaveRendered(wall, Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"vpn-dropped-wall{wall.ViewModel.Number}.png")));
            vpn.IsInstalled = false;
            host.Vpn.Retry();
            await Delay(500);
            SaveRendered(window, Path.Combine(folder, "vpn-not-installed.png"));
            vpn.IsInstalled = true;
            host.Vpn.Retry();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            List<CellView> cells = [.. walls.OpenWindows.SelectMany(w => w.CellViews)];
            while (clock.Elapsed < TimeSpan.FromSeconds(20) && cells.Any(c => ((CellViewModel)c.DataContext!).Status != "playing"))
                await Delay(250);
            report.Add(string.Create(CultureInfo.InvariantCulture, $"vpn: waited {clock.Elapsed.TotalSeconds:0.0} s for the cells to play again"));
            report.Add("vpn: reconnected, pages held " + host.Web.Held + ", web views " + LiveWebViews(window, walls)
                + ", cells " + string.Join(" | ", cells.Select(c => ((CellViewModel)c.DataContext!).Status)));

            host.Update(c => c with { Vpn = c.Vpn with { AutoConnect = false } });
            await Delay(500);
            SaveRendered(window, Path.Combine(folder, "vpn-off.png"));
            report.Add("vpn-off.png: saved");
        }
        catch (Exception ex)
        {
            report.Add("failed: " + ex.GetType().Name + ": " + ex.Message);
        }
        await File.WriteAllLinesAsync(Path.Combine(folder, "screenshots.txt"), report);
        quit();
    }

    private static async Task SaveCollapsed(MainWindow window, MainWindowViewModel vm, string folder)
    {
        vm.ToggleRailCommand.Execute(null);
        await Delay(300);
        SaveRendered(window, Path.Combine(folder, "browser-collapsed.png"));
        vm.ToggleRailCommand.Execute(null);
        await Delay(300);
    }

    private static int LiveWebViews(MainWindow window, WallManager walls) =>
        walls.OpenWindows.Cast<Visual>().Append(window).Sum(w => w.GetVisualDescendants().OfType<Avalonia.Controls.NativeWebView>().Count());

    private static Task Delay(int ms) => Task.Delay(ms);

    private static async Task<string> Save(string folder, string name, Func<Stream, Task<bool>> capture)
    {
        await using FileStream file = File.Create(Path.Combine(folder, name));
        return await capture(file) ? "saved" : "nothing to capture";
    }

    private static void SaveRendered(Visual visual, string path)
    {
        var size = new PixelSize((int)visual.Bounds.Width, (int)visual.Bounds.Height);
        using var bitmap = new RenderTargetBitmap(size);
        bitmap.Render(visual);
        bitmap.Save(path, PngBitmapEncoderOptions.Default);
        Dispatcher.UIThread.RunJobs();
    }
}
