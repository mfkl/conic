using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using Conic.Engine.Vlc4;
using Conic.Services;
using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;
using MenuItem = Conic.Win32.MenuItem;

namespace Conic.Windows;

/// <summary>
/// The player window: Conic's title bar, recent media when nothing plays,
/// and the video under Conic's floating control bar, bound to the shared
/// <see cref="PlayerPresentationViewModel"/>. The menus and lists are
/// standard Windows controls; Conic draws the title bar and the chrome over
/// the video.
/// </summary>
internal sealed unsafe class MainWindow : Window
{
    private const int FirstMenuId = 1000;
    private const nuint ChromeTimer = 1;
    private const uint ChromeTimerMilliseconds = 250;
    private readonly PlayerPresentationViewModel _player;
    private readonly PlayerSettingsService _settings;
    private readonly TitleBar _titleBar;
    private readonly Taskbar _taskbar;
    private readonly DisplayRequest _display = new();
    private bool _hadVideo;
    // Home's sections, beside its content.
    private readonly HomeNav _nav;
    private bool _sidebarOpen = true;
    // File, Playback, View and Help, under the title bar's ⋮.
    private readonly MenuBar _menu;
    private readonly Dictionary<int, PlayerMenuItem> _menuItems = [];
    private MenuBar? _contextMenu;
    // Home: Continue watching, Recent and Favorites as groups of thumbnails, or one section's.
    private readonly IconList _home;
    private readonly Label _homeEmpty;
    // Nothing opened yet: the cone and the two ways in.
    private readonly Button _openFile;
    private readonly Button _openFolder;
    private RECT _cone;
    private bool _welcome;
    private readonly ShellThumbnails _thumbnails = new();
    private List<HomeMediaItem> _homeItems = [];
    private int _homeVersion;
    private bool _homeDirty = true;
    private bool _miniPlayer;
    private readonly VideoView _video;
    private readonly ControlBar _bar;
    private readonly TitleOverlay _overlay;
    // Docked beside the video.
    private readonly Drawer _drawer;
    private bool _drawerShown;
    private readonly LibraryPanel _library;
    private bool _libraryShown;
    // The bar overlays the video in a window too, so it may hide there.
    private readonly ChromeVisibilityController _chrome = new(overlaysInWindow: true);
    private POINT _lastCursor;
    private long _lastActivity = Environment.TickCount64;
    private bool _menuOpen;
    private bool _fullscreen;
    private WINDOWPLACEMENT _windowedPlacement;
    private nint _windowedStyle;
    private SettingsWindow? _settingsWindow;
    private MessagesWindow? _messagesWindow;
    private PromptWindow? _prompt;

    public void BringToFront()
    {
        if (IsIconic(Handle)) ShowWindow(Handle, SW.SW_RESTORE);
        SetForegroundWindow(Handle);
    }

    /// <summary>Where media keys go, when they come to the window.</summary>
    public Action<MediaSessionButton>? MediaKeys { get; set; }

    /// <summary>The window VLC draws the video into.</summary>
    public nint VideoHandle => (nint)_video.Handle;

    public MainWindow(PlayerPresentationViewModel player, PlayerSettingsService settings, UiThread ui)
        : base("Conic", 960, 600, minimumWidth: 560, minimumHeight: 360)
    {
        _player = player;
        _settings = settings;

        _menu = new MenuBar(BuildMenu(PlayerMenus.MenuBar(MenuPlatform.Windows)), popup: true);
        Painter painter = new();
        _titleBar = new TitleBar(this, player, painter);
        _titleBar.Clicked += OnTitleClicked;
        _taskbar = new Taskbar(this, player);
        _nav = new HomeNav(this, player, painter);
        UseCustomFrame();

        _video = new VideoView(this) { IsVisible = false };
        _home = new IconList(this, 192, 108);
        _home.ItemActivated += index =>
        {
            if (index >= 0 && index < _homeItems.Count)
                _player.Registry.Execute(PlayerCommandId.OpenRecent, _homeItems[index].Source);
        };
        // A wrapping list shows more than the design's row of five cards.
        _player.HomeSectionCardLimit = 24;
        foreach (IReadOnlyList<HomeMediaItem> section in new[] { _player.HomeContinueItems, _player.HomeRecentItems, _player.HomeFavoriteItems, _player.HomeItems })
            ((System.Collections.Specialized.INotifyCollectionChanged)section).CollectionChanged += (_, _) => _homeDirty = true;
        _homeEmpty = new Label(this, wrap: true) { IsSecondaryText = true, IsVisible = false };
        _openFile = new Button(this, "Open File", style: ButtonStyle.Accent) { IsVisible = false };
        _openFile.Click += () => _player.Registry.Execute(PlayerCommandId.OpenMedia);
        _openFolder = new Button(this, "Open Folder", style: ButtonStyle.Accent) { IsVisible = false };
        _openFolder.Click += () => _player.Registry.Execute(PlayerCommandId.OpenFolder);
        _bar = new ControlBar(this, _player);
        _overlay = new TitleOverlay(this, _titleBar);
        DropTarget drop = new(_player.OpenDroppedSources, _player.OpenDroppedText);
        foreach (HWND target in new[] { Handle, _bar.Handle, _overlay.Handle })
            drop.Register(target);

        _drawer = new Drawer(this, _player) { IsVisible = false };
        _library = new LibraryPanel(this, _player) { IsVisible = false };

        _player.PropertyChanged += OnPlayerChanged;
        _player.VideoAdjustments.PropertyChanged += OnPlayerChanged;
        _player.AboutRequested += (_, _) => ShowAbout();
        _player.MessagesRequested += (_, _) => ShowMessages();
        _player.JumpToTimeRequested += (_, _) => ShowJumpPrompt();
        _player.MinimalInterfaceRequested += (_, _) => ToggleMinimalInterface();
        _player.HelpRequested += (_, _) => Process.Start(new ProcessStartInfo(HelpUri) { UseShellExecute = true });
        _player.PlaybackFinished += (_, _) => OnPlaybackFinished();
        ui.PreTranslate = OnKey;
        SetTimer(Handle, ChromeTimer, ChromeTimerMilliseconds, null);
        Refresh();
    }

    protected override LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        // Messages during creation come before the title bar exists.
        if (_titleBar is null)
            return null;
        if (_taskbar.OnMessage(message, wParam, lParam) is { } taskbar)
            return taskbar;
        if (_titleBar.OnMessage(message, wParam, lParam) is { } title)
            return title;
        if (_nav.OnMessage(message, wParam, lParam) is { } nav)
            return nav;
        switch (message)
        {
            // Without a caption: the client area starts at the window's top, below the
            // monitor's edge when maximized.
            case WM.WM_NCCALCSIZE when wParam != 0 && _titleBar.HasWindowButtons && !_fullscreen:
                RECT* bounds = (RECT*)lParam;
                int top = bounds->top, left = bounds->left;
                DefWindowProcW(Handle, message, wParam, lParam);
                _titleBar.ResizeBorder = bounds->left - left;
                bounds->top = top + (IsZoomed(Handle) ? bounds->left - left : 0);
                return 0;
            case WM.WM_NCHITTEST:
                LRESULT hit = DefWindowProcW(Handle, message, wParam, lParam);
                if (hit != HTCLIENT) return hit;
                POINT point = new() { x = (short)LOWORD(lParam), y = (short)HIWORD(lParam) };
                ScreenToClient(Handle, &point);
                return _titleBar.HitTest(point);
            case WM.WM_PAINT:
                PAINTSTRUCT paint;
                HDC context = BeginPaint(Handle, &paint);
                RECT client;
                GetClientRect(Handle, &client);
                _titleBar.Paint(context, client.right);
                _nav.Paint(context);
                if (_welcome) AppIcon.Draw(context, _cone);
                EndPaint(Handle, &paint);
                return 0;
            case WM.WM_ERASEBKGND:
                RECT content;
                GetClientRect(Handle, &content);
                content.top = _titleBar.Height;
                content.left = _nav.Width;
                // Black around the video, under the title overlay.
                FillRect((HDC)(nint)wParam, &content, _titleBar.IsShown ? BackgroundBrush : (HBRUSH)GetStockObject(BLACK_BRUSH));
                return 1;
            // Alt, F10 or Alt and a menu's letter: the ⋮ menu.
            case WM.WM_SYSCOMMAND when ((nint)wParam & 0xFFF0) == SC.SC_KEYMENU && lParam != ' ':
                ShowMoreMenu((char)(nint)lParam);
                return 0;
            case WM.WM_DWMCOMPOSITIONCHANGED:
                UseCustomFrame();
                break;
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
            case WM.WM_APPCOMMAND when MediaKeys is { } press && MediaKey((int)(HIWORD(lParam) & 0x0FFF)) is { } button:
                press(button);
                return 1;
            case WM.WM_CONTEXTMENU:
                ShowContextMenu((HWND)(nint)wParam, lParam);
                return 0;
            case WM.WM_TIMER when wParam == ChromeTimer:
                UpdateChrome();
                return 0;
        }
        return null;
    }

    protected override void OnLayout(int width, int height)
    {
        int margin = Scale(12), top = _titleBar.Height, nav = _nav.Width;
        height -= top;
        _nav.Top = top;
        // The drawer or the library docks on the right, under the title overlay; the video fills the rest.
        int panel = _drawerShown || _libraryShown ? Math.Min(Scale(360), width / 2) : 0;
        int panelTop = _titleBar.IsShown ? top : _titleBar.FullHeight;
        if (_drawerShown) _drawer.SetBounds(width - panel, panelTop, panel, height + top - panelTop);
        if (_libraryShown) _library.SetBounds(width - panel, panelTop, panel, height + top - panelTop);
        width -= panel;
        _home.SetBounds(nav + margin, top + margin, width - nav - 2 * margin, height - 2 * margin);
        _homeEmpty.SetBounds(nav + 2 * margin, top + 2 * margin, width - nav - 4 * margin, Scale(60));
        // The cone over the two buttons, in the middle of the content.
        int cone = Scale(96), button = Scale(112), buttonHeight = Scale(32), gap = Scale(24);
        int middle = nav + (width - nav) / 2, coneTop = top + (height - cone - Scale(32) - buttonHeight) / 2;
        _cone = new RECT { left = middle - cone / 2, top = coneTop, right = middle + cone / 2, bottom = coneTop + cone };
        _openFile.SetBounds(middle - gap / 2 - button, _cone.bottom + Scale(32), button, buttonHeight);
        _openFolder.SetBounds(middle + gap / 2, _cone.bottom + Scale(32), button, buttonHeight);
        if (_player.ShowMiniPlayer)
        {
            // The mini player: the video itself, small in the corner of Home.
            int miniWidth = Math.Min(Scale(320), width / 2), miniHeight = miniWidth * 9 / 16;
            _video.SetBounds(width - margin - miniWidth, top + height - margin - miniHeight, miniWidth, miniHeight);
            SetWindowPos(_video.Handle, HWND.HWND_TOP, 0, 0, 0, 0, SWP.SWP_NOMOVE | SWP.SWP_NOSIZE | SWP.SWP_NOACTIVATE);
        }
        else
        {
            // Under the overlay the top resize border stays uncovered.
            int border = top == 0 && _titleBar.OnResizeBorder(default) ? _titleBar.ResizeBorder : 0;
            _video.SetBounds(0, top + border, width, height - border);
        }
        PlaceBar();
    }

    protected override void OnMenuOpening(HMENU menu)
    {
        IReadOnlyDictionary<PlayerCommandId, string> shortcuts =
            PlayerShortcutPolicy.Effective(_player.Registry, _settings.Current.ShortcutOverrides);
        MenuBar owner = _contextMenu is { } context && context.ItemsOf(menu).Count > 0 ? context : _menu;
        foreach (int id in owner.ItemsOf(menu))
        {
            if (!_menuItems.TryGetValue(id, out PlayerMenuItem? item) || item.Command is not { } command) continue;
            owner.SetText(id, _player.MenuHeader(item), shortcuts.TryGetValue(command, out string? gesture) ? PlayerShortcutPolicy.Display(gesture) : null);
            owner.SetEnabled(id, _player.Registry.CanExecute(command, item.Parameter));
        }
    }

    // The video's menu, or a queue item's or a Home card's.
    private void ShowContextMenu(HWND source, LPARAM point)
    {
        IReadOnlyList<PlayerMenuItem>? items = null;
        if (source == _drawer.QueueList.Handle)
        {
            if (_drawer.QueueItemAt(_drawer.QueueList.ContextItem(point)) is { } queued) items = PlayerMenus.QueueItemMenu(queued.Token);
        }
        else if (source == _home.Handle)
        {
            int index = _home.ContextItem(point);
            if (index >= 0 && index < _homeItems.Count) items = PlayerMenus.HomeItemMenu(_homeItems[index]);
        }
        else if (_video.IsVisible && (source == _video.Handle || IsChild(_video.Handle, source)))
        {
            items = PlayerMenus.VideoContextMenu;
        }
        if (items is null) return;

        POINT at = new() { x = (short)LOWORD(point), y = (short)HIWORD(point) };
        if (point == -1)
        {
            RECT area;
            GetWindowRect(source, &area);
            at = new() { x = (area.left + area.right) / 2, y = (area.top + area.bottom) / 2 };
        }
        int count = _menuItems.Count;
        _contextMenu = new MenuBar(BuildMenu(items), popup: true);
        int chosen = _contextMenu.Show(this, at.x, at.y);
        _contextMenu.Destroy();
        _contextMenu = null;
        PlayerMenuItem? item = _menuItems.GetValueOrDefault(chosen);
        for (int id = FirstMenuId + count; _menuItems.Remove(id); id++) { }
        if (item?.Command is { } command)
            _player.Registry.Execute(command, item.Parameter);
    }

    protected override void OnMenuCommand(int id)
    {
        if (!_menuItems.TryGetValue(id, out PlayerMenuItem? item))
            return;
        if (item.Command is { } command)
            _player.Registry.Execute(command, item.Parameter);
        else if (item.WindowAction is MenuWindowAction.Exit or MenuWindowAction.Close)
            Close();
        else if (item.WindowAction == MenuWindowAction.Minimize)
            ShowWindow(Handle, SW.SW_MINIMIZE);
    }

    private void OnTitleClicked(TitlePart part)
    {
        switch (part)
        {
            case TitlePart.Sidebar:
                _sidebarOpen = !_sidebarOpen;
                Refresh();
                break;
            case TitlePart.Queue:
                _player.Registry.Execute(PlayerCommandId.ToggleQueue);
                break;
            case TitlePart.More:
                ShowMoreMenu();
                break;
            case TitlePart.Minimize:
                SendMessageW(Handle, WM.WM_SYSCOMMAND, SC.SC_MINIMIZE, 0);
                break;
            case TitlePart.Maximize:
                SendMessageW(Handle, WM.WM_SYSCOMMAND, IsZoomed(Handle) ? (nuint)SC.SC_RESTORE : SC.SC_MAXIMIZE, 0);
                break;
            case TitlePart.Close:
                Close();
                break;
        }
    }

    private static MediaSessionButton? MediaKey(int command) => command switch
    {
        APPCOMMAND.APPCOMMAND_MEDIA_PLAY_PAUSE => MediaSessionButton.TogglePause,
        APPCOMMAND.APPCOMMAND_MEDIA_PLAY => MediaSessionButton.Play,
        APPCOMMAND.APPCOMMAND_MEDIA_PAUSE => MediaSessionButton.Pause,
        APPCOMMAND.APPCOMMAND_MEDIA_STOP => MediaSessionButton.Stop,
        APPCOMMAND.APPCOMMAND_MEDIA_PREVIOUSTRACK => MediaSessionButton.Previous,
        APPCOMMAND.APPCOMMAND_MEDIA_NEXTTRACK => MediaSessionButton.Next,
        _ => null,
    };

    // A letter opens that letter's menu.
    private void ShowMoreMenu(char key = '\0')
    {
        RECT more = _titleBar.MoreBounds();
        POINT corner = new() { x = more.right, y = more.bottom };
        ClientToScreen(Handle, &corner);
        if (key != '\0') PostMessageW(Handle, WM.WM_CHAR, key, 0);
        int chosen = _menu.Show(this, corner.x, corner.y, rightAligned: true);
        if (chosen != 0) OnMenuCommand(chosen);
    }

    // Composition off (Windows 7 Basic): Windows' caption, the title bar below it.
    private void UseCustomFrame()
    {
        BOOL composition;
        _titleBar.HasWindowButtons = DwmIsCompositionEnabled(&composition).SUCCEEDED && composition;
        SetWindowPos(Handle, HWND.NULL, 0, 0, 0, 0, SWP.SWP_NOMOVE | SWP.SWP_NOSIZE | SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE | SWP.SWP_FRAMECHANGED);
    }

    /// <summary>
    /// Full screen: the window loses its frame and title bar and covers its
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
            _fullscreen = true;
            _titleBar.HasWindowButtons = false;
            SetWindowLongPtrW(Handle, GWL.GWL_STYLE, _windowedStyle & ~(nint)WS.WS_OVERLAPPEDWINDOW);
            RECT area = monitor.rcMonitor;
            SetWindowPos(Handle, HWND.HWND_TOP, area.left, area.top, area.right - area.left, area.bottom - area.top,
                SWP.SWP_NOOWNERZORDER | SWP.SWP_FRAMECHANGED);
        }
        else
        {
            _fullscreen = false;
            SetWindowLongPtrW(Handle, GWL.GWL_STYLE, _windowedStyle);
            WINDOWPLACEMENT placement = _windowedPlacement;
            SetWindowPlacement(Handle, &placement);
            UseCustomFrame();
        }
        _chrome.SetFullscreen(_fullscreen);
        _player.IsFullscreen = _fullscreen;
        Refresh();
        WakeChrome();
        PlaceBar();
    }

    // Conic's README, the closest it has to VLC's help.
    private const string HelpUri = "https://github.com/mfkl/conic#readme";

    // Hide UI, VLC's minimal view: no control bar; the right-click menu and the shortcuts stay.
    private void ToggleMinimalInterface()
    {
        _chrome.SetMinimal(!_chrome.IsMinimal);
        WakeChrome();
        PlaceBar();
    }

    public void ShowUrlPrompt() =>
        ShowPrompt("Open Network Stream", "Network URL. You can enter multiple links, one per line (Shift+Enter).", _player.UrlText, "Open", text =>
        {
            _player.UrlText = text;
            _player.Registry.Execute(PlayerCommandId.SubmitUrl);
            return _player.HasOpenError ? _player.OpenError : null;
        }, multiline: true);

    private void ShowJumpPrompt() =>
        ShowPrompt("Jump to Time", $"Type h:mm:ss, m:ss or seconds, up to {_player.JumpToTimeLengthText}.", _player.JumpToTimeStartText, "Jump",
            text => _player.JumpToTime(text, out string? error) ? null : error);

    private void ShowPrompt(string title, string hint, string text, string action, Func<string, string?> submit, bool multiline = false)
    {
        if (_prompt is not null) return;
        _prompt = new PromptWindow(this, title, hint, text, action, submit, multiline);
        _prompt.Closed += () => _prompt = null;
        _prompt.ShowModal();
    }

    public void ShowSettings()
    {
        if (_settingsWindow is { } open)
        {
            open.Activate();
            return;
        }
        SettingsViewModel settings = new(_settings, _player.Registry, new WindowsSettingsPlatform());
        _settingsWindow = new SettingsWindow(this, settings);
        _settingsWindow.Closed += () => _settingsWindow = null;
        _settingsWindow.Show();
    }

    public void ShowMessages()
    {
        if (_messagesWindow is { } open)
        {
            open.Activate();
            return;
        }
        _messagesWindow = new MessagesWindow(new MessagesViewModel(Vlc4Log.Messages));
        _messagesWindow.Closed += () => _messagesWindow = null;
        _messagesWindow.CenterOn(this);
        _messagesWindow.Show();
    }

    protected override void OnClosed()
    {
        KillTimer(Handle, ChromeTimer);
        UiThread.Quit();
    }

    private IReadOnlyList<MenuItem> BuildMenu(IReadOnlyList<PlayerMenuItem> items)
    {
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
                // Command shortcuts are set when the menu opens: they can change.
                built.Add(new MenuItem(item.Header, id, Shortcut: item.WindowAction == MenuWindowAction.Exit ? "Alt+F4" : null));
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

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Raised when the section changes, which may leave the cards as they were.
        if (e.PropertyName == nameof(PlayerPresentationViewModel.ShowHomeSections)) _homeDirty = true;
        Refresh();
    }

    private void OnPlaybackFinished()
    {
        switch (_settings.Current.PlaybackFinished)
        {
            case "Home":
                if (_fullscreen) ToggleFullscreen();
                _player.IsHomeOpen = true;
                break;
            case "Quit":
                Close();
                break;
        }
    }

    private void Refresh()
    {
        // Home, or the player; on Home, media that plays shows as the mini player.
        bool home = _player.IsHomeOpen || !_player.HasPlayableMedia;
        bool video = _player.HasPlayableMedia;
        bool nav = home && _sidebarOpen, welcome = home && _player.ShowHomeWelcome, titleShown = home && !_fullscreen;
        if (_home.IsVisible != (home && !welcome) || _video.IsVisible != video || _miniPlayer != _player.ShowMiniPlayer || _nav.IsShown != nav || _welcome != welcome || _titleBar.IsShown != titleShown)
        {
            _home.IsVisible = home && !welcome;
            _video.IsVisible = video;
            _miniPlayer = _player.ShowMiniPlayer;
            _nav.IsShown = nav;
            _titleBar.IsShown = titleShown;
            _welcome = welcome;
            _openFile.IsVisible = _openFolder.IsVisible = welcome;
            Relayout();
            InvalidateRect(Handle, null, true);
        }
        if (_homeDirty && home)
            RefreshHome();
        _homeEmpty.IsVisible = home && !welcome && !_player.HomeHasItems;
        if (_homeEmpty.Text != _player.HomeEmptyMessage) _homeEmpty.Text = _player.HomeEmptyMessage;
        _titleBar.IsSidebarOpen = _sidebarOpen;
        _nav.Update();
        _chrome.SetPlaybackState(_player.IsPlaying, _settings.Current.AutoHideControls);
        string title = _player.HasPlayableMedia && !home ? _player.TitleBarText : string.Empty;
        Title = title.Length == 0 ? "Conic" : $"{title} - Conic";
        _titleBar.Update();
        _taskbar.Update();
        _display.Hold(_settings.Current.StopScreensaver && _player.IsPlaying && _player.VideoAdjustments.Available);
        StartFullscreenIfWanted();
        RefreshDrawer();
        ShowBarIfWanted();
        _bar.Invalidate();
    }

    // Settings › Video › Start videos in fullscreen: when a video output appears.
    private void StartFullscreenIfWanted()
    {
        bool video = _player.VideoAdjustments.Available;
        if (video == _hadVideo) return;
        _hadVideo = video;
        if (video && _settings.Current.StartFullscreen && !_fullscreen && !_player.IsHomeOpen)
            UiThread.Instance.Post(() =>
            {
                if (!_fullscreen) ToggleFullscreen();
            });
    }

    /// <summary>Home's sections as groups, or the chosen section's cards; each card's thumbnail asked from the shell.</summary>
    private void RefreshHome()
    {
        _homeDirty = false;
        int version = ++_homeVersion;
        List<(int, string)> groups = [];
        List<HomeMediaItem> items = [];
        List<IconListItem> cards = [];
        (int, string, IReadOnlyList<HomeMediaItem>)[] sections = _player.ShowHomeSections
            ? [(1, "Continue watching", _player.HomeContinueItems), (2, "Recent", _player.HomeRecentItems), (3, "Favorites", _player.HomeFavoriteItems)]
            : [(1, _player.HomeSection, _player.HomeGridItems)];
        foreach ((int id, string header, IReadOnlyList<HomeMediaItem> section) in sections)
        {
            if (section.Count == 0) continue;
            groups.Add((id, header));
            foreach (HomeMediaItem item in section)
            {
                items.Add(item);
                cards.Add(new IconListItem(id, item.Title));
            }
        }
        _homeItems = items;
        _home.SetItems(groups, cards);
        int width = _home.ImageWidth, height = _home.ImageHeight;
        for (int index = 0; index < items.Count; index++)
        {
            int card = index;
            HomeMediaItem item = items[index];
            SetCard(card, item, HBITMAP.NULL);
            _thumbnails.Request(item.Source, width, height, bitmap =>
            {
                // Home may have changed while the shell worked.
                if (version == _homeVersion)
                    SetCard(card, item, (HBITMAP)bitmap);
                DeleteObject((HGDIOBJ)bitmap);
            });
        }
    }

    private void SetCard(int index, HomeMediaItem item, HBITMAP thumbnail)
    {
        HBITMAP card = HomeCards.Compose(this, item, thumbnail, _home.ImageWidth, _home.ImageHeight);
        _home.SetImage(index, card);
        DeleteObject((HGDIOBJ)card);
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
            && _chrome.TryHide(seekDragging: _bar.IsDragging, menuOpen: _menuOpen, chromePointerOver: _bar.Contains(cursor) || _overlay.Contains(cursor), chromeFocused: false))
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

    // No bar over the mini player: Home is showing.
    private void ShowBarIfWanted()
    {
        _bar.IsVisible = _video.IsVisible && !_player.ShowMiniPlayer && !IsIconic(Handle) && _chrome.IsVisible;
        if (_overlay is not null) _overlay.IsVisible = _bar.IsVisible && !_titleBar.IsShown;
    }

    /// <summary>Puts the floating bar over the bottom of the video.</summary>
    private void PlaceBar()
    {
        if (_bar is null)
            return;
        if (_video.IsVisible && !IsIconic(Handle))
        {
            RECT video;
            GetWindowRect(_video.Handle, &video);
            int height = Scale(ControlBar.HeightDip);
            _bar.SetBounds(video.left, video.bottom - height, video.right - video.left, height);
            RECT client;
            GetClientRect(Handle, &client);
            POINT origin = default;
            ClientToScreen(Handle, &origin);
            // Over a docked panel only the title bar itself, not the shade below it.
            int shade = _drawerShown || _libraryShown ? _titleBar.FullHeight : Scale(TitleOverlay.HeightDip);
            _overlay?.SetBounds(origin.x, origin.y, client.right, shade);
        }
        ShowBarIfWanted();
    }

    private void RefreshDrawer()
    {
        bool drawer = _player.IsQueueOpen, library = _player.IsLibraryOpen && !drawer;
        if (drawer != _drawerShown || library != _libraryShown)
        {
            _drawerShown = drawer;
            _libraryShown = library;
            _drawer.IsVisible = drawer;
            _library.IsVisible = library;
            Relayout();
        }
        if (drawer) _drawer.Refresh();
        if (library) _library.Refresh();
    }

    private void ShowAbout()
    {
        string text = $"Conic\n\nNative Windows controls over VLC {Engine.Vlc4.Vlc4Runtime.Directory}.";
        fixed (char* message = text, caption = "About Conic")
            MessageBoxW(Handle, message, caption, MB.MB_OK | MB.MB_ICONINFORMATION);
    }
}
