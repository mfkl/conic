using Player.Application;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>
/// The process's Direct2D and DirectWrite factories (Windows 7 and later),
/// used on the UI thread only, and Conic's icons as cached Direct2D
/// geometries.
/// </summary>
public static unsafe class Direct2D
{
    private static ID2D1Factory* s_factory;
    private static IDWriteFactory* s_write;
    private static readonly Dictionary<IconLayer, (nint Geometry, nint Stroke)> Icons = new(ReferenceEqualityComparer.Instance);

    public static ID2D1Factory* Factory
    {
        get
        {
            if (s_factory == null)
            {
                ID2D1Factory* factory;
                Guid id = __uuidof<ID2D1Factory>();
                ThrowIfFailed(D2D1CreateFactory(D2D1_FACTORY_TYPE.D2D1_FACTORY_TYPE_SINGLE_THREADED, &id, null, (void**)&factory), "D2D1CreateFactory");
                s_factory = factory;
            }
            return s_factory;
        }
    }

    public static IDWriteFactory* Write
    {
        get
        {
            if (s_write == null)
            {
                IDWriteFactory* write;
                Guid id = __uuidof<IDWriteFactory>();
                ThrowIfFailed(DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED, &id, (IUnknown**)&write), "DWriteCreateFactory");
                s_write = write;
            }
            return s_write;
        }
    }

    public static DXGI_RGBA Color(byte red, byte green, byte blue, float alpha = 1) =>
        new() { r = red / 255f, g = green / 255f, b = blue / 255f, a = alpha };

    /// <summary>Draws a 24x24 icon scaled into <paramref name="bounds"/>.</summary>
    public static void DrawIcon(ID2D1RenderTarget* target, IconData icon, D2D_RECT_F bounds, ID2D1Brush* brush)
    {
        float scale = (float)((bounds.right - bounds.left) / PlayerIcons.Size);
        D2D_MATRIX_3X2_F previous;
        target->GetTransform(&previous);
        D2D_MATRIX_3X2_F transform = new() { _11 = scale, _22 = scale, _31 = bounds.left, _32 = bounds.top };
        D2D_MATRIX_3X2_F combined = Multiply(transform, previous);
        target->SetTransform(&combined);
        foreach (IconLayer layer in icon.Layers)
        {
            (nint geometry, nint stroke) = Geometry(layer);
            if (layer.Fill)
                target->FillGeometry((ID2D1Geometry*)geometry, brush, null);
            if (layer.StrokeThickness > 0)
                target->DrawGeometry((ID2D1Geometry*)geometry, brush, (float)layer.StrokeThickness, (ID2D1StrokeStyle*)stroke);
        }
        target->SetTransform(&previous);
    }

    private static (nint Geometry, nint Stroke) Geometry(IconLayer layer)
    {
        if (Icons.TryGetValue(layer, out (nint Geometry, nint Stroke) cached))
            return cached;

        ID2D1PathGeometry* geometry;
        ThrowIfFailed(Factory->CreatePathGeometry(&geometry), "CreatePathGeometry");
        ID2D1GeometrySink* sink;
        ThrowIfFailed(geometry->Open(&sink), "ID2D1PathGeometry.Open");
        sink->SetFillMode(layer.EvenOdd ? D2D1_FILL_MODE.D2D1_FILL_MODE_ALTERNATE : D2D1_FILL_MODE.D2D1_FILL_MODE_WINDING);
        bool open = false;
        foreach (PathCommand command in layer.Commands)
        {
            D2D_POINT_2F end = new((float)command.X, (float)command.Y);
            switch (command.Kind)
            {
                case PathCommandKind.MoveTo:
                    if (open) sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_OPEN);
                    sink->BeginFigure(end, D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_FILLED);
                    open = true;
                    break;
                case PathCommandKind.LineTo:
                    sink->AddLine(end);
                    break;
                case PathCommandKind.CubicTo:
                    D2D1_BEZIER_SEGMENT bezier = new()
                    {
                        point1 = new((float)command.X1, (float)command.Y1),
                        point2 = new((float)command.X2, (float)command.Y2),
                        point3 = end,
                    };
                    sink->AddBezier(&bezier);
                    break;
                case PathCommandKind.ArcTo:
                    // SVG's sweep flag 1 turns the positive way, which is clockwise with y down.
                    D2D1_ARC_SEGMENT arc = new()
                    {
                        point = end,
                        size = new D2D_SIZE_F((float)command.X1, (float)command.Y1),
                        rotationAngle = (float)command.X2,
                        sweepDirection = command.Sweep ? D2D1_SWEEP_DIRECTION.D2D1_SWEEP_DIRECTION_CLOCKWISE : D2D1_SWEEP_DIRECTION.D2D1_SWEEP_DIRECTION_COUNTER_CLOCKWISE,
                        arcSize = command.LargeArc ? D2D1_ARC_SIZE.D2D1_ARC_SIZE_LARGE : D2D1_ARC_SIZE.D2D1_ARC_SIZE_SMALL,
                    };
                    sink->AddArc(&arc);
                    break;
                case PathCommandKind.Close:
                    if (open) sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_CLOSED);
                    open = false;
                    break;
            }
        }
        if (open) sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_OPEN);
        ThrowIfFailed(sink->Close(), "ID2D1GeometrySink.Close");
        sink->Release();

        D2D1_CAP_STYLE cap = layer.Cap switch
        {
            IconLineCap.Flat => D2D1_CAP_STYLE.D2D1_CAP_STYLE_FLAT,
            IconLineCap.Square => D2D1_CAP_STYLE.D2D1_CAP_STYLE_SQUARE,
            _ => D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND,
        };
        D2D1_STROKE_STYLE_PROPERTIES properties = new()
        {
            startCap = cap,
            endCap = cap,
            dashCap = cap,
            lineJoin = layer.Join switch
            {
                IconLineJoin.Miter => D2D1_LINE_JOIN.D2D1_LINE_JOIN_MITER,
                IconLineJoin.Bevel => D2D1_LINE_JOIN.D2D1_LINE_JOIN_BEVEL,
                _ => D2D1_LINE_JOIN.D2D1_LINE_JOIN_ROUND,
            },
            miterLimit = 4,
        };
        ID2D1StrokeStyle* stroke;
        ThrowIfFailed(Factory->CreateStrokeStyle(&properties, null, 0, &stroke), "CreateStrokeStyle");
        cached = ((nint)geometry, (nint)stroke);
        Icons[layer] = cached;
        return cached;
    }

    private static D2D_MATRIX_3X2_F Multiply(D2D_MATRIX_3X2_F a, D2D_MATRIX_3X2_F b) => new()
    {
        _11 = a._11 * b._11 + a._12 * b._21,
        _12 = a._11 * b._12 + a._12 * b._22,
        _21 = a._21 * b._11 + a._22 * b._21,
        _22 = a._21 * b._12 + a._22 * b._22,
        _31 = a._31 * b._11 + a._32 * b._21 + b._31,
        _32 = a._31 * b._12 + a._32 * b._22 + b._32,
    };

    public static void ThrowIfFailed(HRESULT result, string what)
    {
        if (result.FAILED)
            throw new InvalidOperationException($"{what} failed (0x{(int)result:X8}).");
    }
}
