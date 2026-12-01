using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>
/// The menu bar in the dark theme. Windows draws a window's menu bar light
/// whatever the theme; its undocumented WM_UAHDRAWMENU and
/// WM_UAHDRAWMENUITEM messages let the window draw the bar and its items
/// instead, as File Explorer and Notepad++ do. The popup menus are dark
/// through <see cref="DarkMode.InitializeApp"/>.
/// </summary>
public abstract unsafe partial class Window
{
    private const uint WM_UAHDRAWMENU = 0x0091;
    private const uint WM_UAHDRAWMENUITEM = 0x0092;
    private const int OBJID_MENU = -3;
    private const uint ODS_SELECTED = 0x1, ODS_GRAYED = 0x2, ODS_DISABLED = 0x4, ODS_HOTLIGHT = 0x40, ODS_INACTIVE = 0x80, ODS_NOACCEL = 0x100;
    private const uint DT_CENTER = 0x1, DT_VCENTER = 0x4, DT_SINGLELINE = 0x20, DT_HIDEPREFIX = 0x100000;
    private const uint MIIM_STRING = 0x40;
    private const int TRANSPARENT = 1;

    private static readonly COLORREF MenuHotColor = RGB(0x3D, 0x3D, 0x3D);
    private static readonly COLORREF MenuPressedColor = RGB(0x4D, 0x4D, 0x4D);
    private static readonly COLORREF MenuDisabledTextColor = RGB(0x80, 0x80, 0x80);

    [StructLayout(LayoutKind.Sequential)]
    private struct UahMenu
    {
        public HMENU Menu;
        public HDC Context;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UahMenuItem
    {
        public int Position;
        public fixed int Metrics[8];
        public fixed uint PopupWidths[4];
        public uint UpdateMaxWidths;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UahDrawMenuItem
    {
        public DRAWITEMSTRUCT Draw;
        public UahMenu Menu;
        public UahMenuItem Item;
    }

    private LRESULT? DrawDarkMenuBar(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (!IsDark)
            return null;
        switch (message)
        {
            case WM_UAHDRAWMENU:
                if (MenuBarRect() is { } bar)
                    FillRect(((UahMenu*)lParam)->Context, &bar, _darkBackground);
                return 1;
            case WM_UAHDRAWMENUITEM:
                DrawMenuBarItem((UahDrawMenuItem*)lParam);
                return 1;
            case WM.WM_NCPAINT:
            case WM.WM_NCACTIVATE:
                LRESULT result = DefWindowProcW(Handle, message, wParam, lParam);
                PaintMenuBarBottomLine();
                return result;
        }
        return null;
    }

    private void DrawMenuBarItem(UahDrawMenuItem* item)
    {
        char* text = stackalloc char[256];
        MENUITEMINFOW info = new()
        {
            cbSize = (uint)sizeof(MENUITEMINFOW),
            fMask = MIIM_STRING,
            dwTypeData = text,
            cch = 255,
        };
        if (!GetMenuItemInfoW(item->Menu.Menu, (uint)item->Item.Position, true, &info))
            text[0] = '\0';

        uint state = item->Draw.itemState;
        COLORREF fill = (state & ODS_SELECTED) != 0 ? MenuPressedColor
            : (state & ODS_HOTLIGHT) != 0 ? MenuHotColor
            : DarkBackgroundColor;
        HBRUSH brush = CreateSolidBrush(fill);
        FillRect(item->Menu.Context, &item->Draw.rcItem, brush);
        DeleteObject(brush);

        SetBkMode(item->Menu.Context, TRANSPARENT);
        SetTextColor(item->Menu.Context, (state & (ODS_INACTIVE | ODS_GRAYED | ODS_DISABLED)) != 0 ? MenuDisabledTextColor : DarkTextColor);
        uint format = DT_CENTER | DT_SINGLELINE | DT_VCENTER | ((state & ODS_NOACCEL) != 0 ? DT_HIDEPREFIX : 0);
        DrawTextW(item->Menu.Context, text, -1, &item->Draw.rcItem, format);
    }

    /// <summary>Windows draws a light line under the menu bar, outside both: covered here.</summary>
    private void PaintMenuBarBottomLine()
    {
        if (MenuBarRect() is null)
            return;
        RECT client;
        GetClientRect(Handle, &client);
        MapWindowPoints(Handle, HWND.NULL, (POINT*)&client, 2);
        RECT window;
        GetWindowRect(Handle, &window);
        OffsetRect(&client, -window.left, -window.top);
        RECT line = client;
        line.bottom = line.top;
        line.top--;
        HDC context = GetWindowDC(Handle);
        FillRect(context, &line, _darkBackground);
        ReleaseDC(Handle, context);
    }

    /// <summary>The menu bar, in window coordinates; null without one.</summary>
    private RECT? MenuBarRect()
    {
        MENUBARINFO info = new() { cbSize = (uint)sizeof(MENUBARINFO) };
        if (!GetMenuBarInfo(Handle, OBJID_MENU, 0, &info))
            return null;
        RECT window;
        GetWindowRect(Handle, &window);
        RECT bar = info.rcBar;
        OffsetRect(&bar, -window.left, -window.top);
        return bar;
    }
}
