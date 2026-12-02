using Player.Application;
using Player.Contracts;
using Xunit;
using Xunit.Abstractions;

namespace Conic.Engine.Vlc4.Tests;

/// <summary>The queue over VLC 4's playlist, playing the test clip in a real core.</summary>
public sealed class QueueTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly string[] Headless = ["--vout=dummy", "--aout=adummy", "--no-video-title-show", "--no-auto-preparse"];

    [SkippableFact]
    public void AQueueOpensPlaysTheFirstAndMovesOn()
    {
        string media = PlaybackTests.RequirePrerequisites();
        using Vlc4Engine engine = new(Headless);

        engine.OpenQueue([media, media]);
        PlaybackQueueState queue = WaitFor(engine, state => state.Items.Count == 2 && state.CurrentIndex == 0, "two items, the first current");
        WaitForPlayer(engine, state => state.Status == PlaybackStatus.Playing, "playing");
        Assert.All(queue.Items, item => Assert.Equal(media, item.Source));
        Assert.All(queue.Items, item => Assert.Equal("engine-smoke.mkv", item.Name));
        Assert.NotEqual(queue.Items[0].Token, queue.Items[1].Token);
        Assert.True(queue.Items[0].IsCurrent);

        engine.Next();
        WaitFor(engine, state => state.CurrentIndex == 1 && state.Items[1].IsCurrent, "the second current");
        WaitForPlayer(engine, state => state.Status == PlaybackStatus.Playing, "playing the second");

        engine.Previous();
        WaitFor(engine, state => state.CurrentIndex == 0, "back to the first");
    }

    [SkippableFact]
    public void ItemsAreAddedMovedRemovedAndCleared()
    {
        string media = PlaybackTests.RequirePrerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.Open(media);
        PlaybackQueueState one = WaitFor(engine, state => state.Items.Count == 1, "one item");

        engine.Enqueue([media, media]);
        PlaybackQueueState three = WaitFor(engine, state => state.Items.Count == 3, "three items");
        Assert.Equal(one.Items[0].Token, three.Items[0].Token);

        string first = three.Items[0].Token;
        engine.Move(first, 2);
        WaitFor(engine, state => state.Items[2].Token == first && state.Items[2].IsCurrent, "the first moved to the end, still current");

        engine.Remove(three.Items[1].Token);
        WaitFor(engine, state => state.Items.Count == 2 && state.Items.All(item => item.Token != three.Items[1].Token), "one removed");

        engine.ClearQueue();
        WaitFor(engine, state => state.Status == QueueLoadState.Empty && state.Items.Count == 0, "empty");
    }

    [SkippableFact]
    public void RepeatAndOrderAreThePlaylists()
    {
        string media = PlaybackTests.RequirePrerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.OpenQueue([media, media]);
        WaitFor(engine, state => state.Items.Count == 2, "two items");

        engine.SetRepeatMode(QueueRepeatMode.All);
        WaitFor(engine, state => state.Repeat == QueueRepeatMode.All, "repeat all");
        engine.SetOrder(QueueOrder.Random);
        WaitFor(engine, state => state.Order == QueueOrder.Random, "random");
        engine.SetRepeatMode(QueueRepeatMode.CurrentItem);
        WaitFor(engine, state => state.Repeat == QueueRepeatMode.CurrentItem, "repeat one");
    }

    [SkippableFact]
    public void RepeatAndOrderCarryToANewCore()
    {
        string media = PlaybackTests.RequirePrerequisites();
        using Vlc4Engine engine = new(Headless);
        engine.SetRepeatMode(QueueRepeatMode.All);
        engine.SetOrder(QueueOrder.Random);
        engine.OpenQueue([media, media]);
        WaitFor(engine, state => state.Items.Count == 2 && state.Repeat == QueueRepeatMode.All && state.Order == QueueOrder.Random, "the first core");

        engine.OpenArguments = ["--rate=2"];
        engine.OpenQueue([media, media]);
        WaitForPlayer(engine, state => Math.Abs(state.PlaybackRate - 2) < 0.01, "a new core");
        WaitFor(engine, state => state.Repeat == QueueRepeatMode.All && state.Order == QueueOrder.Random, "the new core");
    }

    private PlaybackQueueState WaitFor(Vlc4Engine engine, Func<PlaybackQueueState, bool> condition, string what)
    {
        DateTime deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            PlaybackQueueState state = engine.QueueState;
            if (condition(state))
            {
                output.WriteLine($"{what}: {state.Items.Count} items, current {state.CurrentIndex}");
                return state;
            }
            Thread.Sleep(50);
        }
        PlaybackQueueState last = engine.QueueState;
        throw new TimeoutException($"Not {what} within {Timeout.TotalSeconds} s; last queue: {last.Status}, {last.Items.Count} items, current {last.CurrentIndex}, {last.Repeat}, {last.Order}");
    }

    private static void WaitForPlayer(Vlc4Engine engine, Func<MediaEngineState, bool> condition, string what)
    {
        DateTime deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition(engine.State)) return;
            Thread.Sleep(50);
        }
        throw new TimeoutException($"Not {what}; last state: {engine.State}");
    }
}
