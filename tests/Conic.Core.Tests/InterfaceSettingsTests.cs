using Player.Application;
using Xunit;

namespace Conic.UITests;

/// <summary>Settings › Interface: Auto-hide the controls decides whether fullscreen controls hide.</summary>
public sealed class InterfaceSettingsTests
{
    [Fact]
    public void AutoHideTheControlsDecidesWhetherFullscreenControlsHide()
    {
        // Phase 9d split this from Reduce motion (the settings migration
        // turns it off for users who had Reduce motion on).
        ChromeVisibilityController controller = new();
        controller.SetFullscreen(true);
        controller.SetPlaybackState(isPlaying: true, autoHide: false);
        Assert.False(controller.HidesAutomatically);
        controller.SetPlaybackState(isPlaying: true, autoHide: true);
        Assert.True(controller.HidesAutomatically);
    }
}
