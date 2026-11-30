using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Conic.Engine.Vlc4;

/// <summary>
/// The app's side of the Conic.Control plugin: the plugin calls back with
/// VLC's main playlist when its interface opens, and with 0 when it closes.
/// The plugin keeps one callback, so the process has one host.
/// </summary>
internal sealed unsafe class ControlHost
{
    private static readonly Lock CreateGate = new();
    private static ControlHost? s_shared;
    private readonly ManualResetEventSlim _ready = new(false);
    private nint _playlist;

    private ControlHost(string pluginPath)
    {
        if (!File.Exists(pluginPath))
            throw new FileNotFoundException(
                "The Conic.Control plugin is not in VLC's plugins directory; eng/publish-control.ps1 puts it there.", pluginPath);
        // The same path as VLC loads it from, so both get the same module.
        nint library = NativeLibrary.Load(pluginPath);
        var setCallback = (delegate* unmanaged[Cdecl]<nint, nint, void>)NativeLibrary.GetExport(library, "conic_set_playlist_callback");
        // The host lives as long as the process, as the plugin does.
        GCHandle self = GCHandle.Alloc(this);
        setCallback((nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnPlaylist, GCHandle.ToIntPtr(self));
    }

    public static ControlHost Shared
    {
        get
        {
            lock (CreateGate)
                return s_shared ??= new ControlHost(Vlc4Runtime.ControlPluginPath);
        }
    }

    /// <summary>Forgets the last playlist before a new core starts.</summary>
    public void Reset()
    {
        Volatile.Write(ref _playlist, 0);
        _ready.Reset();
    }

    public nint WaitForPlaylist(TimeSpan timeout) =>
        _ready.Wait(timeout) && Volatile.Read(ref _playlist) is var playlist and not 0
            ? playlist
            : throw new TimeoutException("The Conic.Control interface did not lend VLC's playlist.");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPlaylist(nint opaque, nint playlist)
    {
        if (GCHandle.FromIntPtr(opaque).Target is not ControlHost host)
            return;
        Volatile.Write(ref host._playlist, playlist);
        if (playlist != 0)
            host._ready.Set();
    }
}
