using Player.Contracts;
using VLCLR.Native.Interop;
using Xunit;

namespace Conic.Engine.Vlc4.Tests;

/// <summary>How VLC 4's player states read as Conic's playback status.</summary>
public sealed class StatusMappingTests
{
    [Theory]
    [InlineData(PlayerState.Started, false, PlaybackStatus.Opening)]
    [InlineData(PlayerState.Playing, true, PlaybackStatus.Playing)]
    [InlineData(PlayerState.Paused, true, PlaybackStatus.Paused)]
    // Before the player has started the open, Stopped means not yet.
    [InlineData(PlayerState.Stopped, false, PlaybackStatus.Opening)]
    [InlineData(PlayerState.Stopped, true, PlaybackStatus.Stopped)]
    [InlineData(PlayerState.Stopping, true, PlaybackStatus.Stopped)]
    public void PlayerStatesReadAsPlaybackStatus(PlayerState state, bool started, PlaybackStatus expected) =>
        Assert.Equal(expected, Vlc4Engine.MapStatus(state, PlayerError.None, started));

    [Fact]
    public void AnErrorIsAFaultWhateverTheState() =>
        Assert.Equal(PlaybackStatus.Faulted, Vlc4Engine.MapStatus(PlayerState.Stopped, PlayerError.Generic, started: true));
}
