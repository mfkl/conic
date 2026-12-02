using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>
/// Home's sections down the left of the main window, drawn in its client
/// area under the title bar, with Settings at the bottom. The content panel
/// beside it gets a rounded top-left corner.
/// </summary>
internal sealed unsafe class HomeNav(Window window, PlayerPresentationViewModel player, Painter painter)
{
    public const int WidthDip = 208;
    private const int ItemDip = 40, CornerDip = 8;
    // VLC's orange.
    public static readonly DXGI_RGBA Accent = Direct2D.Color(255, 136, 0);
    private static readonly (string Section, string Icon, string ActiveIcon)[] Sections =
    [
        ("Home", "Home", "HomeActive"),
        ("Continue watching", "Playback", "Playback"),
        ("Recent", "Recent", "Recent"),
        ("Favorites", "Favorite", "FavoriteActive"),
    ];
    private const string Settings = "Settings";
    private string _hover = string.Empty, _pressed = string.Empty, _shown = string.Empty;
    private bool _tracking;

    public bool IsShown { get; set; }

    public int Width => IsShown ? window.Scale(WidthDip) : 0;

    /// <summary>Where the nav starts: under the title bar.</summary>
    public int Top { get; set; }

    public void Update()
    {
        if (player.HomeSection == _shown) return;
        _shown = player.HomeSection;
        Invalidate();
    }

    public LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (!IsShown) return null;
        POINT point = new() { x = (short)LOWORD(lParam), y = (short)HIWORD(lParam) };
        switch (message)
        {
            case WM.WM_MOUSEMOVE:
                if (!_tracking)
                {
                    TRACKMOUSEEVENT track = new() { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TME.TME_LEAVE, hwndTrack = window.Handle };
                    _tracking = TrackMouseEvent(&track);
                }
                SetHover(ItemAt(point));
                return null;
            case WM.WM_MOUSELEAVE:
                _tracking = false;
                SetHover(string.Empty);
                return null;
            case WM.WM_LBUTTONDOWN when ItemAt(point) is { Length: > 0 } item:
                _pressed = item;
                SetCapture(window.Handle);
                return 0;
            case WM.WM_LBUTTONUP when _pressed.Length > 0:
                ReleaseCapture();
                string pressed = _pressed;
                _pressed = string.Empty;
                if (ItemAt(point) != pressed) return 0;
                if (pressed == Settings) player.Registry.Execute(PlayerCommandId.OpenSettings);
                else player.Registry.Execute(PlayerCommandId.SelectHomeSection, pressed);
                return 0;
        }
        return null;
    }

    public void Paint(HDC context)
    {
        if (!IsShown) return;
        bool dark = window.IsDark;
        RECT client;
        GetClientRect(window.Handle, &client);
        DXGI_RGBA background = TitleBar.Background(dark);
        ID2D1RenderTarget* target = painter.Begin(context, new RECT { top = Top, right = Width, bottom = client.bottom });
        target->Clear(&background);
        D2D_MATRIX_3X2_F shift = D2D_MATRIX_3X2_F.Translation(0, -Top);
        target->SetTransform(&shift);
        using (Brushes brushes = new(target))
        {
            foreach ((string item, RECT bounds) in Items(client.bottom))
            {
                bool selected = item == player.HomeSection;
                if (item == _hover)
                {
                    float inset = window.Scale(4);
                    D2D1_ROUNDED_RECT hover = new() { rect = new(bounds.left + inset, bounds.top + inset, bounds.right - inset, bounds.bottom - inset), radiusX = inset, radiusY = inset };
                    target->FillRoundedRectangle(&hover, brushes.Get(TitleBar.HoverFill(dark)));
                }
                float middle = (bounds.top + bounds.bottom) / 2f, icon = window.Scale(20), x = bounds.left + window.Scale(16);
                if (selected)
                {
                    float half = window.Scale(10), bar = window.Scale(3);
                    D2D1_ROUNDED_RECT marker = new() { rect = new(bounds.left + window.Scale(2), middle - half, bounds.left + window.Scale(2) + bar, middle + half), radiusX = bar / 2, radiusY = bar / 2 };
                    target->FillRoundedRectangle(&marker, brushes.Get(Accent));
                }
                DXGI_RGBA text = TitleBar.Foreground(dark, selected ? 1 : 0.72f);
                string iconName = Sections.FirstOrDefault(section => section.Section == item) is { Section: not null } entry ? (selected ? entry.ActiveIcon : entry.Icon) : "Settings";
                Direct2D.DrawIcon(target, PlayerIcons.Get(iconName), new D2D_RECT_F(x, middle - icon / 2, x + icon, middle + icon / 2), brushes.Get(selected ? Accent : text));
                D2D_RECT_F label = new(x + icon + window.Scale(12), bounds.top, bounds.right - window.Scale(8), bounds.bottom);
                Painter.DrawText(target, item, painter.Text(window.Scale(14), bold: selected), label, brushes.Get(text));
            }
        }
        D2D_MATRIX_3X2_F identity = D2D_MATRIX_3X2_F.Identity;
        target->SetTransform(&identity);
        painter.End();

        // The content panel's rounded corner.
        int corner = window.Scale(CornerDip);
        target = painter.Begin(context, new RECT { left = Width, top = Top, right = Width + corner, bottom = Top + corner });
        target->Clear(&background);
        using (Brushes brushes = new(target))
        {
            D2D1_ROUNDED_RECT panel = new() { rect = new(0, 0, 2 * corner, 2 * corner), radiusX = corner, radiusY = corner };
            target->FillRoundedRectangle(&panel, brushes.Get(dark ? Direct2D.Color(0x20, 0x20, 0x20) : Direct2D.Color(255, 255, 255)));
        }
        painter.End();
    }

    private List<(string Item, RECT Bounds)> Items(int bottom)
    {
        int item = window.Scale(ItemDip), margin = window.Scale(8), top = Top + margin;
        List<(string, RECT)> items = [];
        foreach ((string section, _, _) in Sections)
        {
            items.Add((section, new RECT { left = margin, top = top, right = Width - margin, bottom = top + item }));
            top += item;
        }
        items.Add((Settings, new RECT { left = margin, top = bottom - margin - item, right = Width - margin, bottom = bottom - margin }));
        return items;
    }

    private string ItemAt(POINT point)
    {
        if (point.x >= Width || point.y < Top) return string.Empty;
        RECT client;
        GetClientRect(window.Handle, &client);
        foreach ((string item, RECT bounds) in Items(client.bottom))
            if (point.x >= bounds.left && point.x < bounds.right && point.y >= bounds.top && point.y < bounds.bottom)
                return item;
        return string.Empty;
    }

    private void SetHover(string item)
    {
        if (item == _hover) return;
        _hover = item;
        Invalidate();
    }

    private void Invalidate()
    {
        if (!IsShown) return;
        RECT area;
        GetClientRect(window.Handle, &area);
        area.top = Top;
        area.right = Width + window.Scale(CornerDip);
        InvalidateRect(window.Handle, &area, false);
    }
}
