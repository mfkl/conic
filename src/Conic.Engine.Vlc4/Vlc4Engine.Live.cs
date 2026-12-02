using System.Globalization;
using System.Runtime.InteropServices;
using Player.Application;
using VLCLR.Native.Interop;

namespace Conic.Engine.Vlc4;

// Settings › Audio, Subtitles and Video on a playing core, as VLC's own
// dialogs set them. A new core starts with them in its options.
public sealed unsafe partial class Vlc4Engine
{
    // Engine thread only.
    private (LiveAudioSettings Audio, LiveSubtitleSettings Subtitles, LiveVideoSettings Video)? _live;
    private LiveAudioSettings? _appliedAudio;
    private LiveSubtitleSettings? _appliedSubtitles;
    private LiveVideoSettings? _appliedVideo;

    public void SetLiveSettings(LiveAudioSettings audio, LiveSubtitleSettings subtitles, LiveVideoSettings video) => Post(() =>
    {
        _live = (audio, subtitles, video);
        if (_core is { } core) ApplyLive(core);
    });

    internal T Inspect<T>(Func<VlcCore?, T> read)
    {
        TaskCompletionSource<T> result = new();
        Post(() =>
        {
            try { result.SetResult(read(_core)); }
            catch (Exception exception) { result.SetException(exception); }
        });
        return result.Task.GetAwaiter().GetResult();
    }

    // A new core's options already have them.
    private void ResetLive() =>
        (_appliedAudio, _appliedSubtitles, _appliedVideo) = (_live?.Audio, _live?.Subtitles, _live?.Video);

    private void ApplyLive(VlcCore core)
    {
        if (_live is not { } live) return;
        (LiveAudioSettings audio, LiveSubtitleSettings subtitles, LiveVideoSettings video) = live;
        if (audio != _appliedAudio) ApplyAudio(core, audio, _appliedAudio);
        if (subtitles != _appliedSubtitles) ApplySubtitles(core, subtitles);
        if (!video.Equals(_appliedVideo)) ApplyVideo(core, video, _appliedVideo);
    }

    private void ApplyAudio(VlcCore core, LiveAudioSettings wanted, LiveAudioSettings? applied)
    {
        AudioOutput* output = VlcPlayerAout.Hold(core.Player);
        if (output == null) return;
        try
        {
            ObjectHeader* target = (ObjectHeader*)output;
            SetAll(target, [
                ("equalizer-bands", wanted.EqualizerBands), ("equalizer-preamp", (float)wanted.EqualizerPreamp),
                ("norm-max-level", (float)wanted.NormalizationLevel), ("pitch-shift", (float)wanted.PitchShift),
                ("spatialaudio-headphones", wanted.SpatialHeadphones),
                ("audio-replay-gain-mode", wanted.ReplayGainMode), ("audio-replay-gain-preamp", (float)wanted.ReplayGainPreamp),
                ("compressor-rms-peak", (float)wanted.CompressorRmsPeak), ("compressor-attack", (float)wanted.CompressorAttack),
                ("compressor-release", (float)wanted.CompressorRelease), ("compressor-threshold", (float)wanted.CompressorThreshold),
                ("compressor-ratio", (float)wanted.CompressorRatio), ("compressor-knee", (float)wanted.CompressorKnee),
                ("compressor-makeup-gain", (float)wanted.CompressorMakeupGain),
                ("spatializer-roomsize", (float)wanted.SpatializerRoomSize), ("spatializer-width", (float)wanted.SpatializerWidth),
                ("spatializer-wet", (float)wanted.SpatializerWet), ("spatializer-dry", (float)wanted.SpatializerDry),
                ("spatializer-damp", (float)wanted.SpatializerDamp),
            ]);
            // Setting it restarts the output.
            if (wanted.StereoMode != (applied?.StereoMode ?? 0))
                SetAll(target, [("stereo-mode", (long)wanted.StereoMode)]);
            // The filters restart when audio-filter changes; a parameter they
            // read only when they start needs a restart too.
            bool parameters = applied is null || wanted.NormalizationLevel != applied.NormalizationLevel ||
                wanted.PitchShift != applied.PitchShift || wanted.SpatialHeadphones != applied.SpatialHeadphones;
            if (applied is null || wanted.Filters != applied.Filters || (parameters && wanted.Filters.Length > 0))
            {
                if (applied?.Filters == wanted.Filters) SetAll(target, [("audio-filter", string.Empty)]);
                SetAll(target, [("audio-filter", wanted.Filters)]);
            }
            // Only an output that started on an MMDevice endpoint takes another.
            if (wanted.Device is { } device && applied?.Device is { } current && device != current)
            {
                nint id = Marshal.StringToCoTaskMemUTF8(device);
                try { Aout.DeviceSet(output, (byte*)id); }
                finally { Marshal.FreeCoTaskMem(id); }
            }
            _appliedAudio = wanted;
        }
        finally { Aout.Release(output); }
    }

    // The text renderer reads the colors from the player at each line.
    private void ApplySubtitles(VlcCore core, LiveSubtitleSettings wanted)
    {
        core.Lock();
        try { VlcPlayer.SetSubtitleTextScale(core.Player, (uint)wanted.TextScale); }
        finally { core.Unlock(); }
        SetAll((ObjectHeader*)core.Player, [
            ("freetype-color", (long)wanted.Color), ("freetype-outline-thickness", (long)wanted.OutlineThickness),
            ("freetype-background-opacity", (long)wanted.BackgroundOpacity), ("freetype-background-color", (long)wanted.BackgroundColor),
        ]);
        _appliedSubtitles = wanted;
    }

    // Only what changed: each set restarts the filter chain, and the crop
    // would replace one chosen in the Video panel. The player keeps them for
    // a later output.
    private void ApplyVideo(VlcCore core, LiveVideoSettings wanted, LiveVideoSettings? applied)
    {
        List<(string, object)> values = [];
        if (!wanted.SameFilters(applied))
            values.AddRange([.. wanted.Parameters.Select(pair => (pair.Key, pair.Value)), ("video-filter", wanted.VideoFilter), ("sub-source", wanted.SubSource)]);
        if (applied is null || wanted.Deinterlace != applied.Deinterlace || wanted.DeinterlaceMethod != applied.DeinterlaceMethod)
            values.AddRange([("deinterlace-mode", wanted.DeinterlaceMethod), ("deinterlace", (long)wanted.Deinterlace)]);
        if (applied is null ? wanted.Crop != default : wanted.Crop != applied.Crop)
        {
            (int left, int top, int right, int bottom) = wanted.Crop;
            values.Add(("crop", left + top + right + bottom == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{left}+{top}+{right}+{bottom}")));
        }
        SetAll((ObjectHeader*)core.Player, values);
        VoutThread* output = VlcPlayerVout.Hold(core.Player);
        if (output != null)
        {
            SetAll((ObjectHeader*)output, values);
            Vout.Release(output);
        }
        _appliedVideo = wanted;
    }

    // Creates each variable the object lacks, inheriting its option, then sets it.
    private static void SetAll(ObjectHeader* target, IEnumerable<(string Name, object Value)> values)
    {
        foreach ((string name, object value) in values)
        {
            int type = value switch
            {
                string => VlcVariables.VarString,
                float => VlcVariables.VarFloat,
                long => VlcVariables.VarInteger,
                bool => VlcVariables.VarBool,
                _ => throw new ArgumentException($"{name} has an unsupported type.", nameof(values)),
            };
            nint utf8Name = Marshal.StringToCoTaskMemUTF8(name);
            nint text = value is string s ? Marshal.StringToCoTaskMemUTF8(s) : 0;
            try
            {
                if (Var.Type(target, (byte*)utf8Name) == 0)
                    Var.Create(target, (byte*)utf8Name, type | VlcVariables.VarDoinherit);
                Value native = value switch
                {
                    string => new() { String = (byte*)text },
                    float number => new() { Float = number },
                    long number => new() { Int = number },
                    _ => new() { Bool = (bool)value ? (byte)1 : (byte)0 },
                };
                Var.SetChecked(target, (byte*)utf8Name, type, native);
            }
            finally
            {
                Marshal.FreeCoTaskMem(utf8Name);
                if (text != 0) Marshal.FreeCoTaskMem(text);
            }
        }
    }
}
