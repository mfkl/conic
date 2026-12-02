using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>
/// A borderless window over its owner whose every pixel, transparency
/// included, Direct2D draws: chrome that floats over the video. The owner
/// keeps the focus (it never activates), and it stays above the owner.
/// Windows 7 and later.
/// </summary>
public abstract unsafe class LayeredWindow
{
    private const string ClassName = "ConicLayered";
    private const int MA_NOACTIVATE = 3;
    private static bool s_registered;
    private GCHandle _self;
    private ID2D1DCRenderTarget* _target;
    private HDC _memory;
    private HBITMAP _bitmap;
    private HGDIOBJ _previousBitmap;
    private int _bitmapWidth, _bitmapHeight;
    private int _x, _y, _width, _height;
    private bool _visible;
    private bool _trackingLeave;

    protected LayeredWindow(Window owner)
    {
        Owner = owner;
        Register();
        _self = GCHandle.Alloc(this);
        fixed (char* className = ClassName)
        {
            Handle = CreateWindowExW(WS.WS_EX_LAYERED | WS.WS_EX_TOOLWINDOW | WS.WS_EX_NOACTIVATE, className, null, WS.WS_POPUP,
                0, 0, 0, 0, owner.Handle, HMENU.NULL, GetModuleHandleW(null), (void*)GCHandle.ToIntPtr(_self));
        }
        if (Handle == HWND.NULL)
            throw new InvalidOperationException("Windows could not create the layered window.");
    }

    public Window Owner { get; }

    public HWND Handle { get; }

    /// <summary>The owner's DPI over 96.</summary>
    public float Scale => Owner.Dpi / (float)DisplayScale.Default;

    public bool IsVisible
    {
        get => _visible;
        set
        {
            if (_visible == value) return;
            _visible = value;
            if (value) Render();
            ShowWindow(Handle, value ? SW.SW_SHOWNOACTIVATE : SW.SW_HIDE);
        }
    }

    /// <summary>Whether the window shows and covers <paramref name="point"/>, in screen pixels.</summary>
    public bool Contains(POINT point) =>
        _visible && point.x >= _x && point.x < _x + _width && point.y >= _y && point.y < _y + _height;

    /// <summary>Places the window, in screen pixels.</summary>
    public void SetBounds(int x, int y, int width, int height)
    {
        bool resized = width != _width || height != _height;
        (_x, _y, _width, _height) = (x, y, width, height);
        if (resized)
            Render();
        else
            SetWindowPos(Handle, HWND.NULL, x, y, 0, 0, SWP.SWP_NOSIZE | SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);
    }

    /// <summary>Draws the window again.</summary>
    public void Invalidate() => Render();

    /// <summary>The window's place on the screen, in pixels.</summary>
    public RECT ScreenBounds => new() { left = _x, top = _y, right = _x + _width, bottom = _y + _height };

    /// <summary>
    /// The UI Automation provider (an IRawElementProviderSimple pointer) that
    /// describes the drawn content to screen readers, or 0 for none.
    /// </summary>
    protected virtual nint AccessibilityProvider => 0;

    /// <summary>Draws the content, in pixels, on a transparent surface.</summary>
    protected abstract void OnRender(ID2D1RenderTarget* target, float width, float height);

    protected virtual void OnMouseMove(float x, float y) { }

    protected virtual void OnMouseDown(float x, float y) { }

    protected virtual void OnMouseUp(float x, float y) { }

    protected virtual void OnMouseLeave() { }

    protected virtual void OnMouseDoubleClick(float x, float y) => OnMouseDown(x, y);

    /// <summary>Whether a point, in the window's pixels, goes to the owner below instead.</summary>
    protected virtual bool PassesThrough(int x, int y) => false;

    private void Render()
    {
        if (!_visible || _width <= 0 || _height <= 0)
            return;
        HDC screen = GetDC(HWND.NULL);
        try
        {
            EnsureSurface(screen);
            RECT area = new() { right = _width, bottom = _height };
            _target->BindDC(_memory, &area);
            _target->BeginDraw();
            DXGI_RGBA clear = default;
            _target->Clear(&clear);
            OnRender((ID2D1RenderTarget*)_target, _width, _height);
            if (_target->EndDraw(null, null) == D2DERR.D2DERR_RECREATE_TARGET)
            {
                _target->Release();
                _target = null;
                return;
            }
            POINT position = new() { x = _x, y = _y };
            SIZE size = new() { cx = _width, cy = _height };
            POINT origin = default;
            BLENDFUNCTION blend = new() { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
            UpdateLayeredWindow(Handle, screen, &position, &size, _memory, &origin, 0, &blend, ULW_ALPHA);
        }
        finally
        {
            ReleaseDC(HWND.NULL, screen);
        }
    }

    private void EnsureSurface(HDC screen)
    {
        if (_target == null)
        {
            D2D1_RENDER_TARGET_PROPERTIES properties = new()
            {
                type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
                pixelFormat = new D2D1_PIXEL_FORMAT
                {
                    format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                    alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED,
                },
            };
            ID2D1DCRenderTarget* target;
            Direct2D.ThrowIfFailed(Direct2D.Factory->CreateDCRenderTarget(&properties, &target), "CreateDCRenderTarget");
            _target = target;
        }
        if (_memory == HDC.NULL)
            _memory = CreateCompatibleDC(screen);
        if (_bitmap != HBITMAP.NULL && _bitmapWidth == _width && _bitmapHeight == _height)
            return;
        if (_bitmap != HBITMAP.NULL)
        {
            SelectObject(_memory, _previousBitmap);
            DeleteObject(_bitmap);
        }
        // A top-down 32-bit bitmap: the premultiplied BGRA layered windows take.
        BITMAPINFO info = new()
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = _width,
                biHeight = -_height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            },
        };
        void* bits;
        _bitmap = CreateDIBSection(screen, &info, DIB_RGB_COLORS, &bits, HANDLE.NULL, 0);
        _previousBitmap = SelectObject(_memory, (HGDIOBJ)_bitmap);
        (_bitmapWidth, _bitmapHeight) = (_width, _height);
    }

    private LRESULT Dispatch(uint message, WPARAM wParam, LPARAM lParam)
    {
        float x = (short)LOWORD(lParam), y = (short)HIWORD(lParam);
        switch (message)
        {
            case WM.WM_GETOBJECT when (int)(nint)lParam == Accessibility.Uia.RootObjectId && AccessibilityProvider is not 0 and var provider:
                return Accessibility.Uia.UiaReturnRawElementProvider((nint)Handle, (nint)wParam, (nint)lParam, provider);
            case WM.WM_MOUSEACTIVATE:
                return MA_NOACTIVATE;
            case WM.WM_MOUSEMOVE:
                if (!_trackingLeave)
                {
                    TRACKMOUSEEVENT track = new() { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TME.TME_LEAVE, hwndTrack = Handle };
                    _trackingLeave = TrackMouseEvent(&track);
                }
                OnMouseMove(x, y);
                return 0;
            case WM.WM_NCHITTEST:
                POINT screen = new() { x = (short)LOWORD(lParam), y = (short)HIWORD(lParam) };
                return PassesThrough(screen.x - _x, screen.y - _y) ? HTTRANSPARENT : HTCLIENT;
            case WM.WM_LBUTTONDOWN:
                SetCapture(Handle);
                OnMouseDown(x, y);
                return 0;
            case WM.WM_LBUTTONDBLCLK:
                SetCapture(Handle);
                OnMouseDoubleClick(x, y);
                return 0;
            case WM.WM_LBUTTONUP:
                ReleaseCapture();
                OnMouseUp(x, y);
                return 0;
            case WM.WM_MOUSELEAVE:
                _trackingLeave = false;
                OnMouseLeave();
                return 0;
        }
        return DefWindowProcW(Handle, message, wParam, lParam);
    }

    private static void Register()
    {
        if (s_registered) return;
        fixed (char* className = ClassName)
        {
            WNDCLASSEXW windowClass = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = CS.CS_DBLCLKS,
                lpfnWndProc = &Procedure,
                hInstance = GetModuleHandleW(null),
                hCursor = LoadCursorW(HINSTANCE.NULL, IDC.IDC_ARROW),
                lpszClassName = className,
            };
            if (RegisterClassExW(&windowClass) == 0)
                throw new InvalidOperationException("Windows could not register the layered window class.");
        }
        s_registered = true;
    }

    [UnmanagedCallersOnly]
    private static LRESULT Procedure(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == WM.WM_NCCREATE)
            SetWindowLongPtrW(window, GWLP.GWLP_USERDATA, (nint)((CREATESTRUCTW*)lParam)->lpCreateParams);
        nint handle = GetWindowLongPtrW(window, GWLP.GWLP_USERDATA);
        if (handle == 0 || GCHandle.FromIntPtr(handle).Target is not LayeredWindow target || target.Handle == HWND.NULL)
            return DefWindowProcW(window, message, wParam, lParam);
        try
        {
            return target.Dispatch(message, wParam, lParam);
        }
        catch (Exception exception)
        {
            Environment.FailFast("Unhandled exception in a layered window procedure.", exception);
            return 0;
        }
    }
}
