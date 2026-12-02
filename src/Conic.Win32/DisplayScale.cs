using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>
/// Dots per inch per window. Windows 10 1607 and later give each monitor's
/// (per-monitor v2, from the manifest); Windows 7 and 8 give the system's.
/// </summary>
public static unsafe class DisplayScale
{
    public const int Default = 96;

    private static readonly delegate* unmanaged[Stdcall]<HWND, uint> GetDpiForWindowExport =
        (delegate* unmanaged[Stdcall]<HWND, uint>)Export("user32.dll", "GetDpiForWindow");

    private static readonly delegate* unmanaged[Stdcall]<uint, uint, void*, uint, uint, BOOL> SystemParametersInfoForDpiExport =
        (delegate* unmanaged[Stdcall]<uint, uint, void*, uint, uint, BOOL>)Export("user32.dll", "SystemParametersInfoForDpi");

    public static int ForWindow(HWND window)
    {
        if (GetDpiForWindowExport != null && window != HWND.NULL)
            return (int)GetDpiForWindowExport(window);
        return ForSystem();
    }

    public static int ForSystem()
    {
        HDC screen = GetDC(HWND.NULL);
        int dpi = GetDeviceCaps(screen, LOGPIXELSX);
        ReleaseDC(HWND.NULL, screen);
        return dpi > 0 ? dpi : Default;
    }

    public static int Scale(int value, int dpi) => MulDiv(value, dpi, Default);

    public static HFONT CreateMessageFont(int dpi, int weight = 0, double size = 1)
    {
        NONCLIENTMETRICSW metrics = new() { cbSize = (uint)sizeof(NONCLIENTMETRICSW) };
        if (SystemParametersInfoForDpiExport != null)
        {
            SystemParametersInfoForDpiExport(SPI.SPI_GETNONCLIENTMETRICS, metrics.cbSize, &metrics, 0, (uint)dpi);
        }
        else
        {
            // Windows 7 and 8 give the font at the system DPI, the only one there.
            SystemParametersInfoW(SPI.SPI_GETNONCLIENTMETRICS, metrics.cbSize, &metrics, 0);
            metrics.lfMessageFont.lfHeight = MulDiv(metrics.lfMessageFont.lfHeight, dpi, ForSystem());
        }
        if (weight > 0) metrics.lfMessageFont.lfWeight = weight;
        metrics.lfMessageFont.lfHeight = (int)Math.Round(metrics.lfMessageFont.lfHeight * size);
        return CreateFontIndirectW(&metrics.lfMessageFont);
    }

    /// <summary>A function of a system DLL that only some Windows versions have, or null.</summary>
    internal static void* Export(string library, string name) =>
        NativeLibrary.TryLoad(library, out nint handle) && NativeLibrary.TryGetExport(handle, name, out nint address)
            ? (void*)address
            : null;
}
