using System.Runtime.InteropServices;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Win32;

/// <summary>
/// Takes files, and text such as a link from a browser, dropped on the
/// windows it is registered for. Needs OleInitialize on the UI thread.
/// </summary>
public sealed unsafe class DropTarget
{
    private const ushort CF_UNICODETEXT = 13, CF_HDROP = 15;
    private static readonly void** s_table = CreateTable();
    private readonly Action<IReadOnlyList<string>> _files;
    private readonly Action<string> _text;
    private readonly void** _native;
    private uint _accepted;

    public DropTarget(Action<IReadOnlyList<string>> files, Action<string> text)
    {
        _files = files;
        _text = text;
        // Lives as long as the app: [table, this].
        _native = (void**)NativeMemory.Alloc(2, (nuint)sizeof(void*));
        _native[0] = s_table;
        _native[1] = (void*)GCHandle.ToIntPtr(GCHandle.Alloc(this));
    }

    public HRESULT Register(HWND window) => RegisterDragDrop(window, (IDropTarget*)_native);

    private static DropTarget Of(void* self) => (DropTarget)GCHandle.FromIntPtr((nint)((void**)self)[1]).Target!;

    private static void** CreateTable()
    {
        void** table = (void**)NativeMemory.Alloc(7, (nuint)sizeof(void*));
        table[0] = (delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterface;
        table[1] = (delegate* unmanaged<void*, uint>)&AddRef;
        table[2] = (delegate* unmanaged<void*, uint>)&Release;
        table[3] = (delegate* unmanaged<void*, IDataObject*, uint, POINTL, uint*, int>)&DragEnter;
        table[4] = (delegate* unmanaged<void*, uint, POINTL, uint*, int>)&DragOver;
        table[5] = (delegate* unmanaged<void*, int>)&DragLeave;
        table[6] = (delegate* unmanaged<void*, IDataObject*, uint, POINTL, uint*, int>)&Drop;
        return table;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterface(void* self, Guid* id, void** result)
    {
        if (*id == IID.IID_IUnknown || *id == IID.IID_IDropTarget)
        {
            *result = self;
            return S.S_OK;
        }
        *result = null;
        return E.E_NOINTERFACE;
    }

    [UnmanagedCallersOnly]
    private static uint AddRef(void* self) => 1;

    [UnmanagedCallersOnly]
    private static uint Release(void* self) => 1;

    [UnmanagedCallersOnly]
    private static int DragEnter(void* self, IDataObject* data, uint keys, POINTL point, uint* effect)
    {
        DropTarget target = Of(self);
        bool readable = Has(data, CF_HDROP) || Has(data, CF_UNICODETEXT);
        // A browser offers a link; Explorer a copy.
        target._accepted = !readable ? DROPEFFECT_NONE : (*effect & DROPEFFECT_COPY) != 0 ? DROPEFFECT_COPY : *effect & DROPEFFECT_LINK;
        *effect = target._accepted;
        return S.S_OK;
    }

    [UnmanagedCallersOnly]
    private static int DragOver(void* self, uint keys, POINTL point, uint* effect)
    {
        *effect = Of(self)._accepted;
        return S.S_OK;
    }

    [UnmanagedCallersOnly]
    private static int DragLeave(void* self) => S.S_OK;

    [UnmanagedCallersOnly]
    private static int Drop(void* self, IDataObject* data, uint keys, POINTL point, uint* effect)
    {
        DropTarget target = Of(self);
        *effect = target._accepted;
        try
        {
            if (Files(data) is { Count: > 0 } files) target._files(files);
            else if (Text(data) is { Length: > 0 } text) target._text(text);
        }
        catch (Exception exception)
        {
            Environment.FailFast("Unhandled exception in a drop.", exception);
        }
        return S.S_OK;
    }

    private static bool Has(IDataObject* data, ushort format)
    {
        FORMATETC request = Request(format);
        return data->QueryGetData(&request) == S.S_OK;
    }

    private static FORMATETC Request(ushort format) =>
        new() { cfFormat = format, dwAspect = (uint)DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = (uint)TYMED.TYMED_HGLOBAL };

    private static List<string>? Files(IDataObject* data)
    {
        FORMATETC request = Request(CF_HDROP);
        STGMEDIUM medium;
        if (data->GetData(&request, &medium).FAILED) return null;
        HDROP drop = (HDROP)medium.hGlobal.Value;
        List<string> files = [];
        uint count = DragQueryFileW(drop, uint.MaxValue, null, 0);
        for (uint index = 0; index < count; index++)
        {
            uint length = DragQueryFileW(drop, index, null, 0);
            char[] name = new char[length + 1];
            fixed (char* buffer = name)
                DragQueryFileW(drop, index, buffer, length + 1);
            files.Add(new string(name, 0, (int)length));
        }
        ReleaseStgMedium(&medium);
        return files;
    }

    private static string? Text(IDataObject* data)
    {
        FORMATETC request = Request(CF_UNICODETEXT);
        STGMEDIUM medium;
        if (data->GetData(&request, &medium).FAILED) return null;
        char* characters = (char*)GlobalLock(medium.hGlobal);
        string? text = characters == null ? null : new string(characters);
        GlobalUnlock(medium.hGlobal);
        ReleaseStgMedium(&medium);
        return text;
    }
}
