using System.Text.Json.Serialization;
using Conic.Services;

namespace Player.Application;

/// <summary>
/// Every document Conic writes, serialized by generated code rather than
/// reflection, so Native AOT keeps it working. Names are read in any case,
/// as the reflection serializer did.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(PlayerSettings))]
[JsonSerializable(typeof(MediaHistoryDocument))]
[JsonSerializable(typeof(RememberedVolume))]
[JsonSerializable(typeof(WindowGeometry))]
[JsonSerializable(typeof(string[]))]
// The values older settings versions are migrated from, one by one.
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(double?))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
internal sealed partial class ConicJsonContext : JsonSerializerContext;
