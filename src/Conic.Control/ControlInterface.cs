using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using VLCLR.Plugin;

namespace Conic.Control;

/// <summary>
/// The interface module the Conic app adds to each VLC core it starts: it
/// hands the app VLC's main playlist while the interface is open, and
/// nothing else. The app drives the playlist and its player itself.
/// </summary>
[VLCModule("conic_control")]
[VLCCapability("interface", Score = 0)]
[VLCDescription("Lends VLC's main playlist to the Conic app")]
public partial class ControlInterface : VLCInterfaceBase
{
    protected override bool OnOpen()
    {
        PlaylistCallback.Publish(Playlist.Handle);
        return true;
    }

    protected override void OnClose() => PlaylistCallback.Publish(0);
}

/// <summary>
/// The app's callback. The app and this plugin are separate Native AOT
/// images, so the app registers a C function pointer through the exported
/// <c>conic_set_playlist_callback</c> before it starts the core.
/// </summary>
internal static unsafe class PlaylistCallback
{
    // Registration and calls share this gate, so the app's unregistering
    // waits for a call in progress before it frees what opaque points to.
    private static readonly Lock Gate = new();
    private static delegate* unmanaged[Cdecl]<nint, nint, void> s_callback;
    private static nint s_opaque;

    [UnmanagedCallersOnly(EntryPoint = "conic_set_playlist_callback", CallConvs = [typeof(CallConvCdecl)])]
    public static void Set(nint callback, nint opaque)
    {
        lock (Gate)
        {
            s_callback = (delegate* unmanaged[Cdecl]<nint, nint, void>)callback;
            s_opaque = opaque;
        }
    }

    /// <summary>Calls the app with <paramref name="playlist"/> (0 when the interface closes).</summary>
    public static void Publish(nint playlist)
    {
        lock (Gate)
        {
            if (s_callback != null)
                s_callback(s_opaque, playlist);
        }
    }
}
