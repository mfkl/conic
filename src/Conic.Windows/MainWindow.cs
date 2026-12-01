using System.ComponentModel;
using System.Globalization;
using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;
using MenuItem = Conic.Win32.MenuItem;

namespace Conic.Windows;

/// <summary>
/// The player window: the menu bar, recent media when nothing plays, and
/// the video under Conic's floating control bar, bound to the shared
/// <see cref="PlayerPresentationViewModel"/>. The menus and lists are
/// standard Windows controls; Conic draws only the chrome over the video.
/// </summary>
internal sealed unsafe class MainWindow : Window
{
    private const int FirstMenuId = 1000;
    private const nuint ChromeTimer = 1;
    private const uint ChromeTimerMilliseconds = 250;
    private readonly PlayerPresentationViewModel _player;
    private readonly PlayerSettingsService _settings;
    private readonly MenuBar _menu;
    private readonly Dictionary<int, PlayerMenuItem> _menuItems = [];
    private readonly ListView _recent;
    private readonly VideoView _video;
    private readonly ControlBar _bar;
    // The queue panel, docked beside the video.
    private readonly Label _queueTitle;
    private readonly ListView _queueList;
    private readonly Button _repeat;
    private readonly Button _shuffle;
    private readonly Button _clearQueue;
    private IReadOnlyList<QueueItem> _queueItems = [];
    private bool _queueShown;
    // The bar overlays the video in a window too, so it may hide there.
    private readonly ChromeVisibilityController _chrome = new(overlaysInWindow: true);
    private IReadOnlyList<RecentMediaEntry> _recentItems = [];
    private POINT _lastCursor;
    private long _lastActivity = Environment.TickCount64;
    private bool _menuOpen;
    private bool _fullscreen;
    private WINDOWPLACEMENT _windowedPlacement;
    private nint _windowedStyle;

    /// <summary>The window VLC draws the video into.</summary>
    public nint VideoHandle => (nint)_video.Handle;

    public MainWindow(PlayerPresentationViewModel player, PlayerSettingsService settings, UiThread ui)
        : base("Conic", 960, 600, minimumWidth: 560, minimumHeight: 360)
    {
        _player = player;
        _settings = settings;

        _menu = new MenuBar(BuildMenu(PlayerMenus.MenuBar(MenuPlatform.Windows)));
        _menu.AttachTo(this);

        _video = new VideoView(this) { IsVisible = false };
        _recent = new ListView(this);
        _recent.AddColumn("Recent media", 320);
        _recent.AddColumn("Location", 380);
        _recent.AddColumn("Opened", 150);
        _recent.CellText = RecentCell;
        _recent.ItemActivated += index =>
        {
            if (index >= 0 && index < _recentItems.Count)
                _player.Registry.Execute(PlayerCommandId.OpenRecent, _recentItems[index].Source);
        };
        _bar = new ControlBar(this, _player);

        _queueTitle = new Label(this, "Queue");
        _queueList = new ListView(this);
        _queueList.AddColumn("#", 36);
        _queueList.AddColumn("Title", 264);
        _queueList.CellText = QueueCell;
        _queueList.ItemActivated += index =>
        {
            if (index >= 0 && index < _queueItems.Count)
                _player.SelectQueueItemCommand.Execute(_queueItems[index].Token);
        };
        _queueList.KeyDown += key =>
        {
            int index = _queueList.SelectedIndex;
            if (key == VK.VK_DELETE && index >= 0 && index < _queueItems.Count)
                _player.RemoveQueueItemCommand.Execute(_queueItems[index].Token);
        };
        _repeat = new Button(this, _player.RepeatLabel);
        _shuffle = new Button(this, _player.ShuffleLabel);
        _clearQueue = new Button(this, "Clear");
        _repeat.Click += () => _player.CycleRepeatCommand.Execute(null);
        _shuffle.Click += () => _player.ToggleShuffleCommand.Execute(null);
        _clearQueue.Click += () => _player.ClearQueueCommand.Execute(null);
        foreach (Control control in QueuePanel)
            control.IsVisible = false;

        _player.PropertyChanged += OnPlayerChanged;
        _player.AboutRequested += (_, _) => ShowAbout();
        ui.PreTranslate = OnKey;
        SetTimer(Handle, ChromeTimer, ChromeTimerMilliseconds, null);
        Refresh();
    }

    private Control[] QueuePanel => [_queueTitle, _queueList, _repeat, _shuffle, _clearQueue];

    protected override LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            // The bar is a window of its own: it follows this one.
            case WM.WM_MOVE:
            case WM.WM_WINDOWPOSCHANGED:
                PlaceBar();
                break;
            case WM.WM_ENTERMENULOOP:
                _menuOpen = true;
                WakeChrome();
                break;
            case WM.WM_EXITMENULOOP:
                _menuOpen = false;
                _lastActivity = Environment.TickCount64;
                break;
            case WM.WM_TIMER when wParam == ChromeTimer:
                UpdateChrome();
                return 0;
        }
        return null;
    }

    protected override void OnLayout(int width, int height)
    {
        int margin = Scale(12);
        // The queue docks on the right; the video fills the rest.
        int panel = _queueShown ? Math.Min(Scale(320), width / 2) : 0;
        if (panel > 0)
        {
            int left = width - panel + margin, inner = panel - 2 * margin, row = Scale(30), gap = Scale(8);
            _queueTitle.SetBounds(left, margin, inner, row);
            int buttons = height - margin - row;
            int third = (inner - 2 * gap) / 3;
            _repeat.SetBounds(left, buttons, third, row);
            _shuffle.SetBounds(left + third + gap, buttons, third, row);
            _clearQueue.SetBounds(left + 2 * (third + gap), buttons, inner - 2 * (third + gap), row);
            _queueList.SetBounds(left, margin + row + gap, inner, buttons - gap - (margin + row + gap));
            _queueList.FitColumns();
        }
        width -= panel;
        _video.SetBounds(0, 0, width, height);
        _recent.SetBounds(margin, margin, width - 2 * margin, height - 2 * margin);
        _recent.FitColumns();
        PlaceBar();
    }

    protected override void OnMenuOpening(HMENU menu)
    {
        foreach (int id in _menu.ItemsOf(menu))
        {
            if (_menuItems.TryGetValue(id, out PlayerMenuItem? item) && item.Command is { } command)
                _menu.SetEnabled(id, _player.Registry.CanExecute(command));
        }
    }

    protected override void OnMenuCommand(int id)
    {
        if (!_menuItems.TryGetValue(id, out PlayerMenuItem? item))
            return;
        if (item.Command is { } command)
            _player.Registry.Execute(command);
        else if (item.WindowAction is MenuWindowAction.Exit or MenuWindowAction.Close)
            Close();
        else if (item.WindowAction == MenuWindowAction.Minimize)
            ShowWindow(Handle, SW.SW_MINIMIZE);
    }

    /// <summary>
    /// Full screen: the window loses its frame and menu bar and covers its
    /// monitor; leaving it restores both and the window's place.
    /// </summary>
    public void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            WINDOWPLACEMENT placement = new() { length = (uint)sizeof(WINDOWPLACEMENT) };
            GetWindowPlacement(Handle, &placement);
            _windowedPlacement = placement;
            _windowedStyle = GetWindowLongPtrW(Handle, GWL.GWL_STYLE);
            MONITORINFO monitor = new() { cbSize = (uint)sizeof(MONITORINFO) };
            GetMonitorInfoW(MonitorFromWindow(Handle, MONITOR.MONITOR_DEFAULTTONEAREST), &monitor);
            MenuBar.DetachFrom(this);
            SetWindowLongPtrW(Handle, GWL.GWL_STYLE, _windowedStyle & ~(nint)WS.WS_OVERLAPPEDWINDOW);
            RECT area = monitor.rcMonitor;
            SetWindowPos(Handle, HWND.HWND_TOP, area.left, area.top, area.right - area.left, area.bottom - area.top,
                SWP.SWP_NOOWNERZORDER | SWP.SWP_FRAMECHANGED);
        }
        else
        {
            SetWindowLongPtrW(Handle, GWL.GWL_STYLE, _windowedStyle);
            _menu.AttachTo(this);
            WINDOWPLACEMENT placement = _windowedPlacement;
            SetWindowPlacement(Handle, &placement);
            SetWindowPos(Handle, HWND.NULL, 0, 0, 0, 0,
                SWP.SWP_NOMOVE | SWP.SWP_NOSIZE | SWP.SWP_NOZORDER | SWP.SWP_NOOWNERZORDER | SWP.SWP_FRAMECHANGED);
        }
        _fullscreen = !_fullscreen;
        _chrome.SetFullscreen(_fullscreen);
        _player.IsFullscreen = _fullscreen;
        WakeChrome();
        PlaceBar();
    }

    protected override void OnClosed()
    {
        KillTimer(Handle, ChromeTimer);
        UiThread.Quit();
    }

    private IReadOnlyList<MenuItem> BuildMenu(IReadOnlyList<PlayerMenuItem> items)
    {
        IReadOnlyDictionary<PlayerCommandId, string> shortcuts =
            PlayerShortcutPolicy.Effective(_player.Registry, _settings.Current.ShortcutOverrides);
        List<MenuItem> built = [];
        foreach (PlayerMenuItem item in items)
        {
            if (item.Items is not null)
            {
                built.Add(new MenuItem("&" + item.Header, Items: BuildMenu(item.Items)));
            }
            else if (item.IsSeparator)
            {
                built.Add(new MenuItem(string.Empty));
            }
            else
            {
                int id = FirstMenuId + _menuItems.Count;
                _menuItems[id] = item;
                string? shortcut = item.Command is { } command && shortcuts.TryGetValue(command, out string? gesture)
                    ? PlayerShortcutPolicy.Display(gesture)
                    : item.WindowAction == MenuWindowAction.Exit ? "Alt+F4" : null;
                built.Add(new MenuItem(item.Header, id, Shortcut: shortcut));
            }
        }
        return built;
    }

    /// <summary>A key pressed in this window: the app's shortcuts take it first.</summary>
    private bool OnKey(nint message)
    {
        MSG* key = (MSG*)message;
        if (key->message is not (WM.WM_KEYDOWN or WM.WM_SYSKEYDOWN) || GetAncestor(key->hwnd, GA.GA_ROOT) != Handle)
            return false;
        WakeChrome();
        if (Keys.Gesture(key->wParam) is not { } gesture)
            return false;
        // Escape leaves full screen, as in every player.
        if (gesture == "Escape" && _fullscreen)
        {
            ToggleFullscreen();
            return true;
        }
        IReadOnlyDictionary<PlayerCommandId, string> shortcuts =
            PlayerShortcutPolicy.Effective(_player.Registry, _settings.Current.ShortcutOverrides);
        return PlayerShortcutPolicy.TryDispatch(_player.Registry, shortcuts, gesture);
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        // The video takes the recent list's place while media is loaded.
        if (_video.IsVisible != _player.HasPlayableMedia)
        {
            _video.IsVisible = _player.HasPlayableMedia;
            _recent.IsVisible = !_player.HasPlayableMedia;
            PlaceBar();
        }
        _chrome.SetPlaybackState(_player.IsPlaying, _settings.Current.AutoHideControls);
        string title = _player.HasPlayableMedia ? _player.TitleBarText : string.Empty;
        Title = title.Length == 0 ? "Conic" : $"{title} - Conic";
        if (!ReferenceEquals(_recentItems, _player.RecentItems))
        {
            _recentItems = _player.RecentItems;
            _recent.ItemCount = _recentItems.Count;
        }
        RefreshQueue();
        ShowBarIfWanted();
        _bar.Invalidate();
    }

    /// <summary>
    /// Every quarter second: a pointer that moved over the window shows the
    /// bar; after the Settings › Interface timeout without one, it hides,
    /// unless the pointer is on it, a seek is dragged or a menu is open.
    /// </summary>
    private void UpdateChrome()
    {
        POINT cursor;
        GetCursorPos(&cursor);
        bool moved = cursor.x != _lastCursor.x || cursor.y != _lastCursor.y;
        _lastCursor = cursor;
        if (moved && IsOverWindow(cursor))
        {
            WakeChrome();
            return;
        }
        long idle = Environment.TickCount64 - _lastActivity;
        if (_chrome.IsVisible && idle >= _settings.Current.ControlTimeoutSeconds * 1000L
            && _chrome.TryHide(seekDragging: _bar.IsDragging, menuOpen: _menuOpen, chromePointerOver: _bar.Contains(cursor), chromeFocused: false))
        {
            ShowBarIfWanted();
        }
    }

    private void WakeChrome()
    {
        _lastActivity = Environment.TickCount64;
        if (_chrome.IsVisible) return;
        _chrome.Wake();
        ShowBarIfWanted();
    }

    private bool IsOverWindow(POINT cursor)
    {
        RECT window;
        GetWindowRect(Handle, &window);
        return cursor.x >= window.left && cursor.x < window.right && cursor.y >= window.top && cursor.y < window.bottom;
    }

    private void ShowBarIfWanted() => _bar.IsVisible = _video.IsVisible && !IsIconic(Handle) && _chrome.IsVisible;

    /// <summary>Puts the floating bar over the bottom of the video.</summary>
    private void PlaceBar()
    {
        if (_bar is null)
            return;
        if (_video.IsVisible && !IsIconic(Handle))
        {
            RECT video;
            GetWindowRect(_video.Handle, &video);
            int margin = Scale(ControlBar.MarginDip);
            int width = Math.Min(video.right - video.left - 2 * margin, Scale(ControlBar.MaximumWidthDip));
            int height = Scale(ControlBar.HeightDip);
            _bar.SetBounds(video.left + (video.right - video.left - width) / 2, video.bottom - margin - height, width, height);
        }
        ShowBarIfWanted();
    }

    private void RefreshQueue()
    {
        bool shown = _player.IsQueuePanelOpen;
        if (shown != _queueShown)
        {
            _queueShown = shown;
            foreach (Control control in QueuePanel)
                control.IsVisible = shown;
            Relayout();
        }
        if (!shown)
            return;
        SetText(_queueTitle, $"Queue · {_player.QueueSummaryText}");
        SetText(_repeat, _player.RepeatLabel);
        SetText(_shuffle, _player.ShuffleLabel);
        _clearQueue.IsEnabled = _player.HasQueueItems;
        if (!ReferenceEquals(_queueItems, _player.VisibleQueueItems))
        {
            _queueItems = _player.VisibleQueueItems;
            _queueList.ItemCount = _queueItems.Count;
        }
    }

    private static void SetText(Control control, string text)
    {
        if (control.Text != text) control.Text = text;
    }

    private string QueueCell(int row, int column)
    {
        if (row < 0 || row >= _queueItems.Count) return string.Empty;
        QueueItem item = _queueItems[row];
        return column == 0
            // The item that plays shows a play triangle instead of its number.
            ? (item.IsCurrent ? "▶" : (item.Index + 1).ToString(CultureInfo.CurrentCulture))
            : item.Name;
    }

    private string RecentCell(int row, int column)
    {
        if (row < 0 || row >= _recentItems.Count) return string.Empty;
        RecentMediaEntry entry = _recentItems[row];
        return column switch
        {
            0 => entry.DisplayName,
            1 => Uri.TryCreate(entry.Source, UriKind.Absolute, out Uri? uri) && !uri.IsFile ? uri.Host : Path.GetDirectoryName(entry.Source) ?? entry.Source,
            _ => entry.LastOpenedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
        };
    }

    private void ShowAbout()
    {
        string text = $"Conic\n\nNative Windows controls over VLC {Engine.Vlc4.Vlc4Runtime.Directory}.";
        fixed (char* message = text, caption = "About Conic")
            MessageBoxW(Handle, message, caption, MB.MB_OK | MB.MB_ICONINFORMATION);
    }
}
