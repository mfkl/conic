namespace Conic.Win32;

/// <summary>Values from the Windows SDK headers (winuser.h, commctrl.h).</summary>
internal static class Constants
{
    public const int COLOR_WINDOW = 5;
    public const int COLOR_WINDOWTEXT = 8;

    public const int FW_SEMIBOLD = 600;

    public const uint DLGC_WANTALLKEYS = 0x0004;
    public const uint DLGC_WANTCHARS = 0x0080;

    public const uint LVS_EX_FULLROWSELECT = 0x00000020;
    public const uint LVS_EX_DOUBLEBUFFER = 0x00010000;

    public const uint MF_STRING = 0x0;
    public const uint MF_ENABLED = 0x0;
    public const uint MF_BYCOMMAND = 0x0;
    public const uint MF_GRAYED = 0x1;
    public const uint MF_UNCHECKED = 0x0;
    public const uint MF_CHECKED = 0x8;
    public const uint MF_POPUP = 0x10;
    public const uint MF_SEPARATOR = 0x800;
    public const uint TPM_RIGHTBUTTON = 0x2;
    public const uint TPM_RIGHTALIGN = 0x8;
    public const uint TPM_RETURNCMD = 0x100;
}
