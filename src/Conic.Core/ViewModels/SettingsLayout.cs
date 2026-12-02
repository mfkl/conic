using System.Numerics;
using System.Windows.Input;
using Player.Application;

namespace Conic.ViewModels;

/// <summary>
/// One row of a Settings page, described once for every platform: its
/// label, help, apply badge (Live, Next open, Restart) and how it reads and
/// writes <see cref="SettingsViewModel"/>. Each platform maps the kinds to
/// its own controls (a check box, a switch, a combo box, a spin box...).
/// </summary>
internal abstract record SettingRow(string Label, string? Badge, string? Help)
{
    /// <summary>Shown only when true; always shown when null.</summary>
    public Func<SettingsViewModel, bool>? Visible { get; init; }

    /// <summary>Editable only when true; always editable when null.</summary>
    public Func<SettingsViewModel, bool>? Enabled { get; init; }

    public bool IsVisible(SettingsViewModel settings) => Visible?.Invoke(settings) ?? true;

    public bool IsEnabled(SettingsViewModel settings) => Enabled?.Invoke(settings) ?? true;
}

internal sealed record ToggleRow(string Label, string? Badge, string? Help,
    Func<SettingsViewModel, bool> Get, Action<SettingsViewModel, bool> Set) : SettingRow(Label, Badge, Help);

/// <summary>A choice among options: <see cref="SettingOption"/>s or plain strings.</summary>
internal sealed record ChoiceRow(string Label, string? Badge, string? Help,
    Func<SettingsViewModel, IReadOnlyList<object>> Options,
    Func<SettingsViewModel, object?> Get,
    Action<SettingsViewModel, object> Set) : SettingRow(Label, Badge, Help)
{
    public static string OptionLabel(object option) => option is SettingOption setting ? setting.Label : option.ToString() ?? string.Empty;
}

internal sealed record NumberRow(string Label, string? Badge, string? Help, double Minimum, double Maximum, double Increment,
    Func<SettingsViewModel, double> Get, Action<SettingsViewModel, double> Set) : SettingRow(Label, Badge, Help)
{
    /// <summary>A bound maximum (the startup volume's is the maximum volume); <see cref="Maximum"/> otherwise.</summary>
    public Func<SettingsViewModel, double>? DynamicMaximum { get; init; }

    public double MaximumFor(SettingsViewModel settings) => DynamicMaximum?.Invoke(settings) ?? Maximum;
}

/// <summary>A slider with its value written beside it by <see cref="Format"/>, a composite format such as "{0:0}%".</summary>
internal sealed record SliderRow(string Label, string? Badge, string? Help, double Minimum, double Maximum, string Format,
    Func<SettingsViewModel, double> Get, Action<SettingsViewModel, double> Set) : SettingRow(Label, Badge, Help);

internal sealed record TextRow(string Label, string? Badge, string? Help,
    Func<SettingsViewModel, string> Get, Action<SettingsViewModel, string> Set) : SettingRow(Label, Badge, Help)
{
    /// <summary>Shown while the text is empty.</summary>
    public string? Placeholder { get; init; }

    /// <summary>Masked as it is typed.</summary>
    public bool IsPassword { get; init; }

    /// <summary>A #RRGGBB color: platforms show a swatch of it.</summary>
    public bool IsColor { get; init; }
}

/// <summary>A button that runs a command; with <see cref="Confirmation"/>, only once the user confirms.</summary>
internal sealed record ActionRow(string Label, string? Badge, string? Help, string ButtonText,
    Func<SettingsViewModel, ICommand?> Command) : SettingRow(Label, Badge, Help)
{
    public string? Confirmation { get; init; }
}

/// <summary>A titled group of rows on one page.</summary>
internal sealed record SettingSection(string Page, string Title, IReadOnlyList<SettingRow> Rows)
{
    public Func<SettingsViewModel, bool>? Visible { get; init; }

    public bool IsVisible(SettingsViewModel settings) => Visible?.Invoke(settings) ?? true;
}

/// <summary>The Settings pages' sections and rows, in the design's order.</summary>
internal static partial class SettingsLayout
{
    private static IReadOnlyList<SettingSection>? s_sections;

    public static IReadOnlyList<SettingSection> Sections => s_sections ??= Generated();

    public static IEnumerable<SettingSection> SectionsOf(string page) => Sections.Where(section => section.Page == page);

    private static ToggleRow Toggle(string label, string? badge, string? help,
        Func<SettingsViewModel, bool> get, Action<SettingsViewModel, bool> set) => new(label, badge, help, get, set);

    private static ChoiceRow Choice<T>(string label, string? badge, string? help,
        Func<SettingsViewModel, IReadOnlyList<T>> options, Func<SettingsViewModel, T?> get, Action<SettingsViewModel, T> set) where T : class =>
        new(label, badge, help, settings => options(settings), settings => get(settings), (settings, value) => { if (value is T typed) set(settings, typed); });

    private static NumberRow Number<T>(string label, string? badge, string? help, double minimum, double maximum, double increment,
        Func<SettingsViewModel, T> get, Action<SettingsViewModel, T> set) where T : INumber<T> =>
        new(label, badge, help, minimum, maximum, increment, settings => double.CreateChecked(get(settings)), (settings, value) => set(settings, T.CreateChecked(value)));

    private static SliderRow Slider<T>(string label, string? badge, string? help, double minimum, double maximum, string format,
        Func<SettingsViewModel, T> get, Action<SettingsViewModel, T> set) where T : INumber<T> =>
        new(label, badge, help, minimum, maximum, format, settings => double.CreateChecked(get(settings)), (settings, value) => set(settings, T.CreateSaturating(value)));

    private static TextRow Text(string label, string? badge, string? help,
        Func<SettingsViewModel, string> get, Action<SettingsViewModel, string> set) => new(label, badge, help, get, set);

    private static ActionRow Action(string label, string? badge, string? help, string buttonText, Func<SettingsViewModel, ICommand?> command) =>
        new(label, badge, help, buttonText, command);
}
