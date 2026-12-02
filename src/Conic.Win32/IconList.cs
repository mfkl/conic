using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>An item of an <see cref="IconList"/>: its group and label.</summary>
public sealed record IconListItem(int Group, string Text);

/// <summary>
/// A list view of large pictures in labelled groups, as File Explorer shows
/// a Videos folder: thumbnails fill in as they arrive. Windows 7 and later
/// (comctl32 version 6 groups).
/// </summary>
public sealed unsafe class IconList : Control
{
    private const uint LVS_ICON = 0x0, LVS_AUTOARRANGE = 0x100;
    private const uint LVGF_HEADER = 0x1, LVGF_GROUPID = 0x10;
    private const uint LVIF_GROUPID = 0x100;
    private const uint ILC_COLOR32 = 0x20;
    private const int LVSIL_NORMAL = 0;
    private static readonly COLORREF Placeholder = RGB(0x3A, 0x3A, 0x3A);

    private readonly int _imageWidth, _imageHeight;
    private HIMAGELIST _images;
    private bool _dark;

    /// <param name="imageWidth">The pictures' width, in 96-DPI units.</param>
    /// <param name="imageHeight">Their height.</param>
    public IconList(Window parent, int imageWidth, int imageHeight)
        : base(parent, "SysListView32", string.Empty, WS.WS_TABSTOP | LVS_ICON | LVS_AUTOARRANGE | (uint)(LVS.LVS_SINGLESEL | LVS.LVS_SHOWSELALWAYS))
    {
        (_imageWidth, _imageHeight) = (imageWidth, imageHeight);
        uint extended = Constants.LVS_EX_DOUBLEBUFFER;
        SendMessageW(Handle, LVM.LVM_SETEXTENDEDLISTVIEWSTYLE, extended, (nint)extended);
        SendMessageW(Handle, LVM.LVM_ENABLEGROUPVIEW, 1, 0);
        CreateImages();
        ApplyTheme(parent.IsDark);
    }

    public event Action<int>? ItemActivated;

    public int ContextItem(LPARAM point) => ListView.ContextItem(Handle, point);

    public int ImageWidth => Parent.Scale(_imageWidth);

    public int ImageHeight => Parent.Scale(_imageHeight);

    /// <summary>Replaces the groups and items; every item shows the placeholder until its picture comes.</summary>
    public void SetItems(IReadOnlyList<(int Id, string Header)> groups, IReadOnlyList<IconListItem> items)
    {
        SendMessageW(Handle, WM.WM_SETREDRAW, 0, 0);
        SendMessageW(Handle, LVM.LVM_DELETEALLITEMS, 0, 0);
        SendMessageW(Handle, LVM.LVM_REMOVEALLGROUPS, 0, 0);
        // Pictures of earlier items are dropped, the placeholder kept.
        ImageList_SetImageCount(_images, 1);
        foreach ((int id, string header) in groups)
        {
            fixed (char* text = header)
            {
                LVGROUP group = new()
                {
                    cbSize = (uint)sizeof(LVGROUP),
                    mask = LVGF_HEADER | LVGF_GROUPID,
                    pszHeader = text,
                    iGroupId = id,
                };
                SendMessageW(Handle, LVM.LVM_INSERTGROUP, unchecked((nuint)(-1)), (nint)(&group));
            }
        }
        for (int index = 0; index < items.Count; index++)
        {
            fixed (char* text = items[index].Text)
            {
                LVITEMW item = new()
                {
                    mask = LVIF.LVIF_TEXT | LVIF.LVIF_IMAGE | LVIF_GROUPID,
                    iItem = index,
                    pszText = text,
                    iImage = 0,
                    iGroupId = items[index].Group,
                };
                SendMessageW(Handle, LVM.LVM_INSERTITEMW, 0, (nint)(&item));
            }
        }
        SendMessageW(Handle, WM.WM_SETREDRAW, 1, 0);
        InvalidateRect(Handle, null, true);
    }

    /// <summary>Shows <paramref name="bitmap"/> (ImageWidth x ImageHeight, copied) for an item.</summary>
    public void SetImage(int index, HBITMAP bitmap)
    {
        int image = ImageList_Add(_images, bitmap, HBITMAP.NULL);
        if (image < 0) return;
        LVITEMW item = new() { mask = LVIF.LVIF_IMAGE, iItem = index, iImage = image };
        SendMessageW(Handle, LVM.LVM_SETITEMW, 0, (nint)(&item));
    }

    internal override LRESULT OnNotify(NMHDR* header)
    {
        if (header->code == LVN.LVN_ITEMACTIVATE)
            ItemActivated?.Invoke(((NMITEMACTIVATE*)header)->iItem);
        return 0;
    }

    internal override void ApplyTheme(bool dark)
    {
        _dark = dark;
        // ItemsView is File Explorer's theme for item lists: it colors the
        // group headers too.
        DarkMode.ApplyToControl(Handle, "DarkMode_ItemsView");
        COLORREF background = dark ? Window.DarkBackgroundColor : GetSysColor(Constants.COLOR_WINDOW);
        COLORREF text = dark ? Window.DarkTextColor : GetSysColor(Constants.COLOR_WINDOWTEXT);
        SendMessageW(Handle, LVM.LVM_SETBKCOLOR, 0, (nint)(uint)background);
        SendMessageW(Handle, LVM.LVM_SETTEXTBKCOLOR, 0, (nint)(uint)background);
        SendMessageW(Handle, LVM.LVM_SETTEXTCOLOR, 0, (nint)(uint)text);
    }

    internal override void OnDpiChanged(HFONT font)
    {
        base.OnDpiChanged(font);
        // The pictures are rebuilt at the new size when the items are set again.
        CreateImages();
    }

    private void CreateImages()
    {
        int width = ImageWidth, height = ImageHeight;
        HIMAGELIST previous = _images;
        _images = ImageList_Create(width, height, ILC_COLOR32, 16, 16);
        HBITMAP placeholder = CreateSolidBitmap(width, height, Placeholder);
        ImageList_Add(_images, placeholder, HBITMAP.NULL);
        DeleteObject(placeholder);
        SendMessageW(Handle, LVM.LVM_SETIMAGELIST, LVSIL_NORMAL, (nint)_images);
        // Room for the picture and two lines of label under it.
        int spacingX = width + Parent.Scale(24), spacingY = height + Parent.Scale(56);
        SendMessageW(Handle, LVM.LVM_SETICONSPACING, 0, (nint)(uint)((spacingY << 16) | (spacingX & 0xFFFF)));
        if (previous != HIMAGELIST.NULL)
            ImageList_Destroy(previous);
    }

    /// <summary>A 32-bit bitmap of one color.</summary>
    public static HBITMAP CreateSolidBitmap(int width, int height, COLORREF color)
    {
        BITMAPINFO info = new()
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
            },
        };
        void* bits;
        HDC screen = GetDC(HWND.NULL);
        HBITMAP bitmap = CreateDIBSection(screen, &info, DIB_RGB_COLORS, &bits, HANDLE.NULL, 0);
        ReleaseDC(HWND.NULL, screen);
        uint pixel = 0xFF000000 | ((uint)GetRValue(color) << 16) | ((uint)GetGValue(color) << 8) | GetBValue(color);
        new Span<uint>(bits, width * height).Fill(pixel);
        return bitmap;
    }
}
