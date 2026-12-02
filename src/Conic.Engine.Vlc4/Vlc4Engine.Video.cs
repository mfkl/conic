using System.Globalization;
using System.Runtime.InteropServices;
using Player.Application;
using VLCLR.Native.Interop;

namespace Conic.Engine.Vlc4;

// The Video tab's aspect ratio, crop and zoom, on the playing video output.
// The choices are VLC 4's own (src/video_output/vout_intf.c): reading them
// from VLC needs var_Change, which is variadic.
public sealed unsafe partial class Vlc4Engine : IVideoAdjustmentTransport
{
    private static readonly VideoChoice[] Aspects =
    [
        new("", "Default"), new("16:9", "16:9"), new("4:3", "4:3"), new("1:1", "1:1"), new("16:10", "16:10"),
        new("221:100", "2.21:1"), new("235:100", "2.35:1"), new("239:100", "2.39:1"), new("5:4", "5:4"), new("fill", "Fill Window"),
    ];
    private static readonly VideoChoice[] Crops =
    [
        new("", "Default"), new("16:10", "16:10"), new("16:9", "16:9"), new("4:3", "4:3"), new("185:100", "1.85:1"),
        new("221:100", "2.21:1"), new("235:100", "2.35:1"), new("239:100", "2.39:1"), new("5:3", "5:3"), new("5:4", "5:4"), new("1:1", "1:1"),
    ];
    private static readonly VideoChoice[] Zooms =
    [
        new("fit", "Fit to window"), new("0.25", "1:4 Quarter"), new("0.5", "1:2 Half"), new("1", "1:1 Original"), new("2", "2:1 Double"),
    ];
    private VideoAdjustmentState _videoAdjustments = VideoAdjustmentState.Unavailable;

    public VideoAdjustmentState VideoAdjustments => Volatile.Read(ref _videoAdjustments);

    public event EventHandler<VideoAdjustmentState>? VideoAdjustmentsChanged;

    public void SetVideoAdjustment(VideoAdjustmentState expected, string setting, string value) => Post(() => WithPlaylist(core =>
    {
        VideoAdjustmentState current = _videoAdjustments;
        if (!current.Available || expected.QueueGeneration != current.QueueGeneration || expected.OutputToken != current.OutputToken)
            return;
        (string, object)[] values = setting switch
        {
            "aspect-ratio" or "crop" => [(setting, value)],
            "zoom" when value == "fit" => [("autoscale", true)],
            "zoom" when float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float zoom) => [("autoscale", false), ("zoom", zoom)],
            _ => [],
        };
        // The player keeps them for the outputs of later media.
        SetAll((ObjectHeader*)core.Player, values);
        VoutThread* output = VlcPlayerVout.Hold(core.Player);
        if (output == null) return;
        SetAll((ObjectHeader*)output, values);
        Vout.Release(output);
        MarkDirty();
    }));

    // From Publish, outside the player lock: reading under it stalled
    // playback. VLC hands out a dummy output
    // when there is none, hence the video track check.
    private void ReadVideoAdjustments(VlcCore core, bool video)
    {
        VoutThread* output = video ? VlcPlayerVout.Hold(core.Player) : null;
        VideoAdjustmentState next;
        if (output == null)
        {
            next = VideoAdjustmentState.Unavailable with { QueueGeneration = _generation };
        }
        else
        {
            ObjectHeader* vout = (ObjectHeader*)output;
            string zoom = Bool(vout, "autoscale") ? "fit" : Float(vout, "zoom").ToString(CultureInfo.InvariantCulture);
            next = new VideoAdjustmentState(_generation, _mediaGeneration, (ulong)output, Aspects, Crops, Zooms,
                String(vout, "aspect-ratio"), String(vout, "crop"), zoom);
            Vout.Release(output);
        }
        if (next.Equals(_videoAdjustments))
            return;
        Volatile.Write(ref _videoAdjustments, next);
        if (_events is { } context)
            context.Post(_ => VideoAdjustmentsChanged?.Invoke(this, next), null);
        else
            VideoAdjustmentsChanged?.Invoke(this, next);
    }

    private static string String(ObjectHeader* target, string name)
    {
        Value value = Get(target, name, VlcVariables.VarString);
        if (value.String == null) return string.Empty;
        string text = Marshal.PtrToStringUTF8((nint)value.String) ?? string.Empty;
        LibvlcFree(value.String);
        return text;
    }

    private static bool Bool(ObjectHeader* target, string name) => Get(target, name, VlcVariables.VarBool).Bool != 0;

    private static float Float(ObjectHeader* target, string name) => Get(target, name, VlcVariables.VarFloat).Float;

    private static Value Get(ObjectHeader* target, string name, int type)
    {
        nint utf8 = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            Value value = default;
            return Var.GetChecked(target, (byte*)utf8, type, &value) == 0 ? value : default;
        }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }
}
