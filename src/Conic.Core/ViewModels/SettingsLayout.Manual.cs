namespace Conic.ViewModels;

/// <summary>
/// Rows the Avalonia view builds from several controls, which
/// eng/make-settings-layout.ps1 can't read, written as plain rows here.
/// </summary>
internal static partial class SettingsLayout
{
    private const string RememberLastVolume = "Remember last volume";
    private const string AlwaysStartAt = "Always start at a set volume";
    private const string CropHelp = "Pixels cut from the left, top, right and bottom; they replace the crop ratio";

    private static IEnumerable<SettingRow> Manual(string page, string section, string label) => (page, section, label) switch
    {
        ("Privacy", "History", "Recent history") =>
        [
            Action(label, null, null, "Clear recent history…", settings => settings.ClearRecentCommand) with { Confirmation = "Clear recent history?" },
        ],
        ("Privacy", "History", "Resume positions") =>
        [
            Action(label, null, null, "Clear resume positions…", settings => settings.ClearResumeHistoryCommand) with { Confirmation = "Clear saved resume positions?" },
        ],
        ("Video", "Framing", "Crop (pixels)") =>
        [
            Number("Crop left (pixels)", "Live", CropHelp, 0, 4000, 1, settings => settings.CropLeft, (settings, value) => settings.CropLeft = value),
            Number("Crop top (pixels)", "Live", CropHelp, 0, 4000, 1, settings => settings.CropTop, (settings, value) => settings.CropTop = value),
            Number("Crop right (pixels)", "Live", CropHelp, 0, 4000, 1, settings => settings.CropRight, (settings, value) => settings.CropRight = value),
            Number("Crop bottom (pixels)", "Live", CropHelp, 0, 4000, 1, settings => settings.CropBottom, (settings, value) => settings.CropBottom = value),
        ],
        ("Audio", "Volume", "Startup volume") =>
        [
            Choice<string>(label, "Restart",
                "Remember last volume starts with the volume and mute of your last session; otherwise VLC starts at the volume set here",
                _ => [RememberLastVolume, AlwaysStartAt],
                settings => settings.RemembersVolume ? RememberLastVolume : AlwaysStartAt,
                (settings, value) =>
                {
                    if (value == RememberLastVolume) settings.RemembersVolume = true;
                    else settings.StartsAtFixedVolume = true;
                }),
            Number("Start at (%)", "Restart", "The volume VLC starts at when it doesn't remember the last one",
                0, double.MaxValue, 1, settings => settings.StartupVolume, (settings, value) => settings.StartupVolume = value)
                with { DynamicMaximum = settings => (double)settings.MaximumVolume, Enabled = settings => settings.StartsAtFixedVolume },
        ],
        _ => throw new InvalidOperationException($"No hand-written row for {page} › {section} › {label}."),
    };
}
