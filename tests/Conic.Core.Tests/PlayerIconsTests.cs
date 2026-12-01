using Player.Application;
using Xunit;

namespace Player.Application.Tests;

/// <summary>The shared icon set and its path parser.</summary>
public sealed class PlayerIconsTests
{
    [Fact]
    public void EveryIconParsesAndStaysInsideItsArtwork()
    {
        Assert.True(PlayerIcons.All.Count >= 80);
        foreach ((string name, IconData icon) in PlayerIcons.All)
        {
            Assert.NotEmpty(icon.Layers);
            foreach (IconLayer layer in icon.Layers)
            {
                Assert.True(layer.Fill || layer.StrokeThickness > 0, $"{name} has a layer that draws nothing");
                Assert.Equal(PathCommandKind.MoveTo, layer.Commands[0].Kind);
                Assert.All(layer.Commands, command =>
                {
                    Assert.InRange(command.X, -1, PlayerIcons.Size + 1);
                    Assert.InRange(command.Y, -1, PlayerIcons.Size + 1);
                });
            }
        }
    }

    [Fact]
    public void ThePlayerControlsIconsExist()
    {
        foreach (string name in new[] { "Play", "Pause", "Stop", "Previous", "Next", "Backward10Sec", "Forward10Sec", "VolumeHigh", "VolumeMute", "Fullscreen", "FullscreenExit", "Queue", "Pip" })
            Assert.True(PlayerIcons.All.ContainsKey(name), name);
    }

    [Fact]
    public void HorizontalVerticalAndImplicitLinesBecomeLinesFromTheLastPoint()
    {
        IReadOnlyList<PathCommand> path = IconPath.Parse("M1 2H5V7L3 3 4 4Z");

        Assert.Equal(
            [(PathCommandKind.MoveTo, 1d, 2d), (PathCommandKind.LineTo, 5d, 2d), (PathCommandKind.LineTo, 5d, 7d),
             (PathCommandKind.LineTo, 3d, 3d), (PathCommandKind.LineTo, 4d, 4d), (PathCommandKind.Close, 1d, 2d)],
            path.Select(command => (command.Kind, command.X, command.Y)));
    }

    [Fact]
    public void NumbersMaySitTogetherAndArcFlagsNeedNoSpaces()
    {
        IReadOnlyList<PathCommand> path = IconPath.Parse("M-1.5.5L2-3A2,2 0 11 10,6C1 2 3 4 5 6z");

        Assert.Equal((-1.5, 0.5), (path[0].X, path[0].Y));
        Assert.Equal((2d, -3d), (path[1].X, path[1].Y));
        Assert.Equal((PathCommandKind.ArcTo, 10d, 6d, 2d, 2d, true, true), (path[2].Kind, path[2].X, path[2].Y, path[2].X1, path[2].Y1, path[2].LargeArc, path[2].Sweep));
        Assert.Equal((1d, 2d, 3d, 4d, 5d, 6d), (path[3].X1, path[3].Y1, path[3].X2, path[3].Y2, path[3].X, path[3].Y));
        Assert.Equal(PathCommandKind.Close, path[4].Kind);
    }

    [Fact]
    public void RelativeCommandsAddToTheCurrentPoint()
    {
        IReadOnlyList<PathCommand> path = IconPath.Parse("M10 10l2 3h1v-4");

        Assert.Equal([(10d, 10d), (12d, 13d), (13d, 13d), (13d, 9d)], path.Select(command => (command.X, command.Y)));
    }
}
