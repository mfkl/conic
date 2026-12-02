using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal sealed unsafe class WindowsClipboard(Func<HWND> owner) : IClipboardService
{
    private const uint CF_UNICODETEXT = 13;

    public Task<string?> GetTextAsync()
    {
        if (!OpenClipboard(owner())) return Task.FromResult<string?>(null);
        try
        {
            HANDLE data = GetClipboardData(CF_UNICODETEXT);
            char* text = data == HANDLE.NULL ? null : (char*)GlobalLock((HGLOBAL)data.Value);
            if (text == null) return Task.FromResult<string?>(null);
            try { return Task.FromResult<string?>(new string(text)); }
            finally { GlobalUnlock((HGLOBAL)data.Value); }
        }
        finally { CloseClipboard(); }
    }

    // Null when copied, else why not.
    public Task<string?> SetTextAsync(string text)
    {
        if (!OpenClipboard(owner())) return Task.FromResult<string?>("The clipboard is in use.");
        try
        {
            HGLOBAL memory = GlobalAlloc(GMEM.GMEM_MOVEABLE, (nuint)((text.Length + 1) * sizeof(char)));
            char* copy = memory == HGLOBAL.NULL ? null : (char*)GlobalLock(memory);
            if (copy == null) return Task.FromResult<string?>("Out of memory.");
            text.AsSpan().CopyTo(new Span<char>(copy, text.Length));
            copy[text.Length] = '\0';
            GlobalUnlock(memory);
            EmptyClipboard();
            if (SetClipboardData(CF_UNICODETEXT, (HANDLE)memory.Value) == HANDLE.NULL)
            {
                GlobalFree(memory);
                return Task.FromResult<string?>("The clipboard did not take the text.");
            }
            return Task.FromResult<string?>(null);
        }
        finally { CloseClipboard(); }
    }
}
