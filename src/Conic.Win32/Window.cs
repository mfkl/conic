using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;
using static Conic.Win32.Constants;

namespace Conic.Win32;

/// <summary>What a window's background is: Settings' page and its cards differ in shade.</summary>
public enum Surface
{
    Window,
    Page,
    Card,
}

/// <summary>
/// A top-level window with standard controls. It routes their
/// notifications to the <see cref="Control"/> objects, keeps their font at
/// the window's DPI and follows the light or dark theme. Sizes given to it
/// are in 96-DPI units, scaled with <see cref="Scale"/>.
/// </summary>
public abstract unsafe partial class Window
{
    private const string ClassName = "ConicWindow";
    private const uint WM_DPICHANGED_AFTERPARENT = 0x02E3;
    private const uint WM_CTLCOLOREDIT = 0x0133, WM_CTLCOLORLISTBOX = 0x0134;
    private static bool s_registered;
    private readonly Dictionary<nint, Control> _controls = [];
    private readonly List<Window> _panels = [];
    private readonly Window? _parent;
    private GCHandle _self;
    private int _nextControlId = 100;
    private readonly Surface _surface;
    private HBRUSH _background;
    private HFONT _boldFont, _headingFont;
    // Layout waits for Show: the subclass creates its controls after the base constructor.
    private bool _shown;

    public static readonly COLORREF DarkBackgroundColor = RGB(0x20, 0x20, 0x20);
    public static readonly COLORREF DarkTextColor = RGB(0xFF, 0xFF, 0xFF);
    public static readonly COLORREF DarkSecondaryTextColor = RGB(0xA0, 0xA0, 0xA0);
    public static readonly COLORREF LightSecondaryTextColor = RGB(0x5F, 0x5F, 0x5F);

    protected Window(string title, int width, int height, int minimumWidth = 480, int minimumHeight = 320)
        : this(HWND.NULL, title, width, height, minimumWidth, minimumHeight) { }

    protected Window(Window owner, string title, int width, int height, int minimumWidth = 480, int minimumHeight = 320, bool fixedSize = false, Surface surface = Surface.Window)
        : this(owner.Handle, title, width, height, minimumWidth, minimumHeight, fixedSize, surface) { }

    private Window(HWND owner, string title, int width, int height, int minimumWidth, int minimumHeight, bool fixedSize = false, Surface surface = Surface.Window)
    {
        _surface = surface;
        MinimumWidth = minimumWidth;
        MinimumHeight = minimumHeight;
        Create(owner, title, (fixedSize ? (uint)(WS.WS_CAPTION | WS.WS_SYSMENU) : WS.WS_OVERLAPPEDWINDOW) | WS.WS_CLIPCHILDREN, 0);
        SetWindowPos(Handle, HWND.NULL, 0, 0, Scale(width), Scale(height), SWP.SWP_NOMOVE | SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);
        DarkMode.ApplyToWindow(Handle);
    }

    protected Window(Window parent, uint style, Surface surface = Surface.Window)
    {
        _parent = parent;
        _surface = surface;
        Create(parent.Handle, string.Empty, WS.WS_CHILD | WS.WS_VISIBLE | WS.WS_CLIPCHILDREN | style, WS.WS_EX_CONTROLPARENT);
        parent._panels.Add(this);
        DarkMode.ApplyToControl(Handle);
    }

    private void Create(HWND parent, string title, uint style, uint extendedStyle)
    {
        RegisterClass();
        IsDark = DarkMode.IsEnabled;
        _self = GCHandle.Alloc(this);
        fixed (char* className = ClassName, text = title)
        {
            CreateWindowExW(extendedStyle, className, text, style,
                CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT,
                parent, HMENU.NULL, GetModuleHandleW(null), (void*)GCHandle.ToIntPtr(_self));
        }
        if (Handle == HWND.NULL)
            throw new InvalidOperationException("Windows could not create the window.");
        Dpi = DisplayScale.ForWindow(Handle);
        CreateFonts();
    }

    public HWND Handle { get; private set; }

    public int Dpi { get; private set; } = DisplayScale.Default;

    /// <summary>The message font at the window's DPI, which every control uses.</summary>
    public HFONT Font { get; private set; }

    public bool IsDark { get; private set; }

    public HFONT FontFor(FontRole role) => role switch
    {
        FontRole.Bold => _boldFont,
        FontRole.Heading => _headingFont,
        _ => Font,
    };

    public COLORREF TextColor(bool secondary = false) => secondary
        ? (IsDark ? DarkSecondaryTextColor : LightSecondaryTextColor)
        : (IsDark ? DarkTextColor : GetSysColor(COLOR_WINDOWTEXT));

    public int MinimumWidth { get; }

    public int MinimumHeight { get; }

    public string Title
    {
        set { fixed (char* text = value) SetWindowTextW(Handle, text); }
    }

    public COLORREF BackgroundColor => (_surface, IsDark) switch
    {
        (Surface.Card, true) => RGB(0x2B, 0x2B, 0x2B),
        (Surface.Card, false) => RGB(0xFF, 0xFF, 0xFF),
        (Surface.Page, false) => RGB(0xF3, 0xF3, 0xF3),
        (_, true) => DarkBackgroundColor,
        _ => GetSysColor(COLOR_WINDOW),
    };

    public HBRUSH BackgroundBrush => _background;

    public int Scale(int value) => DisplayScale.Scale(value, Dpi);

    public void Show()
    {
        _shown = true;
        Layout();
        ShowWindow(Handle, SW.SW_SHOWNORMAL);
        UpdateWindow(Handle);
    }

    public void Close() => SendMessageW(Handle, WM.WM_CLOSE, 0, 0);

    public void Activate()
    {
        if (IsIconic(Handle)) ShowWindow(Handle, SW.SW_RESTORE);
        SetForegroundWindow(Handle);
    }

    public void CenterOn(Window other)
    {
        RECT over, own;
        GetWindowRect(other.Handle, &over);
        GetWindowRect(Handle, &own);
        MONITORINFO monitor = new() { cbSize = (uint)sizeof(MONITORINFO) };
        GetMonitorInfoW(MonitorFromWindow(other.Handle, MONITOR.MONITOR_DEFAULTTONEAREST), &monitor);
        RECT work = monitor.rcWork;
        int width = own.right - own.left, height = own.bottom - own.top;
        int x = Math.Clamp(over.left + (over.right - over.left - width) / 2, work.left, Math.Max(work.left, work.right - width));
        int y = Math.Clamp(over.top + (over.bottom - over.top - height) / 2, work.top, Math.Max(work.top, work.bottom - height));
        SetWindowPos(Handle, HWND.NULL, x, y, 0, 0, SWP.SWP_NOSIZE | SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);
    }

    /// <summary>Lays out the controls in the client area, in pixels.</summary>
    protected virtual void OnLayout(int width, int height) { }

    protected virtual void OnDpiChanged() { }

    protected virtual void OnThemeChanged() { }

    /// <summary>A menu item or an accelerator was chosen.</summary>
    protected virtual void OnMenuCommand(int id) { }

    /// <summary>A menu is about to open: update its items.</summary>
    protected virtual void OnMenuOpening(HMENU menu) { }

    /// <summary>The window was destroyed.</summary>
    protected virtual void OnClosed() { }

    /// <summary>Any message before the window's own handling; return a result to stop it there.</summary>
    protected virtual LRESULT? OnMessage(uint message, WPARAM wParam, LPARAM lParam) => null;

    protected internal virtual void OnControlFocused(Control control) { }

    internal void Add(Control control) => _controls[control.Handle] = control;

    internal int NextControlId() => _nextControlId++;

    internal void Remove(Control control) => _controls.Remove(control.Handle);

    private void CreateFonts()
    {
        Font = DisplayScale.CreateMessageFont(Dpi);
        _boldFont = DisplayScale.CreateMessageFont(Dpi, FW_SEMIBOLD);
        _headingFont = DisplayScale.CreateMessageFont(Dpi, FW_SEMIBOLD, 1.5);
    }

    private void DeleteFonts()
    {
        DeleteObject(Font);
        DeleteObject(_boldFont);
        DeleteObject(_headingFont);
    }

    private void ApplyDpi(int dpi)
    {
        Dpi = dpi;
        (HFONT font, HFONT bold, HFONT heading) = (Font, _boldFont, _headingFont);
        CreateFonts();
        foreach (Control control in _controls.Values)
            control.OnDpiChanged(Font);
        DeleteObject(font);
        DeleteObject(bold);
        DeleteObject(heading);
        OnDpiChanged();
    }

    /// <summary>Lays the controls out again (after a panel shows or hides).</summary>
    protected void Relayout()
    {
        if (_shown) Layout();
    }

    private void Layout()
    {
        RECT client;
        GetClientRect(Handle, &client);
        OnLayout(client.right, client.bottom);
    }

    private void ApplyTheme()
    {
        IsDark = DarkMode.IsEnabled;
        DeleteObject(_background);
        _background = CreateSolidBrush(BackgroundColor);
        if (_parent is null) DarkMode.ApplyToWindow(Handle);
        else DarkMode.ApplyToControl(Handle);
        foreach (Control control in _controls.Values)
            control.ApplyTheme(IsDark);
        foreach (Window panel in _panels)
            panel.ApplyTheme();
        OnThemeChanged();
        RedrawWindow(Handle, null, HRGN.NULL, RDW.RDW_INVALIDATE | RDW.RDW_ERASE | RDW.RDW_ALLCHILDREN | RDW.RDW_FRAME);
    }

    private LRESULT Dispatch(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (OnMessage(message, wParam, lParam) is { } handled)
            return handled;
        switch (message)
        {
            case WM.WM_SIZE:
                if (_shown) OnLayout(LOWORD(lParam), HIWORD(lParam));
                return 0;
            case WM.WM_GETMINMAXINFO:
                MINMAXINFO* limits = (MINMAXINFO*)lParam;
                limits->ptMinTrackSize = new POINT { x = Scale(MinimumWidth), y = Scale(MinimumHeight) };
                return 0;
            case WM_DPICHANGED_AFTERPARENT:
                ApplyDpi(DisplayScale.ForWindow(Handle));
                return 0;
            case WM.WM_DPICHANGED:
                ApplyDpi(HIWORD(wParam));
                RECT* suggested = (RECT*)lParam;
                SetWindowPos(Handle, HWND.NULL, suggested->left, suggested->top,
                    suggested->right - suggested->left, suggested->bottom - suggested->top, SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);
                if (_shown) Layout();
                return 0;
            case WM.WM_COMMAND:
                if (lParam != 0 && _controls.TryGetValue((nint)lParam, out Control? source))
                    source.OnCommand(HIWORD(wParam));
                else if (lParam == 0)
                    OnMenuCommand(LOWORD(wParam));
                return 0;
            case WM.WM_NOTIFY:
                NMHDR* header = (NMHDR*)lParam;
                return _controls.TryGetValue(header->hwndFrom, out Control? notifier) ? notifier.OnNotify(header) : 0;
            case WM.WM_HSCROLL:
            case WM.WM_VSCROLL:
                if (lParam != 0 && _controls.TryGetValue((nint)lParam, out Control? scrolled))
                    scrolled.OnScroll(LOWORD(wParam));
                return 0;
            case WM.WM_CTLCOLORSTATIC:
            case WM.WM_CTLCOLORBTN:
            case WM_CTLCOLOREDIT:
            case WM_CTLCOLORLISTBOX:
                HDC context = (HDC)(nint)wParam;
                bool secondary = _controls.TryGetValue((nint)lParam, out Control? colored) && colored.IsSecondaryText;
                SetTextColor(context, TextColor(secondary));
                SetBkColor(context, BackgroundColor);
                return (nint)BackgroundBrush;
            case WM.WM_ERASEBKGND:
                RECT area;
                GetClientRect(Handle, &area);
                FillRect((HDC)(nint)wParam, &area, BackgroundBrush);
                return 1;
            case WM.WM_SETTINGCHANGE:
                if (lParam != 0 && new string((char*)lParam) == "ImmersiveColorSet")
                {
                    DarkMode.Refresh();
                    ApplyTheme();
                }
                return 0;
            case WM.WM_INITMENUPOPUP:
                OnMenuOpening((HMENU)(nint)wParam);
                return 0;
            case WM.WM_DESTROY:
                OnClosed();
                return 0;
            case WM.WM_NCDESTROY:
                _self.Free();
                _parent?._panels.Remove(this);
                DeleteFonts();
                DeleteObject(_background);
                HWND destroyed = Handle;
                Handle = HWND.NULL;
                return DefWindowProcW(destroyed, message, wParam, lParam);
        }
        return DefWindowProcW(Handle, message, wParam, lParam);
    }

    private static void RegisterClass()
    {
        if (s_registered) return;
        fixed (char* className = ClassName)
        {
            WNDCLASSEXW windowClass = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = CS.CS_HREDRAW | CS.CS_VREDRAW,
                lpfnWndProc = &WindowProcedure,
                hInstance = GetModuleHandleW(null),
                hCursor = LoadCursorW(HINSTANCE.NULL, IDC.IDC_ARROW),
                // The C# compiler stores ApplicationIcon as group 32512.
                hIcon = LoadIconW(GetModuleHandleW(null), (char*)32512),
                lpszClassName = className,
            };
            if (RegisterClassExW(&windowClass) == 0)
                throw new InvalidOperationException("Windows could not register the window class.");
        }
        s_registered = true;
    }

    [UnmanagedCallersOnly]
    private static LRESULT WindowProcedure(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == WM.WM_NCCREATE)
        {
            nint self = (nint)((CREATESTRUCTW*)lParam)->lpCreateParams;
            SetWindowLongPtrW(window, GWLP.GWLP_USERDATA, self);
            if (GCHandle.FromIntPtr(self).Target is Window created)
            {
                created.Handle = window;
                created._background = CreateSolidBrush(created.BackgroundColor);
            }
        }
        nint handle = GetWindowLongPtrW(window, GWLP.GWLP_USERDATA);
        if (handle == 0 || GCHandle.FromIntPtr(handle).Target is not Window target)
            return DefWindowProcW(window, message, wParam, lParam);
        try
        {
            return target.Dispatch(message, wParam, lParam);
        }
        catch (Exception exception)
        {
            // An exception must not unwind through Windows' frames.
            Environment.FailFast("Unhandled exception in a window procedure.", exception);
            return 0;
        }
    }
}
