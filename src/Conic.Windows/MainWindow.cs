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
/// The player window: the menu bar, recent media, the seek bar and the
/// transport controls, all standard Windows controls bound to the shared
/// <see cref="PlayerPresentationViewModel"/>. Video comes in gate 4.
/// </summary>
internal sealed unsafe class MainWindow : Window
{
    private const int FirstMenuId = 1000;
    private readonly PlayerPresentationViewModel _player;
    private readonly PlayerSettingsService _settings;
    private readonly MenuBar _menu;
    private readonly Dictionary<int, PlayerMenuItem> _menuItems = [];
    private readonly ListView _recent;
    private readonly VideoView _video;
    private readonly Label _elapsed;
    private readonly Slider _seek;
    private readonly Label _duration;
    private readonly Button _open;
    private readonly Button _playPause;
    private readonly Button _stop;
    private readonly Button _back;
    private readonly Button _forward;
    private readonly Label _nowPlaying;
    private readonly Button _mute;
    private readonly Slider _volume;
    private IReadOnlyList<RecentMediaEntry> _recentItems = [];
    private readonly ControlBar? _bar;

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

        _elapsed = new Label(this, "00:00");
        _seek = new Slider(this, 1000);
        _duration = new Label(this, "00:00", alignRight: true);
        _seek.DragStarted += _player.BeginSeek;
        _seek.Dragging += value => _player.Position = value / 1000d;
        _seek.Changed += value =>
        {
            _player.Position = value / 1000d;
            if (_player.IsSeeking) _player.CommitSeek();
        };

        _open = new Button(this, "Open…");
        _playPause = new Button(this, "Play");
        _stop = new Button(this, "Stop");
        _back = new Button(this, _player.SkipBackwardLabel);
        _forward = new Button(this, _player.SkipForwardLabel);
        _nowPlaying = new Label(this);
        _mute = new Button(this, "Mute");
        _volume = new Slider(this, (int)AudioEngineOptions.MaximumVolumeLimit);
        _open.Click += () => _player.Registry.Execute(PlayerCommandId.OpenMedia);
        _playPause.Click += () => _player.Registry.Execute(PlayerCommandId.TogglePause);
        _stop.Click += () => _player.Registry.Execute(PlayerCommandId.Stop);
        _back.Click += () => _player.Registry.Execute(PlayerCommandId.SkipBackward);
        _forward.Click += () => _player.Registry.Execute(PlayerCommandId.SkipForward);
        _mute.Click += () => _player.Registry.Execute(PlayerCommandId.ToggleMute);
        _volume.Dragging += value => _player.Volume = value;
        _volume.Changed += value => _player.Volume = value;

        // Option B (the default): Conic's control bar floats over the video.
        // CONIC_CHROME=native keeps option A, standard controls below it.
        if (Environment.GetEnvironmentVariable("CONIC_CHROME") != "native")
        {
            _bar = new ControlBar(this, _player);
            foreach (Control control in NativeTransport)
                control.IsVisible = false;
        }

        _player.PropertyChanged += OnPlayerChanged;
        _player.AboutRequested += (_, _) => ShowAbout();
        ui.PreTranslate = OnKey;
        Refresh();
    }

    private Control[] NativeTransport => [_elapsed, _seek, _duration, _open, _playPause, _stop, _back, _forward, _nowPlaying, _mute, _volume];

    protected override LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        // The bar is a window of its own: it follows this one.
        if (message is WM.WM_MOVE or WM.WM_WINDOWPOSCHANGED)
            PlaceBar();
        return null;
    }

    protected override void OnLayout(int width, int height)
    {
        int margin = Scale(12), gap = Scale(8), row = Scale(30), time = Scale(64);
        int buttons = height - margin - row;
        int seek = buttons - gap - row;
        if (_bar is not null)
        {
            // The video fills the window, the recent list keeps a margin.
            _video.SetBounds(0, 0, width, height);
            _recent.SetBounds(margin, margin, width - 2 * margin, height - 2 * margin);
            _recent.FitColumns();
            PlaceBar();
            return;
        }
        _recent.SetBounds(margin, margin, width - 2 * margin, seek - gap - margin);
        _recent.FitColumns();
        _video.SetBounds(margin, margin, width - 2 * margin, seek - gap - margin);

        _elapsed.SetBounds(margin, seek, time, row);
        _seek.SetBounds(margin + time + gap, seek, width - 2 * (margin + time + gap), row);
        _duration.SetBounds(width - margin - time, seek, time, row);

        int x = margin;
        foreach ((Control control, int size) in new (Control, int)[] { (_open, 88), (_playPause, 88), (_stop, 88), (_back, 56), (_forward, 56) })
        {
            control.SetBounds(x, buttons, Scale(size), row);
            x += Scale(size) + gap;
        }
        int volume = Scale(140), mute = Scale(88);
        int right = width - margin;
        _volume.SetBounds(right - volume, buttons, volume, row);
        _mute.SetBounds(right - volume - gap - mute, buttons, mute, row);
        _nowPlaying.SetBounds(x + gap, buttons, right - volume - 2 * gap - mute - x - gap, row);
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

    protected override void OnClosed() => UiThread.Quit();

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
        if (Keys.Gesture(key->wParam) is not { } gesture)
            return false;
        IReadOnlyDictionary<PlayerCommandId, string> shortcuts =
            PlayerShortcutPolicy.Effective(_player.Registry, _settings.Current.ShortcutOverrides);
        return PlayerShortcutPolicy.TryDispatch(_player.Registry, shortcuts, gesture);
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        Update(_elapsed, _player.ElapsedText);
        Update(_duration, _player.DurationText);
        if (!_seek.IsDragging) _seek.Value = (int)Math.Round(_player.Position * 1000);
        _seek.IsEnabled = _player.CanSeek;
        Update(_playPause, _player.IsPlaying ? "Pause" : "Play");
        _playPause.IsEnabled = _player.CanTogglePlayback;
        _stop.IsEnabled = _player.HasPlayableMedia;
        Update(_mute, _player.IsMuted ? "Unmute" : "Mute");
        if (!_volume.IsDragging) _volume.Value = (int)Math.Round(_player.Volume);
        string title = _player.HasPlayableMedia ? _player.MediaTitle : string.Empty;
        Update(_nowPlaying, title);
        // The video takes the recent list's place while media is loaded.
        if (_video.IsVisible != _player.HasPlayableMedia)
        {
            _video.IsVisible = _player.HasPlayableMedia;
            _recent.IsVisible = !_player.HasPlayableMedia;
            PlaceBar();
        }
        Title = title.Length == 0 ? "Conic" : $"{_player.TitleBarText} - Conic";
        if (!ReferenceEquals(_recentItems, _player.RecentItems))
        {
            _recentItems = _player.RecentItems;
            _recent.ItemCount = _recentItems.Count;
        }
        _bar?.Invalidate();
    }

    /// <summary>Puts the floating bar over the bottom of the video, or hides it.</summary>
    private void PlaceBar()
    {
        if (_bar is null)
            return;
        if (!_video.IsVisible || IsIconic(Handle))
        {
            _bar.IsVisible = false;
            return;
        }
        RECT video;
        GetWindowRect(_video.Handle, &video);
        int margin = Scale(ControlBar.MarginDip);
        int width = Math.Min(video.right - video.left - 2 * margin, Scale(ControlBar.MaximumWidthDip));
        int height = Scale(ControlBar.HeightDip);
        _bar.SetBounds(video.left + (video.right - video.left - width) / 2, video.bottom - margin - height, width, height);
        _bar.IsVisible = true;
    }

    private static void Update(Control control, string text)
    {
        if (control.Text != text) control.Text = text;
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
