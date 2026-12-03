using System.Globalization;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;
using static Conic.Win32.Constants;

namespace Conic.Win32;

// The dark theme leaves check box text black, so it is drawn here. A switch
// is drawn in both themes; its text stays its accessible name.
public sealed unsafe class CheckBox : Control
{
    private static readonly Painter s_painter = new();
    private readonly bool _switch;
    private const int BP_CHECKBOX = 3;
    private const uint CDIS_SELECTED = 0x1, CDIS_DISABLED = 0x4, CDIS_HOT = 0x40;
    private const uint UISF_HIDEFOCUS = 0x1;
    private const uint BM_GETCHECK = 0xF0, BM_SETCHECK = 0xF1, BST_CHECKED = 1;
    private bool _quiet;

    public CheckBox(Window parent, string text, bool isSwitch = false)
        : base(parent, "BUTTON", text, WS.WS_TABSTOP | BS.BS_AUTOCHECKBOX)
    {
        _switch = isSwitch;
        ApplyTheme(parent.IsDark);
    }

    public event Action<bool>? Changed;

    public bool IsChecked
    {
        get => SendMessageW(Handle, BM_GETCHECK, 0, 0) == BST_CHECKED;
        set
        {
            _quiet = true;
            SendMessageW(Handle, BM_SETCHECK, value ? BST_CHECKED : 0u, 0);
            _quiet = false;
        }
    }

    public int PreferredWidth => _switch ? MeasureText("Off").cx + Parent.Scale(58) : MeasureText().cx + Parent.Scale(24);

    internal override void OnCommand(int code)
    {
        if (code == BN.BN_CLICKED && !_quiet) Changed?.Invoke(IsChecked);
    }

    internal override void ApplyTheme(bool dark) => DarkMode.ApplyToControl(Handle);

    internal override LRESULT OnNotify(NMHDR* header)
    {
        const uint CustomDraw = unchecked((uint)-12); // NM_CUSTOMDRAW
        if (header->code != CustomDraw || !(Parent.IsDark || _switch))
            return 0;
        NMCUSTOMDRAW* draw = (NMCUSTOMDRAW*)header;
        if (draw->dwDrawStage != CDDS.CDDS_PREPAINT)
            return 0;
        if (_switch)
        {
            PaintSwitch(draw);
            return CDRF_SKIPDEFAULT;
        }
        HTHEME theme;
        fixed (char* themeClass = "Button")
            theme = OpenThemeData(Handle, themeClass);
        if (theme == HTHEME.NULL)
            return 0;
        try
        {
            Paint(draw, theme);
        }
        finally
        {
            CloseThemeData(theme);
        }
        return CDRF_SKIPDEFAULT;
    }

    private void PaintSwitch(NMCUSTOMDRAW* draw)
    {
        HDC context = draw->hdc;
        RECT area = draw->rc;
        FillRect(context, &area, Parent.BackgroundBrush);
        bool on = IsChecked, dark = Parent.IsDark;
        bool disabled = (draw->uItemState & CDIS_DISABLED) != 0, hot = (draw->uItemState & CDIS_HOT) != 0;
        bool focused = GetFocus() == Handle && (SendMessageW(Handle, WM.WM_QUERYUISTATE, 0, 0) & UISF_HIDEFOCUS) == 0;

        // The track, with room around it for the focus ring.
        int margin = Parent.Scale(3), width = Parent.Scale(40), height = Parent.Scale(20);
        int top = area.top + (area.bottom - area.top - height) / 2 - margin;
        RECT frame = new() { left = area.right - width - 2 * margin, top = top, right = area.right, bottom = top + height + 2 * margin };
        ID2D1RenderTarget* target = s_painter.Begin(context, frame);
        DXGI_RGBA background = Color(Parent.BackgroundColor);
        target->Clear(&background);
        DXGI_RGBA off = disabled ? (dark ? Direct2D.Color(0x5A, 0x5A, 0x5A) : Direct2D.Color(0xBF, 0xBF, 0xBF)) : (dark ? Direct2D.Color(0xC5, 0xC5, 0xC5) : Direct2D.Color(0x5F, 0x5F, 0x5F));
        DXGI_RGBA accent = disabled ? off : hot ? Direct2D.Color(0xFF, 0x9A, 0x26) : Direct2D.Color(0xFF, 0x88, 0x00);
        float half = height / 2f, knob = Parent.Scale(hot && !disabled ? 7 : 6);
        D2D1_ROUNDED_RECT track = new() { rect = new(margin + 0.5f, margin + 0.5f, margin + width - 0.5f, margin + height - 0.5f), radiusX = half, radiusY = half };
        D2D1_ELLIPSE thumb = new() { point = new(margin + (on ? width - half : half), margin + half), radiusX = knob, radiusY = knob };
        using (Brushes brushes = new(target))
        {
            if (on)
            {
                target->FillRoundedRectangle(&track, brushes.Get(accent));
                target->FillEllipse(&thumb, brushes.Get(disabled ? background : dark ? Direct2D.Color(0, 0, 0) : Direct2D.Color(0xFF, 0xFF, 0xFF)));
            }
            else
            {
                target->DrawRoundedRectangle(&track, brushes.Get(off), 1, null);
                target->FillEllipse(&thumb, brushes.Get(off));
            }
            if (focused)
            {
                D2D1_ROUNDED_RECT ring = new() { rect = new(1, 1, frame.right - frame.left - 1, frame.bottom - frame.top - 1), radiusX = half + margin, radiusY = half + margin };
                COLORREF text = Parent.TextColor();
                target->DrawRoundedRectangle(&ring, brushes.Get(Color(text)), 2, null);
            }
        }
        s_painter.End();

        HGDIOBJ previous = SelectObject(context, (HGDIOBJ)(nint)Parent.FontFor(FontRole));
        SetBkMode(context, TRANSPARENT);
        SetTextColor(context, Parent.TextColor(secondary: disabled));
        RECT label = new() { left = area.left, top = area.top, right = frame.left - Parent.Scale(9), bottom = area.bottom };
        fixed (char* chars = on ? "On" : "Off")
            DrawTextW(context, chars, -1, &label, (uint)(DT.DT_RIGHT | DT.DT_VCENTER | DT.DT_SINGLELINE | DT.DT_NOPREFIX));
        SelectObject(context, previous);
    }

    private static DXGI_RGBA Color(COLORREF color) => Direct2D.Color(GetRValue(color), GetGValue(color), GetBValue(color));

    private void Paint(NMCUSTOMDRAW* draw, HTHEME theme)
    {
        HDC context = draw->hdc;
        RECT area = draw->rc;
        FillRect(context, &area, Parent.BackgroundBrush);

        bool disabled = (draw->uItemState & CDIS_DISABLED) != 0;
        int state = (IsChecked ? 4 : 0) + (disabled ? 4 : (draw->uItemState & CDIS_SELECTED) != 0 ? 3 : (draw->uItemState & CDIS_HOT) != 0 ? 2 : 1);
        SIZE glyph;
        GetThemePartSize(theme, context, BP_CHECKBOX, state, null, THEMESIZE.TS_DRAW, &glyph);
        int top = area.top + (area.bottom - area.top - glyph.cy) / 2;
        RECT box = new() { left = area.left, top = top, right = area.left + glyph.cx, bottom = top + glyph.cy };
        DrawThemeBackground(theme, context, BP_CHECKBOX, state, &box, null);

        HGDIOBJ previous = SelectObject(context, (HGDIOBJ)(nint)Parent.FontFor(FontRole));
        SetBkMode(context, TRANSPARENT);
        SetTextColor(context, Parent.TextColor(secondary: disabled));
        string text = Text;
        RECT label = new() { left = box.right + Parent.Scale(6), top = area.top, right = area.right, bottom = area.bottom };
        fixed (char* chars = text)
        {
            DrawTextW(context, chars, -1, &label, (uint)(DT.DT_LEFT | DT.DT_VCENTER | DT.DT_SINGLELINE | DT.DT_END_ELLIPSIS | DT.DT_NOPREFIX));
            bool focusShown = (SendMessageW(Handle, WM.WM_QUERYUISTATE, 0, 0) & UISF_HIDEFOCUS) == 0;
            if (GetFocus() == Handle && focusShown)
            {
                RECT focus = label;
                DrawTextW(context, chars, -1, &focus, (uint)(DT.DT_CALCRECT | DT.DT_SINGLELINE | DT.DT_NOPREFIX));
                int height = focus.bottom - focus.top;
                focus.top = label.top + (label.bottom - label.top - height) / 2 - 1;
                focus.bottom = focus.top + height + 2;
                focus.left -= 1;
                focus.right = Math.Min(focus.right + 1, area.right);
                DrawFocusRect(context, &focus);
            }
        }
        SelectObject(context, previous);
    }
}

public sealed unsafe class ComboBox : Control
{
    private bool _quiet;
    private string[] _items = [];

    public ComboBox(Window parent)
        : base(parent, "COMBOBOX", string.Empty, WS.WS_TABSTOP | WS.WS_VSCROLL | (uint)CBS.CBS_DROPDOWNLIST) => ApplyTheme(parent.IsDark);

    public event Action<int>? SelectionChanged;

    public int SelectedIndex
    {
        get => (int)SendMessageW(Handle, CB.CB_GETCURSEL, 0, 0);
        set
        {
            if (value == SelectedIndex) return;
            _quiet = true;
            SendMessageW(Handle, CB.CB_SETCURSEL, unchecked((nuint)value), 0);
            _quiet = false;
        }
    }

    protected override bool LeavesWheelUnlessFocused => true;

    public void SetItems(IReadOnlyList<string> items)
    {
        if (items.SequenceEqual(_items)) return;
        _items = [.. items];
        _quiet = true;
        SendMessageW(Handle, WM.WM_SETREDRAW, 0, 0);
        SendMessageW(Handle, CB.CB_RESETCONTENT, 0, 0);
        SendMessageW(Handle, CB.CB_INITSTORAGE, (nuint)_items.Length, _items.Sum(item => (item.Length + 1) * sizeof(char)));
        foreach (string item in _items)
        {
            fixed (char* text = item)
                SendMessageW(Handle, CB.CB_ADDSTRING, 0, (nint)text);
        }
        SendMessageW(Handle, WM.WM_SETREDRAW, 1, 0);
        _quiet = false;
    }

    // A combo box's height is its open list's; the closed box follows the font.
    public override void SetBounds(int x, int y, int width, int height) =>
        base.SetBounds(x, y, width, Parent.Scale(320));

    public int ClosedHeight
    {
        get
        {
            RECT area;
            GetWindowRect(Handle, &area);
            return area.bottom - area.top;
        }
    }

    internal override void OnCommand(int code)
    {
        if (code == CBN.CBN_SELCHANGE && !_quiet) SelectionChanged?.Invoke(SelectedIndex);
    }

    internal override void ApplyTheme(bool dark) => DarkMode.ApplyToControl(Handle, "DarkMode_CFD");
}

public sealed unsafe class TextBox : Control
{
    private const uint EM_SETCUEBANNER = 0x1501;
    private bool _quiet;
    private string _committed = string.Empty;

    private readonly bool _multiline;

    public TextBox(Window parent, bool password = false, bool multiline = false)
        : base(parent, "EDIT", string.Empty,
            WS.WS_TABSTOP | (multiline ? WS.WS_VSCROLL | (uint)(ES.ES_MULTILINE | ES.ES_WANTRETURN | ES.ES_AUTOVSCROLL) : (uint)ES.ES_AUTOHSCROLL)
                | (uint)(password ? ES.ES_PASSWORD : 0), WS.WS_EX_CLIENTEDGE)
    {
        _multiline = multiline;
        ApplyTheme(parent.IsDark);
    }

    public event Action<string>? TextChanged;

    // Enter; in a multiline box Shift+Enter starts a line instead.
    public event Action? Entered;

    // On Enter, or on leaving the box, when the text changed.
    public event Action<string>? Committed;

    public string Placeholder
    {
        set
        {
            fixed (char* text = value)
                SendMessageW(Handle, EM_SETCUEBANNER, 1, (nint)text);
        }
    }

    public void SelectAll() => SendMessageW(Handle, EM.EM_SETSEL, 0, -1);

    public void SetText(string text)
    {
        _committed = text;
        if (Text == text) return;
        _quiet = true;
        Text = text;
        _quiet = false;
    }

    internal override void OnCommand(int code)
    {
        if (_quiet) return;
        if (code == EN.EN_CHANGE) TextChanged?.Invoke(Text);
        else if (code == EN.EN_KILLFOCUS) Commit();
    }

    internal override LRESULT? OnControlMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            // Enter commits instead of pressing the default button.
            case WM.WM_GETDLGCODE when lParam != 0 && ((MSG*)lParam)->message == WM.WM_KEYDOWN && ((MSG*)lParam)->wParam == VK.VK_RETURN:
                return (LRESULT)(nint)DLGC_WANTALLKEYS;
            case WM.WM_KEYDOWN when wParam == VK.VK_RETURN && !NewLine:
                Commit();
                Entered?.Invoke();
                return 0;
            case WM.WM_CHAR when wParam == '\r' && !NewLine:
                return 0; // No beep.
        }
        return null;
    }

    // Explorer's theme darkens the scrollbar too.
    internal override void ApplyTheme(bool dark) => DarkMode.ApplyToControl(Handle, _multiline ? "DarkMode_Explorer" : "DarkMode_CFD");

    private bool NewLine => _multiline && GetKeyState(VK.VK_SHIFT) < 0;

    private void Commit()
    {
        string text = Text;
        if (text == _committed) return;
        _committed = text;
        Committed?.Invoke(text);
    }
}

public sealed unsafe class NumberBox : Control
{
    private readonly UpDown _arrows;
    private bool _quiet;
    private double _value;

    public NumberBox(Window parent, double minimum, double maximum, double increment)
        : base(parent, "EDIT", string.Empty, WS.WS_TABSTOP | (uint)ES.ES_AUTOHSCROLL, WS.WS_EX_CLIENTEDGE)
    {
        (Minimum, Maximum, Increment) = (minimum, maximum, increment);
        _arrows = new UpDown(parent);
        _arrows.Step += steps => Commit(Value + steps * Increment);
        ApplyTheme(parent.IsDark);
    }

    public double Minimum { get; }

    public double Maximum { get; set; }

    public double Increment { get; }

    public double Value
    {
        get => _value;
        set
        {
            _value = value;
            string text = Format(value);
            if (Text == text) return;
            _quiet = true;
            Text = text;
            _quiet = false;
        }
    }

    public event Action<double>? Committed;

    public override bool IsEnabled
    {
        get => base.IsEnabled;
        set
        {
            base.IsEnabled = value;
            _arrows.IsEnabled = value;
        }
    }

    public override bool IsVisible
    {
        get => base.IsVisible;
        set
        {
            base.IsVisible = value;
            _arrows.IsVisible = value;
        }
    }

    public override void SetBounds(int x, int y, int width, int height)
    {
        int arrows = Parent.Scale(18);
        base.SetBounds(x, y, width - arrows, height);
        _arrows.SetBounds(x + width - arrows, y, arrows, height);
    }

    public override void Destroy()
    {
        _arrows.Destroy();
        base.Destroy();
    }

    internal override void OnCommand(int code)
    {
        if (code == EN.EN_KILLFOCUS && !_quiet) CommitText();
    }

    internal override LRESULT? OnControlMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case WM.WM_GETDLGCODE when lParam != 0 && ((MSG*)lParam)->message == WM.WM_KEYDOWN && ((MSG*)lParam)->wParam == VK.VK_RETURN:
                return (LRESULT)(nint)DLGC_WANTALLKEYS;
            case WM.WM_KEYDOWN when wParam == VK.VK_RETURN:
                CommitText();
                return 0;
            case WM.WM_KEYDOWN when wParam == VK.VK_UP || wParam == VK.VK_DOWN:
                Commit(Value + (wParam == VK.VK_UP ? Increment : -Increment));
                return 0;
            case WM.WM_CHAR when wParam == '\r':
                return 0;
        }
        return null;
    }

    internal override void ApplyTheme(bool dark) => DarkMode.ApplyToControl(Handle, "DarkMode_CFD");

    private void CommitText()
    {
        string text = Text.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double typed)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out typed))
            Commit(typed);
        else
            Value = _value;
    }

    private void Commit(double value)
    {
        value = Math.Clamp(Math.Round(value, Decimals + 2), Minimum, Math.Max(Minimum, Maximum));
        bool changed = value != _value;
        Value = value;
        if (changed) Committed?.Invoke(value);
    }

    // As many as the increment has.
    private int Decimals
    {
        get
        {
            string step = Increment.ToString("0.########", CultureInfo.InvariantCulture);
            int point = step.IndexOf('.');
            return point < 0 ? 0 : step.Length - point - 1;
        }
    }

    private string Format(double value) =>
        value.ToString("0." + new string('#', Math.Max(Decimals, 2)), CultureInfo.CurrentCulture);

    // No buddy: the box formats and steps the value itself. No dark theme:
    // it turns the box white.
    private sealed class UpDown : Control
    {
        private const uint UDS_HOTTRACK = 0x100, UDS_NOTHOUSANDS = 0x80;
        private const uint UDM_SETRANGE32 = WM.WM_USER + 111;
        private const uint UDN_DELTAPOS = unchecked((uint)-722);

        public UpDown(Window parent)
            : base(parent, "msctls_updown32", string.Empty, UDS_HOTTRACK | UDS_NOTHOUSANDS) =>
            SendMessageW(Handle, UDM_SETRANGE32, unchecked((nuint)(-1000)), 1000);

        public event Action<int>? Step;

        internal override LRESULT OnNotify(NMHDR* header)
        {
            if (header->code != UDN_DELTAPOS) return 0;
            Step?.Invoke(((NMUPDOWN*)header)->iDelta);
            return 1; // Keep the position.
        }
    }
}

// Reports each key pressed in it, for shortcuts; Tab still moves on.
public sealed unsafe class KeyBox : Control
{
    public KeyBox(Window parent)
        : base(parent, "EDIT", string.Empty, WS.WS_TABSTOP | (uint)(ES.ES_AUTOHSCROLL | ES.ES_READONLY), WS.WS_EX_CLIENTEDGE) =>
        ApplyTheme(parent.IsDark);

    public event Action<int>? KeyPressed;

    internal override LRESULT? OnControlMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case WM.WM_GETDLGCODE:
                bool tab = lParam != 0 && ((MSG*)lParam)->message == WM.WM_KEYDOWN && ((MSG*)lParam)->wParam == VK.VK_TAB
                    && (GetKeyState(VK.VK_CONTROL) & 0x8000) == 0;
                return tab ? 0 : (LRESULT)(nint)(DLGC_WANTALLKEYS | DLGC_WANTCHARS);
            case WM.WM_KEYDOWN:
            case WM.WM_SYSKEYDOWN:
                if ((int)(nuint)wParam is not (VK.VK_SHIFT or VK.VK_CONTROL or VK.VK_MENU or VK.VK_LWIN or VK.VK_RWIN))
                    KeyPressed?.Invoke((int)wParam);
                return 0;
            case WM.WM_CHAR:
            case WM.WM_SYSCHAR:
            case WM.WM_KEYUP:
            case WM.WM_SYSKEYUP:
                return 0;
        }
        return null;
    }

    internal override void ApplyTheme(bool dark) => DarkMode.ApplyToControl(Handle, "DarkMode_CFD");
}

// Bold groups that stay open, each with its items; an item carries a tag.
public sealed unsafe class TreeView : Control
{
    private const uint TVS_EX_DOUBLEBUFFER = 0x4;
    private const uint TVN_SELCHANGEDW = unchecked((uint)-451), TVN_ITEMEXPANDINGW = unchecked((uint)-454);
    private const int NoTag = int.MinValue;
    private const uint TVE_COLLAPSE = 1, TVE_EXPAND = 2;
    private const uint TVGN_ROOT = 0, TVGN_NEXT = 1, TVGN_CHILD = 4, TVGN_CARET = 9;
    private HTREEITEM _group;
    private bool _quiet;

    public TreeView(Window parent)
        : base(parent, "SysTreeView32", string.Empty,
            WS.WS_TABSTOP | (uint)(TVS.TVS_SHOWSELALWAYS | TVS.TVS_FULLROWSELECT | TVS.TVS_DISABLEDRAGDROP | TVS.TVS_NOHSCROLL),
            0)
    {
        SendMessageW(Handle, TVM.TVM_SETEXTENDEDSTYLE, TVS_EX_DOUBLEBUFFER, (nint)TVS_EX_DOUBLEBUFFER);
        ApplyTheme(parent.IsDark);
        SetItemHeight();
    }

    public event Action<int>? Selected;

    public void Clear()
    {
        _quiet = true;
        SendMessageW(Handle, TVM.TVM_DELETEITEM, 0, (nint)TVI_ROOT);
        _quiet = false;
        _group = HTREEITEM.NULL;
    }

    public void AddGroup(string text) => _group = Insert(HTREEITEM.NULL, text, NoTag, bold: true);

    public void AddItem(string text, int tag)
    {
        Insert(_group, text, tag, bold: false);
        if (_group != HTREEITEM.NULL)
            SendMessageW(Handle, TVM.TVM_EXPAND, TVE_EXPAND, (nint)_group);
    }

    public void Select(int tag)
    {
        if (Find(tag) is not { } item) return;
        _quiet = true;
        SendMessageW(Handle, TVM.TVM_SELECTITEM, TVGN_CARET, (nint)item);
        _quiet = false;
    }

    internal override LRESULT OnNotify(NMHDR* header)
    {
        switch (header->code)
        {
            case TVN_ITEMEXPANDINGW:
                return ((NMTREEVIEWW*)header)->action == TVE_COLLAPSE ? 1 : 0;
            case TVN_SELCHANGEDW:
                if (_quiet) return 0;
                TVITEMW item = ((NMTREEVIEWW*)header)->itemNew;
                int tag = (int)item.lParam;
                if (tag == NoTag)
                {
                    // A group selects its first item.
                    HTREEITEM first = (HTREEITEM)(nint)SendMessageW(Handle, TVM.TVM_GETNEXTITEM, TVGN_CHILD, (nint)item.hItem);
                    if (first != HTREEITEM.NULL)
                        SendMessageW(Handle, TVM.TVM_SELECTITEM, TVGN_CARET, (nint)first);
                    return 0;
                }
                Selected?.Invoke(tag);
                return 0;
        }
        return 0;
    }

    internal override void ApplyTheme(bool dark)
    {
        DarkMode.ApplyToControl(Handle);
        nint background = (nint)(uint)Parent.BackgroundColor;
        nint text = dark ? (nint)(uint)Window.DarkTextColor : -1;
        SendMessageW(Handle, TVM.TVM_SETBKCOLOR, 0, background);
        SendMessageW(Handle, TVM.TVM_SETTEXTCOLOR, 0, text);
    }

    internal override void OnDpiChanged(HFONT font)
    {
        base.OnDpiChanged(font);
        SetItemHeight();
    }

    private void SetItemHeight() => SendMessageW(Handle, TVM.TVM_SETITEMHEIGHT, (nuint)Parent.Scale(28), 0);

    private HTREEITEM Insert(HTREEITEM parent, string text, int tag, bool bold)
    {
        fixed (char* chars = text)
        {
            TVINSERTSTRUCTW insert = new()
            {
                hParent = parent,
                hInsertAfter = TVI_LAST,
            };
            insert.Anonymous.item = new TVITEMW
            {
                mask = TVIF.TVIF_TEXT | TVIF.TVIF_PARAM | TVIF.TVIF_STATE,
                pszText = chars,
                lParam = tag,
                state = bold ? (uint)(TVIS.TVIS_BOLD | TVIS.TVIS_EXPANDED) : 0,
                stateMask = (uint)(TVIS.TVIS_BOLD | TVIS.TVIS_EXPANDED),
            };
            return (HTREEITEM)(nint)SendMessageW(Handle, TVM.TVM_INSERTITEMW, 0, (nint)(&insert));
        }
    }

    private HTREEITEM? Find(int tag)
    {
        for (HTREEITEM group = Next(HTREEITEM.NULL, TVGN_ROOT); group != HTREEITEM.NULL; group = Next(group, TVGN_NEXT))
        {
            if (Tag(group) == tag) return group;
            for (HTREEITEM item = Next(group, TVGN_CHILD); item != HTREEITEM.NULL; item = Next(item, TVGN_NEXT))
                if (Tag(item) == tag) return item;
        }
        return null;
    }

    private HTREEITEM Next(HTREEITEM item, uint relation) =>
        (HTREEITEM)(nint)SendMessageW(Handle, TVM.TVM_GETNEXTITEM, relation, (nint)item);

    private int Tag(HTREEITEM handle)
    {
        TVITEMW item = new() { mask = TVIF.TVIF_PARAM, hItem = handle };
        SendMessageW(Handle, TVM.TVM_GETITEMW, 0, (nint)(&item));
        return (int)item.lParam;
    }
}
