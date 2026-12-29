using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using StreamWall.App.ViewModels;
using StreamWall.Core.Config;

namespace StreamWall.App.Views;

/// <summary>
/// The Browser page: a column of tabs (audio mute, title, close; middle-click closes; drag to
/// reorder; + opens), and beside it a card holding the toolbar (back, forward, reload, address, zoom, Send to
/// wall) and the tabs' web views, of which only the selected one shows. Background tabs keep running
/// (some sites pause hidden video). Styled by App.axaml's classes (tab, icon, accent).
/// </summary>
public sealed class BrowserView : DockPanel
{
    /// <summary>Gap between tabs; a tab's slot is its height plus this.</summary>
    internal const double TabGap = 3;

    internal const double TabHeight = 36;

    /// <summary>How far the pointer must move before a press on a tab becomes a drag.</summary>
    private const double DragThreshold = 6;

    private readonly StackPanel _tabStrip = new() { Orientation = Orientation.Vertical, Spacing = TabGap, Name = "TabStrip" };
    private readonly ScrollViewer _stripScroller;
    private readonly DockPanel _column = new() { Name = "TabColumn", Margin = new Thickness(0, 0, 10, 0) };
    private readonly Dictionary<Guid, TabHeader> _headers = [];
    private readonly Button _newTab = Icons.Button(Icons.Add, "New tab", "NewTabButton");
    private readonly Button _back = Icons.Button(Icons.Back, "Back", "BackButton");
    private readonly Button _forward = Icons.Button(Icons.Forward, "Forward", "ForwardButton");
    private readonly Button _reload = Icons.Button(Icons.Reload, "Reload", "ReloadButton");
    private readonly TextBox _address = new()
    {
        Name = "AddressBox",
        PlaceholderText = "Address",
        VerticalContentAlignment = VerticalAlignment.Center,
        MinHeight = 34,
        CornerRadius = new CornerRadius(17),
        Padding = new Thickness(14, 0),
    };
    private readonly Button _zoomOut = Icons.Button(Icons.ZoomOut, "Zoom out", "ZoomOutButton");
    private readonly Button _zoomText = new() { Name = "ZoomResetButton", Classes = { "icon" }, FontSize = 12, Padding = new Thickness(6, 0), Height = 30, MinWidth = 50 };
    private readonly Button _zoomIn = Icons.Button(Icons.ZoomIn, "Zoom in", "ZoomInButton");
    private readonly Button _send = new() { Content = "Send to wall", Name = "SendToWallButton", Classes = { "accent" }, MinHeight = 34 };
    private readonly TextBlock _message = new() { Classes = { "quiet" }, Margin = new Thickness(6, 8, 6, 0) };
    private readonly Panel _body = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Dictionary<Guid, BrowserTabView> _views = [];

    private BrowserViewModel? _vm;
    private BrowserTabViewModel? _selected;

    // Dragging a tab: pressed (maybe a click), then dragging once it moves past the threshold.
    private BrowserTabViewModel? _pressedTab;
    private Point _pressedAt;
    private bool _dragging;

    public BrowserView()
    {
        _stripScroller = new ScrollViewer
        {
            Name = "TabStripScroller",
            Content = _tabStrip,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
        };
        ToolTip.SetTip(_zoomText, "Reset zoom to 100%");

        _newTab.Width = _newTab.Height = 30;
        var head = new DockPanel { Margin = new Thickness(8, 2, 2, 6) };
        DockPanel.SetDock(_newTab, Dock.Right);
        head.Children.Add(_newTab);
        head.Children.Add(new TextBlock { Text = "TABS", Classes = { "label" }, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(head, Dock.Top);
        _column.Children.Add(head);
        // Tabs past the height scroll with the mouse wheel; no scroll bar is ever shown.
        _column.Children.Add(_stripScroller);
        _stripScroller.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            double step = (e.Delta.Y + e.Delta.X) * 60;
            _stripScroller.Offset = new Vector(0, Math.Max(0, _stripScroller.Offset.Y - step));
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        // Drag to reorder: the scroller (which never moves) holds the pointer while tabs move under it.
        _stripScroller.AddHandler(PointerMovedEvent, OnStripPointerMoved, handledEventsToo: true);
        _stripScroller.AddHandler(PointerReleasedEvent, (_, _) => EndDrag(), handledEventsToo: true);
        _stripScroller.PointerCaptureLost += (_, _) => EndDrag();

        foreach (Button b in new[] { _back, _forward, _reload, _zoomOut, _zoomIn })
        {
            b.Width = 32;
            b.Height = 30;
            b.FontSize = 14;
        }
        var toolbar = new DockPanel();
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_back);
        left.Children.Add(_forward);
        left.Children.Add(_reload);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_zoomOut);
        right.Children.Add(_zoomText);
        right.Children.Add(_zoomIn);
        right.Children.Add(new Border { Width = 8 });
        right.Children.Add(_send);
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        toolbar.Children.Add(left);
        toolbar.Children.Add(right);
        toolbar.Children.Add(_address);

        // The toolbar, any message and the page share one card.
        var card = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(_message, Dock.Top);
        card.Children.Add(toolbar);
        card.Children.Add(_message);
        card.Children.Add(_body);
        _message.IsVisible = false;

        DockPanel.SetDock(_column, Dock.Left);
        Children.Add(_column);
        Children.Add(new Border
        {
            Classes = { "card" },
            Padding = new Thickness(8),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(0),
            Child = card,
        });

        _back.Click += (_, _) => Current?.GoBack();
        _forward.Click += (_, _) => Current?.GoForward();
        _reload.Click += (_, _) => Current?.Reload();
        _address.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            string? target = BrowserViewModel.ToAddress(_address.Text ?? "");
            if (target is null && _vm is not null)
                _vm.Message = "That is not an address.";
            else if (target is not null)
                Current?.Navigate(target);
        };
    }

    private BrowserTabView? Current => _selected is not null && _views.TryGetValue(_selected.Id, out BrowserTabView? v) ? v : null;

    /// <summary>Screenshot mode: the selected tab's zoom straight from its controller.</summary>
    internal double? CurrentZoomFactor => Current?.ZoomFactor;

    /// <summary>Screenshot mode: whether a tab's web view is muted (null before it exists).</summary>
    internal bool? IsWebViewMuted(BrowserTabViewModel tab) => _views.TryGetValue(tab.Id, out BrowserTabView? v) ? v.IsWebViewMuted : null;

    /// <summary>Screenshot mode: the selected tab's page as PNG.</summary>
    internal Task<bool> CaptureAsync(Stream png) => Current?.CaptureAsync(png) ?? Task.FromResult(false);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnBrowserChanged;
            _vm.Tabs.CollectionChanged -= OnTabsChanged;
        }
        _vm = DataContext as BrowserViewModel;
        if (_vm is null)
            return;
        _vm.PropertyChanged += OnBrowserChanged;
        _vm.Tabs.CollectionChanged += OnTabsChanged;
        _newTab.Command = _vm.NewTabCommand;
        _send.Command = _vm.SendToWallCommand;
        _zoomOut.Command = _vm.ZoomOutCommand;
        _zoomIn.Command = _vm.ZoomInCommand;
        _zoomText.Command = _vm.ZoomResetCommand;
        ApplyTabWidth();
        SyncTabs();
        Select(_vm.SelectedTab);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible)
            ShowSelected();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (IsEffectivelyVisible)
            ShowSelected();
    }

    private void OnBrowserChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BrowserViewModel.SelectedTab))
            Select(_vm?.SelectedTab);
        else if (e.PropertyName == nameof(BrowserViewModel.TabWidth))
            ApplyTabWidth();
        else if (e.PropertyName == nameof(BrowserViewModel.Message))
        {
            _message.Text = _vm?.Message;
            _message.IsVisible = !string.IsNullOrEmpty(_vm?.Message);
        }
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncTabs();

    /// <summary>One view per tab: new tabs get one (a link's tab starts loading now), closed tabs release theirs.</summary>
    private void SyncTabs()
    {
        if (_vm is null)
            return;
        foreach (Guid gone in _views.Keys.Where(id => _vm.Tabs.All(t => t.Id != id)).ToList())
        {
            _views[gone].Close();
            _body.Children.Remove(_views[gone]);
            _views.Remove(gone);
        }
        foreach (BrowserTabViewModel tab in _vm.Tabs.Where(t => !_views.ContainsKey(t.Id)))
        {
            var view = new BrowserTabView(tab, _vm) { IsVisible = false };
            _views[tab.Id] = view;
            _body.Children.Add(view);
            if (tab.LoadNow && IsEffectivelyVisible)
                view.EnsureCreated();
        }
        SyncStrip();
    }

    private void Select(BrowserTabViewModel? tab)
    {
        if (_selected is not null)
            _selected.PropertyChanged -= OnSelectedChanged;
        _selected = tab;
        if (_selected is not null)
            _selected.PropertyChanged += OnSelectedChanged;
        foreach (BrowserTabView view in _views.Values)
            view.IsVisible = view.Tab == tab;
        ShowSelected();
        SyncToolbar();
        // The selected tab is always scrolled into view.
        if (tab is not null && _headers.TryGetValue(tab.Id, out TabHeader? header))
            header.BringIntoView();
    }

    private void ShowSelected()
    {
        if (IsEffectivelyVisible)
            Current?.EnsureCreated();
    }

    private void OnSelectedChanged(object? sender, PropertyChangedEventArgs e) => SyncToolbar();

    private void SyncToolbar()
    {
        _back.IsEnabled = _selected?.CanGoBack == true;
        _forward.IsEnabled = _selected?.CanGoForward == true;
        _zoomText.Content = string.Create(CultureInfo.InvariantCulture, $"{_selected?.ZoomPercent ?? 100}%");
        if (!_address.IsFocused)
            _address.Text = _selected?.Url;
    }

    /// <summary>
    /// The tab strip: one header per tab, created once and updated in place (a changing title or
    /// audio never rebuilds the strip), in the tabs' order. Headers are moved, never re-added, so a
    /// tab being dragged stays in the strip.
    /// </summary>
    private void SyncStrip()
    {
        if (_vm is null)
            return;
        foreach (Guid gone in _headers.Keys.Where(id => _vm.Tabs.All(t => t.Id != id)).ToList())
        {
            _headers[gone].Detach();
            _tabStrip.Children.Remove(_headers[gone]);
            _headers.Remove(gone);
        }
        for (int i = 0; i < _vm.Tabs.Count; i++)
        {
            BrowserTabViewModel tab = _vm.Tabs[i];
            if (!_headers.TryGetValue(tab.Id, out TabHeader? header))
            {
                header = new TabHeader(tab, _vm, this);
                _headers[tab.Id] = header;
            }
            int at = _tabStrip.Children.IndexOf(header);
            if (at == i)
                continue;
            if (at < 0)
                _tabStrip.Children.Insert(i, header);
            else
                _tabStrip.Children.Move(at, i);
        }
    }

    /// <summary>A left press on a tab: it is selected, and may become a drag.</summary>
    private void TabPressed(BrowserTabViewModel tab, PointerPressedEventArgs e)
    {
        _pressedTab = tab;
        _pressedAt = e.GetPosition(_tabStrip);
        _dragging = false;
    }

    private void OnStripPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedTab is not { } tab || _vm is null)
            return;
        if (!e.GetCurrentPoint(_stripScroller).Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }
        Point at = e.GetPosition(_tabStrip);
        if (!_dragging)
        {
            if (Math.Abs(at.Y - _pressedAt.Y) < DragThreshold)
                return;
            _dragging = true;
            e.Pointer.Capture(_stripScroller);
            if (_headers.TryGetValue(tab.Id, out TabHeader? dragged))
                dragged.Classes.Add("dragging");
        }
        // Near either end of a column too long to show, it scrolls along.
        double inView = e.GetPosition(_stripScroller).Y;
        if (inView < 24)
            _stripScroller.Offset = new Vector(0, Math.Max(0, _stripScroller.Offset.Y - 16));
        else if (inView > _stripScroller.Bounds.Height - 24)
            _stripScroller.Offset = new Vector(0, _stripScroller.Offset.Y + 16);
        _vm.MoveTab(tab, BrowserRules.DropIndex(at.Y, TabHeight + TabGap, _vm.Tabs.Count));
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (_dragging && _pressedTab is { } tab && _headers.TryGetValue(tab.Id, out TabHeader? dragged))
            dragged.Classes.Remove("dragging");
        _pressedTab = null;
        _dragging = false;
    }

    /// <summary>The column's width (Settings); every tab fills it.</summary>
    private void ApplyTabWidth() => _column.Width = _vm?.TabWidth ?? BrowserRules.DefaultTabWidth;

    /// <summary>
    /// One tab in the column: speaker, title, close. All are the same size, the speaker's slot always reserved (shown only
    /// while the tab plays or is muted) and the title trimmed, so nothing about a tab can change its
    /// size or push its neighbors around. Left-click selects (and a drag reorders); middle-click closes.
    /// </summary>
    private sealed class TabHeader : Border
    {
        private readonly BrowserTabViewModel _tab;
        private readonly TextBlock _title = new()
        {
            Classes = { "tabtitle" },
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0),
        };
        private readonly Button _audio = Icons.Button(Icons.Volume, "Mute tab", "TabAudioButton");
        private readonly Button _close = Icons.Button(Icons.Close, "Close tab", "TabCloseButton");

        public TabHeader(BrowserTabViewModel tab, BrowserViewModel vm, BrowserView strip)
        {
            _tab = tab;
            Name = "TabHeader";
            Tag = tab;
            Height = TabHeight;
            Classes.Add("tab");
            _close.FontSize = 10;

            _audio.Command = tab.ToggleMuteCommand;
            _close.Command = vm.CloseTabCommand;
            _close.CommandParameter = tab;
            var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_audio, Dock.Left);
            DockPanel.SetDock(_close, Dock.Right);
            row.Children.Add(_audio);
            row.Children.Add(_close);
            row.Children.Add(_title);
            Child = row;

            PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                {
                    vm.SelectTabCommand.Execute(tab);
                    strip.TabPressed(tab, e);
                }
            };
            // Middle-click closes, like a browser.
            PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton == MouseButton.Middle)
                {
                    e.Handled = true;
                    vm.CloseTabCommand.Execute(tab);
                }
            };
            tab.PropertyChanged += OnTabChanged;
            Update();
        }

        public void Detach() => _tab.PropertyChanged -= OnTabChanged;

        private void OnTabChanged(object? sender, PropertyChangedEventArgs e) => Update();

        private void Update()
        {
            _title.Text = _tab.Title;
            ToolTip.SetTip(this, _tab.Title);
            // A tab not visited yet is silent, so it shows no speaker.
            bool audible = (_tab.IsPlayingAudio && _tab.IsVisited) || _tab.IsMuted;
            // The slot stays; only the icon appears, so the title never shifts.
            _audio.Opacity = audible ? 1 : 0;
            _audio.IsHitTestVisible = audible;
            _audio.Content = _tab.IsMuted ? Icons.Mute : Icons.Volume;
            ToolTip.SetTip(_audio, _tab.IsMuted ? "Unmute tab" : "Mute tab");
            Classes.Set("selected", _tab.IsSelected);
        }
    }
}
