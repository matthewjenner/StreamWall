using Avalonia.Controls;
using StreamWall.App.ViewModels;
using StreamWall.App.Views;

namespace StreamWall.App.Tests;

/// <summary>A tab opened from a link is silent until first visited, then sounds without being unmuted.</summary>
public sealed class TabAudioUiTests
{
    private const string Link = "https://stream.example.invalid/view/1";

    [Fact]
    public Task ALinkTabIsSilentUntilVisitedThenKeepsItsSound() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        BrowserViewModel browser = ui.ViewModel.Browser;
        BrowserTabViewModel first = browser.SelectedTab!;
        first.IsSilent.Should().BeFalse("the tab the app opens on is visited");

        BrowserTabViewModel link = browser.OpenTab(Link, focus: false);
        link.IsPlayingAudio = true;
        ui.Settle();
        (link.IsSilent, link.IsMuted, link.LoadNow).Should().Be((true, false, true), "it loads, silently, without being marked muted");
        Speaker(ui, link).Opacity.Should().Be(0, "a silent tab shows no speaker");

        browser.SelectedTab = link;
        ui.Settle();
        link.IsSilent.Should().BeFalse("visiting it turns the sound on");
        Speaker(ui, link).Opacity.Should().Be(1);

        browser.SelectedTab = first;
        link.IsSilent.Should().BeFalse("it plays on after leaving");
    });

    [Fact]
    public Task ATabYouMuteStaysMuted() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        BrowserViewModel browser = ui.ViewModel.Browser;
        BrowserTabViewModel link = browser.OpenTab(Link, focus: false);
        link.ToggleMuteCommand.Execute(null);
        browser.SelectedTab = link;
        link.IsSilent.Should().BeTrue();
        link.ToggleMuteCommand.Execute(null);
        link.IsSilent.Should().BeFalse();
    });

    [Fact]
    public Task ATabOpenedInFrontSoundsAtOnce() => TestApp.Run(() =>
    {
        using UiHarness ui = UiHarness.Start();
        ui.ViewModel.Browser.OpenTab(Link, focus: true).IsSilent.Should().BeFalse();
    });

    private static Button Speaker(UiHarness ui, BrowserTabViewModel tab)
    {
        Border header = ui.Find<Border>(b => b.Name == "TabHeader" && b.Tag == tab, "the tab");
        return ui.FindAll<Button>(b => b.Name == "TabAudioButton").Single(b => b.Parent?.Parent == header);
    }
}
