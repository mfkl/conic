using System.ComponentModel;
using Player.Application;
using Conic.ViewModels;
using Conic.Win32;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

// VLC's Tools › Messages. Not owned, so it may sit behind the player.
internal sealed unsafe class MessagesWindow : Window
{
    private const int IDCANCEL = 2;
    private const nuint RefreshTimer = 1, NoticeTimer = 2;
    private readonly MessagesViewModel _messages;
    private readonly Label _verbosityLabel;
    private readonly ComboBox _verbosity;
    private readonly TextBox _filter;
    private readonly Button _clear;
    private readonly Button _copy;
    private readonly Button _save;
    private readonly ListView _list;
    private readonly Label _status;
    private readonly CheckBox _follow;
    private string? _notice;

    public MessagesWindow(MessagesViewModel messages)
        : base("Messages", 900, 560, minimumWidth: 560, minimumHeight: 320)
    {
        _messages = messages;
        _verbosityLabel = new Label(this, "Verbosity");
        _verbosity = new ComboBox(this);
        _verbosity.SetItems([.. messages.VerbosityChoices.Select(choice => choice.Label)]);
        _verbosity.SelectedIndex = messages.SelectedVerbosity.Level;
        _verbosity.SelectionChanged += index => _messages.SelectedVerbosity = _messages.VerbosityChoices[index];
        _filter = new TextBox(this) { Placeholder = "Filter" };
        _filter.TextChanged += text => _messages.Filter = text;
        _clear = new Button(this, "Clear");
        _clear.Click += _messages.Clear;
        _copy = new Button(this, "Copy");
        _copy.Click += Copy;
        _save = new Button(this, "Save…");
        _save.Click += Save;
        _list = new ListView(this);
        _list.AddColumn("Time", 90);
        _list.AddColumn("Type", 60);
        _list.AddColumn("Source", 150);
        _list.AddColumn("Message", 560);
        _list.CellText = Cell;
        _status = new Label(this) { IsSecondaryText = true };
        _follow = new CheckBox(this, "Follow new messages") { IsChecked = true };
        _messages.PropertyChanged += OnMessagesChanged;
        ShowMessages();
        SetTimer(Handle, RefreshTimer, 250, null);
    }

    public event Action? Closed;

    protected override void OnLayout(int width, int height)
    {
        int margin = Scale(12), gap = Scale(8), row = Scale(26);
        int label = Scale(64), combo = Scale(180), button = Scale(80);
        _verbosityLabel.SetBounds(margin, margin, label, row);
        _verbosity.SetBounds(margin + label, margin, combo, row);
        int right = width - margin;
        foreach (Button action in new[] { _save, _copy, _clear })
        {
            right -= button;
            action.SetBounds(right, margin, button, row);
            right -= gap;
        }
        int filter = margin + label + combo + gap;
        _filter.SetBounds(filter, margin, Math.Max(0, right - filter), row);
        int bottom = height - margin - row;
        int follow = _follow.PreferredWidth;
        _follow.SetBounds(width - margin - follow, bottom, follow, row);
        _status.SetBounds(margin, bottom, Math.Max(0, width - 2 * margin - follow - gap), row);
        int top = margin + row + gap;
        _list.SetBounds(margin, top, width - 2 * margin, bottom - gap - top);
        _list.FitColumns();
    }

    protected override void OnMenuCommand(int id)
    {
        // Escape
        if (id == IDCANCEL) Close();
    }

    protected override LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == WM.WM_TIMER && wParam == RefreshTimer)
        {
            if (_messages.Refresh() > 0) ShowMessages();
            return 0;
        }
        if (message == WM.WM_TIMER && wParam == NoticeTimer)
        {
            KillTimer(Handle, NoticeTimer);
            _notice = null;
            ShowMessages();
            return 0;
        }
        return null;
    }

    protected override void OnClosed()
    {
        KillTimer(Handle, RefreshTimer);
        KillTimer(Handle, NoticeTimer);
        _messages.PropertyChanged -= OnMessagesChanged;
        Closed?.Invoke();
    }

    private string Cell(int row, int column)
    {
        if (row >= _messages.Messages.Count) return string.Empty;
        EngineMessage message = _messages.Messages[row];
        return column switch
        {
            0 => message.Time.ToString("HH:mm:ss.fff"),
            1 => message.TypeName,
            2 => message.Source,
            _ => message.Text,
        };
    }

    private void OnMessagesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MessagesViewModel.Messages) or nameof(MessagesViewModel.Summary)) ShowMessages();
    }

    private void ShowMessages()
    {
        int count = _messages.Messages.Count;
        _list.ItemCount = count;
        if (_follow.IsChecked && count > 0) _list.EnsureVisible(count - 1);
        string status = _notice is null ? _messages.Summary : $"{_messages.Summary} · {_notice}";
        if (_status.Text != status) _status.Text = status;
    }

    // The selected message, or every shown one.
    private void Copy()
    {
        int selected = _list.SelectedIndex;
        string text = _messages.Text(selected >= 0 && selected < _messages.Messages.Count ? [_messages.Messages[selected]] : null);
        string? error = new WindowsClipboard(() => Handle).SetTextAsync(text).Result;
        Notify(error is null ? "Copied" : $"Copy failed: {error}");
    }

    private void Save()
    {
        if (new FileDialogs(() => Handle).Save("vlc-messages.txt", "txt", [("Text files", "*.txt")]) is not { } path) return;
        try
        {
            File.WriteAllText(path, _messages.Text());
            Notify($"Saved to {Path.GetFileName(path)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Notify($"Save failed: {exception.Message}");
        }
    }

    private void Notify(string text)
    {
        _notice = text;
        ShowMessages();
        SetTimer(Handle, NoticeTimer, 4000, null);
    }
}
