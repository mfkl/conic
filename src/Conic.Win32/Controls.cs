using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;
using static Conic.Win32.Constants;

namespace Conic.Win32;

/// <summary>A standard child control of a <see cref="Window"/>.</summary>
public abstract unsafe class Control
{
    protected Control(Window parent, string className, string text, uint style, uint extendedStyle = 0)
    {
        Parent = parent;
        Id = parent.NextControlId();
        fixed (char* windowClass = className, windowText = text)
        {
            Handle = CreateWindowExW(extendedStyle, windowClass, windowText, WS.WS_CHILD | WS.WS_VISIBLE | style,
                0, 0, 0, 0, parent.Handle, (HMENU)(nint)Id, GetModuleHandleW(null), null);
        }
        if (Handle == HWND.NULL)
            throw new InvalidOperationException($"Windows could not create a {className} control.");
        parent.Add(this);
        SendMessageW(Handle, WM.WM_SETFONT, (WPARAM)(nint)parent.Font, 1);
    }

    public Window Parent { get; }

    public HWND Handle { get; }

    public int Id { get; }

    public string Text
    {
        get
        {
            int length = GetWindowTextLengthW(Handle);
            char[] buffer = new char[length + 1];
            fixed (char* text = buffer)
                GetWindowTextW(Handle, text, buffer.Length);
            return new string(buffer, 0, length);
        }
        set
        {
            fixed (char* text = value)
                SetWindowTextW(Handle, text);
        }
    }

    public bool IsEnabled
    {
        get => IsWindowEnabled(Handle);
        set => EnableWindow(Handle, value);
    }

    public bool IsVisible
    {
        get => IsWindowVisible(Handle);
        set => ShowWindow(Handle, value ? SW.SW_SHOW : SW.SW_HIDE);
    }

    /// <summary>Places the control, in pixels of the parent's client area.</summary>
    public void SetBounds(int x, int y, int width, int height) =>
        SetWindowPos(Handle, HWND.NULL, x, y, Math.Max(0, width), Math.Max(0, height), SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);

    public void Focus() => SetFocus(Handle);

    internal virtual void OnCommand(int code) { }

    internal virtual LRESULT OnNotify(NMHDR* header) => 0;

    internal virtual void OnScroll(int code) { }

    internal virtual void ApplyTheme(bool dark) { }

    internal virtual void OnDpiChanged(HFONT font) => SendMessageW(Handle, WM.WM_SETFONT, (WPARAM)(nint)font, 1);
}

public sealed class Button : Control
{
    public Button(Window parent, string text)
        : base(parent, "BUTTON", text, WS.WS_TABSTOP | BS.BS_PUSHBUTTON) => ApplyTheme(parent.IsDark);

    public event Action? Click;

    internal override void OnCommand(int code)
    {
        if (code == BN.BN_CLICKED) Click?.Invoke();
    }

    internal override void ApplyTheme(bool dark) => DarkMode.ApplyToControl(Handle);
}

public sealed class Label : Control
{
    public Label(Window parent, string text = "", bool alignRight = false)
        : base(parent, "STATIC", text, (uint)(SS.SS_NOPREFIX | SS.SS_ENDELLIPSIS | SS.SS_CENTERIMAGE | (alignRight ? SS.SS_RIGHT : SS.SS_LEFT))) { }
}

/// <summary>A trackbar from 0 to <see cref="Maximum"/>, without tick marks.</summary>
public sealed unsafe class Slider : Control
{
    private bool _dragging;

    public Slider(Window parent, int maximum = 1000)
        : base(parent, "msctls_trackbar32", string.Empty, WS.WS_TABSTOP | (uint)(TBS.TBS_HORZ | TBS.TBS_NOTICKS | TBS.TBS_BOTH))
    {
        Maximum = maximum;
        SendMessageW(Handle, TBM.TBM_SETRANGEMIN, 0, 0);
        SendMessageW(Handle, TBM.TBM_SETRANGEMAX, 1, maximum);
        SendMessageW(Handle, TBM.TBM_SETPAGESIZE, 0, Math.Max(1, maximum / 20));
    }

    public int Maximum { get; }

    public bool IsDragging => _dragging;

    /// <summary>The position; setting it does not raise the events.</summary>
    public int Value
    {
        get => (int)SendMessageW(Handle, TBM.TBM_GETPOS, 0, 0);
        set
        {
            if (!_dragging) SendMessageW(Handle, TBM.TBM_SETPOS, 1, Math.Clamp(value, 0, Maximum));
        }
    }

    /// <summary>The user is dragging the thumb (each move).</summary>
    public event Action<int>? Dragging;

    /// <summary>The user chose a position: a drag ended, a click or a key.</summary>
    public event Action<int>? Changed;

    public event Action? DragStarted;

    internal override void OnScroll(int code)
    {
        switch (code)
        {
            case TB.TB_THUMBTRACK:
                if (!_dragging)
                {
                    _dragging = true;
                    DragStarted?.Invoke();
                }
                Dragging?.Invoke(Value);
                break;
            case TB.TB_THUMBPOSITION:
                break;
            case TB.TB_ENDTRACK:
                if (_dragging)
                {
                    _dragging = false;
                    Changed?.Invoke(Value);
                }
                break;
            default:
                // A page or line step: the channel clicked, or a key.
                Changed?.Invoke(Value);
                break;
        }
    }
}

/// <summary>A report list view whose rows are asked for when shown (LVS_OWNERDATA).</summary>
public sealed unsafe class ListView : Control
{
    private readonly List<int> _columnWidths = [];
    private readonly GCHandle _self;
    private bool _dark;

    public ListView(Window parent)
        : base(parent, "SysListView32", string.Empty,
            WS.WS_TABSTOP | (uint)(LVS.LVS_REPORT | LVS.LVS_OWNERDATA | LVS.LVS_SINGLESEL | LVS.LVS_SHOWSELALWAYS))
    {
        uint extended = LVS_EX_FULLROWSELECT | LVS_EX_DOUBLEBUFFER;
        SendMessageW(Handle, LVM.LVM_SETEXTENDEDLISTVIEWSTYLE, extended, (nint)extended);
        // The header notifies the list view, not the window: the list view is
        // subclassed to color the header's text in the dark theme.
        _self = GCHandle.Alloc(this);
        SetWindowSubclass(Handle, &Subclass, 1, (nuint)(nint)GCHandle.ToIntPtr(_self));
        ApplyTheme(parent.IsDark);
    }

    /// <summary>The text of a cell: row, column.</summary>
    public Func<int, int, string>? CellText { get; set; }

    public event Action<int>? ItemActivated;

    /// <summary>A key pressed in the list (its virtual-key code).</summary>
    public event Action<int>? KeyDown;

    /// <summary>The selected row, or -1.</summary>
    public int SelectedIndex => (int)SendMessageW(Handle, LVM.LVM_GETNEXTITEM, unchecked((nuint)(-1)), LVNI.LVNI_SELECTED);

    public int ItemCount
    {
        set
        {
            SendMessageW(Handle, LVM.LVM_SETITEMCOUNT, (WPARAM)(nuint)Math.Max(0, value), LVSICF_NOSCROLL);
            InvalidateRect(Handle, null, true);
        }
    }

    /// <summary>Adds a column, its width in 96-DPI units.</summary>
    public void AddColumn(string title, int width)
    {
        fixed (char* text = title)
        {
            LVCOLUMNW column = new()
            {
                mask = LVCF_TEXT | LVCF_WIDTH,
                pszText = text,
                cx = Parent.Scale(width),
            };
            SendMessageW(Handle, LVM.LVM_INSERTCOLUMNW, (WPARAM)(nuint)_columnWidths.Count, (nint)(&column));
        }
        _columnWidths.Add(width);
    }

    /// <summary>
    /// Shares the list's width between the columns in the proportions of
    /// their widths, so no horizontal scroll bar shows.
    /// </summary>
    public void FitColumns()
    {
        if (_columnWidths.Count == 0) return;
        RECT client;
        GetClientRect(Handle, &client);
        int total = _columnWidths.Sum(), used = 0;
        for (int index = 0; index < _columnWidths.Count; index++)
        {
            int width = index == _columnWidths.Count - 1
                ? client.right - used
                : client.right * _columnWidths[index] / total;
            SendMessageW(Handle, LVM.LVM_SETCOLUMNWIDTH, (WPARAM)(nuint)index, Math.Max(0, width));
            used += width;
        }
    }

    internal override LRESULT OnNotify(NMHDR* header)
    {
        switch (header->code)
        {
            case LVN.LVN_GETDISPINFOW:
                LVITEMW* item = &((NMLVDISPINFOW*)header)->item;
                if ((item->mask & LVIF.LVIF_TEXT) != 0 && item->cchTextMax > 0)
                {
                    string text = CellText?.Invoke(item->iItem, item->iSubItem) ?? string.Empty;
                    int length = Math.Min(text.Length, item->cchTextMax - 1);
                    text.AsSpan(0, length).CopyTo(new Span<char>(item->pszText, length));
                    item->pszText[length] = '\0';
                }
                return 0;
            case LVN.LVN_ITEMACTIVATE:
                ItemActivated?.Invoke(((NMITEMACTIVATE*)header)->iItem);
                return 0;
            case LVN.LVN_KEYDOWN:
                KeyDown?.Invoke(((NMLVKEYDOWN*)header)->wVKey);
                return 0;
        }
        return 0;
    }

    internal override void ApplyTheme(bool dark)
    {
        _dark = dark;
        DarkMode.ApplyToControl(Handle);
        HWND header = (HWND)(nint)SendMessageW(Handle, LVM.LVM_GETHEADER, 0, 0);
        if (header != HWND.NULL)
            DarkMode.ApplyToControl(header, "DarkMode_ItemsView");
        COLORREF background = dark ? Window.DarkBackgroundColor : GetSysColor(COLOR_WINDOW);
        COLORREF text = dark ? Window.DarkTextColor : GetSysColor(COLOR_WINDOWTEXT);
        SendMessageW(Handle, LVM.LVM_SETBKCOLOR, 0, (nint)(uint)background);
        SendMessageW(Handle, LVM.LVM_SETTEXTBKCOLOR, 0, (nint)(uint)background);
        SendMessageW(Handle, LVM.LVM_SETTEXTCOLOR, 0, (nint)(uint)text);
    }

    internal override void OnDpiChanged(HFONT font)
    {
        base.OnDpiChanged(font);
        for (int index = 0; index < _columnWidths.Count; index++)
            SendMessageW(Handle, LVM.LVM_SETCOLUMNWIDTH, (WPARAM)(nuint)index, Parent.Scale(_columnWidths[index]));
    }

    [UnmanagedCallersOnly]
    private static LRESULT Subclass(HWND window, uint message, WPARAM wParam, LPARAM lParam, nuint id, nuint data)
    {
        const uint CustomDraw = unchecked((uint)-12); // NM_CUSTOMDRAW
        if (message == WM.WM_NOTIFY && ((NMHDR*)lParam)->code == CustomDraw
            && GCHandle.FromIntPtr((nint)data).Target is ListView { _dark: true })
        {
            NMCUSTOMDRAW* draw = (NMCUSTOMDRAW*)lParam;
            if (draw->dwDrawStage == CDDS.CDDS_PREPAINT)
                return CDRF_NOTIFYITEMDRAW;
            if (draw->dwDrawStage == CDDS.CDDS_ITEMPREPAINT)
            {
                SetTextColor(draw->hdc, Window.DarkTextColor);
                return 0; // CDRF_DEFAULT
            }
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }
}
