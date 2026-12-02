using System.Globalization;
using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

// The panel on the right: the shared drawer's tabs, three at a time
// (PlayerPresentationViewModel.Panels).
internal sealed class Drawer : Window
{
    private static readonly string[] AllTabs = ["Queue", "Chapters", "Audio", "Subtitles", "Playback", "Video", "Information"];
    private readonly PlayerPresentationViewModel _player;
    private readonly Dictionary<string, Button> _tabs = [];
    private readonly Button _close;
    private readonly Label _title;
    private readonly Label _status;

    private readonly Button _repeat;
    private readonly Button _shuffle;
    private readonly Button _clearQueue;
    private IReadOnlyList<QueueItem> _queueItems = [];

    // Chapters, audio or subtitle tracks.
    private readonly ListView _choices;
    private readonly ComboBox _titles;
    private IReadOnlyList<(string Id, string Label, bool Selected)> _choiceItems = [];
    // What the lists, the delay box and the layout show now: rebuilt only when it changes.
    private object? _choiceSource;
    private object? _titleSource;
    private int? _shownDelay;
    private string _layout = string.Empty;
    private readonly Label _delayLabel;
    private readonly NumberBox _delay;
    private readonly Button _resetDelay;
    private readonly Button _addFile;

    private readonly Label _speedText;
    private readonly Slider _speed;

    public Drawer(Window parent, PlayerPresentationViewModel player) : base(parent, 0)
    {
        _player = player;
        foreach (string tab in AllTabs)
        {
            Button button = new(this, tab == "Information" ? "Info" : tab, toggle: true);
            button.Click += () => _player.DrawerTab = tab;
            _tabs[tab] = button;
        }
        _close = new Button(this, "✕");
        _close.Click += () => _player.IsQueueOpen = false;
        _title = new Label(this);
        _status = new Label(this, wrap: true) { IsSecondaryText = true };

        QueueList = new ListView(this);
        QueueList.AddColumn("#", 36);
        QueueList.AddColumn("Title", 264);
        QueueList.CellText = QueueCell;
        QueueList.ItemActivated += index =>
        {
            if (QueueItemAt(index) is { } item) _player.SelectQueueItemCommand.Execute(item.Token);
        };
        QueueList.KeyDown += key =>
        {
            if (key == VK.VK_DELETE && QueueItemAt(QueueList.SelectedIndex) is { } item)
                _player.RemoveQueueItemCommand.Execute(item.Token);
        };
        _repeat = new Button(this, _player.RepeatLabel);
        _shuffle = new Button(this, _player.ShuffleLabel);
        _clearQueue = new Button(this, "Clear");
        _repeat.Click += () => _player.CycleRepeatCommand.Execute(null);
        _shuffle.Click += () => _player.ToggleShuffleCommand.Execute(null);
        _clearQueue.Click += () => _player.ClearQueueCommand.Execute(null);

        _titles = new ComboBox(this);
        _titles.SelectionChanged += index =>
        {
            if (index >= 0 && index < _player.Titles.Count) _player.SelectTitleCommand.Execute(_player.Titles[index].Id);
        };
        _choices = new ListView(this);
        _choices.AddColumn(string.Empty, 28);
        _choices.AddColumn("Name", 272);
        _choices.CellText = (row, column) => row < _choiceItems.Count
            ? column == 0 ? (_choiceItems[row].Selected ? "✓" : string.Empty) : _choiceItems[row].Label
            : string.Empty;
        _choices.ItemActivated += Choose;
        _delayLabel = new Label(this);
        _delay = new NumberBox(this, -MediaDelayPolicy.MaximumMilliseconds, MediaDelayPolicy.MaximumMilliseconds, MediaDelayPolicy.StepMilliseconds);
        _delay.Committed += value =>
        {
            if (_player.IsAudioTab) _player.AudioDelayMilliseconds = (int)value;
            else _player.SubtitleDelayMilliseconds = (int)value;
        };
        _resetDelay = new Button(this, "Reset");
        _resetDelay.Click += () => (_player.IsAudioTab ? _player.ResetAudioDelayCommand : _player.ResetSubtitleDelayCommand).Execute(null);
        _addFile = new Button(this, "Add file…");
        _addFile.Click += () => (_player.IsAudioTab ? _player.AttachExternalAudioCommand : _player.AttachExternalSubtitleCommand).Execute(null);

        _speedText = new Label(this);
        _speed = new Slider(this, 7);
        _speed.Changed += value => _player.PlaybackSpeed = PlayerPresentationViewModel.MinimumSliderSpeed + value * .25;
        Show();
    }

    public ListView QueueList { get; }

    public bool IsVisible
    {
        set => ShowWindow(Handle, value ? SW.SW_SHOWNA : SW.SW_HIDE);
    }

    public QueueItem? QueueItemAt(int index) => index >= 0 && index < _queueItems.Count ? _queueItems[index] : null;

    public void SetBounds(int x, int y, int width, int height) =>
        SetWindowPos(Handle, HWND.NULL, x, y, Math.Max(0, width), Math.Max(0, height), SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);

    public void Refresh()
    {
        string tab = _player.DrawerTab;
        IReadOnlyList<string> visible = _player.VisibleDrawerTabs;
        foreach ((string name, Button button) in _tabs)
        {
            button.IsVisible = visible.Contains(name);
            button.IsChecked = name == tab;
        }
        bool empty = tab switch
        {
            "Chapters" => _player.Chapters.Count == 0,
            "Audio" => _player.AudioTracks.Count == 0,
            "Subtitles" => _player.SubtitleTracks.Count == 0,
            _ => true,
        };
        Control[] page = Page(tab, empty);
        foreach (Control control in Pages)
            control.IsVisible = page.Contains(control);
        // Another tab shows other choices.
        if (tab != _layout.Split(' ')[0]) _choiceSource = null;
        if (tab is not ("Audio" or "Subtitles")) _shownDelay = null;

        switch (tab)
        {
            case "Queue":
                SetText(_title, $"Queue · {_player.QueueSummaryText}");
                SetText(_repeat, _player.RepeatLabel);
                SetText(_shuffle, _player.ShuffleLabel);
                _clearQueue.IsEnabled = _player.HasQueueItems;
                if (!ReferenceEquals(_queueItems, _player.VisibleQueueItems))
                {
                    _queueItems = _player.VisibleQueueItems;
                    QueueList.ItemCount = _queueItems.Count;
                }
                QueueList.Invalidate();
                break;
            case "Chapters":
                SetText(_title, "Titles and chapters");
                if (!ReferenceEquals(_titleSource, _player.Titles))
                {
                    _titleSource = _player.Titles;
                    _titles.SetItems([.. _player.Titles.Select(title => title.Label)]);
                    _titles.SelectedIndex = IndexOfSelected(_player.Titles.Select(title => title.IsSelected));
                }
                SetChoices(_player.Chapters, () => [.. _player.Chapters.Select(chapter => (chapter.Id, chapter.Label, chapter.IsSelected))]);
                SetStatus("Open media to select titles and chapters.", "This media has no titles or chapters.");
                break;
            case "Audio" or "Subtitles":
                bool audio = tab == "Audio";
                SetText(_title, audio ? "Audio tracks" : "Subtitle tracks");
                IReadOnlyList<MediaTrack> tracks = audio ? _player.AudioTracks : _player.SubtitleTracks;
                SetChoices(tracks, () => [.. tracks.Select(track => (track.Id, track.Label, track.IsSelected))]);
                SetStatus(audio ? "Open media to select audio tracks." : "Open media to select subtitle tracks.",
                    audio ? "No audio tracks are available." : "No subtitle tracks are available.");
                SetText(_delayLabel, audio ? "Audio delay (ms)" : "Subtitle delay (ms)");
                int delay = audio ? _player.AudioDelayMilliseconds : _player.SubtitleDelayMilliseconds;
                if (_shownDelay != delay) _delay.Value = (_shownDelay = delay).Value;
                _delay.IsEnabled = _resetDelay.IsEnabled = _player.CanAdjustDelays;
                _addFile.IsEnabled = (audio ? _player.AttachExternalAudioCommand : _player.AttachExternalSubtitleCommand).CanExecute(null);
                break;
            case "Playback":
                SetText(_title, "Playback");
                SetText(_speedText, $"Speed {_player.PlaybackRateText}");
                _speed.Value = (int)Math.Round((_player.PlaybackSpeed - PlayerPresentationViewModel.MinimumSliderSpeed) / .25);
                break;
            default:
                SetText(_title, tab == "Video" ? "Video" : "Media information");
                SetText(_status, "Not available yet with VLC 4.");
                break;
        }
        string layout = $"{tab} {visible.Count} {_titles.IsVisible} {_status.IsVisible}";
        if (layout == _layout) return;
        _layout = layout;
        Relayout();
    }

    protected override void OnLayout(int width, int height)
    {
        int margin = Scale(12), gap = Scale(8), row = Scale(28);
        int inner = width - 2 * margin;
        // The tab row, with the close button at its end.
        IReadOnlyList<string> visible = _player.VisibleDrawerTabs;
        int closeWidth = row, tabWidth = (inner - closeWidth - gap) / Math.Max(1, visible.Count);
        for (int index = 0; index < visible.Count; index++)
            _tabs[visible[index]].SetBounds(margin + index * tabWidth, margin, tabWidth - Scale(2), row);
        _close.SetBounds(width - margin - closeWidth, margin, closeWidth, row);
        int top = margin + row + gap;
        _title.SetBounds(margin, top, inner, row);
        top += row + gap;
        int bottom = height - margin;

        switch (_player.DrawerTab)
        {
            case "Queue":
                int third = (inner - 2 * gap) / 3;
                _repeat.SetBounds(margin, bottom - row, third, row);
                _shuffle.SetBounds(margin + third + gap, bottom - row, third, row);
                _clearQueue.SetBounds(margin + 2 * (third + gap), bottom - row, inner - 2 * (third + gap), row);
                QueueList.SetBounds(margin, top, inner, bottom - row - gap - top);
                QueueList.FitColumns();
                break;
            case "Chapters":
                if (_player.Titles.Count > 0)
                {
                    _titles.SetBounds(margin, top, inner, row);
                    top += row + gap;
                }
                LayoutChoices(top, bottom, inner, margin);
                break;
            case "Audio" or "Subtitles":
                _addFile.SetBounds(margin, bottom - row, inner, row);
                bottom -= row + gap;
                int box = Scale(96), reset = Scale(72);
                _delayLabel.SetBounds(margin, bottom - row, inner - box - reset - 2 * gap, row);
                _delay.SetBounds(width - margin - reset - gap - box, bottom - row, box, row);
                _resetDelay.SetBounds(width - margin - reset, bottom - row, reset, row);
                LayoutChoices(top, bottom - row - gap, inner, margin);
                break;
            case "Playback":
                _speedText.SetBounds(margin, top, inner, row);
                _speed.SetBounds(margin, top + row, inner, row);
                break;
            default:
                _status.SetBounds(margin, top, inner, Scale(60));
                break;
        }
    }

    private Control[] Pages =>
        [QueueList, _repeat, _shuffle, _clearQueue, _titles, _choices, _status, _delayLabel, _delay, _resetDelay, _addFile, _speedText, _speed];

    // A list of choices, or the status line where it is empty.
    private Control[] Page(string tab, bool empty) => tab switch
    {
        "Queue" => [QueueList, _repeat, _shuffle, _clearQueue],
        "Chapters" => _player.Titles.Count > 0 ? [_titles, empty ? _status : _choices] : [empty ? _status : _choices],
        "Audio" or "Subtitles" => [empty ? _status : _choices, _delayLabel, _delay, _resetDelay, _addFile],
        "Playback" => [_speedText, _speed],
        _ => [_status],
    };

    private void LayoutChoices(int top, int bottom, int inner, int margin)
    {
        _choices.SetBounds(margin, top, inner, bottom - top);
        _choices.FitColumns();
        _status.SetBounds(margin, top, inner, Scale(60));
    }

    private void SetChoices(object source, Func<IReadOnlyList<(string, string, bool)>> items)
    {
        if (ReferenceEquals(source, _choiceSource)) return;
        _choiceSource = source;
        _choiceItems = items();
        _choices.ItemCount = _choiceItems.Count;
        _choices.Invalidate();
    }

    private void SetStatus(string unavailable, string none) =>
        SetText(_status, _player.IsMediaCapabilitiesLoading ? "Loading media controls…" : _player.AreMediaControlsUnavailable ? unavailable : none);

    private void Choose(int index)
    {
        if (index < 0 || index >= _choiceItems.Count) return;
        string id = _choiceItems[index].Id;
        (_player.DrawerTab switch
        {
            "Chapters" => _player.SelectChapterCommand,
            "Audio" => _player.SelectAudioTrackCommand,
            _ => _player.SelectSubtitleTrackCommand,
        }).Execute(id);
    }

    private string QueueCell(int row, int column)
    {
        if (QueueItemAt(row) is not { } item) return string.Empty;
        return column == 0
            // The item that plays shows a play triangle instead of its number.
            ? (item.IsCurrent ? "▶" : (item.Index + 1).ToString(CultureInfo.CurrentCulture))
            : item.Name;
    }

    private static int IndexOfSelected(IEnumerable<bool> selected) => selected.Select((on, index) => on ? index : -1).FirstOrDefault(index => index >= 0, -1);

    private static void SetText(Control control, string text)
    {
        if (control.Text != text) control.Text = text;
    }
}
