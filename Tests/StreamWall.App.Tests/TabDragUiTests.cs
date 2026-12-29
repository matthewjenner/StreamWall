using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using StreamWall.App.ViewModels;
using StreamWall.Core.Config;

namespace StreamWall.App.Tests;

/// <summary>Browser tabs reorder by dragging up and down, and the new order is saved.</summary>
public sealed class TabDragUiTests
{
    private const double Slot = Views.BrowserView.TabHeight + Views.BrowserView.TabGap;

    private static AppConfig Tabs(int count) => new()
    {
        Browser = new BrowserConfig
        {
            Tabs = [.. Enumerable.Range(0, count).Select(i => $"https://cams.example.invalid/{i}")],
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

    /// <summary>Presses on <paramref name="from"/>, moves in small steps down by <paramref name="dy"/>, releases.</summary>
    private static void Drag(UiHarness ui, Point from, double dy)
    {
        ui.Window.MouseMove(from, RawInputModifiers.None);
        ui.Window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        int steps = Math.Max(1, (int)Math.Abs(dy / 10));
        for (int i = 1; i <= steps; i++)
        {
            ui.Window.MouseMove(new Point(from.X, from.Y + dy * i / steps), RawInputModifiers.LeftMouseButton);
            ui.Settle(10);
        }
        ui.Window.MouseUp(new Point(from.X, from.Y + dy), MouseButton.Left, RawInputModifiers.None);
        ui.Settle();
    }

    private static List<string> Urls(UiHarness ui) => [.. ui.ViewModel.Browser.Tabs.Select(t => t.Url)];

    [Fact]
    public Task DraggingATabDownMovesItAndSavesTheOrder() => TestApp.Run(() =>
    {
        using UiHarness ui = OnBrowser(4);
        BrowserTabViewModel first = ui.ViewModel.Browser.Tabs[0];
        Drag(ui, Center(ui, Headers(ui)[0]), Slot * 2);

        ui.ViewModel.Browser.Tabs.IndexOf(first).Should().Be(2, "it was dropped over the third slot");
        ui.ViewModel.Browser.SelectedTab.Should().BeSameAs(first, "the dragged tab is selected, as in a browser");
        ui.Settle(500);
        ui.Host.Config.Browser.Tabs.Should().Equal(Urls(ui), "the new order is saved");
        ui.Host.Config.Browser.ActiveTab.Should().Be(2);
        Headers(ui).Select(h => h.Tag).Should().Equal(ui.ViewModel.Browser.Tabs, "the strip shows the new order");
    });

    [Fact]
    public Task DraggingATabUpPastTheStartPutsItFirst() => TestApp.Run(() =>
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
        Drag(ui, Center(ui, header), Slot);
        Headers(ui)[1].Should().BeSameAs(header, "headers move, never rebuilt");
        header.Classes.Should().NotContain("dragging", "the drag ended");

        ui.MiddleClick(Headers(ui)[0]);
        ui.ViewModel.Browser.Tabs.Should().HaveCount(2);
    });
}
