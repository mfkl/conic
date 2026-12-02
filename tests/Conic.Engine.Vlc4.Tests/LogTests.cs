using Player.Application;
using Xunit;

namespace Conic.Engine.Vlc4.Tests;

public sealed class LogTests
{
    [SkippableFact]
    public void KeepsVlcsFormattedMessages()
    {
        string media = PlaybackTests.RequirePrerequisites();
        Vlc4Log.Messages.Verbosity = EngineMessageLog.MaximumVerbosity;
        long before = Vlc4Log.Messages.LastSequence;
        using Vlc4Engine engine = new(["--vout=dummy", "--aout=adummy", "--no-video-title-show", "--no-auto-preparse"]);
        engine.Open(media);

        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (!Vlc4Log.Messages.Since(before).Any(message => message.Text.Contains("engine-smoke.mkv")))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"{Vlc4Log.Messages.Since(before).Count} messages, none naming the clip.");
            Thread.Sleep(50);
        }
        IReadOnlyList<EngineMessage> messages = Vlc4Log.Messages.Since(before);
        Assert.All(messages, message => Assert.NotEmpty(message.Module));
        Assert.DoesNotContain(messages, message => message.Text.Contains("%s"));
    }
}
