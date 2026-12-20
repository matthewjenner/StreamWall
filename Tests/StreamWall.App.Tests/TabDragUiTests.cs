using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using StreamWall.App.ViewModels;
using StreamWall.Core.Config;

namespace StreamWall.App.Tests;

/// <summary>v0.2.4: Browser tabs reorder by dragging, and the new order is saved.</summary>
public sealed class TabDragUiTests
{
    private static AppConfig Tabs(int count) => new()
    {
        Browser = new BrowserConfig
        {
            Tabs = [.. Enumerable.Range(0, count).Select(i => $"https://cams.example.invalid/{i}")],
            TabWidth = 160,
        },
    };

    private static UiHarness OnBrowser(int count)
    {
        UiHarness ui = UiHarness.Start(Tabs(count));
        ui.Click(ui.Named<Button>("BrowserTabButton"));
        return ui;
    }

    private static List<Border> Headers(UiHarness ui) => [.. ui.FindAll<Border>(b => b.Name == "TabHeader")];

    private static Point Center(UiHarness ui, Control c) =>
        c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), ui.Window)!.Value;

    /// <summary>Presses on <paramref name="from"/>, moves in small steps by <paramref name="dx"/>, releases.</summary>
    private static void Drag(UiHarness ui, Point from, double dx)
    {
        ui.Window.MouseMove(from, RawInputModifiers.None);
        ui.Window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        int steps = Math.Max(1, (int)Math.Abs(dx / 20));
        for (int i = 1; i <= steps; i++)
        {
            ui.Window.MouseMove(new Point(from.X + dx * i / steps, from.Y), RawInputModifiers.LeftMouseButton);
            ui.Settle(10);
        }
        ui.Window.MouseUp(new Point(from.X + dx, from.Y), MouseButton.Left, RawInputModifiers.None);
        ui.Settle();
    }

    private static List<string> Urls(UiHarness ui) => [.. ui.ViewModel.Browser.Tabs.Select(t => t.Url)];

    [Fact]
    public Task DraggingATabRightMovesItAndSavesTheOrder() => TestApp.Run(() =>
    {
        using UiHarness ui = OnBrowser(4);
        BrowserTabViewModel first = ui.ViewModel.Browser.Tabs[0];
        Drag(ui, Center(ui, Headers(ui)[0]), 162 * 2);

        ui.ViewModel.Browser.Tabs.IndexOf(first).Should().Be(2, "it was dropped over the third slot");
        ui.ViewModel.Browser.SelectedTab.Should().BeSameAs(first, "the dragged tab is selected, as in a browser");
        ui.Settle(500);
        ui.Host.Config.Browser.Tabs.Should().Equal(Urls(ui), "the new order is saved");
        ui.Host.Config.Browser.ActiveTab.Should().Be(2);
        Headers(ui).Select(h => h.Tag).Should().Equal(ui.ViewModel.Browser.Tabs, "the strip shows the new order");
    });

    [Fact]
    public Task DraggingATabLeftPastTheStartPutsItFirst() => TestApp.Run(() =>
    {
        using UiHarness ui = OnBrowser(3);
        BrowserTabViewModel last = ui.ViewModel.Browser.Tabs[2];
        Drag(ui, Center(ui, Headers(ui)[2]), -600);
        ui.ViewModel.Browser.Tabs.IndexOf(last).Should().Be(0);
    });

    [Fact]
    public Task ASmallWobbleIsAClickNotADrag() => TestApp.Run(() =>
    {
        using UiHarness ui = OnBrowser(3);
        List<string> before = Urls(ui);
        BrowserTabViewModel second = ui.ViewModel.Browser.Tabs[1];
        Drag(ui, Center(ui, Headers(ui)[1]), 3);
        Urls(ui).Should().Equal(before);
        ui.ViewModel.Browser.SelectedTab.Should().BeSameAs(second, "it was clicked");
    });

    [Fact]
    public Task TheDraggedTabKeepsItsHeaderAndTheOthersCloseAndMiddleClickStillWork() => TestApp.Run(() =>
    {
        using UiHarness ui = OnBrowser(3);
        Border header = Headers(ui)[0];
        Drag(ui, Center(ui, header), 162);
        Headers(ui)[1].Should().BeSameAs(header, "headers move, never rebuilt");
        header.Classes.Should().NotContain("dragging", "the drag ended");

        ui.MiddleClick(Headers(ui)[0]);
        ui.ViewModel.Browser.Tabs.Should().HaveCount(2);
    });
}
