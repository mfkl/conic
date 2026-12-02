using Conic.ViewModels;

namespace Player.Application;

/// <summary>What a menu item does that is the window's, not a command's.</summary>
public enum MenuWindowAction { None, Close, Exit, Minimize, Zoom }

public enum MenuPlatform { Windows, MacOS, Linux }

/// <summary>
/// One item of the menu bar: a submenu (<see cref="Items"/>), a separator,
/// a registry command or a window action. Each platform turns these into
/// its own menus; the shortcut shown is the command's effective shortcut.
/// </summary>
public sealed record PlayerMenuItem(
    string Header,
    PlayerCommandId? Command = null,
    IReadOnlyList<PlayerMenuItem>? Items = null,
    MenuWindowAction WindowAction = MenuWindowAction.None,
    object? Parameter = null)
{
    public static PlayerMenuItem Separator { get; } = new(string.Empty);

    public bool IsSeparator => Header.Length == 0;
}

/// <summary>
/// The menu bar of every platform. Its menus and commands are the same
/// everywhere; only where the platform's conventions differ does it change
/// (Exit and Settings in File on Windows and Linux, a Window menu and
/// Close Window on macOS, where Settings is in the application menu).
/// </summary>
public static class PlayerMenus
{
    public static IReadOnlyList<PlayerMenuItem> MenuBar(MenuPlatform platform)
    {
        bool mac = platform == MenuPlatform.MacOS;
        List<PlayerMenuItem> file =
        [
            Item("Open File…", PlayerCommandId.OpenMedia),
            Item("Open Folder…", PlayerCommandId.OpenFolder),
            Item("Open Network Stream…", PlayerCommandId.OpenUrl),
            Item("Open Location from Clipboard", PlayerCommandId.OpenFromClipboard),
            PlayerMenuItem.Separator,
            Item("Load Playlist…", PlayerCommandId.LoadPlaylist),
            Item("Save Playlist…", PlayerCommandId.SavePlaylist),
            PlayerMenuItem.Separator,
            Item("Media Information", PlayerCommandId.MediaInformation),
            PlayerMenuItem.Separator,
        ];
        if (mac)
            file.Add(new("Close Window", WindowAction: MenuWindowAction.Close));
        else
            file.AddRange([Item("Settings…", PlayerCommandId.OpenSettings), PlayerMenuItem.Separator, new("Exit", WindowAction: MenuWindowAction.Exit)]);

        List<PlayerMenuItem> view =
        [
            Item("Home", PlayerCommandId.ShowHome),
            Item("Now Playing", PlayerCommandId.ShowPlayer),
            Item("Library", PlayerCommandId.OpenLibrary),
            PlayerMenuItem.Separator,
            Item("Picture in Picture", PlayerCommandId.TogglePictureInPicture),
            Item("Hide UI", PlayerCommandId.ToggleMinimalInterface),
            Item(mac ? "Enter Full Screen" : "Full Screen", PlayerCommandId.ToggleFullscreen),
        ];
        if (!mac)
            view.AddRange([PlayerMenuItem.Separator, Item("Messages", PlayerCommandId.ShowMessages)]);

        List<PlayerMenuItem> bar =
        [
            Menu("File", file),
            Menu("Playback",
            [
                Item("Play/Pause", PlayerCommandId.TogglePause),
                Item("Stop", PlayerCommandId.Stop),
                PlayerMenuItem.Separator,
                Item("Previous", PlayerCommandId.QueuePrevious),
                Item("Next", PlayerCommandId.QueueNext),
                Item("Skip Backward", PlayerCommandId.SkipBackward),
                Item("Skip Forward", PlayerCommandId.SkipForward),
                Item("Jump to Time…", PlayerCommandId.JumpToTime),
                Item("Next Frame", PlayerCommandId.NextFrame),
                Item("A-B Loop", PlayerCommandId.ToggleABLoop),
                Item("Next Program", PlayerCommandId.CycleProgram),
                PlayerMenuItem.Separator,
                Item("Previous Chapter", PlayerCommandId.PreviousChapter),
                Item("Next Chapter", PlayerCommandId.NextChapter),
                PlayerMenuItem.Separator,
                Item("Faster", PlayerCommandId.PlaybackFaster),
                Item("Slower", PlayerCommandId.PlaybackSlower),
                Item("Normal Speed", PlayerCommandId.PlaybackNormal),
                PlayerMenuItem.Separator,
                Item("Volume Up", PlayerCommandId.VolumeUp),
                Item("Volume Down", PlayerCommandId.VolumeDown),
                Item("Mute", PlayerCommandId.ToggleMute),
                Item("Tracks and Synchronization", PlayerCommandId.ToggleMediaControls),
                Item("Playback Queue", PlayerCommandId.ToggleQueue),
                PlayerMenuItem.Separator,
                Item("Take Snapshot", PlayerCommandId.Snapshot),
            ]),
            Menu("View", view),
        ];
        if (mac)
        {
            bar.Add(Menu("Window",
            [
                new("Minimize", WindowAction: MenuWindowAction.Minimize),
                new("Zoom", WindowAction: MenuWindowAction.Zoom),
                PlayerMenuItem.Separator,
                Item("Messages", PlayerCommandId.ShowMessages),
            ]));
        }
        bar.Add(Menu("Help",
        [
            Item(mac ? "Conic Help" : "Help", PlayerCommandId.ShowHelp),
            Item("About Conic", PlayerCommandId.ShowAbout),
        ]));
        return bar;
    }

    /// <summary>The items macOS adds to its application menu, after About.</summary>
    public static IReadOnlyList<PlayerMenuItem> MacApplicationMenu { get; } = [Item("Settings…", PlayerCommandId.OpenSettings)];

    public static IReadOnlyList<PlayerMenuItem> VideoContextMenu { get; } =
    [
        Item("Play/Pause", PlayerCommandId.TogglePause),
        Item("Stop", PlayerCommandId.Stop),
        Item("Previous Item", PlayerCommandId.QueuePrevious),
        Item("Next Item", PlayerCommandId.QueueNext),
        Item("Skip Backward", PlayerCommandId.SkipBackward),
        Item("Skip Forward", PlayerCommandId.SkipForward),
        Item("Hide UI", PlayerCommandId.ToggleMinimalInterface),
        PlayerMenuItem.Separator,
        Menu("Playback",
        [
            Item("Speed 0.5×", PlayerCommandId.SetPlaybackRate, 0.5),
            Item("Speed 1×", PlayerCommandId.SetPlaybackRate, 1.0),
            Item("Speed 1.5×", PlayerCommandId.SetPlaybackRate, 1.5),
            Item("Speed 2×", PlayerCommandId.SetPlaybackRate, 2.0),
            Item("Faster", PlayerCommandId.PlaybackFaster),
            Item("Slower", PlayerCommandId.PlaybackSlower),
            PlayerMenuItem.Separator,
            Item("Previous Chapter", PlayerCommandId.PreviousChapter),
            Item("Next Chapter", PlayerCommandId.NextChapter),
            Item("Chapters", PlayerCommandId.ToggleMediaControls, "Chapters"),
            PlayerMenuItem.Separator,
            Item("Jump to Time…", PlayerCommandId.JumpToTime),
            Item("Next Frame", PlayerCommandId.NextFrame),
            Item("A-B Loop", PlayerCommandId.ToggleABLoop),
            Item("Next Program", PlayerCommandId.CycleProgram),
        ]),
        Menu("Video",
        [
            Item("Full Screen", PlayerCommandId.ToggleFullscreen),
            Item("Picture in Picture", PlayerCommandId.TogglePictureInPicture),
            Item("Video Adjustments", PlayerCommandId.ToggleMediaControls, "Video"),
        ]),
        Menu("Audio",
        [
            Item("Mute", PlayerCommandId.ToggleMute),
            Item("Volume Up", PlayerCommandId.VolumeUp),
            Item("Volume Down", PlayerCommandId.VolumeDown),
            Item("Audio Tracks", PlayerCommandId.ToggleMediaControls, "Audio"),
        ]),
        Menu("Subtitle", [Item("Subtitle Tracks", PlayerCommandId.ToggleMediaControls, "Subtitles")]),
        PlayerMenuItem.Separator,
        Menu("More",
        [
            Item("Media Information", PlayerCommandId.MediaInformation),
            Item("Messages", PlayerCommandId.ShowMessages),
            Item("Settings", PlayerCommandId.OpenSettings),
            Item("Help", PlayerCommandId.ShowHelp),
            Item("About Conic", PlayerCommandId.ShowAbout),
        ]),
        Menu("Playlist",
        [
            Item("Playback Queue", PlayerCommandId.ToggleQueue),
            Item("Repeat", PlayerCommandId.QueueRepeat),
            Item("Shuffle", PlayerCommandId.QueueShuffle),
        ]),
        Menu("Open Media",
        [
            Item("Open File…", PlayerCommandId.OpenMedia),
            Item("Open Folder…", PlayerCommandId.OpenFolder),
            Item("Open Network Stream…", PlayerCommandId.OpenUrl),
            Item("Open Location from Clipboard", PlayerCommandId.OpenFromClipboard),
            Item("Load Playlist…", PlayerCommandId.LoadPlaylist),
        ]),
    ];

    internal static IReadOnlyList<PlayerMenuItem> HomeItemMenu(HomeMediaItem item) =>
    [
        Item("Play", PlayerCommandId.OpenRecent, item.Source),
        Item("Add to Queue", PlayerCommandId.Enqueue, item.Source),
        item.IsFavorite ? Item("Remove from Favorites", PlayerCommandId.RemoveFavorite, item.Source) : Item("Add to Favorites", PlayerCommandId.AddFavorite, item.Source),
        PlayerMenuItem.Separator,
        Item("Remove from This Section", PlayerCommandId.RemoveHomeItem, item),
    ];

    public static IReadOnlyList<PlayerMenuItem> QueueItemMenu(string token) =>
    [
        Item("Play", PlayerCommandId.QueueSelect, token),
        Item("Remove from Queue", PlayerCommandId.QueueRemove, token),
        PlayerMenuItem.Separator,
        Item("Sort by Name", PlayerCommandId.SortQueue),
        Item("Clear Queue", PlayerCommandId.QueueClear),
    ];

    private static PlayerMenuItem Item(string header, PlayerCommandId command, object? parameter = null) => new(header, command, Parameter: parameter);

    private static PlayerMenuItem Menu(string header, IReadOnlyList<PlayerMenuItem> items) => new(header, Items: items);
}
