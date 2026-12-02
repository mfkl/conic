using System.Runtime.InteropServices;
using Player.Application;
using Player.Contracts;
using VLCLR.Native.Interop;
using Xunit;

namespace Conic.Engine.Vlc4.Tests;

// Settings changed while the test clip plays reach the playing core's outputs.
public sealed unsafe class LiveSettingsTests
{
    private static readonly string[] Headless = ["--vout=dummy", "--aout=adummy", "--no-video-title-show", "--no-auto-preparse"];

    [SkippableFact]
    public void ChangesReachThePlayingOutputs()
    {
        string media = PlaybackTests.RequirePrerequisites();
        using Vlc4Engine engine = new(Headless);
        Apply(engine, PlayerSettings.Default);
        engine.Open(media);
        Wait(() => engine.State.Status == PlaybackStatus.Playing && engine.Inspect(core => VlcPlayerVout.Hold(core!.Player) is var vout && vout != null && Release(vout)));

        Apply(engine, PlayerSettings.Default with
        {
            Equalizer = true,
            EqualizerBands = "1 2 3 4 5 6 7 8 9 10",
            SubtitleTextScale = 150,
            SubtitleColor = "#FF0000",
            Contrast = 1.5,
            CropLeft = 10,
            CropRight = 20,
        });

        Wait(() => engine.Inspect(core =>
        {
            AudioOutput* audio = VlcPlayerAout.Hold(core!.Player);
            VoutThread* video = VlcPlayerVout.Hold(core.Player);
            try
            {
                return String((ObjectHeader*)audio, "equalizer-bands") == "1 2 3 4 5 6 7 8 9 10"
                    && String((ObjectHeader*)audio, "audio-filter") == "equalizer:gain"
                    && String((ObjectHeader*)video, "video-filter") == "adjust"
                    && String((ObjectHeader*)video, "crop") == "10+0+20+0"
                    && Integer((ObjectHeader*)video, "freetype-color") == 0xFF0000
                    && VlcPlayer.GetSubtitleTextScale(core.Player) == 150;
            }
            finally
            {
                Aout.Release(audio);
                Vout.Release(video);
            }
        }));
    }

    private static void Apply(Vlc4Engine engine, PlayerSettings settings) =>
        engine.SetLiveSettings(AudioEngineOptions.Live(settings), SubtitleEngineOptions.Live(settings), VideoEngineOptions.Live(settings));

    private static bool Release(VoutThread* vout)
    {
        Vout.Release(vout);
        return true;
    }

    // The copy VLC returns is left to it: a few bytes per test.
    private static string? String(ObjectHeader* target, string name) =>
        Get(target, name, VlcVariables.VarString, out Value value) ? Marshal.PtrToStringUTF8((nint)value.String) : null;

    private static long? Integer(ObjectHeader* target, string name) =>
        Get(target, name, VlcVariables.VarInteger, out Value value) ? value.Int : null;

    private static bool Get(ObjectHeader* target, string name, int type, out Value value)
    {
        nint text = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            Value read;
            bool found = Var.Inherit(target, (byte*)text, type, &read) == 0;
            value = read;
            return found;
        }
        finally { Marshal.FreeCoTaskMem(text); }
    }

    private static void Wait(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Not applied within 20 s.");
            System.Threading.Thread.Sleep(50);
        }
    }
}
