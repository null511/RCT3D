using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RCT3D.Render.Rides.Tracks;

internal sealed record TrackPieceShape
{
    public const string VerticalLoopFileName = "vertical-loop.json";
    public const string HalfLoopFileName = "half-loop.json";
    public const string MediumHalfLoopFileName = "medium-half-loop.json";
    public const string LargeHalfLoopFileName = "large-half-loop.json";
    public const string QuarterLoopFileName = "quarter-loop.json";
    public const string CorkscrewFileName = "corkscrew.json";
    public const string LargeCorkscrewFileName = "large-corkscrew.json";
    public const float MinimumHandleRatio = 0.01f;
    public const float MaximumHandleRatio = 2.0f;

    private static readonly JsonSerializerOptions jsonOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
    };
    private static readonly ConcurrentDictionary<string, Lazy<TrackPieceShape>> runtime = new();

    public static TrackPieceShape GetRuntime(string fileName) => runtime.GetOrAdd(fileName, name => new Lazy<TrackPieceShape>(() =>
        Load(Path.Combine(AppContext.BaseDirectory, "Content", "TrackPieces", name)))).Value;

    public required int Version { get; init; }
    public required float LowerHandleRatio { get; init; }
    public required float UpperHandleRatio { get; init; }

    public void Validate()
    {
        if (Version != 1)
            throw new InvalidDataException($"Unsupported track piece definition version {Version}; expected 1.");
        ValidateRatio(LowerHandleRatio, nameof(LowerHandleRatio));
        ValidateRatio(UpperHandleRatio, nameof(UpperHandleRatio));
    }

    private static void ValidateRatio(float value, string name)
    {
        if (!float.IsFinite(value) || value < MinimumHandleRatio || value > MaximumHandleRatio)
            throw new InvalidDataException($"{name} must be finite and between {MinimumHandleRatio} and {MaximumHandleRatio} times the endpoint chord length.");
    }

    public static TrackPieceShape Load(string path) => Parse(File.ReadAllText(path));

    public static TrackPieceShape Parse(string json)
    {
        var shape = JsonSerializer.Deserialize<TrackPieceShape>(json, jsonOptions)
            ?? throw new InvalidDataException("A track piece definition must contain an object.");
        shape.Validate();
        return shape;
    }

    public void Save(string path)
    {
        Validate();
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                JsonSerializer.Serialize(stream, this, jsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}
