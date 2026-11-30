using System.Reflection;
using System.Runtime.InteropServices;

namespace Conic.Engine.Vlc4;

/// <summary>
/// The VLC 4 runtime of the process: its libraries, loaded once, and where
/// VLC finds the Conic.Control plugin. VLCLR's bindings name libvlccore and
/// libvlc; they resolve to the libraries loaded here.
/// </summary>
public static partial class Vlc4Runtime
{
    private static readonly Lock Gate = new();
    private static string? s_directory;
    private static nint s_core;
    private static nint s_public;

    public static bool IsInitialized => Volatile.Read(ref s_directory) is not null;

    /// <summary>The directory holding libvlccore, libvlc and plugins/.</summary>
    public static string Directory => Volatile.Read(ref s_directory)
        ?? throw new InvalidOperationException("Vlc4Runtime.Initialize has not run.");

    public static string ControlPluginFileName =>
        OperatingSystem.IsWindows() ? "libconic_control_plugin.dll"
        : OperatingSystem.IsMacOS() ? "libconic_control_plugin.dylib"
        : "libconic_control_plugin.so";

    /// <summary>
    /// The control plugin, in a directory of VLC's own plugins directory:
    /// VLC finds it there without VLC_PLUGIN_PATH, which VLC on Windows reads
    /// from its C runtime's copy of the environment.
    /// </summary>
    public static string ControlPluginPath => Path.Combine(Directory, "plugins", "conic", ControlPluginFileName);

    internal static nint CoreLibrary => s_core;

    internal static nint PublicLibrary => s_public;

    public static void Initialize(string directory)
    {
        directory = Path.GetFullPath(directory);
        lock (Gate)
        {
            if (s_directory is not null)
            {
                if (!string.Equals(s_directory, directory, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"VLC is already loaded from {s_directory}.");
                return;
            }
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("A VLC 4 runtime is pinned for Windows only so far.");

            // libvlccore's own dependencies sit beside it.
            if (!SetDllDirectoryW(directory))
                throw new IOException($"Windows could not add {directory} to the library search path.");
            s_core = NativeLibrary.Load(Path.Combine(directory, "libvlccore.dll"));
            s_public = NativeLibrary.Load(Path.Combine(directory, "libvlc.dll"));
            NativeLibrary.SetDllImportResolver(typeof(VLCLR.Native.Interop.VlcPlayer).Assembly, Resolve);
            Volatile.Write(ref s_directory, directory);
        }
    }

    /// <summary>
    /// The runtime a development checkout uses: CONIC_VLC_DIR, or the newest
    /// VLC 4 that eng/get-vlc.ps1 extracted under artifacts/dependencies of
    /// the first parent of <paramref name="start"/> that has one.
    /// </summary>
    public static string? FindDevelopmentRuntime(string? start = null)
    {
        if (Environment.GetEnvironmentVariable("CONIC_VLC_DIR") is { Length: > 0 } configured)
            return Path.GetFullPath(configured);
        for (DirectoryInfo? directory = new(start ?? AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string dependencies = Path.Combine(directory.FullName, "artifacts", "dependencies");
            if (!System.IO.Directory.Exists(dependencies))
                continue;
            string? newest = System.IO.Directory.EnumerateDirectories(dependencies, "vlc-4*")
                .Where(candidate => File.Exists(Path.Combine(candidate, "libvlccore.dll")))
                .Order(StringComparer.Ordinal)
                .LastOrDefault();
            if (newest is not null)
                return newest;
        }
        return null;
    }

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath) => name switch
    {
        "libvlccore" => s_core,
        "libvlc" => s_public,
        _ => 0,
    };

    [LibraryImport("kernel32", EntryPoint = "SetDllDirectoryW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetDllDirectoryW(string path);
}
