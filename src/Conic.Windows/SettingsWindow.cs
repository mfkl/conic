using System.ComponentModel;
using Conic.ViewModels;
using Conic.Win32;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal sealed unsafe class SettingsWindow : Window
{
    private const int IDCANCEL = 2;
    private readonly SettingsViewModel _settings;
    private readonly TextBox _search;
    private readonly TreeView _pages;
    private readonly Label _title;
    private readonly Label _error;
    private readonly Button _resetPage;
    private readonly Button _resetAll;
    // Each page is built when first shown and kept.
    private readonly Dictionary<string, PageView> _views = [];
    private PageView? _view;
    private RECT _pageBounds;
    private bool _refreshPending;

    public SettingsWindow(Window owner, SettingsViewModel settings)
        : base(owner, "Settings", 900, 640, minimumWidth: 640, minimumHeight: 420, surface: Surface.Page)
    {
        _settings = settings;
        _search = new TextBox(this) { Placeholder = "Search settings" };
        _search.TextChanged += text => _settings.Search = text;
        _pages = new TreeView(this);
        _pages.Selected += index => _settings.SelectedPage = _settings.Pages[index];
        _title = new Label(this) { FontRole = FontRole.Heading };
        _error = new Label(this);
        _resetPage = new Button(this, "Reset page");
        _resetPage.Click += () => _settings.ResetPageCommand.Execute(null);
        _resetAll = new Button(this, "Reset all…");
        _resetAll.Click += ResetAll;
        _settings.PropertyChanged += OnSettingsChanged;
        FillPages();
        BuildPage();
        CenterOn(owner);
    }

    public event Action? Closed;

    protected override void OnLayout(int width, int height)
    {
        int margin = Scale(12), gap = Scale(8), line = Scale(26);
        int navigation = Scale(220);
        _search.SetBounds(margin, margin, navigation, line);
        _pages.SetBounds(margin, margin + line + gap, navigation, height - 2 * margin - line - gap);

        int left = margin + navigation + Scale(12);
        int titleHeight = Scale(40);
        _title.SetBounds(left + Scale(24), margin - Scale(4), width - left - Scale(24) - margin, titleHeight);
        int button = Scale(110), bottom = height - margin - line;
        _resetAll.SetBounds(width - margin - button, bottom, button, line);
        _resetPage.SetBounds(width - margin - 2 * button - gap, bottom, button, line);
        _error.SetBounds(left + Scale(24), bottom, Math.Max(0, width - margin - 2 * button - 2 * gap - left - Scale(24)), line);
        int top = margin + titleHeight;
        _pageBounds = new RECT { left = left, top = top, right = width, bottom = bottom - gap };
        _view?.Panel.SetBounds(left, top, width - left, bottom - gap - top);
    }

    protected override void OnMenuCommand(int id)
    {
        // Escape
        if (id == IDCANCEL) Close();
    }

    protected override void OnClosed()
    {
        _settings.PropertyChanged -= OnSettingsChanged;
        Closed?.Invoke();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SettingsViewModel.FilteredPages):
                FillPages();
                return;
            case nameof(SettingsViewModel.SelectedPage):
                _pages.Select(IndexOf(_settings.SelectedPage));
                BuildPage();
                return;
        }
        // One refresh per batch of notifications.
        if (_refreshPending) return;
        _refreshPending = true;
        UiThread.Instance.Post(() =>
        {
            _refreshPending = false;
            if (Handle != HWND.NULL) RefreshPage();
        });
    }

    private int IndexOf(SettingsPage page)
    {
        for (int index = 0; index < _settings.Pages.Count; index++)
        {
            if (ReferenceEquals(_settings.Pages[index], page)) return index;
        }
        return -1;
    }

    private void FillPages()
    {
        _pages.Clear();
        string? group = null;
        foreach (SettingsPage page in _settings.FilteredPages)
        {
            if (page.Group != group)
            {
                group = page.Group;
                _pages.AddGroup(group);
            }
            _pages.AddItem(page.Name, IndexOf(page));
        }
        _pages.Select(IndexOf(_settings.SelectedPage));
    }

    private void BuildPage()
    {
        SettingsPage page = _settings.SelectedPage;
        _title.Text = _settings.HasSettingsResults ? page.Title : "No settings match the search";
        string key = _settings.HasSettingsResults ? page.Name : string.Empty;
        bool created = !_views.TryGetValue(key, out PageView? view);
        if (view is null) _views[key] = view = new PageView(new ScrollPanel(this));
        // Built, filled and laid out unseen, then drawn once.
        view.Panel.Freeze();
        // Before the rows: the window may have been resized since, and a new page lays out once.
        view.Panel.SetBounds(_pageBounds.left, _pageBounds.top, _pageBounds.right - _pageBounds.left, _pageBounds.bottom - _pageBounds.top);
        if (created && key.Length > 0)
        {
            view.Panel.Arrange = (width, top) => ArrangePage(view, width, top);
            foreach (SettingSection section in SettingsLayout.SectionsOf(page.Name))
            {
                view.Sections.Add(new SectionView(view.Panel, section, _settings));
                // The shared layout leaves the shortcuts section empty.
                if (page.Name == "Controls" && section.Rows.Count == 0)
                    view.Shortcuts = new ShortcutsView(view.Panel, _settings);
            }
        }
        view.Panel.ResetScroll();
        _view = view;
        RefreshPage(force: true);
        view.Panel.Thaw();
        foreach (PageView other in _views.Values)
            ShowWindow(other.Panel.Handle, other == view ? SW.SW_SHOW : SW.SW_HIDE);
    }

    private void RefreshPage(bool force = false)
    {
        if (_view is not { } view) return;
        bool moved = force;
        foreach (SectionView section in view.Sections)
            moved |= section.Refresh(_settings);
        view.Shortcuts?.Refresh();
        _resetPage.IsEnabled = _settings.CanResetPage;
        string error = _settings.ErrorMessage ?? string.Empty;
        if (_error.Text != error) _error.Text = error;
        if (moved) view.Panel.Rearrange();
    }

    private int ArrangePage(PageView view, int width, int top)
    {
        int margin = Scale(24), y = top + Scale(4);
        int content = Math.Max(0, width - 2 * margin);
        bool first = true;
        foreach (SectionView section in view.Sections)
        {
            if (!section.IsShown && !(section.IsShortcuts && view.Shortcuts is not null)) continue;
            if (!first) y += Scale(18);
            first = false;
            y += section.ArrangeHeading(margin, y, content);
            foreach (RowView row in section.Rows)
            {
                if (!row.IsShown) continue;
                y += row.Arrange(margin, y, content) + Scale(4);
            }
            if (section.IsShortcuts && view.Shortcuts is not null)
                y += view.Shortcuts.Arrange(margin, y, content) + Scale(14);
        }
        return y - top + Scale(12);
    }

    private void ResetAll()
    {
        int answer;
        fixed (char* text = "Reset every setting to its default, the shortcuts included?", caption = "Settings")
            answer = MessageBoxW(Handle, text, caption, MB.MB_YESNO | MB.MB_ICONWARNING | MB.MB_DEFBUTTON2);
        if (answer != IDYES) return;
        // The command's first call only asks; the user already answered.
        if (!_settings.ConfirmReset) _settings.ResetAllCommand.Execute(null);
        _settings.ResetAllCommand.Execute(null);
    }

    private sealed class PageView(ScrollPanel panel)
    {
        public ScrollPanel Panel { get; } = panel;

        public List<SectionView> Sections { get; } = [];

        public ShortcutsView? Shortcuts { get; set; }
    }

    private sealed class SectionView
    {
        private readonly Window page;
        private readonly SettingSection section;
        private readonly Label _heading;
        private readonly List<RowView> rows;

        public SectionView(Window page, SettingSection section, SettingsViewModel settings)
        {
            (this.page, this.section) = (page, section);
            // Before its rows, for screen readers.
            _heading = new Label(page, section.Title) { FontRole = FontRole.Bold };
            rows = section.Rows.Select(row => RowView.Create(page, row, settings)).ToList();
        }

        public IReadOnlyList<RowView> Rows => rows;

        public bool IsShortcuts => section.Rows.Count == 0;

        public bool IsShown { get; private set; } = true;

        public bool Refresh(SettingsViewModel settings)
        {
            bool moved = false;
            foreach (RowView row in rows)
                moved |= row.Refresh();
            bool shown = section.IsVisible(settings) && (IsShortcuts || rows.Any(row => row.IsShown));
            if (shown != IsShown)
            {
                IsShown = shown;
                _heading.IsVisible = shown || IsShortcuts;
                moved = true;
            }
            return moved;
        }

        public int ArrangeHeading(int x, int y, int width)
        {
            int height = page.Scale(28);
            _heading.SetBounds(x, y, width, height);
            return height + page.Scale(6);
        }
    }
}
