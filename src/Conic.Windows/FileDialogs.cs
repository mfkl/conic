using System.Runtime.InteropServices;
using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>Open File and Open Folder through the shell's file dialog (Windows Vista and later).</summary>
internal sealed unsafe class FileDialogs(Func<HWND> owner) : IMediaSourcePicker, IPlaylistDocumentPicker, IExternalTrackPicker
{
    private static readonly Guid FileOpenDialogClass = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    private static readonly Guid FileSaveDialogClass = new("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B");
    private static readonly (string, string)[] MediaTypes =
    [
        ("Media files", "*.mkv;*.mp4;*.m4v;*.avi;*.mov;*.webm;*.wmv;*.ts;*.m2ts;*.mpg;*.mpeg;*.flv;*.ogv;*.mp3;*.flac;*.ogg;*.opus;*.m4a;*.aac;*.wav;*.wma"),
        ("All files", "*.*"),
    ];
    private const uint FOS_PICKFOLDERS = 0x20;
    private const uint FOS_FORCEFILESYSTEM = 0x40;
    private const uint FOS_ALLOWMULTISELECT = 0x200;
    private const uint FOS_PATHMUSTEXIST = 0x800;
    private const uint FOS_FILEMUSTEXIST = 0x1000;

    public Task<string?> PickMediaAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Show(folders: false, types: MediaTypes).FirstOrDefault());

    public Task<IReadOnlyList<string>> PickMediaFilesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Show(folders: false, multiple: true, types: MediaTypes));

    public Task<string?> PickFolderAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Show(folders: true).FirstOrDefault());

    public Task<string?> PickPlaylistToOpenAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Show(folders: false, types: [("Playlists", "*.m3u;*.m3u8;*.xspf;*.pls")]).FirstOrDefault());

    public Task<string?> PickExternalTrackAsync(MediaTrackKind kind, CancellationToken cancellationToken = default) =>
        Task.FromResult(Show(folders: false, types: kind == MediaTrackKind.Subtitle
            ? [("Subtitles", "*.srt;*.ass;*.ssa;*.vtt;*.sub")]
            : [("Audio files", "*.mp3;*.flac;*.ogg;*.opus;*.m4a;*.aac;*.wav;*.wma;*.ac3;*.dts;*.mka")]).FirstOrDefault());

    public Task<string?> PickPlaylistToSaveAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Save("playlist.m3u8", "m3u8", [("M3U8 playlist", "*.m3u8"), ("XSPF playlist", "*.xspf")]));

    // The extension follows the type chosen.
    public string? Save(string fileName, string defaultExtension, (string Name, string Spec)[] types)
    {
        IFileSaveDialog* dialog = null;
        Guid classId = FileSaveDialogClass;
        Guid interfaceId = IID.IID_IFileSaveDialog;
        if (CoCreateInstance(&classId, null, (uint)CLSCTX.CLSCTX_INPROC_SERVER, &interfaceId, (void**)&dialog) < 0)
            return null;
        nint[] strings = SetFileTypes((IFileDialog*)dialog, types);
        try
        {
            fixed (char* name = fileName, extension = defaultExtension)
            {
                dialog->SetFileName(name);
                dialog->SetDefaultExtension(extension);
            }
            IShellItem* item = null;
            if (dialog->Show(owner()) < 0 || dialog->GetResult(&item) < 0)
                return null;
            try { return PathOf(item); }
            finally { item->Release(); }
        }
        finally
        {
            dialog->Release();
            Free(strings);
        }
    }

    private IReadOnlyList<string> Show(bool folders, bool multiple = false, (string Name, string Spec)[]? types = null)
    {
        IFileOpenDialog* dialog = null;
        Guid classId = FileOpenDialogClass;
        Guid interfaceId = IID.IID_IFileOpenDialog;
        if (CoCreateInstance(&classId, null, (uint)CLSCTX.CLSCTX_INPROC_SERVER, &interfaceId, (void**)&dialog) < 0)
            return [];
        nint[] strings = [];
        try
        {
            uint options;
            dialog->GetOptions(&options);
            options |= FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | (folders ? FOS_PICKFOLDERS : FOS_FILEMUSTEXIST) | (multiple ? FOS_ALLOWMULTISELECT : 0);
            dialog->SetOptions(options);
            strings = types is null ? [] : SetFileTypes((IFileDialog*)dialog, types);
            // Cancelled, or the dialog could not open.
            if (dialog->Show(owner()) < 0)
                return [];

            List<string> paths = [];
            IShellItemArray* results = null;
            if (dialog->GetResults(&results) >= 0)
            {
                uint count;
                results->GetCount(&count);
                for (uint index = 0; index < count; index++)
                {
                    IShellItem* item = null;
                    if (results->GetItemAt(index, &item) >= 0)
                    {
                        if (PathOf(item) is { } path) paths.Add(path);
                        item->Release();
                    }
                }
                results->Release();
            }
            return paths;
        }
        finally
        {
            dialog->Release();
            Free(strings);
        }
    }

    // The strings, to free once the dialog is closed.
    private static nint[] SetFileTypes(IFileDialog* dialog, (string Name, string Spec)[] types)
    {
        COMDLG_FILTERSPEC* filters = stackalloc COMDLG_FILTERSPEC[types.Length];
        nint[] strings = [.. types.SelectMany(type => new[] { Marshal.StringToHGlobalUni(type.Name), Marshal.StringToHGlobalUni(type.Spec) })];
        for (int index = 0; index < types.Length; index++)
            filters[index] = new COMDLG_FILTERSPEC { pszName = (char*)strings[2 * index], pszSpec = (char*)strings[2 * index + 1] };
        dialog->SetFileTypes((uint)types.Length, filters);
        return strings;
    }

    private static void Free(nint[] strings)
    {
        foreach (nint text in strings) Marshal.FreeHGlobal(text);
    }

    private static string? PathOf(IShellItem* item)
    {
        char* name = null;
        if (item->GetDisplayName(SIGDN.SIGDN_FILESYSPATH, &name) < 0 || name == null)
            return null;
        string path = new(name);
        CoTaskMemFree(name);
        return path;
    }
}
