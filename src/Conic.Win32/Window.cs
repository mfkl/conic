using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;
using static Conic.Win32.Constants;

namespace Conic.Win32;

/// <summary>
/// A top-level window with standard controls. It routes their
/// notifications to the <see cref="Control"/> objects, keeps their font at
/// the window's DPI and follows the light or dark theme. Sizes given to it
/// are in 96-DPI units, scaled with <see cref="Scale"/>.
/// </summary>
public abstract unsafe partial class Window
{
    private const string ClassName = "ConicWindow";
    private static bool s_registered;
    private readonly Dictionary<nint, Control> _controls = [];
    private GCHandle _self;
    private int _nextControlId = 100;
    private HBRUSH _darkBackground;
    // Layout waits for Show: the subclass creates its controls after the base constructor.
    private bool _shown;

    // The background and text colors of Windows 11's dark windows.
    public static readonly COLORREF DarkBackgroundColor = RGB(0x20, 0x20, 0x20);
    public static readonly COLORREF DarkTextColor = RGB(0xFF, 0xFF, 0xFF);

    protected Window(string title, int width, int height, int minimumWidth = 480, int minimumHeight = 320)
    {
        RegisterClass();
        MinimumWidth = minimumWidth;
        MinimumHeight = minimumHeight;
        _self = GCHandle.Alloc(this);
        fixed (char* className = ClassName, text = title)
        {
            CreateWindowExW(0, className, text, WS.WS_OVERLAPPEDWINDOW | WS.WS_CLIPCHILDREN,
                CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT,
                HWND.NULL, HMENU.NULL, GetModuleHandleW(null), (void*)GCHandle.ToIntPtr(_self));
        }
        if (Handle == HWND.NULL)
            throw new InvalidOperationException("Windows could not create the window.");
        Dpi = DisplayScale.ForWindow(Handle);
        Font = DisplayScale.CreateMessageFont(Dpi);
        SetWindowPos(Handle, HWND.NULL, 0, 0, Scale(width), Scale(height), SWP.SWP_NOMOVE | SWP.SWP_NOZORDER | SWP.SWP_NOACTIVATE);
        IsDark = DarkMode.IsEnabled;
        DarkMode.ApplyToWindow(Handle);
    }

    public HWND Handle { get; private set; }

    public int Dpi { get; private set; } = DisplayScale.Default;

    /// <summary>The message font at the window's DPI, which every control uses.</summary>
    public HFONT Font { get; private set; }

    public bool IsDark { get; private set; }

    public int MinimumWidth { get; }

    public int MinimumHeight { get; }

    public string Title
    {
        set { fixed (char* text = value) SetWindowTextW(Handle, text); }
    }

    public HBRUSH BackgroundBrush => IsDark ? _darkBackground : GetSysColorBrush(COLOR_WINDOW);

    public int Scale(int value) => DisplayScale.Scale(value, Dpi);

    public void Show()
    {
        _shown = true;
        Layout();
        ShowWindow(Handle, SW.SW_SHOWNORMAL);
        UpdateWindow(Handle);
    }

    public void Close() => SendMessageW(Handle, WM.WM_CLOSE, 0, 0);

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

    internal void Add(Control control) => _controls[control.Handle] = control;

    internal int NextControlId() => _nextControlId++;

    internal void Remove(Control control) => _controls.Remove(control.Handle);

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
        DarkMode.ApplyToWindow(Handle);
        foreach (Control control in _controls.Values)
            control.ApplyTheme(IsDark);
        OnThemeChanged();
        RedrawWindow(Handle, null, HRGN.NULL, RDW.RDW_INVALIDATE | RDW.RDW_ERASE | RDW.RDW_ALLCHILDREN | RDW.RDW_FRAME);
    }

    private LRESULT Dispatch(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (OnMessage(message, wParam, lParam) is { } handled)
            return handled;
        if (DrawDarkMenuBar(message, wParam, lParam) is { } menuBar)
            return menuBar;
        switch (message)
        {
            case WM.WM_SIZE:
                if (_shown) OnLayout(LOWORD(lParam), HIWORD(lParam));
                return 0;
            case WM.WM_GETMINMAXINFO:
                MINMAXINFO* limits = (MINMAXINFO*)lParam;
                limits->ptMinTrackSize = new POINT { x = Scale(MinimumWidth), y = Scale(MinimumHeight) };
                return 0;
            case WM.WM_DPICHANGED:
                Dpi = HIWORD(wParam);
                HFONT previous = Font;
                Font = DisplayScale.CreateMessageFont(Dpi);
                foreach (Control control in _controls.Values)
                    control.OnDpiChanged(Font);
                DeleteObject(previous);
                OnDpiChanged();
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
                HDC context = (HDC)(nint)wParam;
                SetTextColor(context, IsDark ? DarkTextColor : GetSysColor(COLOR_WINDOWTEXT));
                SetBkColor(context, IsDark ? DarkBackgroundColor : GetSysColor(COLOR_WINDOW));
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
                DeleteObject(Font);
                DeleteObject(_darkBackground);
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
                hIcon = LoadIconW(GetModuleHandleW(null), (char*)1),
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
                created._darkBackground = CreateSolidBrush(DarkBackgroundColor);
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
