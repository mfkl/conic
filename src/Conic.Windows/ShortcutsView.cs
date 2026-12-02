using Conic.ViewModels;
using Conic.Win32;
using Player.Application;

namespace Conic.Windows;

internal sealed class ShortcutsView
{
    private readonly Window _page;
    private readonly SettingsViewModel _settings;
    private readonly ListView _list;
    private readonly Label _keyLabel;
    private readonly KeyBox _key;
    private readonly Button _assign;
    private readonly Button _reset;
    private readonly Button _resetAll;
    private IReadOnlyList<ShortcutRow> _rows = [];
    private string? _pending;

    public ShortcutsView(Window page, SettingsViewModel settings)
    {
        (_page, _settings) = (page, settings);
        _list = new ListView(page);
        _list.AddColumn("Command", 220);
        _list.AddColumn("Category", 100);
        _list.AddColumn("Shortcut", 120);
        _list.CellText = Cell;
        _keyLabel = new Label(page, "New shortcut");
        _key = new KeyBox(page);
        _assign = new Button(page, "Assign");
        _reset = new Button(page, "Reset");
        _resetAll = new Button(page, "Reset all shortcuts");

        _list.SelectionChanged += _ => ShowSelected();
        _list.ItemActivated += _ => _key.Focus();
        _key.KeyPressed += key =>
        {
            if (Keys.Gesture((nuint)key) is not { } gesture) return;
            _pending = gesture;
            _key.Text = PlayerShortcutPolicy.Display(gesture);
            _assign.IsEnabled = Selected is not null;
        };
        _assign.Click += Assign;
        _reset.Click += () =>
        {
            if (Selected is { } row) _settings.ResetShortcut(row.Command);
        };
        _resetAll.Click += () => _settings.ResetAllShortcutsCommand.Execute(null);
        Refresh();
    }

    private ShortcutRow? Selected => _list.SelectedIndex is int index && index >= 0 && index < _rows.Count ? _rows[index] : null;

    private IEnumerable<Control> Controls => [_list, _keyLabel, _key, _assign, _reset, _resetAll];

    public void Refresh()
    {
        PlayerCommandId? selected = Selected?.Command;
        _rows = _settings.EditableShortcutRows;
        _list.ItemCount = _rows.Count;
        _list.Invalidate();
        int index = selected is { } command ? _rows.ToList().FindIndex(row => row.Command == command) : -1;
        if (index >= 0) _list.Select(index);
        ShowSelected();
    }

    public int Arrange(int x, int y, int width)
    {
        int line = _page.Scale(24), gap = _page.Scale(8), listHeight = _page.Scale(280);
        _list.SetBounds(x, y, width, listHeight);
        _list.FitColumns();
        y += listHeight + gap;
        int labelWidth = _keyLabel.MeasureText().cx;
        _keyLabel.SetBounds(x, y, labelWidth, line);
        int left = x + labelWidth + gap, keyWidth = _page.Scale(140), button = _page.Scale(80);
        _key.SetBounds(left, y, keyWidth, line);
        _assign.SetBounds(left + keyWidth + gap, y - 1, button, line + 2);
        _reset.SetBounds(left + keyWidth + 2 * gap + button, y - 1, button, line + 2);
        int all = _resetAll.MeasureText().cx + _page.Scale(32);
        _resetAll.SetBounds(x + width - all, y - 1, all, line + 2);
        return listHeight + gap + line;
    }

    public void Destroy()
    {
        foreach (Control control in Controls)
            control.Destroy();
    }

    private string Cell(int row, int column)
    {
        if (row < 0 || row >= _rows.Count) return string.Empty;
        ShortcutRow shortcut = _rows[row];
        return column switch
        {
            0 => shortcut.Name,
            1 => shortcut.Category,
            _ => shortcut.PendingGesture,
        };
    }

    private void ShowSelected()
    {
        _pending = null;
        ShortcutRow? row = Selected;
        _key.Text = row?.PendingGesture ?? string.Empty;
        _key.IsEnabled = row is not null;
        _assign.IsEnabled = false;
        _reset.IsEnabled = row is not null && row.PendingGesture != row.DefaultGesture;
    }

    private void Assign()
    {
        if (Selected is not { } row || _pending is null) return;
        string previous = row.PendingGesture;
        row.PendingGesture = PlayerShortcutPolicy.Display(_pending);
        // Refused: a clash or an invalid key.
        if (!_settings.SaveShortcut(row))
            row.PendingGesture = previous;
        Refresh();
    }
}
