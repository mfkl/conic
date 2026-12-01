using Microsoft.Win32;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>
/// Dark title bars, menus and controls when Windows apps use the dark
/// theme, on Windows 10 1809 and later. Windows documents only the title
/// bar's attribute; the rest is uxtheme's undocumented functions, by
/// ordinal, as File Explorer and Notepad use them. Earlier Windows stays light.
/// </summary>
public static unsafe class DarkMode
{
    private const int Windows10October2018 = 17763;
    private const int Windows10May2020 = 19041;
    // DWMWA_USE_IMMERSIVE_DARK_MODE, 19 before Windows 10 2004.
    private const uint ImmersiveDarkMode = 20;
    private const uint ImmersiveDarkModeBefore2004 = 19;

    private static readonly int Build = Environment.OSVersion.Version.Major >= 10 ? Environment.OSVersion.Version.Build : 0;
    private static readonly HMODULE UxTheme = Build >= Windows10October2018 ? LoadUxTheme() : HMODULE.NULL;
    private static readonly delegate* unmanaged[Stdcall]<HWND, byte, byte> AllowDarkModeForWindow = (delegate* unmanaged[Stdcall]<HWND, byte, byte>)Ordinal(133);
    // 135 is AllowDarkModeForApp(bool) on 1809 and SetPreferredAppMode(mode) from 1903.
    private static readonly delegate* unmanaged[Stdcall]<int, int> SetPreferredAppMode = (delegate* unmanaged[Stdcall]<int, int>)Ordinal(135);
    private static readonly delegate* unmanaged[Stdcall]<void> RefreshImmersiveColorPolicyState = (delegate* unmanaged[Stdcall]<void>)Ordinal(104);
    private static readonly delegate* unmanaged[Stdcall]<void> FlushMenuThemes = (delegate* unmanaged[Stdcall]<void>)Ordinal(136);

    public static bool IsSupported => AllowDarkModeForWindow != null && SetPreferredAppMode != null && RefreshImmersiveColorPolicyState != null;

    /// <summary>
    /// Whether Windows asks apps for the dark theme (Settings › Personalization
    /// › Colors). CONIC_THEME=light or dark overrides it, for screenshots.
    /// </summary>
    public static bool IsEnabled => IsSupported && (Environment.GetEnvironmentVariable("CONIC_THEME") switch
    {
        "dark" => true,
        "light" => false,
        _ => AppsUseDarkTheme(),
    });

    /// <summary>Lets the app follow the theme; call before the first window.</summary>
    public static void InitializeApp()
    {
        if (!IsSupported) return;
        // AllowDark: menus follow the theme (1903+); 1809 takes a bool here.
        SetPreferredAppMode(1);
        RefreshImmersiveColorPolicyState();
        if (FlushMenuThemes != null) FlushMenuThemes();
    }

    /// <summary>Lets a top-level window and its controls follow the theme, and colors its title bar.</summary>
    public static void ApplyToWindow(HWND window)
    {
        if (!IsSupported) return;
        AllowDarkModeForWindow(window, IsEnabled ? (byte)1 : (byte)0);
        BOOL dark = IsEnabled;
        uint attribute = Build >= Windows10May2020 ? ImmersiveDarkMode : ImmersiveDarkModeBefore2004;
        DwmSetWindowAttribute(window, attribute, &dark, (uint)sizeof(BOOL));
    }

    /// <summary>The control's dark theme (buttons, list views, scroll bars), or its light one.</summary>
    public static void ApplyToControl(HWND control, string darkTheme = "DarkMode_Explorer")
    {
        if (!IsSupported) return;
        AllowDarkModeForWindow(control, IsEnabled ? (byte)1 : (byte)0);
        fixed (char* theme = IsEnabled ? darkTheme : "Explorer")
            SetWindowTheme(control, theme, null);
        SendMessageW(control, WM.WM_THEMECHANGED, 0, 0);
    }

    /// <summary>After WM_SETTINGCHANGE "ImmersiveColorSet": re-reads the theme.</summary>
    public static void Refresh()
    {
        if (!IsSupported) return;
        RefreshImmersiveColorPolicyState();
        if (FlushMenuThemes != null) FlushMenuThemes();
    }

    private static bool AppsUseDarkTheme()
    {
        using RegistryKey? personalize = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return personalize?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    private static HMODULE LoadUxTheme()
    {
        fixed (char* name = "uxtheme.dll")
            return LoadLibraryW(name);
    }

    private static void* Ordinal(ushort ordinal) =>
        UxTheme == HMODULE.NULL ? null : (void*)GetProcAddress(UxTheme, (sbyte*)ordinal);
}
