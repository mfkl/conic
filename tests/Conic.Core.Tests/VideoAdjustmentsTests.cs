using Player.Application;
using Conic.ViewModels;
using Xunit;

namespace Conic.UITests;

public sealed class VideoAdjustmentsTests
{
    [Fact]
    public void SelectionUsesSnapshotAndWaitsForReadback()
    {
        var transport = new Transport(); var vm = new VideoAdjustmentsViewModel(transport);
        vm.Aspect = new("bogus", "Bogus");
        Assert.Empty(transport.Requests);
        vm.Aspect = vm.Aspects[1];
        Assert.Equal("4:3", Assert.Single(transport.Requests).Value);
        Assert.Equal("", vm.Aspect!.Value);
        Assert.Equal(transport.VideoAdjustments, transport.Requests[0].State);
        vm.Apply(transport.VideoAdjustments with { Aspect = "4:3" });
        Assert.Equal("4:3", vm.Aspect!.Value);
    }
    [Fact]
    public void StaleReadbackCannotRestorePreviousInputAndStopClearsChoices()
    {
        var transport = new Transport(); var vm = new VideoAdjustmentsViewModel(transport);
        vm.Apply(transport.VideoAdjustments with { MediaGeneration = 2, Aspect = "4:3" });
        vm.Apply(transport.VideoAdjustments);
        Assert.Equal("4:3", vm.Aspect!.Value);
        vm.Apply(VideoAdjustmentState.Unavailable with { QueueGeneration = 2 });
        vm.Apply(transport.VideoAdjustments);
        vm.Reset();
        Assert.False(vm.Available);
        Assert.Empty(transport.Requests);
    }
    [Fact]
    public void BindingUpdatesDoNotDispatchMutations()
    {
        var transport = new Transport(); var vm = new VideoAdjustmentsViewModel(transport);
        vm.PropertyChanged += (_, _) => vm.Aspect = vm.Aspects.LastOrDefault();
        vm.Apply(transport.VideoAdjustments);
        Assert.Empty(transport.Requests);
    }
    private sealed class Transport : IVideoAdjustmentTransport
    {
        public VideoAdjustmentState VideoAdjustments { get; } = new(1, 1, 42, [new("", "Default"), new("4:3", "4:3")], [new("", "Default")], [new("fit", "Fit")], "", "", "fit");
        public event EventHandler<VideoAdjustmentState>? VideoAdjustmentsChanged { add { } remove { } }
        public List<(VideoAdjustmentState State, string Setting, string Value)> Requests { get; } = [];
        public void SetVideoAdjustment(VideoAdjustmentState expected, string setting, string value) => Requests.Add((expected, setting, value));
    }
}
