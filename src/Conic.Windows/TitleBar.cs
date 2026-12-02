using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal enum TitlePart { None, Sidebar, Back, Queue, More, Minimize, Maximize, Close }

/// <summary>
/// Conic's title bar: the sidebar toggle on Home, back, the logo, the
/// title, the queue, the ⋮ menu and, when the window has no caption of its
/// own, the window buttons. Drawn at the top of the main window's client
/// area on Home, and by <see cref="TitleOverlay"/> over the video.
/// </summary>
internal sealed unsafe class TitleBar(Window window, PlayerPresentationViewModel player, Painter painter)
{
    public const int HeightDip = 40;
    private static readonly DXGI_RGBA CloseHover = Direct2D.Color(0xC4, 0x2B, 0x1C);
    private TitlePart _hover, _pressed;
    private bool _active = true, _tracking, _trackingFrame;
    private string _state = string.Empty;

    public event Action<TitlePart>? Clicked;

    /// <summary>The overlay draws it: something it shows changed.</summary>
    public event Action? Changed;

    /// <summary>In the window's client area, rather than over the video.</summary>
    public bool IsShown { get; set; } = true;

    /// <summary>Whether the window buttons and the top resize border are Conic's.</summary>
    public bool HasWindowButtons { get; set; }

    public bool IsSidebarOpen { get; set; }

    public int Height => IsShown ? FullHeight : 0;

    public int FullHeight => window.Scale(HeightDip);

    /// <summary>The thickness of the resize border Windows would put above the caption.</summary>
    public int ResizeBorder { get; set; }

    /// <summary>Whether a point of the client area is on the top resize border.</summary>
    public bool OnResizeBorder(POINT point) => HasWindowButtons && !IsZoomed(window.Handle) && point.y < ResizeBorder;

    public static DXGI_RGBA Background(bool dark) => dark ? Direct2D.Color(0, 0, 0) : Direct2D.Color(0xF3, 0xF3, 0xF3);

    public static DXGI_RGBA Foreground(bool dark, float alpha = 1) => dark ? Direct2D.Color(255, 255, 255, alpha) : Direct2D.Color(0x1A, 0x1A, 0x1A, alpha);

    public static DXGI_RGBA HoverFill(bool dark) => dark ? Direct2D.Color(255, 255, 255, 0.1f) : Direct2D.Color(0, 0, 0, 0.06f);

    private bool IsHome => player.IsHomeOpen || !player.HasPlayableMedia;

    private PlayerCommandId BackCommand => IsHome ? PlayerCommandId.ShowPlayer : PlayerCommandId.ShowHome;

    /// <summary>Repaints when what it shows changed.</summary>
    public void Update()
    {
        string state = $"{IsHome} {IsSidebarOpen} {HasWindowButtons} {player.Registry.CanExecute(BackCommand)} {player.TitleBarText}";
        if (state == _state) return;
        _state = state;
        Invalidate();
    }

    public LRESULT HitTest(POINT point)
    {
        if (OnResizeBorder(point))
        {
            RECT client;
            GetClientRect(window.Handle, &client);
            return point.x < ResizeBorder ? HTTOPLEFT : point.x >= client.right - ResizeBorder ? HTTOPRIGHT : HTTOP;
        }
        if (point.y >= Height) return HTCLIENT;
        return PartAt(point) switch
        {
            TitlePart.None => HTCAPTION,
            TitlePart.Minimize => HTMINBUTTON,
            TitlePart.Maximize => HTMAXBUTTON,
            TitlePart.Close => HTCLOSE,
            _ => HTCLIENT,
        };
    }

    /// <summary>The window's mouse and activation messages that concern the title bar in it.</summary>
    public LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        POINT point = new() { x = (short)LOWORD(lParam), y = (short)HIWORD(lParam) };
        switch (message)
        {
            case WM.WM_NCACTIVATE:
                _active = wParam != 0;
                Invalidate();
                return null;
            case WM.WM_MOUSEMOVE when IsShown:
                Track(ref _tracking, 0);
                MouseMove(point);
                return null;
            case WM.WM_MOUSELEAVE:
                _tracking = false;
                if (!IsWindowButton(_hover)) MouseLeave();
                return null;
            case WM.WM_LBUTTONDOWN when IsShown && point.y < Height && MouseDown(point):
                SetCapture(window.Handle);
                return 0;
            case WM.WM_LBUTTONUP when _pressed != TitlePart.None:
                ReleaseCapture();
                MouseUp(point);
                return 0;
            case WM.WM_NCMOUSEMOVE:
                Track(ref _trackingFrame, TME.TME_NONCLIENT);
                SetHover(Part((int)(nint)wParam));
                return null;
            case WM.WM_NCMOUSELEAVE:
                _trackingFrame = false;
                _pressed = TitlePart.None;
                if (IsWindowButton(_hover)) MouseLeave();
                return null;
            // Windows would draw its own buttons on these.
            case WM.WM_NCLBUTTONDOWN or WM.WM_NCLBUTTONDBLCLK when Part((int)(nint)wParam) is not TitlePart.None and var part:
                _pressed = part;
                return 0;
            case WM.WM_NCLBUTTONUP when Part((int)(nint)wParam) is not TitlePart.None and var part:
                Release(part);
                return 0;
        }
        return null;
    }

    public void MouseMove(POINT point) => SetHover(point.y < FullHeight ? PartAt(point) : TitlePart.None);

    public void MouseLeave() => SetHover(TitlePart.None);

    /// <summary>Presses the part under the point; false over empty space.</summary>
    public bool MouseDown(POINT point)
    {
        _pressed = PartAt(point);
        return _pressed != TitlePart.None;
    }

    public void MouseUp(POINT point) => Release(PartAt(point));

    public void Paint(HDC context, int width)
    {
        if (!IsShown) return;
        DXGI_RGBA background = Background(window.IsDark);
        ID2D1RenderTarget* target = painter.Begin(context, new RECT { right = width, bottom = Height });
        target->Clear(&background);
        Draw(target, width, overlay: false);
        painter.End();
    }

    /// <summary>Draws the parts; over the video they are white.</summary>
    public void Draw(ID2D1RenderTarget* target, int width, bool overlay)
    {
        bool dark = window.IsDark || overlay;
        DXGI_RGBA foreground = Foreground(dark, _active || overlay ? 1 : 0.6f), dimmed = Foreground(dark, 0.36f);
        using (Brushes brushes = new(target))
        {
            foreach ((TitlePart part, RECT bounds) in Parts(width))
            {
                bool enabled = part != TitlePart.Back || player.Registry.CanExecute(BackCommand);
                D2D_RECT_F box = new(bounds.left, bounds.top, bounds.right, bounds.bottom);
                if (enabled && part == _hover)
                {
                    if (IsWindowButton(part))
                    {
                        target->FillRectangle(&box, brushes.Get(part == TitlePart.Close ? CloseHover : HoverFill(dark)));
                    }
                    else
                    {
                        float inset = window.Scale(4);
                        D2D1_ROUNDED_RECT rounded = new() { rect = new(box.left + inset, box.top + inset, box.right - inset, box.bottom - inset), radiusX = inset, radiusY = inset };
                        target->FillRoundedRectangle(&rounded, brushes.Get(HoverFill(dark)));
                    }
                }
                float icon = window.Scale(IsWindowButton(part) ? 16 : 20);
                float x = (box.left + box.right - icon) / 2, y = (box.top + box.bottom - icon) / 2;
                DXGI_RGBA color = !enabled ? dimmed
                    : part == TitlePart.Close && part == _hover ? Direct2D.Color(255, 255, 255)
                    : part == TitlePart.Sidebar && IsSidebarOpen ? HomeNav.Accent
                    : foreground;
                // The design's ⋮ is the shared ⋯ turned upright.
                D2D_MATRIX_3X2_F turn = part == TitlePart.More ? D2D_MATRIX_3X2_F.Rotation(90, new D2D_POINT_2F(x + icon / 2, y + icon / 2)) : D2D_MATRIX_3X2_F.Identity;
                target->SetTransform(&turn);
                Direct2D.DrawIcon(target, PlayerIcons.Get(Icon(part)), new D2D_RECT_F(x, y, x + icon, y + icon), brushes.Get(color));
                D2D_MATRIX_3X2_F identity = D2D_MATRIX_3X2_F.Identity;
                target->SetTransform(&identity);
            }
            if (!IsHome && TitleBounds(width) is { } title)
                Painter.DrawText(target, player.TitleBarText, painter.Text(window.Scale(14)), title, brushes.Get(foreground));
        }
        AppIcon.Draw(target, LogoBounds());
    }

    public RECT MoreBounds()
    {
        RECT client;
        GetClientRect(window.Handle, &client);
        return Parts(client.right).First(part => part.Part == TitlePart.More).Bounds;
    }

    private void Release(TitlePart part)
    {
        TitlePart pressed = _pressed;
        _pressed = TitlePart.None;
        if (part != pressed || part == TitlePart.None) return;
        if (part != TitlePart.Back) Clicked?.Invoke(part);
        else if (player.Registry.CanExecute(BackCommand)) player.Registry.Execute(BackCommand);
    }

    private void Track(ref bool tracking, uint frame)
    {
        if (tracking) return;
        TRACKMOUSEEVENT track = new() { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TME.TME_LEAVE | frame, hwndTrack = window.Handle };
        tracking = TrackMouseEvent(&track);
    }

    private void SetHover(TitlePart part)
    {
        if (part == _hover) return;
        _hover = part;
        Invalidate();
    }

    private void Invalidate()
    {
        if (window.Handle == HWND.NULL) return;
        if (!IsShown)
        {
            Changed?.Invoke();
            return;
        }
        RECT client;
        GetClientRect(window.Handle, &client);
        client.bottom = Height;
        InvalidateRect(window.Handle, &client, false);
    }

    private static bool IsWindowButton(TitlePart part) => part is TitlePart.Minimize or TitlePart.Maximize or TitlePart.Close;

    private static TitlePart Part(int hit) => hit switch
    {
        HTMINBUTTON => TitlePart.Minimize,
        HTMAXBUTTON => TitlePart.Maximize,
        HTCLOSE => TitlePart.Close,
        _ => TitlePart.None,
    };

    private string Icon(TitlePart part) => part switch
    {
        TitlePart.Sidebar => IsSidebarOpen ? "SidebarActive" : "Sidebar",
        TitlePart.Back => "ArrowLeft",
        TitlePart.Queue => "Playlist",
        TitlePart.More => "More",
        TitlePart.Minimize => "Minimize",
        TitlePart.Maximize => IsZoomed(window.Handle) ? "Restore" : "Maximize",
        _ => "Close",
    };

    private TitlePart PartAt(POINT point)
    {
        RECT client;
        GetClientRect(window.Handle, &client);
        foreach ((TitlePart part, RECT bounds) in Parts(client.right))
            if (point.x >= bounds.left && point.x < bounds.right && point.y >= bounds.top && point.y < bounds.bottom)
                return part;
        return TitlePart.None;
    }

    private List<(TitlePart Part, RECT Bounds)> Parts(int width)
    {
        int height = FullHeight, button = window.Scale(40), windowButton = window.Scale(46);
        List<(TitlePart, RECT)> parts = [];
        int left = window.Scale(4);
        foreach (TitlePart part in IsHome ? new[] { TitlePart.Sidebar, TitlePart.Back } : [TitlePart.Back])
        {
            parts.Add((part, new RECT { left = left, right = left + button, bottom = height }));
            left += button;
        }
        int right = width;
        if (HasWindowButtons)
        {
            foreach (TitlePart part in new[] { TitlePart.Close, TitlePart.Maximize, TitlePart.Minimize })
            {
                parts.Add((part, new RECT { left = right - windowButton, right = right, bottom = height }));
                right -= windowButton;
            }
        }
        right -= window.Scale(4);
        foreach (TitlePart part in new[] { TitlePart.More, TitlePart.Queue })
        {
            parts.Add((part, new RECT { left = right - button, right = right, bottom = height }));
            right -= button;
        }
        return parts;
    }

    private D2D_RECT_F LogoBounds()
    {
        float size = window.Scale(24), left = window.Scale(4) + window.Scale(40) * (IsHome ? 2 : 1) + window.Scale(8), top = (FullHeight - size) / 2;
        return new D2D_RECT_F(left, top, left + size, top + size);
    }

    private D2D_RECT_F? TitleBounds(int width)
    {
        float left = LogoBounds().right + window.Scale(12);
        float right = Parts(width)[^1].Bounds.left - window.Scale(12);
        return right > left ? new D2D_RECT_F(left, 0, right, FullHeight) : null;
    }
}
