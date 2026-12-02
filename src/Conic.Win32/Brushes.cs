using TerraFX.Interop.DirectX;

namespace Conic.Win32;

/// <summary>The solid brushes of one frame, released after it.</summary>
public readonly unsafe struct Brushes(ID2D1RenderTarget* target) : IDisposable
{
    private readonly List<nint> _created = [];

    public ID2D1Brush* Get(DXGI_RGBA color)
    {
        ID2D1SolidColorBrush* brush;
        Direct2D.ThrowIfFailed(target->CreateSolidColorBrush(&color, null, &brush), "CreateSolidColorBrush");
        _created.Add((nint)brush);
        return (ID2D1Brush*)brush;
    }

    public void Dispose()
    {
        foreach (nint brush in _created)
            ((ID2D1SolidColorBrush*)brush)->Release();
    }
}
