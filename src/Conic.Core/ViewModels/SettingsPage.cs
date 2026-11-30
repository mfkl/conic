using System.ComponentModel;

namespace Conic.ViewModels;

/// <summary>
/// A Settings category: its name, the design group it belongs to ("App",
/// "Media" or "System"), the design icon (<c>Icon.{Icon}</c>, and
/// <c>Icon.{Icon}Active</c> while selected when the set has one) and the
/// extra words search matches.
/// </summary>
internal sealed class SettingsPage(string name, string group, string icon, string keywords) : INotifyPropertyChanged
{
    private bool _showsGroupHeader;

    public string Name { get; } = name;
    public string Group { get; } = group;
    public string Icon { get; } = icon;
    public string Keywords { get; } = keywords;
    public string Title => $"{Name} Settings";

    /// <summary>True for the first visible page of its group.</summary>
    public bool ShowsGroupHeader
    {
        get => _showsGroupHeader;
        set
        {
            if (_showsGroupHeader == value) return;
            _showsGroupHeader = value;
            PropertyChanged?.Invoke(this, new(nameof(ShowsGroupHeader)));
        }
    }

    public bool Matches(string search) =>
        string.IsNullOrWhiteSpace(search) ||
        (Name + " " + Keywords).Contains(search.Trim(), StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Name;

    public event PropertyChangedEventHandler? PropertyChanged;
}
