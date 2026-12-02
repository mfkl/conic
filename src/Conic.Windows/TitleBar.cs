using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal enum TitlePart { None, Sidebar, Back, Queue, More, Minimize, Maximize, Close }

/// <summary>
/// Conic's title bar, drawn at the top of the main window's client area:
/// the sidebar toggle on Home, back, the logo, the title, the queue, the ⋮
/// menu and, when the window has no caption of its own, the window buttons.
/// </summary>
internal sealed unsafe class TitleBar(Window window, PlayerPresentationViewModel player, Painter painter)
{
    public const int HeightDip = 40;
    private static readonly DXGI_RGBA CloseHover = Direct2D.Color(0xC4, 0x2B, 0x1C);
    private HICON _logo;
    private int _logoSize;
    private TitlePart _hover, _pressed;
    private bool _active = true, _tracking, _trackingFrame;
    private string _state = string.Empty;

    public event Action<TitlePart>? Clicked;

    public bool IsShown { get; set; } = true;

    /// <summary>Whether the window buttons and the top resize border are Conic's.</summary>
    public bool HasWindowButtons { get; set; }

    public bool IsSidebarOpen { get; set; }

    public int Height => IsShown ? window.Scale(HeightDip) : 0;

    /// <summary>The thickness of the resize border Windows would put above the caption.</summary>
    public int ResizeBorder { get; set; }

    public static DXGI_RGBA Background(bool dark) => dark ? Direct2D.Color(0, 0, 0) : Direct2D.Color(0xF3, 0xF3, 0xF3);

    public static DXGI_RGBA Foreground(bool dark, float alpha = 1) => dark ? Direct2D.Color(255, 255, 255, alpha) : Direct2D.Color(0x1A, 0x1A, 0x1A, alpha);

    public static DXGI_RGBA HoverFill(bool dark) => dark ? Direct2D.Color(255, 255, 255, 0.1f) : Direct2D.Color(0, 0, 0, 0.06f);

    private bool IsHome => player.IsHomeOpen || !player.HasPlayableMedia;

    private PlayerCommandId BackCommand => IsHome ? PlayerCommandId.ShowPlayer : PlayerCommandId.ShowHome;

    /// <summary>Repaints when what it shows changed.</summary>
    public void Update()
    {
        string state = $"{IsHome} {IsSidebarOpen} {player.Registry.CanExecute(BackCommand)} {player.TitleBarText}";
        if (state == _state) return;
        _state = state;
        Invalidate();
    }

    public LRESULT HitTest(POINT point)
    {
        if (point.y >= Height) return HTCLIENT;
        if (HasWindowButtons && !IsZoomed(window.Handle) && point.y < ResizeBorder)
        {
            RECT client;
            GetClientRect(window.Handle, &client);
            return point.x < ResizeBorder ? HTTOPLEFT : point.x >= client.right - ResizeBorder ? HTTOPRIGHT : HTTOP;
        }
        return PartAt(point) switch
        {
            TitlePart.None => HTCAPTION,
            TitlePart.Minimize => HTMINBUTTON,
            TitlePart.Maximize => HTMAXBUTTON,
            TitlePart.Close => HTCLOSE,
            _ => HTCLIENT,
        };
    }

    /// <summary>The window's mouse and activation messages that concern the title bar.</summary>
    public LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam)
    {
        POINT point = new() { x = (short)LOWORD(lParam), y = (short)HIWORD(lParam) };
        switch (message)
        {
            case WM.WM_NCACTIVATE:
                _active = wParam != 0;
                Invalidate();
                return null;
            case WM.WM_MOUSEMOVE:
                Track(ref _tracking, 0);
                SetHover(point.y < Height ? PartAt(point) : TitlePart.None);
                return null;
            case WM.WM_MOUSELEAVE:
                _tracking = false;
                if (!IsWindowButton(_hover)) SetHover(TitlePart.None);
                return null;
            case WM.WM_LBUTTONDOWN when point.y < Height && PartAt(point) is not TitlePart.None and var part:
                _pressed = part;
                SetCapture(window.Handle);
                return 0;
            case WM.WM_LBUTTONUP when _pressed != TitlePart.None:
                ReleaseCapture();
                Release(PartAt(point));
                return 0;
            case WM.WM_NCMOUSEMOVE:
                Track(ref _trackingFrame, TME.TME_NONCLIENT);
                SetHover(Part((int)(nint)wParam));
                return null;
            case WM.WM_NCMOUSELEAVE:
                _trackingFrame = false;
                _pressed = TitlePart.None;
                if (IsWindowButton(_hover)) SetHover(TitlePart.None);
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

    public void Paint(HDC context, int width)
    {
        if (!IsShown) return;
        bool dark = window.IsDark;
        DXGI_RGBA background = Background(dark), foreground = Foreground(dark, _active ? 1 : 0.6f), dimmed = Foreground(dark, 0.36f);
        ID2D1RenderTarget* target = painter.Begin(context, new RECT { right = width, bottom = Height });
        target->Clear(&background);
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
        painter.End();
        RECT logo = LogoBounds();
        DrawIconEx(context, logo.left, logo.top, Logo(logo.right - logo.left), logo.right - logo.left, logo.bottom - logo.top, 0, HBRUSH.NULL, DI.DI_NORMAL);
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
        if (part != pressed) return;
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
        if (window.Handle == HWND.NULL || !IsShown) return;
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
        int height = Height, button = window.Scale(40), windowButton = window.Scale(46);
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

    private RECT LogoBounds()
    {
        int size = window.Scale(24), left = window.Scale(4) + window.Scale(40) * (IsHome ? 2 : 1) + window.Scale(8), top = (Height - size) / 2;
        return new RECT { left = left, top = top, right = left + size, bottom = top + size };
    }

    private D2D_RECT_F? TitleBounds(int width)
    {
        float left = LogoBounds().right + window.Scale(12);
        float right = Parts(width)[^1].Bounds.left - window.Scale(12);
        return right > left ? new D2D_RECT_F(left, 0, right, Height) : null;
    }

    private HICON Logo(int size)
    {
        if (_logo != HICON.NULL && _logoSize == size) return _logo;
        if (_logo != HICON.NULL) DestroyIcon(_logo);
        _logo = (HICON)LoadImageW(GetModuleHandleW(null), (char*)32512, IMAGE.IMAGE_ICON, size, size, 0);
        _logoSize = size;
        return _logo;
    }
}
