using Conic.Win32;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>
/// The title bar over the video, on a shade that fades down, shown and
/// hidden with the control bar. Empty space moves the window, as a caption.
/// </summary>
internal sealed unsafe class TitleOverlay : LayeredWindow
{
    public const int HeightDip = 64;
    private readonly TitleBar _titleBar;

    public TitleOverlay(Window owner, TitleBar titleBar) : base(owner)
    {
        _titleBar = titleBar;
        _titleBar.Changed += Invalidate;
    }

    protected override void OnRender(ID2D1RenderTarget* target, float width, float height)
    {
        D2D1_GRADIENT_STOP* stops = stackalloc D2D1_GRADIENT_STOP[2];
        stops[0] = new D2D1_GRADIENT_STOP { position = 0, color = Direct2D.Color(0, 0, 0, 0.7f) };
        stops[1] = new D2D1_GRADIENT_STOP { position = 1, color = Direct2D.Color(0, 0, 0, 0) };
        ID2D1GradientStopCollection* collection;
        target->CreateGradientStopCollection(stops, 2, D2D1_GAMMA.D2D1_GAMMA_2_2, D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP, &collection);
        D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES line = new() { startPoint = new(0, 0), endPoint = new(0, height) };
        ID2D1LinearGradientBrush* shade;
        target->CreateLinearGradientBrush(&line, null, collection, &shade);
        D2D_RECT_F all = new(0, 0, width, height);
        target->FillRectangle(&all, (ID2D1Brush*)shade);
        shade->Release();
        collection->Release();
        _titleBar.Draw(target, (int)width, overlay: true);
    }

    // The window's top resize border stays the window's.
    protected override bool PassesThrough(int x, int y) => _titleBar.OnResizeBorder(new POINT { x = x, y = y });

    protected override void OnMouseMove(float x, float y) => _titleBar.MouseMove(Point(x, y));

    protected override void OnMouseLeave() => _titleBar.MouseLeave();

    protected override void OnMouseDown(float x, float y)
    {
        if (_titleBar.MouseDown(Point(x, y))) return;
        // Empty space: Windows moves the owner, Aero Snap included.
        ReleaseCapture();
        SendMessageW(Owner.Handle, WM.WM_NCLBUTTONDOWN, HTCAPTION, PointOnScreen(x, y));
    }

    protected override void OnMouseDoubleClick(float x, float y)
    {
        if (_titleBar.MouseDown(Point(x, y))) return;
        ReleaseCapture();
        SendMessageW(Owner.Handle, WM.WM_NCLBUTTONDBLCLK, HTCAPTION, PointOnScreen(x, y));
    }

    protected override void OnMouseUp(float x, float y) => _titleBar.MouseUp(Point(x, y));

    private static POINT Point(float x, float y) => new() { x = (int)x, y = (int)y };

    private LPARAM PointOnScreen(float x, float y)
    {
        RECT bounds = ScreenBounds;
        return (nint)((((int)y + bounds.top) << 16) | (((int)x + bounds.left) & 0xFFFF));
    }
}
