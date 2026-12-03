using System.Runtime.InteropServices;
using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;
using static Conic.Win32.Constants;

namespace Conic.Win32;

public enum FontRole
{
    Normal,
    Bold,
    Heading,
}

/// <summary>A standard child control of a <see cref="Window"/>.</summary>
public abstract unsafe class Control
{
    private const nuint SubclassId = 100;
    private GCHandle _self;
    private FontRole _fontRole;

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
        _self = GCHandle.Alloc(this);
        SetWindowSubclass(Handle, &ControlSubclass, SubclassId, (nuint)(nint)GCHandle.ToIntPtr(_self));
    }

    public Window Parent { get; }

    public HWND Handle { get; }

    public int Id { get; }

    public bool IsSecondaryText { get; set; }

    public FontRole FontRole
    {
        get => _fontRole;
        set
        {
            _fontRole = value;
            SendMessageW(Handle, WM.WM_SETFONT, (WPARAM)(nint)Parent.FontFor(value), 1);
        }
    }

    // Unless focused, the wheel scrolls the page instead.
    protected virtual bool LeavesWheelUnlessFocused => false;

    public virtual void Destroy()
    {
        Parent.Remove(this);
        DestroyWindow(Handle);
    }

    public SIZE MeasureText(string? text = null, int wrapWidth = 0)
    {
        text ??= Text;
        HDC context = GetDC(Handle);
        HGDIOBJ previous = SelectObject(context, (HGDIOBJ)(nint)Parent.FontFor(FontRole));
        RECT area = new() { right = wrapWidth > 0 ? wrapWidth : 0 };
        uint format = (uint)(DT.DT_CALCRECT | DT.DT_NOPREFIX | (wrapWidth > 0 ? DT.DT_WORDBREAK : DT.DT_SINGLELINE));
        fixed (char* chars = text.Length == 0 ? " " : text)
            DrawTextW(context, chars, -1, &area, format);
        SelectObject(context, previous);
        ReleaseDC(Handle, context);
        return new SIZE { cx = area.right, cy = area.bottom };
    }

    internal virtual LRESULT? OnControlMessage(uint message, WPARAM wParam, LPARAM lParam) => null;

    [UnmanagedCallersOnly]
    private static LRESULT ControlSubclass(HWND window, uint message, WPARAM wParam, LPARAM lParam, nuint id, nuint data)
    {
        GCHandle handle = GCHandle.FromIntPtr((nint)data);
        if (handle.Target is not Control control)
            return DefSubclassProc(window, message, wParam, lParam);
        try
        {
            switch (message)
            {
                case WM.WM_SETFOCUS:
                    control.Parent.OnControlFocused(control);
                    break;
                case WM.WM_MOUSEWHEEL when control.LeavesWheelUnlessFocused && GetFocus() != window:
                    return SendMessageW(control.Parent.Handle, message, wParam, lParam);
                case WM.WM_NCDESTROY:
                    RemoveWindowSubclass(window, &ControlSubclass, id);
                    handle.Free();
                    return DefSubclassProc(window, message, wParam, lParam);
            }
            if (control.OnControlMessage(message, wParam, lParam) is { } handled)
                return handled;
        }
        catch (Exception exception)
        {
            Environment.FailFast("Unhandled exception in a control's subclass.", exception);
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }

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

    public virtual bool IsEnabled
    {
        get => IsWindowEnabled(Handle);
        set => EnableWindow(Handle, value);
    }

    public virtual bool IsVisible
    {
        get => (GetWindowLongW(Handle, GWL.GWL_STYLE) & WS.WS_VISIBLE) != 0;
        set => ShowWindow(Handle, value ? SW.SW_SHOW : SW.SW_HIDE);
    }

    /// <summary>Places the control, in pixels of the parent's client area.</summary>
    public virtual void SetBounds(int x, int y, int width, int height)
    {
        (width, height) = (Math.Max(0, width), Math.Max(0, height));
        // Layout passes repeat: a move costs, a check does not.
        RECT current = Bounds;
        if (current.left == x && current.top == y && current.right - current.left == width && current.bottom - current.top == height) return;
        SetWindowPos(Handle, HWND.NULL, x, y, width, height, SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);
    }

    public RECT Bounds
    {
        get
        {
            RECT area;
            GetWindowRect(Handle, &area);
            MapWindowPoints(HWND.NULL, Parent.Handle, (POINT*)&area, 2);
            return area;
        }
    }

    public void Focus() => SetFocus(Handle);

    internal virtual void OnCommand(int code) { }

    internal virtual LRESULT OnNotify(NMHDR* header) => 0;

    internal virtual void OnScroll(int code) { }

    internal virtual void ApplyTheme(bool dark) { }

    internal virtual void OnDpiChanged(HFONT font) => SendMessageW(Handle, WM.WM_SETFONT, (WPARAM)(nint)Parent.FontFor(_fontRole), 1);
}

public enum ButtonStyle
{
    Standard,
    // Filled with VLC's orange: the main action.
    Accent,
    // Flat until hovered: the icon, or the text when there is none.
    Flat,
    // A part of a segmented control: the checked one is raised.
    Segment,
}

public sealed unsafe class Button : Control
{
    private static readonly Painter s_painter = new();
    private bool _active;

    // A toggle stays pressed while checked: the drawer's tabs.
    // An icon button keeps its text as its accessible name.
    public Button(Window parent, string text, bool toggle = false, ButtonStyle style = ButtonStyle.Standard, string? icon = null)
        : base(parent, "BUTTON", text, WS.WS_TABSTOP | (uint)(toggle ? BS.BS_CHECKBOX | BS.BS_PUSHLIKE : BS.BS_PUSHBUTTON))
    {
        Style = style;
        Icon = icon;
        ApplyTheme(parent.IsDark);
    }

    public event Action? Click;

    public ButtonStyle Style { get; }

    public string? Icon { get; }

    public bool IsChecked
    {
        get => SendMessageW(Handle, 0xF0 /* BM_GETCHECK */, 0, 0) == 1;
        set => SendMessageW(Handle, 0xF1 /* BM_SETCHECK */, value ? 1u : 0u, 0);
    }

    /// <summary>A flat button in VLC's orange: repeat or shuffle on.</summary>
    public bool IsActive
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            InvalidateRect(Handle, null, false);
        }
    }

    /// <summary>Paints the rounded track that segment buttons sit in, a few pixels inside it.</summary>
    public static void PaintSegmentTrack(Window parent, HDC context, RECT bounds)
    {
        if (bounds.right <= bounds.left) return;
        ID2D1RenderTarget* target = s_painter.Begin(context, bounds);
        DXGI_RGBA background = ParentBackground(parent);
        target->Clear(&background);
        float radius = parent.Scale(6);
        D2D1_ROUNDED_RECT shape = new() { rect = new(0, 0, bounds.right - bounds.left, bounds.bottom - bounds.top), radiusX = radius, radiusY = radius };
        using (Brushes brushes = new(target))
            target->FillRoundedRectangle(&shape, brushes.Get(SegmentTrack(parent.IsDark)));
        s_painter.End();
    }

    private static DXGI_RGBA SegmentTrack(bool dark) => dark ? Direct2D.Color(0x2E, 0x2E, 0x2E) : Direct2D.Color(0xE9, 0xE9, 0xE9);

    private static DXGI_RGBA ParentBackground(Window parent)
    {
        COLORREF color = parent.BackgroundColor;
        return Direct2D.Color(GetRValue(color), GetGValue(color), GetBValue(color));
    }

    internal override void OnCommand(int code)
    {
        if (code == BN.BN_CLICKED) Click?.Invoke();
    }

    // Conic draws the styled buttons; Windows keeps their focus, keys and accessibility.
    internal override LRESULT OnNotify(NMHDR* header)
    {
        if (Style == ButtonStyle.Standard || header->code != NM.NM_CUSTOMDRAW) return 0;
        NMCUSTOMDRAW* draw = (NMCUSTOMDRAW*)header;
        if (draw->dwDrawStage != CDDS.CDDS_PREPAINT) return 0; // CDRF_DODEFAULT
        uint state = draw->uItemState;
        bool dark = Parent.IsDark, disabled = (state & CDIS.CDIS_DISABLED) != 0, pressed = (state & CDIS.CDIS_SELECTED) != 0, hot = (state & CDIS.CDIS_HOT) != 0;
        bool checkedSegment = Style == ButtonStyle.Segment && IsChecked;
        float radius = Parent.Scale(4);
        ID2D1RenderTarget* target = s_painter.Begin(draw->hdc, draw->rc);
        DXGI_RGBA background = Style == ButtonStyle.Segment ? SegmentTrack(dark) : ParentBackground(Parent);
        target->Clear(&background);
        using (Brushes brushes = new(target))
        {
            float width = draw->rc.right - draw->rc.left, height = draw->rc.bottom - draw->rc.top;
            D2D1_ROUNDED_RECT shape = new() { rect = new(0, 0, width, height), radiusX = radius, radiusY = radius };
            float alpha = disabled ? 0.38f : Style == ButtonStyle.Segment && !checkedSegment && !hot ? 0.72f : 1;
            DXGI_RGBA foreground = dark ? Direct2D.Color(255, 255, 255, alpha) : Direct2D.Color(0x1A, 0x1A, 0x1A, alpha);
            DXGI_RGBA? fill = Style switch
            {
                ButtonStyle.Accent => disabled ? Direct2D.Color(0x5A, 0x5A, 0x5A) : pressed ? Direct2D.Color(0xD9, 0x73, 0x00) : hot ? Direct2D.Color(0xFF, 0x9A, 0x26) : Direct2D.Color(0xFF, 0x88, 0x00),
                ButtonStyle.Segment when checkedSegment => dark ? Direct2D.Color(0x4A, 0x4A, 0x4A) : Direct2D.Color(255, 255, 255),
                _ when !disabled && pressed => dark ? Direct2D.Color(255, 255, 255, 0.06f) : Direct2D.Color(0, 0, 0, 0.04f),
                _ when !disabled && hot => dark ? Direct2D.Color(255, 255, 255, 0.1f) : Direct2D.Color(0, 0, 0, 0.06f),
                _ => null,
            };
            if (fill is { } color) target->FillRoundedRectangle(&shape, brushes.Get(color));
            if (Style == ButtonStyle.Accent) foreground = Direct2D.Color(255, 255, 255);
            else if (IsActive && !disabled) foreground = Direct2D.Color(0xFF, 0x88, 0x00);
            if ((state & CDIS.CDIS_FOCUS) != 0 && (state & CDIS.CDIS_SHOWKEYBOARDCUES) != 0)
            {
                float inset = Parent.Scale(2);
                D2D1_ROUNDED_RECT ring = new() { rect = new(inset, inset, width - inset, height - inset), radiusX = radius, radiusY = radius };
                target->DrawRoundedRectangle(&ring, brushes.Get(dark || Style == ButtonStyle.Accent ? Direct2D.Color(255, 255, 255) : Direct2D.Color(0, 0, 0)), Parent.Scale(1), null);
            }
            if (Icon is not null)
            {
                float icon = Parent.Scale(20);
                Direct2D.DrawIcon(target, PlayerIcons.Get(Icon), new D2D_RECT_F((width - icon) / 2, (height - icon) / 2, (width + icon) / 2, (height + icon) / 2), brushes.Get(foreground));
            }
            else
            {
                bool bold = Style == ButtonStyle.Accent || checkedSegment;
                // The flat ones at the size of the native controls beside them.
                Painter.DrawText(target, Text, s_painter.Text(Parent.Scale(Style == ButtonStyle.Accent ? 14 : 12), bold, centered: true), new D2D_RECT_F(0, 0, width, height), brushes.Get(foreground));
            }
        }
        s_painter.End();
        return CDRF_SKIPDEFAULT;
    }

    internal override void ApplyTheme(bool dark) => DarkMode.ApplyToControl(Handle);
}

public sealed class Label : Control
{
    public Label(Window parent, string text = "", bool alignRight = false, bool wrap = false)
        : base(parent, "STATIC", text, (uint)(SS.SS_NOPREFIX | (wrap ? 0 : SS.SS_ENDELLIPSIS | SS.SS_CENTERIMAGE) | (alignRight ? SS.SS_RIGHT : SS.SS_LEFT))) { }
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

    protected override bool LeavesWheelUnlessFocused => true;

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
    private const uint LvisFocused = 0x1, LvisSelected = 0x2;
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

    public event Action<int>? SelectionChanged;

    /// <summary>A key pressed in the list (its virtual-key code).</summary>
    public event Action<int>? KeyDown;

    public void Invalidate() => InvalidateRect(Handle, null, true);

    public void Select(int index)
    {
        LVITEMW item = new() { stateMask = LvisSelected | LvisFocused, state = LvisSelected | LvisFocused };
        SendMessageW(Handle, LVM.LVM_SETITEMSTATE, (WPARAM)(nuint)index, (nint)(&item));
        SendMessageW(Handle, LVM.LVM_ENSUREVISIBLE, (WPARAM)(nuint)index, 0);
    }

    public void EnsureVisible(int index) => SendMessageW(Handle, LVM.LVM_ENSUREVISIBLE, (WPARAM)(nuint)index, 0);

    /// <summary>The selected row, or -1.</summary>
    public int SelectedIndex => (int)SendMessageW(Handle, LVM.LVM_GETNEXTITEM, unchecked((nuint)(-1)), LVNI.LVNI_SELECTED);

    public int ContextItem(LPARAM point) => ContextItem(Handle, point);

    // The row a WM_CONTEXTMENU is for: under the pointer, or the selected one (Shift+F10).
    internal static int ContextItem(HWND list, LPARAM point)
    {
        if (point == -1)
            return (int)SendMessageW(list, LVM.LVM_GETNEXTITEM, unchecked((nuint)(-1)), LVNI.LVNI_SELECTED);
        LVHITTESTINFO hit = new() { pt = new POINT { x = (short)LOWORD(point), y = (short)HIWORD(point) } };
        ScreenToClient(list, &hit.pt);
        return (int)SendMessageW(list, LVM.LVM_HITTEST, 0, (nint)(&hit));
    }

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
            case LVN.LVN_ITEMCHANGED:
                NMLISTVIEW* change = (NMLISTVIEW*)header;
                if ((change->uChanged & LVIF.LVIF_STATE) != 0 && (change->uNewState & LvisSelected) != 0
                    && (change->uOldState & LvisSelected) == 0)
                    SelectionChanged?.Invoke(change->iItem);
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
