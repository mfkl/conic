using System;
using System.IO;
using System.Text.Json;

namespace Conic.Services;

/// <summary>Persists the main window's size, position and state across runs.</summary>
internal sealed class WindowGeometryStore
{

    private readonly string _path;

    public WindowGeometryStore(string path) => _path = path;

    public WindowGeometry? Load()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            return JsonSerializer.Deserialize(File.ReadAllText(_path), Player.Application.ConicJsonContext.Default.WindowGeometry);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // A corrupt or unreadable geometry file must never block startup.
            return null;
        }
    }

    public void Save(WindowGeometry geometry)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(geometry, Player.Application.ConicJsonContext.Default.WindowGeometry));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Failing to persist geometry must never block shutdown.
        }
    }
}

internal sealed record WindowGeometry(
    double Width,
    double Height,
    int? X,
    int? Y,
    string State);
