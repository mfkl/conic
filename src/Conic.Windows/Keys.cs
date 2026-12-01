using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>A key press as the gesture text the shortcuts use ("Ctrl+O", "Space", "Shift+]").</summary>
internal static class Keys
{
    public static string? Gesture(nuint virtualKey)
    {
        string? key = KeyName((int)virtualKey);
        if (key is null)
            return null;
        string modifiers = (Down(VK.VK_CONTROL) ? "Ctrl+" : "") + (Down(VK.VK_MENU) ? "Alt+" : "") + (Down(VK.VK_SHIFT) ? "Shift+" : "");
        return modifiers + key;
    }

    private static bool Down(int virtualKey) => (GetKeyState(virtualKey) & 0x8000) != 0;

    private static string? KeyName(int key) => key switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)key).ToString(),
        >= VK.VK_NUMPAD0 and <= VK.VK_NUMPAD9 => ((char)('0' + key - VK.VK_NUMPAD0)).ToString(),
        >= VK.VK_F1 and <= VK.VK_F24 => "F" + (key - VK.VK_F1 + 1),
        VK.VK_SPACE => "Space",
        VK.VK_LEFT => "Left",
        VK.VK_RIGHT => "Right",
        VK.VK_UP => "Up",
        VK.VK_DOWN => "Down",
        VK.VK_RETURN => "Enter",
        VK.VK_ESCAPE => "Escape",
        VK.VK_BACK => "Back",
        VK.VK_DELETE => "Delete",
        VK.VK_HOME => "Home",
        VK.VK_END => "End",
        VK.VK_PRIOR => "PageUp",
        VK.VK_NEXT => "PageDown",
        VK.VK_OEM_COMMA => ",",
        VK.VK_OEM_PLUS => "=",
        VK.VK_OEM_4 => "[",
        VK.VK_OEM_6 => "]",
        VK.VK_MEDIA_PLAY_PAUSE => "MediaPlayPause",
        VK.VK_MEDIA_NEXT_TRACK => "MediaNextTrack",
        VK.VK_MEDIA_PREV_TRACK => "MediaPreviousTrack",
        VK.VK_MEDIA_STOP => "MediaStop",
        _ => null,
    };
}
