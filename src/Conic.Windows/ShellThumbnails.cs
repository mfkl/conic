using System.Collections.Concurrent;
using Conic.Win32;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>
/// The shell's thumbnails of local files (the ones File Explorer shows,
/// from its own cache), made on a background thread, centered on a dark
/// card of the size asked and handed to the UI thread. Windows 7 and later.
/// </summary>
internal sealed unsafe class ShellThumbnails : IDisposable
{
    private const int SIIGBF_THUMBNAILONLY = 0x8;
    private static readonly COLORREF Card = RGB(0x18, 0x18, 0x18);
    private readonly BlockingCollection<Job> _requests = [];
    private readonly Thread _thread;

    private sealed record Job(string Path, int Width, int Height, Action<nint> Done);

    public ShellThumbnails()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Conic thumbnails" };
        _thread.Start();
    }

    /// <summary>
    /// Asks for <paramref name="path"/>'s thumbnail; <paramref name="done"/>
    /// runs on the UI thread with an HBITMAP it must delete, unless the file
    /// has none.
    /// </summary>
    public void Request(string path, int width, int height, Action<nint> done)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            return;
        _requests.Add(new Job(path, width, height, done));
    }

    public void Dispose() => _requests.CompleteAdding();

    private void Run()
    {
        CoInitializeEx(null, (uint)COINIT.COINIT_MULTITHREADED);
        foreach (Job request in _requests.GetConsumingEnumerable())
        {
            nint bitmap;
            try { bitmap = Extract(request.Path, request.Width, request.Height); }
            catch (Exception) { bitmap = 0; }
            if (bitmap != 0)
                UiThread.Instance.Post(() => request.Done(bitmap));
        }
    }

    private static nint Extract(string path, int width, int height)
    {
        IShellItemImageFactory* factory = null;
        Guid id = IID.IID_IShellItemImageFactory;
        fixed (char* name = path)
        {
            if (SHCreateItemFromParsingName(name, null, &id, (void**)&factory) < 0)
                return 0;
        }
        HBITMAP thumbnail;
        try
        {
            // Only a real picture: a file without one keeps the placeholder.
            if (factory->GetImage(new SIZE { cx = width, cy = height }, SIIGBF_THUMBNAILONLY, &thumbnail) < 0)
                return 0;
        }
        finally
        {
            factory->Release();
        }
        try
        {
            return (nint)OnCard(thumbnail, width, height);
        }
        finally
        {
            DeleteObject(thumbnail);
        }
    }

    /// <summary>The thumbnail fitted and centered on a card of exactly width x height.</summary>
    private static HBITMAP OnCard(HBITMAP thumbnail, int width, int height)
    {
        BITMAP source;
        GetObjectW(thumbnail, sizeof(BITMAP), &source);
        double scale = Math.Min((double)width / source.bmWidth, (double)height / source.bmHeight);
        int fittedWidth = Math.Max(1, (int)Math.Round(source.bmWidth * scale));
        int fittedHeight = Math.Max(1, (int)Math.Round(source.bmHeight * scale));

        HBITMAP card = IconList.CreateSolidBitmap(width, height, Card);
        HDC screen = GetDC(HWND.NULL);
        HDC to = CreateCompatibleDC(screen), from = CreateCompatibleDC(screen);
        ReleaseDC(HWND.NULL, screen);
        HGDIOBJ previousTo = SelectObject(to, (HGDIOBJ)card), previousFrom = SelectObject(from, (HGDIOBJ)thumbnail);
        SetStretchBltMode(to, HALFTONE);
        StretchBlt(to, (width - fittedWidth) / 2, (height - fittedHeight) / 2, fittedWidth, fittedHeight,
            from, 0, 0, source.bmWidth, source.bmHeight, SRCCOPY);
        SelectObject(to, previousTo);
        SelectObject(from, previousFrom);
        DeleteDC(to);
        DeleteDC(from);
        return card;
    }
}
