using System.Text.Json;
using Player.Application;
using Xunit;

namespace Player.Application.Tests;

/// <summary>
/// The generated serializer (for Native AOT) writes the same documents as the
/// reflection one the Avalonia app used, so existing files keep loading.
/// </summary>
public sealed class JsonFormatTests
{
    private static readonly JsonSerializerOptions Reflection = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [Fact]
    public void SettingsAreWrittenAsBefore()
    {
        PlayerSettings settings = PlayerSettings.Default with
        {
            ShortcutOverrides = new Dictionary<string, string> { ["TogglePause"] = "K" },
            NormalizationMaximumLevel = 2.5,
        };

        Assert.Equal(JsonSerializer.Serialize(settings, Reflection), JsonSerializer.Serialize(settings, ConicJsonContext.Default.PlayerSettings));
    }

    [Fact]
    public void HistoryIsWrittenAsBefore()
    {
        MediaHistoryService history = new(new MemoryHistory(), () => new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        history.RecordOpened(new MediaSource(@"C:\videos\movie.mkv", MediaSourceKind.File, "movie.mkv"), enabled: true);

        Assert.Equal(
            JsonSerializer.Serialize(new MediaHistoryDocument(MediaHistoryDocument.CurrentVersion, [.. history.Recent], [.. history.Resume], [.. history.Favorites]), Reflection),
            JsonSerializer.Serialize(new MediaHistoryDocument(MediaHistoryDocument.CurrentVersion, [.. history.Recent], [.. history.Resume], [.. history.Favorites]), ConicJsonContext.Default.MediaHistoryDocument));
    }

    private sealed class MemoryHistory : IMediaHistoryStorage
    {
        public string? Read() => null;
        public void WriteAtomically(string content) { }
    }
}
