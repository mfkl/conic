using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal enum TitlePart { None, Back, Queue, More, Minimize, Maximize, Close }

/// <summary>
/// Conic's title bar, drawn at the top of the main window's client area:
/// back, the logo, the title, the queue, the ⋮ menu and, when the window
/// has no caption of its own, the window buttons.
/// </summary>
internal sealed unsafe class TitleBar(Window window, PlayerPresentationViewModel player)
{
    public const int HeightDip = 40;
    private static readonly DXGI_RGBA CloseHover = Direct2D.Color(0xC4, 0x2B, 0x1C);
    private ID2D1DCRenderTarget* _target;
    private IDWriteTextFormat* _titleFormat;
    private int _titleFormatDpi;
    private HICON _logo;
    private int _logoSize;
    private TitlePart _hover, _pressed;
    private bool _active = true, _tracking, _trackingFrame;
    private string _state = string.Empty;

    public event Action<TitlePart>? Clicked;

    public bool IsShown { get; set; } = true;

    /// <summary>Whether the window buttons and the top resize border are Conic's.</summary>
    public bool HasWindowButtons { get; set; }

    public int Height => IsShown ? window.Scale(HeightDip) : 0;

    /// <summary>The thickness of the resize border Windows would put above the caption.</summary>
    public int ResizeBorder { get; set; }

    private bool IsHome => player.IsHomeOpen || !player.HasPlayableMedia;

    private PlayerCommandId BackCommand => IsHome ? PlayerCommandId.ShowPlayer : PlayerCommandId.ShowHome;

    /// <summary>Repaints when what it shows changed.</summary>
    public void Update()
    {
        string state = $"{IsHome} {player.Registry.CanExecute(BackCommand)} {player.TitleBarText}";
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
                if (_hover is TitlePart.Back or TitlePart.Queue or TitlePart.More) SetHover(TitlePart.None);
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
                if (_hover is TitlePart.Minimize or TitlePart.Maximize or TitlePart.Close) SetHover(TitlePart.None);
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
        DXGI_RGBA background = dark ? Direct2D.Color(0, 0, 0) : Direct2D.Color(0xF3, 0xF3, 0xF3);
        DXGI_RGBA foreground = dark ? Direct2D.Color(255, 255, 255, _active ? 1 : 0.6f) : Direct2D.Color(0x1A, 0x1A, 0x1A, _active ? 1 : 0.6f);
        DXGI_RGBA dimmed = dark ? Direct2D.Color(255, 255, 255, 0.36f) : Direct2D.Color(0, 0, 0, 0.36f);
        DXGI_RGBA hover = dark ? Direct2D.Color(255, 255, 255, 0.1f) : Direct2D.Color(0, 0, 0, 0.06f);
        int height = Height;
        RECT area = new() { right = width, bottom = height };
        ID2D1DCRenderTarget* target = Target();
        target->BindDC(context, &area);
        target->BeginDraw();
        target->Clear(&background);
        using (Brushes brushes = new((ID2D1RenderTarget*)target))
        {
            foreach ((TitlePart part, RECT bounds) in Parts(width))
            {
                bool enabled = part != TitlePart.Back || player.Registry.CanExecute(BackCommand);
                bool windowButton = part is TitlePart.Minimize or TitlePart.Maximize or TitlePart.Close;
                D2D_RECT_F box = new(bounds.left, bounds.top, bounds.right, bounds.bottom);
                if (enabled && part == _hover)
                {
                    if (windowButton)
                    {
                        target->FillRectangle(&box, brushes.Get(part == TitlePart.Close ? CloseHover : hover));
                    }
                    else
                    {
                        float inset = window.Scale(4);
                        D2D1_ROUNDED_RECT rounded = new() { rect = new(box.left + inset, box.top + inset, box.right - inset, box.bottom - inset), radiusX = inset, radiusY = inset };
                        target->FillRoundedRectangle(&rounded, brushes.Get(hover));
                    }
                }
                float icon = window.Scale(windowButton ? 16 : 20);
                float x = (box.left + box.right - icon) / 2, y = (box.top + box.bottom - icon) / 2;
                DXGI_RGBA color = !enabled ? dimmed : part == TitlePart.Close && part == _hover ? Direct2D.Color(255, 255, 255) : foreground;
                // The design's ⋮ is the shared ⋯ turned upright.
                D2D_MATRIX_3X2_F turn = part == TitlePart.More ? D2D_MATRIX_3X2_F.Rotation(90, new D2D_POINT_2F(x + icon / 2, y + icon / 2)) : D2D_MATRIX_3X2_F.Identity;
                target->SetTransform(&turn);
                Direct2D.DrawIcon((ID2D1RenderTarget*)target, PlayerIcons.Get(Icon(part)), new D2D_RECT_F(x, y, x + icon, y + icon), brushes.Get(color));
                D2D_MATRIX_3X2_F identity = D2D_MATRIX_3X2_F.Identity;
                target->SetTransform(&identity);
            }
            if (!IsHome && TitleBounds(width) is { } title)
            {
                string text = player.TitleBarText;
                fixed (char* characters = text)
                    target->DrawText(characters, (uint)text.Length, TitleFormat(), &title, brushes.Get(foreground),
                        D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
            }
        }
        if (target->EndDraw(null, null) == D2DERR.D2DERR_RECREATE_TARGET)
        {
            _target->Release();
            _target = null;
        }
        RECT logo = LogoBounds();
        DrawIconEx(context, logo.left, logo.top, Logo(logo.right - logo.left), logo.right - logo.left, logo.bottom - logo.top, 0, HBRUSH.NULL, DI.DI_NORMAL);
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

    private static TitlePart Part(int hit) => hit switch
    {
        HTMINBUTTON => TitlePart.Minimize,
        HTMAXBUTTON => TitlePart.Maximize,
        HTCLOSE => TitlePart.Close,
        _ => TitlePart.None,
    };

    private string Icon(TitlePart part) => part switch
    {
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

    private List<(TitlePart, RECT)> Parts(int width)
    {
        int height = Height, button = window.Scale(40), windowButton = window.Scale(46), right = width;
        List<(TitlePart, RECT)> parts = [(TitlePart.Back, new RECT { left = window.Scale(4), right = window.Scale(4) + button, bottom = height })];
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
        int size = window.Scale(24), left = window.Scale(4) + window.Scale(40) + window.Scale(8), top = (Height - size) / 2;
        return new RECT { left = left, top = top, right = left + size, bottom = top + size };
    }

    private D2D_RECT_F? TitleBounds(int width)
    {
        float left = LogoBounds().right + window.Scale(12);
        float right = Parts(width)[^1].Item2.left - window.Scale(12);
        return right > left ? new D2D_RECT_F(left, 0, right, Height) : null;
    }

    public RECT MoreBounds()
    {
        RECT client;
        GetClientRect(window.Handle, &client);
        return Parts(client.right).First(part => part.Item1 == TitlePart.More).Item2;
    }

    private ID2D1DCRenderTarget* Target()
    {
        if (_target != null) return _target;
        D2D1_RENDER_TARGET_PROPERTIES properties = new()
        {
            type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE },
        };
        ID2D1DCRenderTarget* target;
        Direct2D.ThrowIfFailed(Direct2D.Factory->CreateDCRenderTarget(&properties, &target), "CreateDCRenderTarget");
        return _target = target;
    }

    private IDWriteTextFormat* TitleFormat()
    {
        if (_titleFormat != null && _titleFormatDpi == window.Dpi) return _titleFormat;
        if (_titleFormat != null) _titleFormat->Release();
        IDWriteTextFormat* format;
        fixed (char* family = "Segoe UI", locale = "en-us")
        {
            Direct2D.ThrowIfFailed(Direct2D.Write->CreateTextFormat(family, null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
                DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, window.Scale(14), locale, &format), "CreateTextFormat");
        }
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        DWRITE_TRIMMING trimming = new() { granularity = DWRITE_TRIMMING_GRANULARITY.DWRITE_TRIMMING_GRANULARITY_CHARACTER };
        IDWriteInlineObject* ellipsis;
        Direct2D.Write->CreateEllipsisTrimmingSign(format, &ellipsis);
        format->SetTrimming(&trimming, ellipsis);
        ellipsis->Release();
        _titleFormatDpi = window.Dpi;
        return _titleFormat = format;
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
