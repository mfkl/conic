using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

public sealed unsafe class ScrollPanel : Window
{
    private const uint SIF_RANGE = 0x1, SIF_PAGE = 0x2, SIF_POS = 0x4, SIF_TRACKPOS = 0x10;
    private const int SB_VERT = 1;
    private const uint SW_SCROLLCHILDREN = 0x1, SW_INVALIDATE = 0x2, SW_ERASE = 0x4;
    private int _offset;
    private int _contentHeight;
    private int _wheelRemainder;
    private bool _arranging;
    private int _frozen;

    public ScrollPanel(Window parent) : base(parent, WS.WS_VSCROLL, Surface.Page) { }

    public Func<int, int, int>? Arrange { get; set; }

    public void SetBounds(int x, int y, int width, int height)
    {
        (width, height) = (Math.Max(0, width), Math.Max(0, height));
        RECT current;
        GetWindowRect(Handle, &current);
        MapWindowPoints(HWND.NULL, GetParent(Handle), (POINT*)&current, 2);
        if (current.left == x && current.top == y && current.right - current.left == width && current.bottom - current.top == height) return;
        SetWindowPos(Handle, HWND.NULL, x, y, width, height, SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);
    }

    /// <summary>
    /// Stops drawing until the matching <see cref="Thaw"/>: controls paint
    /// as soon as their value is set, one by one.
    /// </summary>
    public void Freeze()
    {
        if (_frozen++ == 0) SendMessageW(Handle, WM.WM_SETREDRAW, 0, 0);
    }

    public void Thaw()
    {
        if (--_frozen > 0) return;
        SendMessageW(Handle, WM.WM_SETREDRAW, 1, 0);
        RedrawWindow(Handle, null, HRGN.NULL, RDW.RDW_INVALIDATE | RDW.RDW_ERASE | RDW.RDW_ALLCHILDREN | RDW.RDW_FRAME);
    }

    public void Rearrange()
    {
        // The scroll bar showing or hiding resizes the panel: this pass handles it.
        if (_arranging) return;
        _arranging = true;
        RECT client;
        GetClientRect(Handle, &client);
        Freeze();
        _contentHeight = Arrange?.Invoke(client.right, -_offset) ?? 0;
        int clamped = Math.Clamp(_offset, 0, Math.Max(0, _contentHeight - client.bottom));
        if (clamped != _offset)
        {
            _offset = clamped;
            _contentHeight = Arrange?.Invoke(client.right, -_offset) ?? 0;
        }
        UpdateScrollBar(client.bottom);
        // The scroll bar changed the width.
        RECT after;
        GetClientRect(Handle, &after);
        if (after.right != client.right)
            _contentHeight = Arrange?.Invoke(after.right, -_offset) ?? 0;
        _arranging = false;
        Thaw();
    }

    public void ResetScroll() => _offset = 0;

    protected override void OnDpiChanged() => Rearrange();

    protected override LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case WM.WM_SIZE:
                Rearrange();
                return 0;
            case WM.WM_VSCROLL when lParam == 0:
                OnScrollBar(LOWORD(wParam));
                return 0;
            case WM.WM_MOUSEWHEEL:
                int lines = 3;
                SystemParametersInfoW(SPI.SPI_GETWHEELSCROLLLINES, 0, &lines, 0);
                _wheelRemainder += (short)HIWORD(wParam);
                int notches = _wheelRemainder / WHEEL_DELTA;
                _wheelRemainder -= notches * WHEEL_DELTA;
                ScrollTo(_offset - notches * Math.Max(1, lines) * Scale(20));
                return 0;
        }
        return null;
    }

    protected internal override void OnControlFocused(Control control)
    {
        RECT client;
        GetClientRect(Handle, &client);
        // The control may sit in a card.
        RECT bounds;
        GetWindowRect(control.Handle, &bounds);
        MapWindowPoints(HWND.NULL, Handle, (POINT*)&bounds, 2);
        int margin = Scale(12);
        if (bounds.top < 0)
            ScrollTo(_offset + bounds.top - margin);
        else if (bounds.bottom > client.bottom)
            ScrollTo(_offset + Math.Min(bounds.bottom - client.bottom + margin, bounds.top - margin));
    }

    private void OnScrollBar(int code)
    {
        RECT client;
        GetClientRect(Handle, &client);
        int line = Scale(20), page = Math.Max(line, client.bottom - line);
        switch (code)
        {
            case SB.SB_LINEUP: ScrollTo(_offset - line); break;
            case SB.SB_LINEDOWN: ScrollTo(_offset + line); break;
            case SB.SB_PAGEUP: ScrollTo(_offset - page); break;
            case SB.SB_PAGEDOWN: ScrollTo(_offset + page); break;
            case SB.SB_TOP: ScrollTo(0); break;
            case SB.SB_BOTTOM: ScrollTo(int.MaxValue); break;
            case SB.SB_THUMBTRACK:
            case SB.SB_THUMBPOSITION:
                SCROLLINFO info = new() { cbSize = (uint)sizeof(SCROLLINFO), fMask = SIF_TRACKPOS };
                GetScrollInfo(Handle, SB_VERT, &info);
                ScrollTo(info.nTrackPos);
                break;
        }
    }

    private void ScrollTo(int offset)
    {
        RECT client;
        GetClientRect(Handle, &client);
        offset = Math.Clamp(offset, 0, Math.Max(0, _contentHeight - client.bottom));
        if (offset == _offset) return;
        int delta = _offset - offset;
        _offset = offset;
        ScrollWindowEx(Handle, 0, delta, null, null, HRGN.NULL, null, SW_SCROLLCHILDREN | SW_INVALIDATE | SW_ERASE);
        UpdateScrollBar(client.bottom);
        UpdateWindow(Handle);
    }

    private void UpdateScrollBar(int clientHeight)
    {
        SCROLLINFO info = new()
        {
            cbSize = (uint)sizeof(SCROLLINFO),
            fMask = SIF_RANGE | SIF_PAGE | SIF_POS,
            nMin = 0,
            nMax = Math.Max(0, _contentHeight - 1),
            nPage = (uint)Math.Max(0, clientHeight),
            nPos = _offset,
        };
        SetScrollInfo(Handle, SB_VERT, &info, true);
    }
}
