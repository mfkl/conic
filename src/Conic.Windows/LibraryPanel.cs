using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

// The library on the right, in place of the drawer: recent media, favorites and resume positions.
internal sealed unsafe class LibraryPanel : Window
{
    private static readonly string[] Tabs = ["Recent", "Favorites", "Resume"];
    private readonly PlayerPresentationViewModel _player;
    private readonly Dictionary<string, Button> _tabs = [];
    private readonly Button _close;
    private readonly Label _title;
    private readonly Button _favoriteCurrent;
    private readonly ListView _list;
    private readonly Label _empty;
    private readonly Button _remove;
    private readonly Button _clear;
    private readonly Label _prompt;
    private readonly Button _cancel;
    private readonly Button _clearAll;
    private readonly Label _about;
    private IReadOnlyList<(string Source, string Name, string Position)> _rows = [];
    private object? _shownSource;
    private bool _confirming;
    private string _layout = string.Empty;
    private RECT _tabTrack;

    public LibraryPanel(Window parent, PlayerPresentationViewModel player) : base(parent, 0)
    {
        _player = player;
        foreach (string tab in Tabs)
        {
            Button button = new(this, tab, toggle: true, style: ButtonStyle.Segment);
            button.Click += () => _player.LibraryTab = tab;
            _tabs[tab] = button;
        }
        _close = new Button(this, "Close", style: ButtonStyle.Flat, icon: "Close");
        _close.Click += () => _player.IsLibraryOpen = false;
        _title = new Label(this);
        _favoriteCurrent = new Button(this, PlayerText.LibraryFavoriteCurrent);
        _favoriteCurrent.Click += () => _player.Registry.Execute(PlayerCommandId.AddFavorite);
        _list = new ListView(this);
        _list.AddColumn("Name", 220);
        _list.AddColumn("Position", 80);
        _list.CellText = (row, column) => row < _rows.Count ? column == 0 ? _rows[row].Name : _rows[row].Position : string.Empty;
        _list.ItemActivated += Open;
        _list.KeyDown += key =>
        {
            if (key == VK.VK_DELETE) Remove();
        };
        _empty = new Label(this, wrap: true) { IsSecondaryText = true };
        _remove = new Button(this, "Remove", style: ButtonStyle.Flat);
        _remove.Click += Remove;
        _clear = new Button(this, PlayerText.LibraryClear, style: ButtonStyle.Flat);
        _clear.Click += () => Confirm(true);
        _prompt = new Label(this, PlayerText.LibraryClearPrompt);
        _cancel = new Button(this, PlayerText.LibraryCancel);
        _cancel.Click += () => Confirm(false);
        _clearAll = new Button(this, PlayerText.LibraryClearAll);
        _clearAll.Click += () =>
        {
            _player.Registry.Execute(PlayerCommandId.ClearLibrary);
            Confirm(false);
        };
        _about = new Label(this, $"{PlayerText.LibraryDescription} {PlayerText.LibraryPrivacy}", wrap: true) { IsSecondaryText = true };
        Show();
    }

    public bool IsVisible
    {
        set => ShowWindow(Handle, value ? SW.SW_SHOWNA : SW.SW_HIDE);
    }

    public void SetBounds(int x, int y, int width, int height) =>
        SetWindowPos(Handle, HWND.NULL, x, y, Math.Max(0, width), Math.Max(0, height), SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);

    public void Refresh()
    {
        string tab = _player.LibraryTab;
        foreach ((string name, Button button) in _tabs) button.IsChecked = name == tab;
        (string title, string empty, object source) = tab switch
        {
            "Favorites" => (PlayerText.LibraryFavorites, PlayerText.LibraryNoFavorites, (object)_player.FavoriteItems),
            "Resume" => (PlayerText.LibraryResume, PlayerText.LibraryNoResume, _player.ResumeItems),
            _ => (PlayerText.LibraryRecent, PlayerText.LibraryNoRecent, _player.RecentItems),
        };
        SetText(_title, title);
        SetText(_empty, empty);
        if (!ReferenceEquals(source, _shownSource))
        {
            _shownSource = source;
            _rows = source switch
            {
                IReadOnlyList<FavoriteMediaEntry> favorites => [.. favorites.Select(entry => (entry.Source, entry.DisplayName, string.Empty))],
                IReadOnlyList<ResumeEntry> resume => [.. resume.Select(entry => (entry.Source, NameOf(entry.Source), Format(entry.Position)))],
                IReadOnlyList<RecentMediaEntry> recent => [.. recent.Select(entry => (entry.Source, entry.DisplayName, string.Empty))],
                _ => [],
            };
            _list.ItemCount = _rows.Count;
        }
        _list.IsVisible = _rows.Count > 0;
        _empty.IsVisible = _rows.Count == 0;
        _favoriteCurrent.IsVisible = tab == "Favorites" && !_player.IsCurrentFavorite && _player.Registry.CanExecute(PlayerCommandId.AddFavorite);
        _remove.IsVisible = _clear.IsVisible = !_confirming;
        _remove.IsEnabled = _rows.Count > 0;
        _clear.IsEnabled = _player.HasLibraryItems;
        _prompt.IsVisible = _cancel.IsVisible = _clearAll.IsVisible = _confirming;
        string layout = $"{_confirming} {_favoriteCurrent.IsVisible}";
        if (layout == _layout) return;
        _layout = layout;
        Relayout();
    }

    protected override void OnLayout(int width, int height)
    {
        int margin = Scale(12), gap = Scale(8), row = Scale(28);
        int inner = width - 2 * margin;
        int inset = Scale(3);
        _tabTrack = new RECT { left = margin, top = margin, right = width - margin - row - gap, bottom = margin + row };
        int tabWidth = (_tabTrack.right - _tabTrack.left - 2 * inset) / Tabs.Length;
        for (int index = 0; index < Tabs.Length; index++)
            _tabs[Tabs[index]].SetBounds(margin + inset + index * tabWidth, margin + inset, tabWidth, row - 2 * inset);
        InvalidateRect(Handle, null, true);
        _close.SetBounds(width - margin - row, margin, row, row);
        int top = margin + row + gap;
        _title.SetBounds(margin, top, inner, row);
        top += row + gap;
        if (_favoriteCurrent.IsVisible)
        {
            _favoriteCurrent.SetBounds(margin, top, inner, row);
            top += row + gap;
        }

        int bottom = height - margin;
        int about = Scale(104);
        _about.SetBounds(margin, bottom - about, inner, about);
        bottom -= about + gap;
        int half = (inner - gap) / 2;
        if (_confirming)
        {
            _cancel.SetBounds(margin, bottom - row, half, row);
            _clearAll.SetBounds(margin + half + gap, bottom - row, inner - half - gap, row);
            bottom -= row + gap;
            _prompt.SetBounds(margin, bottom - row, inner, row);
        }
        else
        {
            _remove.SetBounds(margin, bottom - row, half, row);
            _clear.SetBounds(margin + half + gap, bottom - row, inner - half - gap, row);
        }
        bottom -= row + gap;
        _list.SetBounds(margin, top, inner, bottom - top);
        _list.FitColumns();
        _empty.SetBounds(margin, top, inner, Scale(60));
    }

    protected override LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message != WM.WM_PAINT) return null;
        PAINTSTRUCT paint;
        HDC context = BeginPaint(Handle, &paint);
        Button.PaintSegmentTrack(this, context, _tabTrack);
        EndPaint(Handle, &paint);
        return 0;
    }

    private void Open(int index)
    {
        if (index < 0 || index >= _rows.Count) return;
        _player.Registry.Execute(PlayerCommandId.OpenRecent, _rows[index].Source);
        _player.IsLibraryOpen = false;
    }

    private void Remove()
    {
        int index = _list.SelectedIndex;
        if (index < 0 || index >= _rows.Count) return;
        PlayerCommandId command = _player.LibraryTab switch
        {
            "Favorites" => PlayerCommandId.RemoveFavorite,
            "Resume" => PlayerCommandId.RemoveResume,
            _ => PlayerCommandId.RemoveRecent,
        };
        _player.Registry.Execute(command, _rows[index].Source);
    }

    private void Confirm(bool confirming)
    {
        _confirming = confirming;
        Refresh();
    }

    private static string NameOf(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) && !uri.IsFile ? source : Path.GetFileName(source);

    private static string Format(TimeSpan position) => position.ToString(position.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    private static void SetText(Control control, string text)
    {
        if (control.Text != text) control.Text = text;
    }
}
