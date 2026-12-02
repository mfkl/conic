using Player.Application;
using Conic;
using Conic.ViewModels;
using Conic.Services;
using Xunit;

namespace Conic.UITests;

public sealed class SettingsLayoutTests
{
    [Fact]
    public void EveryPageHasSectionsAndEverySectionNamesAPage()
    {
        var settings = Create();
        var pages = settings.Pages.Select(page => page.Name).ToHashSet();

        Assert.All(SettingsLayout.Sections, section => Assert.Contains(section.Page, pages));
        Assert.All(pages, page => Assert.NotEmpty(SettingsLayout.SectionsOf(page)));
    }

    [Fact]
    public void LabelsAreUniqueWithinASection()
    {
        Assert.All(SettingsLayout.Sections, section =>
            Assert.Equal(section.Rows.Count, section.Rows.Select(row => row.Label).Distinct().Count()));
    }

    [Fact]
    public void EveryRowReadsADefaultWithinItsRange()
    {
        var settings = Create();

        foreach (var row in SettingsLayout.Sections.SelectMany(section => section.Rows))
        {
            // A hidden row (Output device without a device list) has nothing to read.
            if (!row.IsVisible(settings)) continue;
            _ = row.IsEnabled(settings);
            switch (row)
            {
                case ToggleRow toggle:
                    _ = toggle.Get(settings);
                    break;
                case ChoiceRow choice:
                    var options = choice.Options(settings);
                    Assert.True(options.Count > 0, $"{row.Label} has no options.");
                    if (choice.Get(settings) is { } selected) Assert.Contains(selected, options);
                    break;
                case NumberRow number:
                    Assert.InRange(number.Get(settings), number.Minimum, number.MaximumFor(settings));
                    Assert.True(number.Increment > 0, row.Label);
                    break;
                case SliderRow slider:
                    Assert.InRange(slider.Get(settings), slider.Minimum, slider.Maximum);
                    _ = string.Format(System.Globalization.CultureInfo.InvariantCulture, slider.Format, slider.Get(settings));
                    break;
                case TextRow text:
                    Assert.NotNull(text.Get(settings));
                    break;
                case ActionRow action:
                    Assert.NotNull(action.Command(settings));
                    break;
                default:
                    Assert.Fail($"{row.Label} is a row kind the platforms don't build: {row.GetType().Name}.");
                    break;
            }
        }
    }

    [Fact]
    public void TogglesWriteTheSettings()
    {
        var service = new PlayerSettingsService(new MemoryStorage());
        var settings = new SettingsViewModel(service);

        foreach (var toggle in SettingsLayout.Sections.SelectMany(section => section.Rows).OfType<ToggleRow>())
        {
            var before = service.Current;
            var value = toggle.Get(settings);
            toggle.Set(settings, !value);
            Assert.True(toggle.Get(settings) != value || before != service.Current, toggle.Label);
            toggle.Set(settings, value);
        }
    }

    [Fact]
    public void StartupVolumeIsAChoiceAndANumberBoundByTheMaximum()
    {
        var service = new PlayerSettingsService(new MemoryStorage());
        var settings = new SettingsViewModel(service);
        var rows = SettingsLayout.SectionsOf("Audio").Single(section => section.Title == "Volume").Rows;
        var choice = Assert.IsType<ChoiceRow>(rows.Single(row => row.Label == "Startup volume"));
        var number = Assert.IsType<NumberRow>(rows.Single(row => row.Label == "Start at (%)"));

        choice.Set(settings, choice.Options(settings)[1]);
        Assert.False(service.Current.RememberVolume);
        Assert.True(number.IsEnabled(settings));
        Assert.Equal((double)settings.MaximumVolume, number.MaximumFor(settings));

        choice.Set(settings, choice.Options(settings)[0]);
        Assert.True(service.Current.RememberVolume);
        Assert.False(number.IsEnabled(settings));
    }

    private static SettingsViewModel Create() => new(new PlayerSettingsService(new MemoryStorage()));

    private sealed class MemoryStorage : IPlayerSettingsStorage
    {
        private string? _content;
        public string? Read() => _content;
        public void WriteAtomically(string content) => _content = content;
        public void PreserveInvalid(string content) { }
    }
}
