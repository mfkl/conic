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
        if (!Icons.TryGetValue(size, out nint icon))
        {
            // The C# compiler stores ApplicationIcon as group 32512.
            icon = (nint)LoadImageW(GetModuleHandleW(null), (char*)32512, IMAGE.IMAGE_ICON, size, size, 0);
            Icons[size] = icon;
        }
        DrawIconEx(context, bounds.left, bounds.top, (HICON)icon, size, size, 0, HBRUSH.NULL, DI.DI_NORMAL);
    }
}
