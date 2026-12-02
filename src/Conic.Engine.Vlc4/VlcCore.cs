using System.Runtime.InteropServices;
using VLCLR.Native.Interop;
using NativePlayer = VLCLR.Native.Interop.Player;

namespace Conic.Engine.Vlc4;

/// <summary>
/// One running VLC 4 core and the main playlist the control plugin lends
/// for it, started as libvlc_new starts one. The playlist's lock is its
/// player's lock.
/// </summary>
internal sealed unsafe class VlcCore : IDisposable
{
    private const string ControlInterface = "conic_control";
    private static readonly TimeSpan PlaylistTimeout = TimeSpan.FromSeconds(10);

    private nint _instance;

    private VlcCore(nint instance, Playlist* playlist, IReadOnlyList<string> arguments)
    {
        _instance = instance;
        Playlist = playlist;
        Player = VlcPlaylist.GetPlayer(playlist);
        Arguments = arguments;
    }

    public Playlist* Playlist { get; }

    public NativePlayer* Player { get; }

    /// <summary>The options the core started with.</summary>
    public IReadOnlyList<string> Arguments { get; }

    public static VlcCore Start(IReadOnlyList<string> arguments)
    {
        ControlHost control = ControlHost.Shared;
        control.Reset();

        // argv[0] is a program name VLC's option parser skips; C wants a NULL
        // after the last argument.
        string[] argv = ["conic", .. arguments];
        nint* strings = (nint*)NativeMemory.AllocZeroed((nuint)(argv.Length + 1), (nuint)sizeof(nint));
        nint instance = 0;
        try
        {
            for (int index = 0; index < argv.Length; index++)
                strings[index] = Marshal.StringToCoTaskMemUTF8(argv[index]);

            instance = CoreExports.Create();
            if (instance == 0)
                throw new InvalidOperationException("libvlc_InternalCreate failed.");
            int result = CoreExports.Init(instance, argv.Length, strings);
            if (result != 0)
            {
                CoreExports.Destroy(instance);
                instance = 0;
                throw new InvalidOperationException($"VLC could not start (libvlc_InternalInit returned {result}).");
            }
            Vlc4Log.Attach(instance);

            nint name = Marshal.StringToCoTaskMemUTF8(ControlInterface);
            try { result = CoreExports.AddInterface(instance, (byte*)name); }
            finally { Marshal.FreeCoTaskMem(name); }
            if (result != 0)
                throw new InvalidOperationException(
                    $"VLC could not open the {ControlInterface} interface (result {result}); is {Vlc4Runtime.ControlPluginPath} installed?");

            var playlist = (Playlist*)control.WaitForPlaylist(PlaylistTimeout);
            VlcCore core = new(instance, playlist, argv[1..]);
            instance = 0;
            return core;
        }
        finally
        {
            if (instance != 0)
            {
                CoreExports.Cleanup(instance);
                CoreExports.Destroy(instance);
            }
            for (int index = 0; index < argv.Length; index++)
                if (strings[index] != 0) Marshal.FreeCoTaskMem(strings[index]);
            NativeMemory.Free(strings);
        }
    }

    public void Lock() => VlcPlaylist.Lock(Playlist);

    public void Unlock() => VlcPlaylist.Unlock(Playlist);

    /// <summary>Closes the interfaces (the playlist goes with them) and frees the core.</summary>
    public void Dispose()
    {
        nint instance = _instance;
        if (instance == 0)
            return;
        _instance = 0;
        CoreExports.Cleanup(instance);
        CoreExports.Destroy(instance);
    }

    /// <summary>
    /// libvlccore's startup functions. They are exported but declared in
    /// lib/libvlc_internal.h, outside the headers VLCLR binds.
    /// </summary>
    private static class CoreExports
    {
        private static readonly delegate* unmanaged[Cdecl]<nint> CreateExport = (delegate* unmanaged[Cdecl]<nint>)Export("libvlc_InternalCreate");
        private static readonly delegate* unmanaged[Cdecl]<nint, int, nint*, int> InitExport = (delegate* unmanaged[Cdecl]<nint, int, nint*, int>)Export("libvlc_InternalInit");
        private static readonly delegate* unmanaged[Cdecl]<nint, byte*, int> AddInterfaceExport = (delegate* unmanaged[Cdecl]<nint, byte*, int>)Export("libvlc_InternalAddIntf");
        private static readonly delegate* unmanaged[Cdecl]<nint, void> CleanupExport = (delegate* unmanaged[Cdecl]<nint, void>)Export("libvlc_InternalCleanup");
        private static readonly delegate* unmanaged[Cdecl]<nint, void> DestroyExport = (delegate* unmanaged[Cdecl]<nint, void>)Export("libvlc_InternalDestroy");

        public static nint Create() => CreateExport();
        public static int Init(nint instance, int argc, nint* argv) => InitExport(instance, argc, argv);
        public static int AddInterface(nint instance, byte* name) => AddInterfaceExport(instance, name);
        public static void Cleanup(nint instance) => CleanupExport(instance);
        public static void Destroy(nint instance) => DestroyExport(instance);

        private static nint Export(string name) => NativeLibrary.GetExport(Vlc4Runtime.CoreLibrary, name);
    }
}
