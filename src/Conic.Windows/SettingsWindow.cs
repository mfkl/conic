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
    private readonly ScrollPanel _page;
    private readonly Label _error;
    private readonly Button _resetPage;
    private readonly Button _resetAll;
    private readonly List<SectionView> _sections = [];
    private ShortcutsView? _shortcuts;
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
        _page = new ScrollPanel(this) { Arrange = ArrangePage };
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
        _page.SetBounds(left, top, width - left, bottom - gap - top);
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
        foreach (SectionView section in _sections)
            section.Destroy();
        _sections.Clear();
        _shortcuts?.Destroy();
        _shortcuts = null;

        SettingsPage page = _settings.SelectedPage;
        _title.Text = _settings.HasSettingsResults ? page.Title : "No settings match the search";
        if (_settings.HasSettingsResults)
        {
            foreach (SettingSection section in SettingsLayout.SectionsOf(page.Name))
            {
                _sections.Add(new SectionView(_page, section, _settings));
                // The shared layout leaves the shortcuts section empty.
                if (page.Name == "Controls" && section.Rows.Count == 0)
                    _shortcuts = new ShortcutsView(_page, _settings);
            }
        }
        _page.ResetScroll();
        RefreshPage(force: true);
    }

    private void RefreshPage(bool force = false)
    {
        bool moved = force;
        foreach (SectionView section in _sections)
            moved |= section.Refresh(_settings);
        _shortcuts?.Refresh();
        _resetPage.IsEnabled = _settings.CanResetPage;
        string error = _settings.ErrorMessage ?? string.Empty;
        if (_error.Text != error) _error.Text = error;
        if (moved) _page.Rearrange();
    }

    private int ArrangePage(int width, int top)
    {
        int margin = Scale(24), y = top + Scale(4);
        int content = Math.Max(0, width - 2 * margin);
        bool first = true;
        foreach (SectionView section in _sections)
        {
            if (!section.IsShown && !(section.IsShortcuts && _shortcuts is not null)) continue;
            if (!first) y += Scale(18);
            first = false;
            y += section.ArrangeHeading(margin, y, content);
            foreach (RowView row in section.Rows)
            {
                if (!row.IsShown) continue;
                y += row.Arrange(margin, y, content) + Scale(4);
            }
            if (section.IsShortcuts && _shortcuts is not null)
                y += _shortcuts.Arrange(margin, y, content) + Scale(14);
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

        public void Destroy()
        {
            _heading.Destroy();
            foreach (RowView row in rows)
                row.Destroy();
        }
    }
}
