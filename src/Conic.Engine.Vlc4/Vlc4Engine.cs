using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Player.Application;
using Player.Contracts;
using Player.Domain;
using VLCLR.Native;
using VLCLR.Native.Interop;
using NativePlayer = VLCLR.Native.Interop.Player;
using Thread = System.Threading.Thread;

namespace Conic.Engine.Vlc4;

/// <summary>
/// <see cref="IMediaEngine"/> over VLC 4's main playlist and its player.
/// One engine thread owns the core: every call is queued to it, so the
/// caller (the UI thread) never waits on VLC, and VLC's listeners only mark
/// the state as changed for that thread to read and publish.
/// </summary>
public sealed unsafe partial class Vlc4Engine : IMediaEngine, IPlayerTransport, IQueueTransport
{
    private const string OpenFailed = "VLC could not play this media.";
    private static readonly TimeSpan IdlePublish = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(10);

    private readonly MediaEngineStateStore _states = new();
    private readonly ConcurrentQueue<Action> _requests = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly IReadOnlyList<string> _baseArguments;
    private readonly Thread _thread;
    // The caller's context (the UI thread's) when it has one: queue events go there.
    private readonly SynchronizationContext? _events = SynchronizationContext.Current;
    private GCHandle _self;
    private IReadOnlyList<string> _openArguments = [];
    private int _dirty;
    private int _disposed;
    private volatile bool _stopping;

    // Engine thread only.
    private VlcCore? _core;
    private PlayerCbs* _playerCallbacks;
    private PlayerAoutCbs* _aoutCallbacks;
    private PlayerListenerId* _playerListener;
    private PlayerAoutListenerId* _aoutListener;
    private long _generation;
    // Each new core starts with them.
    private PlaylistPlaybackRepeat _repeat = PlaylistPlaybackRepeat.None;
    private PlaylistPlaybackOrder _order = PlaylistPlaybackOrder.Normal;
    // Until the player has started the open, its Stopped state means "not
    // yet", not "stopped".
    private bool _started;
    // The error VLC reported for this open. VLC clears its own once the
    // failed media is gone, before this thread may read it. Written with
    // the player locked (by VLC's callback, or here under the lock).
    private PlayerError _error;

    /// <param name="arguments">VLC options every core starts with, such as
    /// <c>--vout=dummy</c> for a core without video.</param>
    public Vlc4Engine(IReadOnlyList<string>? arguments = null)
    {
        if (!Vlc4Runtime.IsInitialized)
            throw new InvalidOperationException("Vlc4Runtime.Initialize must run before an engine starts.");
        _baseArguments = arguments?.ToArray() ?? [];
        _self = GCHandle.Alloc(this);
        _thread = new Thread(Run) { IsBackground = true, Name = "Conic VLC engine" };
        _thread.Start();
    }

    public MediaEngineState State => _states.State;

    public event EventHandler<MediaEngineState>? StateChanged
    {
        add => _states.Changed += value;
        remove => _states.Changed -= value;
    }

    /// <summary>
    /// The settings' VLC options for the cores later opens start
    /// (<see cref="PlayerEngineOptions"/>). An open replaces the core when
    /// its options differ from the running one's, and keeps it otherwise.
    /// </summary>
    public IReadOnlyList<string> OpenArguments
    {
        get => Volatile.Read(ref _openArguments);
        set => Volatile.Write(ref _openArguments, (value ?? []).ToArray());
    }

    /// <summary>
    /// The window the video is drawn into (an HWND on Windows), or 0 for
    /// none. Later opens give it to VLC's drawable window module, which
    /// renders into it and follows its size.
    /// </summary>
    public nint VideoWindow { get; set; }

    public void Open(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        OpenQueue([source]);
    }

    /// <summary>Replaces the queue with <paramref name="sources"/> and plays the first.</summary>
    public void OpenQueue(IReadOnlyList<string> sources)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        string[] queue = sources.Where(source => !string.IsNullOrWhiteSpace(source)).ToArray();
        if (queue.Length == 0)
            return;
        long generation = _states.BeginOpen(queue[0]);
        string[] video = VideoWindow != 0 && OperatingSystem.IsWindows()
            ? [$"--drawable-hwnd={VideoWindow.ToString(System.Globalization.CultureInfo.InvariantCulture)}"]
            : [];
        string[] arguments = [.. _baseArguments, .. video, .. OpenArguments];
        Post(() => OpenOnEngine(queue, generation, arguments));
    }

    public void TogglePause() => Post(() => WithPlaylist(core =>
    {
        switch (VlcPlayer.GetState(core.Player))
        {
            case PlayerState.Started or PlayerState.Playing:
                VlcPlaylist.Pause(core.Playlist);
                break;
            case PlayerState.Paused:
                VlcPlaylist.Resume(core.Playlist);
                break;
            default:
                // Play again after the end or a stop, from the item VLC's
                // playlist is on.
                if (VlcPlaylist.GetCurrentIndex(core.Playlist) < 0 && VlcPlaylist.Count(core.Playlist) > 0)
                    VlcPlaylist.GoTo(core.Playlist, 0);
                _started = false;
                _error = PlayerError.None;
                VlcPlaylist.Start(core.Playlist);
                break;
        }
    }));

    public void Stop() => Post(() =>
    {
        WithPlaylist(core => VlcPlaylist.Stop(core.Playlist));
        _started = true;
        _states.Stop(_generation);
    });

    public void Seek(double normalizedPosition)
    {
        if (!double.IsFinite(normalizedPosition)) return;
        double position = Math.Clamp(normalizedPosition, 0, 1);
        Post(() => WithPlaylist(core => VlcPlayer.SeekByPos(core.Player, position, PlayerSeekSpeed.Precise, PlayerWhence.Absolute)));
    }

    public void Skip(TimeSpan offset) => Post(() => WithPlaylist(core =>
        VlcPlayer.SeekByTime(core.Player, offset.Ticks / TimeSpan.TicksPerMicrosecond, PlayerSeekSpeed.Precise, PlayerWhence.Relative)));

    /// <param name="normalizedVolume">1 is 100 %; VLC 4 goes up to 2.</param>
    public void SetVolume(double normalizedVolume)
    {
        if (!double.IsFinite(normalizedVolume)) return;
        float volume = (float)Math.Clamp(normalizedVolume, 0, 2);
        // The player has its audio output from the start, so this needs no media.
        Post(() => { if (_core is { } core) VlcPlayerAout.SetVolume(core.Player, volume); });
    }

    public void SetMuted(bool muted) => Post(() => { if (_core is { } core) VlcPlayerAout.Mute(core.Player, muted ? (byte)1 : (byte)0); });

    public void SetPlaybackRate(double playbackRate)
    {
        if (!double.IsFinite(playbackRate) || playbackRate <= 0) return;
        float rate = (float)playbackRate;
        Post(() => WithPlaylist(core => VlcPlayer.ChangeRate(core.Player, rate)));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _stopping = true;
        _wake.Set();
        if (Thread.CurrentThread != _thread && !_thread.Join(ShutdownTimeout))
            return; // VLC hangs: leave the handle, which a callback may still use.
        _self.Free();
        _wake.Dispose();
    }

    private void Post(Action request)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        _requests.Enqueue(request);
        _wake.Set();
    }

    private void Run()
    {
        while (true)
        {
            _wake.WaitOne(IdlePublish);
            while (_requests.TryDequeue(out Action? request))
            {
                try { request(); }
                catch (Exception exception) { _states.Fault(_generation, exception.Message); }
            }
            if (_stopping)
                break;
            // Listeners mark changes; while media plays its time moves anyway.
            if (Interlocked.Exchange(ref _queueDirty, 0) != 0)
                PublishQueue();
            if (Interlocked.Exchange(ref _dirty, 0) != 0 || _core is not null)
                Publish();
        }
        CloseCore();
    }

    private void OpenOnEngine(IReadOnlyList<string> sources, long generation, IReadOnlyList<string> arguments)
    {
        try
        {
            if (_core is null || !_core.Arguments.SequenceEqual(arguments, StringComparer.Ordinal))
            {
                CloseCore();
                StartCore(arguments);
            }
            VlcCore core = _core!;
            core.Lock();
            try
            {
                VlcPlaylist.Clear(core.Playlist);
                _sources.Clear();
                InsertLocked(core, sources, 0);
                _generation = generation;
                _started = false;
                _error = PlayerError.None;
                if (VlcPlaylist.GoTo(core.Playlist, 0) != 0 || VlcPlaylist.Start(core.Playlist) != 0)
                    throw new InvalidOperationException(OpenFailed);
            }
            finally
            {
                core.Unlock();
            }
            MarkDirty();
            MarkQueueDirty();
        }
        catch (Exception exception)
        {
            _states.Fault(generation, exception.Message);
        }
    }

    private void StartCore(IReadOnlyList<string> arguments)
    {
        VlcCore core = VlcCore.Start(arguments);
        try
        {
            _playerCallbacks = (PlayerCbs*)NativeMemory.AllocZeroed((nuint)PlayerCbs.SizeOf);
            _playerCallbacks->OnCurrentMediaChanged = &OnCurrentMediaChanged;
            _playerCallbacks->OnStateChanged = &OnStateChanged;
            _playerCallbacks->OnErrorChanged = &OnErrorChanged;
            _playerCallbacks->OnRateChanged = &OnRateChanged;
            _playerCallbacks->OnCapabilitiesChanged = &OnCapabilitiesChanged;
            _playerCallbacks->OnPositionChanged = &OnPositionChanged;
            _playerCallbacks->OnLengthChanged = &OnLengthChanged;
            _aoutCallbacks = (PlayerAoutCbs*)NativeMemory.AllocZeroed((nuint)PlayerAoutCbs.SizeOf);
            _aoutCallbacks->OnVolumeChanged = &OnVolumeChanged;
            _aoutCallbacks->OnMuteChanged = &OnMuteChanged;
            _playlistCallbacks = NewPlaylistCallbacks();

            void* data = (void*)GCHandle.ToIntPtr(_self);
            core.Lock();
            try
            {
                _playerListener = VlcPlayer.AddListener(core.Player, _playerCallbacks, data);
                _playlistListener = VlcPlaylist.AddListener(core.Playlist, _playlistCallbacks, data, 0);
                VlcPlaylist.SetPlaybackRepeat(core.Playlist, _repeat);
                VlcPlaylist.SetPlaybackOrder(core.Playlist, _order);
            }
            finally { core.Unlock(); }
            // The audio output's functions need no player lock.
            _aoutListener = VlcPlayerAout.AddListener(core.Player, _aoutCallbacks, data);
            if (_playerListener == null || _aoutListener == null || _playlistListener == null)
                throw new InvalidOperationException("VLC could not register Conic's player listeners.");
            _core = core;
            ResetLive();
        }
        catch
        {
            RemoveListeners(core);
            core.Dispose();
            throw;
        }
    }

    private void CloseCore()
    {
        VlcCore? core = _core;
        if (core is null)
            return;
        _core = null;
        core.Lock();
        try { VlcPlaylist.Stop(core.Playlist); }
        finally { core.Unlock(); }
        RemoveListeners(core);
        core.Dispose();
    }

    private void RemoveListeners(VlcCore core)
    {
        if (_playerListener != null)
        {
            core.Lock();
            try { VlcPlayer.RemoveListener(core.Player, _playerListener); }
            finally { core.Unlock(); }
            _playerListener = null;
        }
        if (_playlistListener != null)
        {
            core.Lock();
            try { VlcPlaylist.RemoveListener(core.Playlist, _playlistListener); }
            finally { core.Unlock(); }
            _playlistListener = null;
        }
        if (_aoutListener != null)
        {
            VlcPlayerAout.RemoveListener(core.Player, _aoutListener);
            _aoutListener = null;
        }
        NativeMemory.Free(_playerCallbacks);
        NativeMemory.Free(_aoutCallbacks);
        NativeMemory.Free(_playlistCallbacks);
        _playerCallbacks = null;
        _aoutCallbacks = null;
        _playlistCallbacks = null;
    }

    private void WithPlaylist(Action<VlcCore> action)
    {
        if (_core is not { } core)
            return;
        core.Lock();
        try { action(core); }
        finally { core.Unlock(); }
    }

    /// <summary>Reads the player and publishes what it shows for the open it plays.</summary>
    private void Publish()
    {
        if (_core is not { } core || _generation == 0)
            return;
        PlayerState state;
        PlayerError error;
        long time, length;
        double position;
        int capabilities;
        float rate;
        ulong currentId;
        bool video;
        core.Lock();
        try
        {
            state = VlcPlayer.GetState(core.Player);
            error = VlcPlayer.GetError(core.Player) is var reported and not PlayerError.None ? reported : _error;
            time = VlcPlayer.GetTime(core.Player);
            length = VlcPlayer.GetLength(core.Player);
            position = VlcPlayer.GetPosition(core.Player);
            capabilities = VlcPlayer.GetCapabilities(core.Player);
            rate = VlcPlayer.GetRate(core.Player);
            nint playing = VlcPlaylist.GetCurrentIndex(core.Playlist);
            currentId = playing >= 0 && (nuint)playing < VlcPlaylist.Count(core.Playlist)
                ? VlcPlaylistItem.GetId(VlcPlaylist.Get(core.Playlist, (nuint)playing))
                : 0;
            bool active = state is PlayerState.Playing or PlayerState.Paused;
            ReadCapabilities(core, currentId, active);
            video = active && VlcPlayer.GetTrackCount(core.Player, EsFormatCategory.VideoEs) > 0;
        }
        finally { core.Unlock(); }
        ReadVideoAdjustments(core, video);
        float volume = VlcPlayerAout.GetVolume(core.Player);
        int muted = VlcPlayerAout.IsMuted(core.Player);

        if (state is PlayerState.Started or PlayerState.Playing or PlayerState.Paused)
            _started = true;
        PlaybackStatus status = MapStatus(state, error, _started);
        MediaEngineState current = _states.State;
        // VLC_TICK_INVALID (0) is an unknown time; a tick is a microsecond.
        _states.Update(
            _generation,
            status,
            position >= 0 ? position : 0,
            TimeSpan.FromMicroseconds(Math.Max(time, 0)),
            TimeSpan.FromMicroseconds(Math.Max(length, 0)),
            volume >= 0 ? volume : current.Volume,
            status is PlaybackStatus.Playing or PlaybackStatus.Paused && (capabilities & VlcPlayer.PlayerCapSeek) != 0,
            status == PlaybackStatus.Faulted ? OpenFailed : null,
            muted >= 0 ? muted == 1 : current.IsMuted,
            rate > 0 ? rate : current.PlaybackRate,
            // The queue moves on within an open: the item VLC plays now.
            title: _items.TryGetValue(currentId, out QueueEntry entry) ? entry.Title : null,
            source: _items.TryGetValue(currentId, out entry) ? entry.Source : null);
    }

    internal static PlaybackStatus MapStatus(PlayerState state, PlayerError error, bool started) =>
        error != PlayerError.None ? PlaybackStatus.Faulted : state switch
        {
            PlayerState.Playing => PlaybackStatus.Playing,
            PlayerState.Paused => PlaybackStatus.Paused,
            PlayerState.Started => PlaybackStatus.Opening,
            _ => started ? PlaybackStatus.Stopped : PlaybackStatus.Opening,
        };

    /// <summary>A media for <paramref name="source"/>: a path becomes the file URI VLC itself makes of it.</summary>
    private static InputItem* NewItem(string source)
    {
        byte* uri;
        bool vlcOwned = false;
        if (Path.IsPathFullyQualified(source))
        {
            nint path = Marshal.StringToCoTaskMemUTF8(source);
            try { uri = VlcUrl.VlcPath2uri((byte*)path, null); }
            finally { Marshal.FreeCoTaskMem(path); }
            if (uri == null)
                return null;
            vlcOwned = true;
        }
        else
        {
            uri = (byte*)Marshal.StringToCoTaskMemUTF8(source);
        }
        try
        {
            return InputItem.NewExt(uri, null, VlcInputItem.InputDurationUnset, InputItemType.Unknown, InputItemNetType.NetUnknown);
        }
        finally
        {
            if (vlcOwned) LibvlcFree(uri);
            else Marshal.FreeCoTaskMem((nint)uri);
        }
    }

    /// <summary>Frees what VLC allocated (vlc_path2uri's string), with VLC's C runtime.</summary>
    private static void LibvlcFree(void* pointer) =>
        ((delegate* unmanaged[Cdecl]<void*, void>)NativeLibrary.GetExport(Vlc4Runtime.PublicLibrary, "libvlc_free"))(pointer);

    private void MarkDirty()
    {
        Interlocked.Exchange(ref _dirty, 1);
        try { _wake.Set(); }
        catch (ObjectDisposedException) { }
    }

    private static void Mark(void* data)
    {
        if (GCHandle.FromIntPtr((nint)data).Target is Vlc4Engine engine)
            engine.MarkDirty();
    }

    // VLC calls these with the player locked: they only mark the state.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCurrentMediaChanged(NativePlayer* player, InputItem* media, void* data) => Mark(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnStateChanged(NativePlayer* player, PlayerState state, void* data) => Mark(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnErrorChanged(NativePlayer* player, PlayerError error, void* data)
    {
        if (error != PlayerError.None && GCHandle.FromIntPtr((nint)data).Target is Vlc4Engine engine)
            engine._error = error;
        Mark(data);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRateChanged(NativePlayer* player, float rate, void* data) => Mark(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCapabilitiesChanged(NativePlayer* player, int oldCapabilities, int newCapabilities, void* data) => Mark(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPositionChanged(NativePlayer* player, long time, double position, void* data) => Mark(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnLengthChanged(NativePlayer* player, long length, void* data) => Mark(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnVolumeChanged(AudioOutput* aout, float volume, void* data) => Mark(data);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMuteChanged(AudioOutput* aout, byte muted, void* data) => Mark(data);
}
