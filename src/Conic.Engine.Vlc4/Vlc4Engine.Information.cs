using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Player.Application;
using VLCLR.Native.Interop;

namespace Conic.Engine.Vlc4;

// Media Information: the playing item's metadata and its streams' codec
// details, from VLC's info categories.
public sealed unsafe partial class Vlc4Engine : IMediaInformationTransport
{
    // Internal ones VLC also keeps as metadata.
    private static readonly MetaType[] HiddenMeta = [MetaType.NowPlaying, MetaType.ESNowPlaying, MetaType.ArtworkURL, MetaType.TrackID];
    private MediaInformationState _information = MediaInformationState.Unavailable;

    public MediaInformationState MediaInformation => Volatile.Read(ref _information);

    public event EventHandler<MediaInformationState>? MediaInformationChanged;

    public void RefreshMediaInformation() => Post(() =>
    {
        MediaInformationState next = MediaInformationState.Unavailable with { QueueGeneration = _generation };
        WithPlaylist(core =>
        {
            InputItem* item = VlcPlayer.GetCurrentMedia(core.Player);
            if (item != null) next = Read(item);
        });
        Volatile.Write(ref _information, next);
        if (_events is { } context)
            context.Post(_ => MediaInformationChanged?.Invoke(this, next), null);
        else
            MediaInformationChanged?.Invoke(this, next);
    });

    private MediaInformationState Read(InputItem* item)
    {
        Dictionary<string, string> metadata = [];
        List<MediaCodecStream> streams = [];
        string name;
        VlcThreads.VlcMutexLock(item->Lock);
        try
        {
            name = Marshal.PtrToStringUTF8((nint)item->Name) ?? string.Empty;
            foreach (MetaType type in Enum.GetValues<MetaType>().Except(HiddenMeta))
            {
                if (Marshal.PtrToStringUTF8((nint)InputItem.GetMetaLocked(item, type)) is { Length: > 0 } value)
                    metadata[Regex.Replace(type.ToString(), "(?<=[a-z])(?=[A-Z])", " ")] = value;
            }
            // Categories and their infos are intrusive lists: the node is inside each entry.
            for (List* node = item->Categories.Next; node != &item->Categories; node = node->Next)
            {
                InfoCategory* category = (InfoCategory*)((byte*)node - InfoCategory.Offsets.Node);
                string title = Marshal.PtrToStringUTF8((nint)category->Name) ?? string.Empty;
                // VLC 4 names them "Stream 'video/0'".
                Match stream = Regex.Match(title, @"/(\d+)'$");
                if (!stream.Success) continue;
                Dictionary<string, string> fields = [];
                for (List* entry = category->Infos.Next; entry != &category->Infos; entry = entry->Next)
                {
                    Info* info = (Info*)((byte*)entry - Info.Offsets.Node);
                    fields[Marshal.PtrToStringUTF8((nint)info->Name) ?? string.Empty] = Marshal.PtrToStringUTF8((nint)info->Value) ?? string.Empty;
                }
                streams.Add(new MediaCodecStream(int.Parse(stream.Groups[1].Value, CultureInfo.InvariantCulture), fields));
            }
        }
        finally { VlcThreads.VlcMutexUnlock(item->Lock); }
        streams.Sort((a, b) => a.Index.CompareTo(b.Index));
        MediaInformationLoadState status = metadata.Count == 0 && streams.Count == 0 ? MediaInformationLoadState.Empty : MediaInformationLoadState.Ready;
        return new(_generation, _mediaGeneration, status, name, new ReadOnlyDictionary<string, string>(metadata), null, streams.AsReadOnly());
    }
}
