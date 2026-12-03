using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>A rounded panel holding one row of controls, as in Windows 11's Settings.</summary>
public sealed unsafe class Card : Window
{
    private static readonly Painter s_painter = new();
    private readonly Window _page;

    public Card(Window page) : base(page, 0, Surface.Card) => _page = page;

    public bool IsVisible
    {
        get => IsWindowVisible(Handle);
        set => ShowWindow(Handle, value ? SW.SW_SHOW : SW.SW_HIDE);
    }

    public void SetBounds(int x, int y, int width, int height)
    {
        (width, height) = (Math.Max(0, width), Math.Max(0, height));
        RECT current;
        GetWindowRect(Handle, &current);
        MapWindowPoints(HWND.NULL, _page.Handle, (POINT*)&current, 2);
        if (current.left == x && current.top == y && current.right - current.left == width && current.bottom - current.top == height) return;
        SetWindowPos(Handle, HWND.NULL, x, y, width, height, SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);
    }

    protected internal override void OnControlFocused(Control control) => _page.OnControlFocused(control);

    protected override LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message != WM.WM_ERASEBKGND) return null;
        RECT area;
        GetClientRect(Handle, &area);
        if (area.right <= 0 || area.bottom <= 0) return 1;
        ID2D1RenderTarget* target = s_painter.Begin((HDC)(nint)wParam, area);
        DXGI_RGBA page = Color(_page.BackgroundColor);
        target->Clear(&page);
        float radius = Scale(6);
        D2D1_ROUNDED_RECT shape = new() { rect = new(0.5f, 0.5f, area.right - 0.5f, area.bottom - 0.5f), radiusX = radius, radiusY = radius };
        using (Brushes brushes = new(target))
        {
            target->FillRoundedRectangle(&shape, brushes.Get(Color(BackgroundColor)));
            target->DrawRoundedRectangle(&shape, brushes.Get(IsDark ? Direct2D.Color(0x1D, 0x1D, 0x1D) : Direct2D.Color(0xE5, 0xE5, 0xE5)), 1, null);
        }
        s_painter.End();
        return 1;
    }

    private static DXGI_RGBA Color(COLORREF color) => Direct2D.Color(GetRValue(color), GetGValue(color), GetBValue(color));
}
