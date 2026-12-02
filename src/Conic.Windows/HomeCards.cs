using Conic.ViewModels;
using Conic.Win32;
using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>
/// Home's card pictures: the thumbnail with rounded corners, or a
/// placeholder with a music or video icon, and the resume progress under it.
/// </summary>
internal static unsafe class HomeCards
{
    private static readonly Painter s_painter = new();

    /// <summary>A new width x height bitmap; <paramref name="thumbnail"/>, when given, is the same size.</summary>
    public static HBITMAP Compose(Window window, HomeMediaItem item, HBITMAP thumbnail, int width, int height)
    {
        HBITMAP card = IconList.CreateSolidBitmap(width, height, window.IsDark ? Window.DarkBackgroundColor : GetSysColor(5 /* COLOR_WINDOW */));
        HDC screen = GetDC(HWND.NULL);
        HDC context = CreateCompatibleDC(screen);
        ReleaseDC(HWND.NULL, screen);
        HGDIOBJ previous = SelectObject(context, (HGDIOBJ)card);
        ID2D1RenderTarget* target = s_painter.Begin(context, new RECT { right = width, bottom = height });
        float radius = window.Scale(6);
        D2D1_ROUNDED_RECT shape = new() { rect = new(0, 0, width, height), radiusX = radius, radiusY = radius };
        using (Brushes brushes = new(target))
        {
            ID2D1Bitmap* picture = thumbnail != HBITMAP.NULL ? Picture(target, thumbnail, width, height) : null;
            if (picture != null)
            {
                ID2D1BitmapBrush* brush;
                target->CreateBitmapBrush(picture, null, null, &brush);
                target->FillRoundedRectangle(&shape, (ID2D1Brush*)brush);
                brush->Release();
                picture->Release();
            }
            else
            {
                target->FillRoundedRectangle(&shape, brushes.Get(Direct2D.Color(0x3A, 0x3A, 0x3A)));
                float icon = window.Scale(40);
                D2D_RECT_F bounds = new((width - icon) / 2, (height - icon) / 2, (width + icon) / 2, (height + icon) / 2);
                Direct2D.DrawIcon(target, PlayerIcons.Get(IsAudio(item.Source) ? "Music" : "Video"), bounds, brushes.Get(Direct2D.Color(255, 255, 255, 0.5f)));
            }
            if (item.HasProgress)
            {
                float inset = window.Scale(8), bar = window.Scale(4), top = height - inset - bar;
                D2D1_ROUNDED_RECT track = new() { rect = new(inset, top, width - inset, top + bar), radiusX = bar / 2, radiusY = bar / 2 };
                target->FillRoundedRectangle(&track, brushes.Get(Direct2D.Color(255, 255, 255, 0.3f)));
                track.rect.right = inset + (float)Math.Clamp(item.Progress, 0, 1) * (width - 2 * inset);
                target->FillRoundedRectangle(&track, brushes.Get(HomeNav.Accent));
            }
        }
        s_painter.End();
        SelectObject(context, previous);
        DeleteDC(context);
        return card;
    }

    private static ID2D1Bitmap* Picture(ID2D1RenderTarget* target, HBITMAP thumbnail, int width, int height)
    {
        BITMAPINFO info = new()
        {
            bmiHeader = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 },
        };
        uint[] pixels = new uint[width * height];
        HDC screen = GetDC(HWND.NULL);
        fixed (uint* bits = pixels)
        {
            int lines = GetDIBits(screen, thumbnail, 0, (uint)height, bits, &info, DIB_RGB_COLORS);
            ReleaseDC(HWND.NULL, screen);
            if (lines != height) return null;
            D2D1_BITMAP_PROPERTIES properties = new()
            {
                pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE },
            };
            ID2D1Bitmap* bitmap;
            return target->CreateBitmap(new D2D_SIZE_U((uint)width, (uint)height), bits, (uint)width * 4, &properties, &bitmap).SUCCEEDED ? bitmap : null;
        }
    }

    private static bool IsAudio(string source)
    {
        string extension = Path.GetExtension(source);
        if (extension.Length == 0) return false;
        PERCEIVED type;
        uint flags;
        char* typeName = null;
        HRESULT result;
        // The function writes to every out argument, null ones included.
        fixed (char* name = extension)
            result = AssocGetPerceivedType(name, &type, &flags, &typeName);
        if (typeName != null) CoTaskMemFree(typeName);
        return result.SUCCEEDED && type == PERCEIVED.PERCEIVED_TYPE_AUDIO;
    }
}
