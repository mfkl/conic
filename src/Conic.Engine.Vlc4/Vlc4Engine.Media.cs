using System.Globalization;
using System.Runtime.InteropServices;
using Player.Application;
using VLCLR.Native.Interop;

namespace Conic.Engine.Vlc4;

// Tracks, titles, chapters, programs and delays of the media that plays,
// read with the rest of the state; Next Frame, chapter steps and snapshots.
public sealed unsafe partial class Vlc4Engine : IMediaCapabilitiesTransport, IPlaybackNavigationTransport, IVideoSnapshotTransport
{
    private const string DisabledTrack = "disabled";
    private MediaCapabilitiesState _capabilities = MediaCapabilitiesState.Initial;
    // Engine thread only.
    private ulong _capabilitiesItem;
    private long _mediaGeneration;

    public MediaCapabilitiesState MediaCapabilities => Volatile.Read(ref _capabilities);

    public event EventHandler<MediaCapabilitiesState>? MediaCapabilitiesChanged;

    public void SelectTrack(MediaTrackKind kind, string id) => Post(() => WithPlaylist(core =>
    {
        EsFormatCategory category = Category(kind);
        for (nuint index = 0, count = VlcPlayer.GetTrackCount(core.Player, category); index < count; index++)
        {
            PlayerTrack* track = VlcPlayer.GetTrackAt(core.Player, category, index);
            if (id == DisabledTrack)
            {
                if (track->Selected != 0) VlcPlayer.UnselectEsId(core.Player, track->EsId);
            }
            else if (TrackId(track) == id)
            {
                VlcPlayer.SelectEsId(core.Player, track->EsId, PlayerSelectPolicy.Exclusive);
                return;
            }
        }
    }));

    public void SelectTitle(string id) => SelectIndex(id, (core, index) => VlcPlayer.SelectTitleIdx(core.Player, index));

    public void SelectChapter(string id) => SelectIndex(id, (core, index) => VlcPlayer.SelectChapterIdx(core.Player, index));

    public void SelectProgram(string id)
    {
        if (int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out int group))
            Post(() => WithPlaylist(core => VlcPlayer.SelectProgram(core.Player, group)));
    }

    public void SetDelayMilliseconds(MediaTrackKind kind, int milliseconds)
    {
        long delay = MediaDelayPolicy.Clamp(milliseconds) * 1000L;
        Post(() => WithPlaylist(core => VlcPlayer.SetCategoryDelay(core.Player, Category(kind), delay, PlayerWhence.Absolute)));
    }

    public void ResetDelay(MediaTrackKind kind) => SetDelayMilliseconds(kind, 0);

    public ExternalTrackAttachmentState AttachExternalTrack(MediaTrackKind kind, string path)
    {
        if (!File.Exists(path))
            return new(false, false, false, "That file could not be found.");
        Post(() => WithPlaylist(core =>
        {
            nint uri = Marshal.StringToCoTaskMemUTF8(new Uri(path).AbsoluteUri);
            try { VlcPlayer.AddAssociatedMedia(core.Player, Category(kind), (byte*)uri, 1, 1, 0); }
            finally { Marshal.FreeCoTaskMem(uri); }
        }));
        return new(true, false, false);
    }

    public void NextFrame() => Post(() => WithPlaylist(core => VlcPlayer.NextVideoFrame(core.Player)));

    public void NextChapter() => Post(() => WithPlaylist(core => VlcPlayer.SelectNextChapter(core.Player)));

    public void PreviousChapter() => Post(() => WithPlaylist(core => VlcPlayer.SelectPrevChapter(core.Player)));

    // VLC writes the file where the core's snapshot options say.
    public bool RequestSnapshot()
    {
        if (State.Status is not (Player.Contracts.PlaybackStatus.Playing or Player.Contracts.PlaybackStatus.Paused))
            return false;
        Post(() => WithPlaylist(core => VlcPlayerVout.Snapshot(core.Player)));
        return true;
    }

    // With the player locked, from Publish.
    private void ReadCapabilities(VlcCore core, ulong item, bool playing)
    {
        if (item != _capabilitiesItem)
        {
            _capabilitiesItem = item;
            _mediaGeneration++;
        }
        MediaCapabilitiesState next;
        if (!playing)
        {
            next = MediaCapabilitiesState.Initial with { QueueGeneration = _generation, MediaGeneration = _mediaGeneration, Status = item == 0 ? MediaCapabilityLoadState.Unavailable : MediaCapabilityLoadState.Loading };
        }
        else
        {
            MediaTrack[] audio = Tracks(core, EsFormatCategory.AudioEs), subtitles = Tracks(core, EsFormatCategory.SpuEs);
            (MediaTitle[] titles, MediaChapter[] chapters) = TitlesAndChapters(core);
            MediaDelays delays = new(
                (int)(VlcPlayer.GetCategoryDelay(core.Player, EsFormatCategory.AudioEs) / 1000),
                (int)(VlcPlayer.GetCategoryDelay(core.Player, EsFormatCategory.SpuEs) / 1000));
            bool empty = audio.Length <= 1 && subtitles.Length <= 1 && titles.Length == 0 && chapters.Length == 0;
            next = new MediaCapabilitiesState(_generation, _mediaGeneration, empty ? MediaCapabilityLoadState.Empty : MediaCapabilityLoadState.Ready,
                audio, subtitles, titles, chapters, delays) { Programs = Programs(core) };
        }
        if (next.Equals(_capabilities))
            return;
        Volatile.Write(ref _capabilities, next);
        if (_events is { } context)
            context.Post(_ => MediaCapabilitiesChanged?.Invoke(this, next), null);
        else
            MediaCapabilitiesChanged?.Invoke(this, next);
    }

    // VLC's Disable choice first, then the tracks.
    private static MediaTrack[] Tracks(VlcCore core, EsFormatCategory category)
    {
        nuint count = VlcPlayer.GetTrackCount(core.Player, category);
        List<MediaTrack> tracks = [];
        bool any = false;
        for (nuint index = 0; index < count; index++)
        {
            PlayerTrack* track = VlcPlayer.GetTrackAt(core.Player, category, index);
            any |= track->Selected != 0;
            string name = Marshal.PtrToStringUTF8((nint)track->Name) is { Length: > 0 } text ? text : $"Track {index + 1}";
            tracks.Add(new MediaTrack(TrackId(track), name, false, track->Selected != 0));
        }
        return [new MediaTrack(DisabledTrack, "Disable", true, !any), .. tracks];
    }

    private static (MediaTitle[], MediaChapter[]) TitlesAndChapters(VlcCore core)
    {
        PlayerTitleList* list = VlcPlayer.GetTitleList(core.Player);
        if (list == null)
            return ([], []);
        nint selectedTitle = VlcPlayer.GetSelectedTitleIdx(core.Player);
        nuint count = VlcPlayerTitleList.GetCount(list);
        // A single title is the media itself: no choice to offer.
        MediaTitle[] titles = count <= 1 ? [] : new MediaTitle[(int)count];
        for (nuint index = 0; index < count && count > 1; index++)
        {
            PlayerTitle* title = VlcPlayerTitleList.GetAt(list, index);
            titles[(int)index] = new MediaTitle(Id(index), Label(title->Name, "Title", index), (nint)index == selectedTitle);
        }
        if (selectedTitle < 0 || (nuint)selectedTitle >= count)
            return (titles, []);
        PlayerTitle* current = VlcPlayerTitleList.GetAt(list, (nuint)selectedTitle);
        nint selectedChapter = VlcPlayer.GetSelectedChapterIdx(core.Player);
        MediaChapter[] chapters = new MediaChapter[(int)current->ChapterCount];
        for (nuint index = 0; index < current->ChapterCount; index++)
            chapters[(int)index] = new MediaChapter(Id(index), Label(current->Chapters[index].Name, "Chapter", index), (nint)index == selectedChapter);
        return (titles, chapters);
    }

    // Only a stream with several programs offers a choice.
    private static MediaProgram[] Programs(VlcCore core)
    {
        nuint count = VlcPlayer.GetProgramCount(core.Player);
        if (count <= 1)
            return [];
        MediaProgram[] programs = new MediaProgram[(int)count];
        for (nuint index = 0; index < count; index++)
        {
            PlayerProgram* program = VlcPlayer.GetProgramAt(core.Player, index);
            string name = Marshal.PtrToStringUTF8((nint)program->Name) is { Length: > 0 } text ? text : $"Program {program->GroupId}";
            programs[(int)index] = new MediaProgram(program->GroupId.ToString(CultureInfo.InvariantCulture), name, program->Selected != 0);
        }
        return programs;
    }

    private void SelectIndex(string id, Action<VlcCore, nuint> select)
    {
        if (nuint.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out nuint index))
            Post(() => WithPlaylist(core => select(core, index)));
    }

    private static string TrackId(PlayerTrack* track) => Marshal.PtrToStringUTF8((nint)VlcEsId.GetStrId(track->EsId)) ?? string.Empty;

    private static string Id(nuint index) => index.ToString(CultureInfo.InvariantCulture);

    private static string Label(byte* name, string kind, nuint index) =>
        Marshal.PtrToStringUTF8((nint)name)?.Trim() is { Length: > 0 } text ? text : $"{kind} {index + 1}";

    private static EsFormatCategory Category(MediaTrackKind kind) => kind == MediaTrackKind.Audio ? EsFormatCategory.AudioEs : EsFormatCategory.SpuEs;
}
