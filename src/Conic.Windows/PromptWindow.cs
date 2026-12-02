using Conic.Win32;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

// A modal box for one value. Submit returns an error to show, or null to close.
internal sealed class PromptWindow : Window
{
    private const int IDCANCEL = 2;
    private readonly Window _owner;
    private readonly Func<string, string?> _submit;
    private readonly Label _hint;
    private readonly TextBox _text;
    private readonly Label _error;
    private readonly Button _cancel;
    private readonly Button _action;
    private readonly bool _multiline;

    public PromptWindow(Window owner, string title, string hint, string text, string action, Func<string, string?> submit, bool multiline = false)
        : base(owner, title, 480, multiline ? 300 : 210, minimumWidth: 480, minimumHeight: multiline ? 300 : 210, fixedSize: true)
    {
        (_owner, _submit, _multiline) = (owner, submit, multiline);
        _hint = new Label(this, hint, wrap: true);
        _text = new TextBox(this, multiline: multiline);
        _text.SetText(text);
        _text.Entered += Submit;
        _error = new Label(this, wrap: true);
        _cancel = new Button(this, "Cancel");
        _cancel.Click += Close;
        _action = new Button(this, action);
        _action.Click += Submit;
        CenterOn(owner);
    }

    public event Action? Closed;

    public void ShowModal()
    {
        EnableWindow(_owner.Handle, false);
        Show();
        _text.Focus();
        _text.SelectAll();
    }

    protected override void OnLayout(int width, int height)
    {
        int margin = Scale(16), gap = Scale(8), line = Scale(26), button = Scale(96);
        int inner = width - 2 * margin;
        int hint = Scale(36), box = _multiline ? Scale(120) : line;
        _hint.SetBounds(margin, margin, inner, hint);
        _text.SetBounds(margin, margin + hint, inner, box);
        _error.SetBounds(margin, margin + hint + box + gap, inner, Scale(36));
        int bottom = height - margin - line;
        _action.SetBounds(width - margin - button, bottom, button, line);
        _cancel.SetBounds(width - margin - 2 * button - gap, bottom, button, line);
    }

    protected override void OnMenuCommand(int id)
    {
        if (id == IDCANCEL) Close();
    }

    protected override LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        // Before the owner loses activation to another app.
        if (message == WM.WM_CLOSE) EnableWindow(_owner.Handle, true);
        return null;
    }

    protected override void OnClosed() => Closed?.Invoke();

    private void Submit()
    {
        if (_submit(_text.Text) is not { } error)
        {
            Close();
            return;
        }
        _error.Text = error;
        _text.Focus();
        _text.SelectAll();
    }
}
