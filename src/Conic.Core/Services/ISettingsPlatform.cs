using Player.Application;

namespace Conic.Services;

/// <summary>
/// What the Settings pages need from the operating system. Each platform
/// app supplies its own; <see cref="None"/> hides the rows that need one.
/// </summary>
internal interface ISettingsPlatform
{
    /// <summary>Whether <see cref="AudioDevices"/> lists the playback devices (Settings › Audio › Output device).</summary>
    bool ListsAudioDevices { get; }

    /// <summary>The system default, then each active playback device (ID, name).</summary>
    IReadOnlyList<SettingOption> AudioDevices();

    /// <summary>Whether secrets such as the proxy password can be kept encrypted in the settings file.</summary>
    bool ProtectsSecrets { get; }

    string? Protect(string? secret);

    string? Unprotect(string? protectedValue);

    static ISettingsPlatform None { get; } = new NoSettingsPlatform();

    private sealed class NoSettingsPlatform : ISettingsPlatform
    {
        public bool ListsAudioDevices => false;
        public IReadOnlyList<SettingOption> AudioDevices() => [];
        public bool ProtectsSecrets => false;
        public string? Protect(string? secret) => null;
        public string? Unprotect(string? protectedValue) => null;
    }
}
