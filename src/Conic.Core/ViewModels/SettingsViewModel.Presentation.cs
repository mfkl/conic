using System.Windows.Input;
using Player.Application;
using Conic.Commands;

namespace Conic.ViewModels;

internal sealed partial class SettingsViewModel
{
    public bool HasSettingsResults => FilteredPages.Any();
    public bool HasShortcutResults => EditableShortcutRows.Count != 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool CanResetPage => IsInterface || IsPrivacy || IsControls || IsPlayback || IsVideo || IsAudio || IsSubtitles || IsLibrary || IsNetwork || IsPerformance;

    public ICommand OpenAudioControlsCommand { get; private set; } = null!;
    public ICommand OpenSubtitleControlsCommand { get; private set; } = null!;
    public ICommand OpenVideoControlsCommand { get; private set; } = null!;
    public ICommand OpenMediaInformationCommand { get; private set; } = null!;
    public ICommand OpenMessagesCommand { get; private set; } = null!;
    public ICommand ClearRecentCommand { get; private set; } = null!;
    public ICommand ClearResumeHistoryCommand { get; private set; } = null!;

    private void InitializeNavigationCommands()
    {
        OpenAudioControlsCommand = Route(PlayerCommandId.ToggleMediaControls, "Audio");
        OpenSubtitleControlsCommand = Route(PlayerCommandId.ToggleMediaControls, "Subtitles");
        OpenVideoControlsCommand = Route(PlayerCommandId.ToggleMediaControls, "Video");
        OpenMediaInformationCommand = Route(PlayerCommandId.MediaInformation);
        OpenMessagesCommand = Route(PlayerCommandId.ShowMessages);
        ClearRecentCommand = Route(PlayerCommandId.ClearRecent);
        ClearResumeHistoryCommand = Route(PlayerCommandId.ClearResumeHistory);
    }

    private ICommand Route(PlayerCommandId command, object? tab = null) => new RegistryCommand(_registry ?? new PlayerCommandRegistry(), command, tab);
}
