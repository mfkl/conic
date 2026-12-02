using Player.Contracts;
using Xunit;
using Xunit.Abstractions;

namespace Conic.Engine.Vlc4.Tests;

/// <summary>
/// The engine playing a real clip in VLC 4, without video or sound windows.
/// Needs the runtime (eng/get-vlc.ps1), the control plugin
/// (eng/publish-control.ps1) and the clip (eng/make-test-media.ps1, or
/// CONIC_TEST_MEDIA); skipped without them.
/// </summary>
public sealed class PlaybackTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    // VLC preparses in vlc-preparser.exe, which it looks for beside the main
    // executable: the test host here, beside Conic.exe in the app.
    private static readonly string[] Headless = ["--vout=dummy", "--aout=adummy", "--no-video-title-show", "--no-auto-preparse"];

    [SkippableFact]
    public void OpensPlaysSeeksPausesAndStops()
    {
        string media = Prerequisites();
        using Vlc4Engine engine = new(Headless);
        List<MediaEngineState> states = [];
        engine.StateChanged += (_, state) => { lock (states) states.Add(state); };

        engine.Open(media);
        MediaEngineState playing = WaitFor(engine, state => state.Status == PlaybackStatus.Playing && state.Elapsed > TimeSpan.Zero, "playing");
        Assert.Equal(media, playing.Source);
        Assert.True(playing.CanSeek);
        Assert.InRange(playing.Duration.TotalSeconds, 9, 11);
        lock (states)
            Assert.Equal(PlaybackStatus.Opening, states[0].Status);

        engine.Seek(0.5);
        WaitFor(engine, state => state.Elapsed >= TimeSpan.FromSeconds(4.5), "past the middle after a seek");

        engine.TogglePause();
        WaitFor(engine, state => state.Status == PlaybackStatus.Paused, "paused");
        // VLC may report the last frame's time just after the pause.
        Thread.Sleep(300);
        TimeSpan paused = engine.State.Elapsed;
        Thread.Sleep(500);
        Assert.Equal(paused, engine.State.Elapsed);

        engine.TogglePause();
        WaitFor(engine, state => state.Status == PlaybackStatus.Playing, "playing again");

        engine.Stop();
        WaitFor(engine, state => state.Status == PlaybackStatus.Stopped, "stopped");
    }

    [SkippableFact]
    public void VolumeMuteAndRateAreThePlayers()
    {
        string media = Prerequisites();
        // adummy has no volume: this takes Windows' audio output, started
        // silent and muted before the volume changes, so nothing is heard.
        using Vlc4Engine engine = new(["--vout=dummy", "--no-video-title-show", "--no-auto-preparse", "--mmdevice-volume=0"]);
        engine.Open(media);
        WaitFor(engine, state => state.Status == PlaybackStatus.Playing, "playing");

        engine.SetMuted(true);
        WaitFor(engine, state => state.IsMuted, "muted");
        engine.SetVolume(0.5);
        WaitFor(engine, state => Math.Abs(state.Volume - 0.5) < 0.01, "half volume");
        engine.SetPlaybackRate(1.5);
        WaitFor(engine, state => Math.Abs(state.PlaybackRate - 1.5) < 0.01, "1.5x");
    }

    [SkippableFact]
    public void PlaysToTheEndAndPlaysAgain()
    {
        string media = Prerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.Open(media);
        WaitFor(engine, state => state.Status == PlaybackStatus.Playing, "playing");
        engine.Seek(0.95);
        WaitFor(engine, state => state.Status == PlaybackStatus.Stopped, "stopped at the end");

        engine.TogglePause();
        WaitFor(engine, state => state.Status == PlaybackStatus.Playing, "playing again after the end");
    }

    [SkippableFact]
    public void AMissingFileFaults()
    {
        Prerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.Open(Path.Combine(Path.GetTempPath(), $"conic-missing-{Guid.NewGuid():N}.mkv"));
        MediaEngineState faulted = WaitFor(engine, state => state.Status == PlaybackStatus.Faulted, "faulted");
        Assert.NotNull(faulted.Error);
    }

    [SkippableFact]
    public void AnOpenWithOtherOptionsStartsANewCoreAndPlays()
    {
        string media = Prerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.Open(media);
        WaitFor(engine, state => state.Status == PlaybackStatus.Playing, "playing");

        engine.OpenArguments = ["--rate=2"];
        engine.Open(media);
        WaitFor(engine, state => state.Status == PlaybackStatus.Playing && Math.Abs(state.PlaybackRate - 2) < 0.01, "playing at 2x in a new core");
    }

    private MediaEngineState WaitFor(Vlc4Engine engine, Func<MediaEngineState, bool> condition, string what)
    {
        DateTime deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            MediaEngineState state = engine.State;
            if (condition(state))
            {
                output.WriteLine($"{what}: {state.Status} {state.Elapsed} / {state.Duration}");
                return state;
            }
            Thread.Sleep(50);
        }
        throw new TimeoutException($"Not {what} within {Timeout.TotalSeconds} s; last state: {engine.State}");
    }

    internal static string RequirePrerequisites() => Prerequisites();

    private static string Prerequisites()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "VLC 4 is pinned for Windows only so far.");
        string? runtime = Vlc4Runtime.FindDevelopmentRuntime();
        Skip.If(runtime is null, "No VLC 4 runtime: run eng/get-vlc.ps1.");
        Skip.IfNot(File.Exists(Path.Combine(runtime!, "plugins", "conic", Vlc4Runtime.ControlPluginFileName)), "No control plugin: run eng/publish-control.ps1.");
        string media = Environment.GetEnvironmentVariable("CONIC_TEST_MEDIA") is { Length: > 0 } configured
            ? Path.GetFullPath(configured)
            : Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(runtime))!, "test-media", "engine-smoke.mkv");
        Skip.IfNot(File.Exists(media), "No test clip: run eng/make-test-media.ps1.");
        Vlc4Runtime.Initialize(runtime!);
        return media;
    }
}
