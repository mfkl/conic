using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>
/// A black child window that a video output draws into: VLC renders into
/// it through its handle (VLC's drawable window module) and follows its
/// size. Windows 7 and later.
/// </summary>
public sealed unsafe class VideoView : Control
{
    private const string ClassName = "ConicVideo";
    private static bool s_registered;

    public VideoView(Window parent)
        : base(parent, Register(), string.Empty, WS.WS_CLIPCHILDREN | WS.WS_CLIPSIBLINGS)
    {
    }

    private static string Register()
    {
        if (s_registered) return ClassName;
        fixed (char* className = ClassName)
        {
            WNDCLASSEXW windowClass = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = CS.CS_DBLCLKS,
                lpfnWndProc = &Procedure,
                hInstance = GetModuleHandleW(null),
                hCursor = LoadCursorW(HINSTANCE.NULL, IDC.IDC_ARROW),
                hbrBackground = (HBRUSH)GetStockObject(BLACK_BRUSH),
                lpszClassName = className,
            };
            if (RegisterClassExW(&windowClass) == 0)
                throw new InvalidOperationException("Windows could not register the video window class.");
        }
        s_registered = true;
        return ClassName;
    }

    [UnmanagedCallersOnly]
    private static LRESULT Procedure(HWND window, uint message, WPARAM wParam, LPARAM lParam) =>
        DefWindowProcW(window, message, wParam, lParam);
}
