using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>Conic's cone from the exe's icon, at the sizes asked for.</summary>
internal static unsafe class AppIcon
{
    private static readonly Dictionary<int, nint> Icons = [];

    public static void Draw(HDC context, RECT bounds)
    {
        int size = bounds.right - bounds.left;
        DrawIconEx(context, bounds.left, bounds.top, Icon(size), size, size, 0, HBRUSH.NULL, DI.DI_NORMAL);
    }

    /// <summary>Draws the cone with Direct2D, transparency kept.</summary>
    public static void Draw(ID2D1RenderTarget* target, D2D_RECT_F bounds)
    {
        int size = (int)(bounds.right - bounds.left);
        ICONINFO info;
        if (!GetIconInfo(Icon(size), &info)) return;
        BITMAPINFO header = new()
        {
            bmiHeader = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = size, biHeight = -size, biPlanes = 1, biBitCount = 32 },
        };
        uint[] pixels = new uint[size * size];
        HDC screen = GetDC(HWND.NULL);
        fixed (uint* bits = pixels)
        {
            bool read = GetDIBits(screen, info.hbmColor, 0, (uint)size, bits, &header, DIB_RGB_COLORS) == size;
            ReleaseDC(HWND.NULL, screen);
            DeleteObject(info.hbmColor);
            DeleteObject(info.hbmMask);
            if (!read) return;
            // Direct2D takes premultiplied alpha.
            for (int index = 0; index < pixels.Length; index++)
            {
                uint pixel = bits[index], alpha = pixel >> 24;
                uint red = ((pixel >> 16) & 0xFF) * alpha / 255, green = ((pixel >> 8) & 0xFF) * alpha / 255, blue = (pixel & 0xFF) * alpha / 255;
                bits[index] = (alpha << 24) | (red << 16) | (green << 8) | blue;
            }
            D2D1_BITMAP_PROPERTIES properties = new()
            {
                pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED },
            };
            ID2D1Bitmap* bitmap;
            if (target->CreateBitmap(new D2D_SIZE_U((uint)size, (uint)size), bits, (uint)size * 4, &properties, &bitmap).FAILED) return;
            target->DrawBitmap(bitmap, &bounds, 1, D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_LINEAR, null);
            bitmap->Release();
        }
    }

    private static HICON Icon(int size)
    {
        if (!Icons.TryGetValue(size, out nint icon))
        {
            // The C# compiler stores ApplicationIcon as group 32512.
            icon = (nint)LoadImageW(GetModuleHandleW(null), (char*)32512, IMAGE.IMAGE_ICON, size, size, 0);
            Icons[size] = icon;
        }
        return (HICON)icon;
    }
}
