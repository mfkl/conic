using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Player.Application;
using VLCLR.Native;
using VLCLR.Native.Interop;

namespace Conic.Engine.Vlc4;

/// <summary>
/// The queue (<see cref="IQueueTransport"/>) over VLC's main playlist. Its
/// listener marks the queue changed; the engine thread reads the playlist
/// and publishes a new <see cref="PlaybackQueueState"/> when it differs.
/// An item's token is its playlist item id.
/// </summary>
public sealed unsafe partial class Vlc4Engine
{
    // vlc_playlist_callbacks members VLCLR leaves out (their parameters
    // are arrays): on_items_reset, on_items_added and on_items_updated.
    private const int OnItemsResetOffset = 0;
    private const int OnItemsAddedOffset = 8;
    private const int OnItemsUpdatedOffset = 32;

    // Engine thread only.
    private PlaylistCallbacks* _playlistCallbacks;
    private PlaylistListenerId* _playlistListener;
    // The sources the app gave, by playlist item id: the queue reports them
    // as given, not as VLC's URIs.
    private readonly Dictionary<ulong, string> _sources = [];
    private Dictionary<ulong, QueueEntry> _items = [];
    private long _queueVersion;

    private int _queueDirty;
    private PlaybackQueueState _queueState = PlaybackQueueState.Initial;

    /// <param name="Title">The media's title meta, or null: the shared state then names it by its file.</param>
    private readonly record struct QueueEntry(string Source, string? Title);

    public PlaybackQueueState QueueState => Volatile.Read(ref _queueState);

    public event EventHandler<PlaybackQueueState>? QueueStateChanged;

    public void Enqueue(IEnumerable<string> sources)
    {
        string[] queue = sources.Where(source => !string.IsNullOrWhiteSpace(source)).ToArray();
        if (queue.Length == 0)
            return;
        if (_core is null && Volatile.Read(ref _queueState).Items.Count == 0)
        {
            // Nothing to add to yet: the queue starts with these.
            OpenQueue(queue);
            return;
        }
        Post(() => WithPlaylist(core =>
        {
            InsertLocked(core, queue, (int)VlcPlaylist.Count(core.Playlist));
            MarkQueueDirty();
        }));
    }

    public void SelectAndPlay(string token) => Post(() => WithPlaylist(core =>
    {
        if (IndexOf(core, token) is not { } index) return;
        _started = false;
        _error = PlayerError.None;
        if (VlcPlaylist.GoTo(core.Playlist, index) == 0)
            VlcPlaylist.Start(core.Playlist);
    }));

    public void Move(string token, int destinationIndex) => Post(() => WithPlaylist(core =>
    {
        if (IndexOf(core, token) is not { } index) return;
        nuint count = VlcPlaylist.Count(core.Playlist);
        nuint target = (nuint)Math.Clamp(destinationIndex, 0, (int)count - 1);
        if (target != (nuint)index)
            VlcPlaylist.Move(core.Playlist, (nuint)index, 1, target);
    }));

    public void Remove(string token) => Post(() => WithPlaylist(core =>
    {
        if (IndexOf(core, token) is { } index)
            VlcPlaylist.Remove(core.Playlist, (nuint)index, 1);
    }));

    public void ClearQueue() => Post(() => WithPlaylist(core => VlcPlaylist.Clear(core.Playlist)));

    public void Previous() => Post(() => WithPlaylist(core =>
    {
        _started = false;
        _error = PlayerError.None;
        VlcPlaylist.Prev(core.Playlist);
    }));

    public void Next() => Post(() => WithPlaylist(core =>
    {
        _started = false;
        _error = PlayerError.None;
        VlcPlaylist.Next(core.Playlist);
    }));

    public void SetRepeatMode(QueueRepeatMode mode)
    {
        PlaylistPlaybackRepeat repeat = mode switch
        {
            QueueRepeatMode.CurrentItem => PlaylistPlaybackRepeat.Current,
            QueueRepeatMode.All => PlaylistPlaybackRepeat.All,
            QueueRepeatMode.None => PlaylistPlaybackRepeat.None,
            _ => (PlaylistPlaybackRepeat)uint.MaxValue,
        };
        if (repeat != (PlaylistPlaybackRepeat)uint.MaxValue)
            Post(() =>
            {
                _repeat = repeat;
                WithPlaylist(core => VlcPlaylist.SetPlaybackRepeat(core.Playlist, repeat));
            });
    }

    public void SetOrder(QueueOrder order) => Post(() =>
    {
        _order = order == QueueOrder.Random ? PlaylistPlaybackOrder.Random : PlaylistPlaybackOrder.Normal;
        WithPlaylist(core => VlcPlaylist.SetPlaybackOrder(core.Playlist, _order));
    });

    /// <summary>Inserts <paramref name="sources"/> at <paramref name="index"/>; the playlist is locked.</summary>
    private void InsertLocked(VlcCore core, IReadOnlyList<string> sources, int index)
    {
        foreach (string source in sources)
        {
            InputItem* media = NewItem(source);
            if (media == null)
                throw new InvalidOperationException($"VLC could not make a media of {source}.");
            try
            {
                int result = VLCCore.PlaylistInsert((nint)core.Playlist, index, (nint)media);
                if (result != 0)
                    throw new InvalidOperationException($"VLC could not queue {source} (error {result}).");
            }
            finally
            {
                InputItem.Release(media);
            }
            _sources[VlcPlaylistItem.GetId(VlcPlaylist.Get(core.Playlist, (nuint)index))] = source;
            index++;
        }
    }

    private static int? IndexOf(VlcCore core, string token)
    {
        if (!ulong.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id))
            return null;
        nint index = VlcPlaylist.IndexOfId(core.Playlist, id);
        return index >= 0 ? (int)index : null;
    }

    /// <summary>Reads the playlist and publishes it when it changed.</summary>
    private void PublishQueue()
    {
        if (_core is not { } core)
            return;
        List<QueueItem> items = [];
        Dictionary<ulong, QueueEntry> entries = [];
        int current;
        PlaylistPlaybackRepeat repeat;
        PlaylistPlaybackOrder order;
        core.Lock();
        try
        {
            nuint count = VlcPlaylist.Count(core.Playlist);
            current = (int)VlcPlaylist.GetCurrentIndex(core.Playlist);
            for (nuint index = 0; index < count; index++)
            {
                PlaylistItem* item = VlcPlaylist.Get(core.Playlist, index);
                ulong id = VlcPlaylistItem.GetId(item);
                InputItem* media = VlcPlaylistItem.GetMedia(item);
                string source = _sources.TryGetValue(id, out string? given) ? given : SourceOf(media);
                string? title = TakeString(InputItem.GetMeta(media, MetaType.Title));
                // The queue shows VLC's name: the title, else the file name.
                string name = TakeString(InputItem.GetTitleFbName(media)) ?? Path.GetFileName(source);
                entries[id] = new QueueEntry(source, title);
                items.Add(new QueueItem(id.ToString(CultureInfo.InvariantCulture), name, source, (int)index, (int)index == current));
            }
            repeat = VlcPlaylist.GetPlaybackRepeat(core.Playlist);
            order = VlcPlaylist.GetPlaybackOrder(core.Playlist);
        }
        finally { core.Unlock(); }

        foreach (ulong gone in _sources.Keys.Where(id => !entries.ContainsKey(id)).ToArray())
            _sources.Remove(gone);
        _items = entries;
        PlaybackQueueState previous = Volatile.Read(ref _queueState);
        PlaybackQueueState next = new(
            _generation,
            previous.Version,
            items.Count == 0 ? QueueLoadState.Empty : QueueLoadState.Ready,
            items,
            current,
            repeat switch
            {
                PlaylistPlaybackRepeat.Current => QueueRepeatMode.CurrentItem,
                PlaylistPlaybackRepeat.All => QueueRepeatMode.All,
                _ => QueueRepeatMode.None,
            },
            order == PlaylistPlaybackOrder.Random ? QueueOrder.Random : QueueOrder.Normal);
        if (next.Equals(previous))
            return;
        next = next with { Version = ++_queueVersion };
        Volatile.Write(ref _queueState, next);
        if (_events is { } context)
            context.Post(_ => QueueStateChanged?.Invoke(this, next), null);
        else
            QueueStateChanged?.Invoke(this, next);
        // The title follows the item that plays now.
        MarkDirty();
    }

    /// <summary>A media's source: its path for a file, else its URI.</summary>
    private static string SourceOf(InputItem* media)
    {
        byte* uri = InputItem.GetURI(media);
        if (uri == null)
            return string.Empty;
        try
        {
            byte* path = VlcUrl.VlcUri2path(uri);
            return TakeString(path) ?? Marshal.PtrToStringUTF8((nint)uri) ?? string.Empty;
        }
        finally
        {
            LibvlcFree(uri);
        }
    }

    /// <summary>A string VLC allocated, freed after reading; null for none.</summary>
    private static string? TakeString(byte* text)
    {
        if (text == null)
            return null;
        try { return Marshal.PtrToStringUTF8((nint)text); }
        finally { LibvlcFree(text); }
    }

    private PlaylistCallbacks* NewPlaylistCallbacks()
    {
        var callbacks = (PlaylistCallbacks*)NativeMemory.AllocZeroed((nuint)PlaylistCallbacks.SizeOf);
        byte* raw = (byte*)callbacks;
        *(delegate* unmanaged[Cdecl]<Playlist*, PlaylistItem**, nuint, void*, void>*)(raw + OnItemsResetOffset) = &OnItemsReset;
        *(delegate* unmanaged[Cdecl]<Playlist*, nuint, PlaylistItem**, nuint, void*, void>*)(raw + OnItemsAddedOffset) = &OnItemsAdded;
        *(delegate* unmanaged[Cdecl]<Playlist*, nuint, PlaylistItem**, nuint, void*, void>*)(raw + OnItemsUpdatedOffset) = &OnItemsUpdated;
        callbacks->OnItemsMoved = &OnItemsMoved;
        callbacks->OnItemsRemoved = &OnItemsRemoved;
        callbacks->OnPlaybackRepeatChanged = &OnPlaybackRepeatChanged;
        callbacks->OnPlaybackOrderChanged = &OnPlaybackOrderChanged;
        callbacks->OnCurrentIndexChanged = &OnCurrentIndexChanged;
        return callbacks;
    }

    private void MarkQueueDirty()
    {
        Interlocked.Exchange(ref _queueDirty, 1);
        try { _wake.Set(); }
        catch (ObjectDisposedException) { }
    }

    private static void MarkQueue(void* data)
    {
        if (GCHandle.FromIntPtr((nint)data).Target is Vlc4Engine engine)
            engine.MarkQueueDirty();
    }

    // VLC calls these with the playlist locked: they only mark the queue.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnItemsReset(Playlist* playlist, PlaylistItem** items, nuint count, void* data) => MarkQueue(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnItemsAdded(Playlist* playlist, nuint index, PlaylistItem** items, nuint count, void* data) => MarkQueue(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnItemsUpdated(Playlist* playlist, nuint index, PlaylistItem** items, nuint count, void* data) => MarkQueue(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnItemsMoved(Playlist* playlist, nuint index, nuint count, nuint target, void* data) => MarkQueue(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnItemsRemoved(Playlist* playlist, nuint index, nuint count, void* data) => MarkQueue(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPlaybackRepeatChanged(Playlist* playlist, PlaylistPlaybackRepeat repeat, void* data) => MarkQueue(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPlaybackOrderChanged(Playlist* playlist, PlaylistPlaybackOrder order, void* data) => MarkQueue(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCurrentIndexChanged(Playlist* playlist, nint index, void* data) => MarkQueue(data);
}
