using Player.Application;
using Xunit;

namespace Player.Application.Tests;

/// <summary>When the control bar may hide.</summary>
public sealed class ChromeVisibilityTests
{
    [Fact]
    public void ADockedBarHidesOnlyWhenItOverlaysTheVideo()
    {
        ChromeVisibilityController docked = new();
        docked.SetPlaybackState(isPlaying: true, autoHide: true);
        Assert.False(docked.TryHide(false, false, false, false));

        docked.SetFullscreen(true);
        Assert.True(docked.TryHide(false, false, false, false));
        Assert.False(docked.IsVisible);
    }

    [Fact]
    public void AFloatingBarHidesInAWindowWhilePlaying()
    {
        ChromeVisibilityController floating = new(overlaysInWindow: true);
        floating.SetPlaybackState(isPlaying: true, autoHide: true);

        Assert.True(floating.OverlaysVideo);
        Assert.True(floating.TryHide(seekDragging: false, menuOpen: false, chromePointerOver: false, chromeFocused: false));
        floating.Wake();
        Assert.True(floating.IsVisible);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void ADragAMenuOrThePointerKeepsItShown(bool seekDragging, bool menuOpen, bool pointerOver)
    {
        ChromeVisibilityController floating = new(overlaysInWindow: true);
        floating.SetPlaybackState(isPlaying: true, autoHide: true);

        Assert.False(floating.TryHide(seekDragging, menuOpen, pointerOver, chromeFocused: false));
        Assert.True(floating.IsVisible);
    }

    [Fact]
    public void PausedOrWithAutoHideOffItStays()
    {
        ChromeVisibilityController floating = new(overlaysInWindow: true);
        floating.SetPlaybackState(isPlaying: false, autoHide: true);
        Assert.False(floating.TryHide(false, false, false, false));

        floating.SetPlaybackState(isPlaying: true, autoHide: false);
        Assert.False(floating.TryHide(false, false, false, false));
    }
}
