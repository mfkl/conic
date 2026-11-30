using Player.Application;
using Conic.ViewModels;
using Xunit;

namespace Conic.UITests;

/// <summary>The Messages window's list.</summary>
public sealed class MessagesTests
{
    [Fact]
    public void TheListShowsNewMessagesThatMatchTheFilter()
    {
        EngineMessageLog log = new() { Verbosity = 2 };
        MessagesViewModel messages = new(log);
        log.Add(EngineMessageType.Debug, "main", "input", "Creating an input for 'a.mp4'");
        log.Add(EngineMessageType.Debug, "videotoolbox", "decoder", "Using Video Toolbox to decode 'h264'");

        Assert.Equal(2, messages.Refresh());
        messages.Filter = "toolbox";
        Assert.Equal(["Using Video Toolbox to decode 'h264'"], messages.Messages.Select(message => message.Text));
        Assert.Equal("1 of 2 messages", messages.Summary);

        log.Add(EngineMessageType.Error, "main", "input", "Your input can't be opened");
        Assert.Equal(0, messages.Refresh());
        messages.Filter = "";
        Assert.Equal(3, messages.Messages.Count);
        Assert.Equal("3 messages", messages.Summary);
    }

    [Fact]
    public void VerbosityIsTheLogsAndClearEmptiesBoth()
    {
        EngineMessageLog log = new();
        MessagesViewModel messages = new(log);
        Assert.Equal("Errors and information", messages.SelectedVerbosity.Label);

        messages.SelectedVerbosity = messages.VerbosityChoices[2];
        Assert.Equal(2, log.Verbosity);
        log.Add(EngineMessageType.Debug, "main", "input", "one");
        messages.Refresh();
        messages.Clear();

        Assert.Empty(messages.Messages);
        Assert.Empty(log.Since(0));
        Assert.Equal("0 messages", messages.Summary);
    }

    [Fact]
    public void TheListDropsWhatTheLogNoLongerKeeps()
    {
        EngineMessageLog log = new(capacity: 2);
        MessagesViewModel messages = new(log);
        for (int index = 1; index <= 3; index++) log.Add(EngineMessageType.Error, "main", "input", $"m{index}");
        messages.Refresh();
        log.Add(EngineMessageType.Error, "main", "input", "m4");
        messages.Refresh();

        Assert.Equal(["m3", "m4"], messages.Messages.Select(message => message.Text));
    }
}

public sealed class MessageColorsTests
{
    [Fact]
    public void QuotedValuesAreSplitOutWithTheirQuotes()
    {
        Assert.Equal(
            [("using video decoder module ", false), ("\"videotoolbox\"", true), (" for ", false), ("'h264'", true)],
            MessageColors.Segments("using video decoder module \"videotoolbox\" for 'h264'"));
    }

    [Theory]
    [InlineData("Your input can't be opened")]
    [InlineData("VLC's \"unterminated")]
    [InlineData("")]
    public void ApostrophesAndUnclosedQuotesStayText(string text)
    {
        Assert.All(MessageColors.Segments(text), segment => Assert.False(segment.IsValue));
        Assert.Equal(text, string.Concat(MessageColors.Segments(text).Select(segment => segment.Text)));
    }

    [Fact]
    public void ModulesKeepOneColourAndTheCoreAndAppHaveTheirOwn()
    {
        Assert.Equal("core", MessageColors.ModuleClass("main"));
        Assert.Equal("app", MessageColors.ModuleClass("conic"));
        Assert.Equal(MessageColors.ModuleClass("videotoolbox"), MessageColors.ModuleClass("videotoolbox"));
        string[] modules = ["videotoolbox", "avcodec", "faad", "auhal", "scaletempo", "cvpx", "swscale", "mkv", "es", "freetype"];
        Assert.True(modules.Select(MessageColors.ModuleClass).Distinct().Count() >= 4, "common modules spread over the hues");
        Assert.All(modules, module => Assert.Matches("^hue[0-5]$", MessageColors.ModuleClass(module)));
    }
}
