using Player.Application;
using Player.Contracts;
using Xunit;

namespace Conic.Engine.Vlc4.Tests;

// The test clip's two audio tracks, subtitle and two chapters, and changing them.
public sealed class MediaCapabilitiesTests
{
    private static readonly string[] Headless = ["--vout=dummy", "--aout=adummy", "--no-video-title-show", "--no-auto-preparse"];

    [SkippableFact]
    public void ReadsAndChangesTracksChaptersAndDelays()
    {
        string media = PlaybackTests.RequirePrerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.Open(media);
        Wait(engine, state => state.AudioTracks.Count == 3 && state.SubtitleTracks.Count == 2 && state.Chapters.Count == 2);

        MediaCapabilitiesState ready = engine.MediaCapabilities;
        Assert.True(ready.Status == MediaCapabilityLoadState.Ready, Describe(ready));
        Assert.True(ready.AudioTracks[0].IsDisabled);
        Assert.True(ready.Chapters.Select(chapter => chapter.Label).SequenceEqual(["Start", "Middle"]), Describe(ready));
        Assert.True(ready.Chapters[0].IsSelected);

        MediaTrack french = ready.AudioTracks[2];
        engine.SelectTrack(MediaTrackKind.Audio, french.Id);
        Wait(engine, state => state.AudioTracks.Single(track => track.Id == french.Id).IsSelected);

        engine.SelectTrack(MediaTrackKind.Subtitle, "disabled");
        Wait(engine, state => state.SubtitleTracks[0].IsSelected);

        engine.SetDelayMilliseconds(MediaTrackKind.Audio, 300);
        Wait(engine, state => state.Delays.AudioMilliseconds == 300);

        engine.NextChapter();
        Wait(engine, state => state.Chapters[1].IsSelected);
    }

    [SkippableFact]
    public void ReadsTheStreamsInformation()
    {
        string media = PlaybackTests.RequirePrerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.Open(media);
        Wait(engine, state => state.Status == MediaCapabilityLoadState.Ready);

        engine.RefreshMediaInformation();
        Until(() => engine.MediaInformation.Status == MediaInformationLoadState.Ready, () => engine.MediaInformation.Summary);
        MediaInformationState information = engine.MediaInformation;
        Assert.Equal("engine-smoke.mkv", information.Name);
        Assert.Equal(4, information.Streams.Count);
        Assert.Contains(information.Streams, stream => stream.Fields.TryGetValue("Codec", out string? codec) && codec.Contains("H264", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact]
    public void ChangesAspectRatioAndZoom()
    {
        string media = PlaybackTests.RequirePrerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.Open(media);
        Until(() => engine.VideoAdjustments.Available, () => "no video output");
        Assert.Equal("fit", engine.VideoAdjustments.Zoom);

        engine.SetVideoAdjustment(engine.VideoAdjustments, "aspect-ratio", "4:3");
        Until(() => engine.VideoAdjustments.Aspect == "4:3", () => engine.VideoAdjustments.ToString());
        engine.SetVideoAdjustment(engine.VideoAdjustments, "zoom", "2");
        Until(() => engine.VideoAdjustments.Zoom == "2", () => engine.VideoAdjustments.ToString());
        engine.SetVideoAdjustment(engine.VideoAdjustments, "zoom", "fit");
        Until(() => engine.VideoAdjustments.Zoom == "fit", () => engine.VideoAdjustments.ToString());
    }

    private static void Until(Func<bool> condition, Func<string> describe)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Not reached; last: {describe()}");
            System.Threading.Thread.Sleep(50);
        }
    }

    private static void Wait(Vlc4Engine engine, Func<MediaCapabilitiesState, bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition(engine.MediaCapabilities))
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Not reached; last state: {Describe(engine.MediaCapabilities)}, engine: {engine.State.Status}");
            System.Threading.Thread.Sleep(50);
        }
    }

    private static string Describe(MediaCapabilitiesState state) =>
        $"{state.Status} audio=[{string.Join(", ", state.AudioTracks.Select(t => $"{t.Id}:{t.Label}{(t.IsSelected ? "*" : "")}"))}] " +
        $"subtitles=[{string.Join(", ", state.SubtitleTracks.Select(t => $"{t.Id}:{t.Label}{(t.IsSelected ? "*" : "")}"))}] " +
        $"chapters=[{string.Join(", ", state.Chapters.Select(c => $"{c.Label}{(c.IsSelected ? "*" : "")}"))}] delays={state.Delays}";
}
