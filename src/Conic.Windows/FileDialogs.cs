using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>Open File and Open Folder through the shell's file dialog (Windows Vista and later).</summary>
internal sealed unsafe class FileDialogs(Func<HWND> owner) : IMediaSourcePicker
{
    private static readonly Guid FileOpenDialogClass = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    private const uint FOS_PICKFOLDERS = 0x20;
    private const uint FOS_FORCEFILESYSTEM = 0x40;
    private const uint FOS_ALLOWMULTISELECT = 0x200;
    private const uint FOS_PATHMUSTEXIST = 0x800;
    private const uint FOS_FILEMUSTEXIST = 0x1000;

    public Task<string?> PickMediaAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Show(folders: false).FirstOrDefault());

    public Task<IReadOnlyList<string>> PickMediaFilesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Show(folders: false, multiple: true));

    public Task<string?> PickFolderAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Show(folders: true).FirstOrDefault());

    private IReadOnlyList<string> Show(bool folders, bool multiple = false)
    {
        IFileOpenDialog* dialog = null;
        Guid classId = FileOpenDialogClass;
        Guid interfaceId = IID.IID_IFileOpenDialog;
        if (CoCreateInstance(&classId, null, (uint)CLSCTX.CLSCTX_INPROC_SERVER, &interfaceId, (void**)&dialog) < 0)
            return [];
        try
        {
            uint options;
            dialog->GetOptions(&options);
            options |= FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | (folders ? FOS_PICKFOLDERS : FOS_FILEMUSTEXIST) | (multiple ? FOS_ALLOWMULTISELECT : 0);
            dialog->SetOptions(options);
            if (!folders)
            {
                fixed (char* mediaName = "Media files", mediaSpec = "*.mkv;*.mp4;*.m4v;*.avi;*.mov;*.webm;*.wmv;*.ts;*.m2ts;*.mpg;*.mpeg;*.flv;*.ogv;*.mp3;*.flac;*.ogg;*.opus;*.m4a;*.aac;*.wav;*.wma",
                       allName = "All files", allSpec = "*.*")
                {
                    COMDLG_FILTERSPEC* filters = stackalloc COMDLG_FILTERSPEC[2];
                    filters[0] = new COMDLG_FILTERSPEC { pszName = mediaName, pszSpec = mediaSpec };
                    filters[1] = new COMDLG_FILTERSPEC { pszName = allName, pszSpec = allSpec };
                    dialog->SetFileTypes(2, filters);
                }
            }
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
        }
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
