using Player.Application;
using Conic.ViewModels;
using Xunit;

namespace Conic.UITests;

/// <summary>The menu bar every platform builds: real commands, each platform's conventions.</summary>
public sealed class PlayerMenusTests
{
    [Theory]
    [InlineData(MenuPlatform.Windows)]
    [InlineData(MenuPlatform.MacOS)]
    [InlineData(MenuPlatform.Linux)]
    public void EveryMenuCommandIsRegistered(MenuPlatform platform)
    {
        PlayerPresentationViewModel vm = new(new Transport(), new Picker(), () => { }, openSettings: () => { });
        HashSet<PlayerCommandId> registered = vm.Registry.Commands.Select(command => command.Id).ToHashSet();

        PlayerMenuItem[] items = [.. All(PlayerMenus.MenuBar(platform)), .. PlayerMenus.MacApplicationMenu];

        Assert.All(items.Where(item => item.Command is not null), item => Assert.Contains(item.Command!.Value, registered));
        Assert.All(items.Where(item => item.Items is not null), menu => Assert.False(menu.Items![0].IsSeparator || menu.Items[^1].IsSeparator, menu.Header));
    }

    [Fact]
    public void EveryRightClickCommandIsRegisteredAndTakesItsItem()
    {
        PlayerPresentationViewModel vm = new(new Transport(), new Picker(), () => { }, openSettings: () => { });
        HashSet<PlayerCommandId> registered = vm.Registry.Commands.Select(command => command.Id).ToHashSet();
        HomeMediaItem home = new("C:\\clip.mkv", "clip", "", 0, false, PlayerCommandId.RemoveRecent, IsFavorite: true);

        PlayerMenuItem[] items = [.. All(PlayerMenus.VideoContextMenu), .. All(PlayerMenus.HomeItemMenu(home)), .. All(PlayerMenus.QueueItemMenu("token"))];

        Assert.All(items.Where(item => item.Command is not null), item => Assert.Contains(item.Command!.Value, registered));
        Assert.Contains(PlayerMenus.HomeItemMenu(home), item => item.Command == PlayerCommandId.RemoveFavorite && Equals(item.Parameter, home.Source));
        Assert.Contains(PlayerMenus.HomeItemMenu(home), item => item.Command == PlayerCommandId.RemoveHomeItem && Equals(item.Parameter, home));
        Assert.Contains(PlayerMenus.QueueItemMenu("token"), item => item.Command == PlayerCommandId.QueueRemove && Equals(item.Parameter, "token"));
    }

    [Fact]
    public void AMenuShowsTheStateOfWhatItToggles()
    {
        PlayerPresentationViewModel vm = new(new Transport(), new Picker(), () => { }, openSettings: () => { });

        Assert.Equal("Play", vm.MenuHeader(new("Play/Pause", PlayerCommandId.TogglePause)));
        Assert.Equal("Repeat off", vm.MenuHeader(new("Repeat", PlayerCommandId.QueueRepeat)));
        Assert.Equal("Stop", vm.MenuHeader(new("Stop", PlayerCommandId.Stop)));
    }

    [Fact]
    public void WindowsHasExitAndSettingsInFileAndMacOSHasAWindowMenu()
    {
        IReadOnlyList<PlayerMenuItem> windows = PlayerMenus.MenuBar(MenuPlatform.Windows);
        IReadOnlyList<PlayerMenuItem> mac = PlayerMenus.MenuBar(MenuPlatform.MacOS);

        Assert.Equal(["File", "Playback", "View", "Help"], windows.Select(menu => menu.Header));
        Assert.Equal(["File", "Playback", "View", "Window", "Help"], mac.Select(menu => menu.Header));
        Assert.Equal(MenuWindowAction.Exit, windows[0].Items![^1].WindowAction);
        Assert.Contains(windows[0].Items!, item => item.Command == PlayerCommandId.OpenSettings);
        Assert.DoesNotContain(All(mac), item => item.Command == PlayerCommandId.OpenSettings);
    }

    private static IEnumerable<PlayerMenuItem> All(IEnumerable<PlayerMenuItem> items) =>
        items.SelectMany(item => item.Items is null ? [item] : All(item.Items).Prepend(item));

    private sealed class Transport : IPlayerTransport
    {
        public void Open(string source) { }
        public void TogglePause() { }
        public void Stop() { }
        public void Seek(double normalizedPosition) { }
        public void SetVolume(double normalizedVolume) { }
        public void SetMuted(bool muted) { }
        public void Skip(TimeSpan offset) { }
        public void SetPlaybackRate(double playbackRate) { }
    }

    private sealed class Picker : IMediaSourcePicker
    {
        public Task<string?> PickMediaAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> PickFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
