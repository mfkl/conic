using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace Conic.Win32;

/// <summary>Direct2D drawing into a window's paint DC, with its text formats.</summary>
public sealed unsafe class Painter
{
    private ID2D1DCRenderTarget* _target;
    private readonly Dictionary<(float Size, bool Bold, bool Centered), nint> _formats = [];

    public ID2D1RenderTarget* Begin(HDC context, RECT area)
    {
        if (_target == null)
        {
            D2D1_RENDER_TARGET_PROPERTIES properties = new()
            {
                type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
                pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE },
            };
            ID2D1DCRenderTarget* target;
            Direct2D.ThrowIfFailed(Direct2D.Factory->CreateDCRenderTarget(&properties, &target), "CreateDCRenderTarget");
            _target = target;
        }
        _target->BindDC(context, &area);
        _target->BeginDraw();
        return (ID2D1RenderTarget*)_target;
    }

    public void End()
    {
        if (_target->EndDraw(null, null) != D2DERR.D2DERR_RECREATE_TARGET) return;
        _target->Release();
        _target = null;
    }

    /// <summary>Segoe UI on one line, centered vertically, cut with an ellipsis.</summary>
    public IDWriteTextFormat* Text(float size, bool bold = false, bool centered = false)
    {
        if (_formats.TryGetValue((size, bold, centered), out nint cached)) return (IDWriteTextFormat*)cached;
        IDWriteTextFormat* format;
        fixed (char* family = "Segoe UI", locale = "en-us")
        {
            Direct2D.ThrowIfFailed(Direct2D.Write->CreateTextFormat(family, null, bold ? DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_SEMI_BOLD : DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
                DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, size, locale, &format), "CreateTextFormat");
        }
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        if (centered) format->SetTextAlignment(DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        DWRITE_TRIMMING trimming = new() { granularity = DWRITE_TRIMMING_GRANULARITY.DWRITE_TRIMMING_GRANULARITY_CHARACTER };
        IDWriteInlineObject* ellipsis;
        Direct2D.Write->CreateEllipsisTrimmingSign(format, &ellipsis);
        format->SetTrimming(&trimming, ellipsis);
        ellipsis->Release();
        _formats[(size, bold, centered)] = (nint)format;
        return format;
    }

    public static void DrawText(ID2D1RenderTarget* target, string text, IDWriteTextFormat* format, D2D_RECT_F bounds, ID2D1Brush* brush)
    {
        fixed (char* characters = text)
            target->DrawText(characters, (uint)text.Length, format, &bounds, brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
    }
}
