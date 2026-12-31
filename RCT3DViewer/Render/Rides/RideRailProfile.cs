using RCT3D.Render.Rides.Tracks;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RCT3D.Render.Rides;

internal enum RailShapeType
{
    Circle,
    Box,
}

internal sealed class RailShape
{
    public const float MaximumOffset = 5.0f;
    public const float MinimumRadius = 0.005f;
    public const float MaximumRadius = 2.0f;
    public const float MinimumSize = 0.01f;
    public const float MaximumSize = 6.0f;
    public const int MinimumSegments = 3;
    public const int MaximumSegments = 32;

    public required RailShapeType Type { get; init; }
    public required float X { get; set; }
    public required float Y { get; set; }
    public float? Radius { get; set; }
    public int? Segments { get; set; }
    public float? Width { get; set; }
    public float? Height { get; set; }
    public TrackRailSwatch Swatch { get; set; } = TrackRailSwatch.Main;
    /// <summary>Fixed "#RRGGBB" color, used when the swatch is <see cref="TrackRailSwatch.None"/>.</summary>
    public string? Color { get; set; }
    public byte Roughness { get; set; } = 100;
    public byte Metalness { get; set; }
    /// <summary>Also emits a copy reflected across X = 0.</summary>
    public bool Mirror { get; set; }
    public bool ChainLiftOnly { get; set; }

    public RailShape Clone() => (RailShape)MemberwiseClone();

    public void Validate()
    {
        ValidateRange(X, -MaximumOffset, MaximumOffset, nameof(X));
        ValidateRange(Y, -MaximumOffset, MaximumOffset, nameof(Y));
        switch (Type) {
            case RailShapeType.Circle:
                ValidateRange(Radius, MinimumRadius, MaximumRadius, nameof(Radius));
                ValidateRange(Segments, MinimumSegments, MaximumSegments, nameof(Segments));
                break;
            case RailShapeType.Box:
                ValidateRange(Width, MinimumSize, MaximumSize, nameof(Width));
                ValidateRange(Height, MinimumSize, MaximumSize, nameof(Height));
                break;
            default:
                throw new InvalidDataException($"Unknown rail shape type {Type}.");
        }

        if (!Enum.IsDefined(Swatch))
            throw new InvalidDataException($"Unknown rail swatch {Swatch}.");
        if (Color is not null || Swatch == TrackRailSwatch.None)
            ParseColor(Color);
    }

    private static void ValidateRange(float? value, float minimum, float maximum, string name)
    {
        if (value is not { } number || !float.IsFinite(number) || number < minimum || number > maximum)
            throw new InvalidDataException($"Rail shape {name} must be between {minimum} and {maximum}.");
    }

    public static TrackRgba8 ParseColor(string? color)
    {
        if (color is not { Length: 7 } || color[0] != '#'
            || !uint.TryParse(color.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException("A fixed rail color must be written as #RRGGBB.");

        return new TrackRgba8((byte)(value >> 16), (byte)(value >> 8), (byte)value, 255);
    }
}

internal sealed class RailProfileLod
{
    public required List<RailShape> Shapes { get; set; }
}

internal sealed class RideRailProfile
{
    public const string CorkscrewRollerCoasterFileName = "corkscrew-roller-coaster.json";

    private static readonly JsonSerializerOptions jsonOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        WriteIndented = true,
    };
    private static readonly ConcurrentDictionary<string, Lazy<RideRailProfile>> runtime = new();

    public required int Version { get; init; }
    public required List<RailProfileLod> Lods { get; init; }

    public static RideRailProfile GetRuntime(string fileName) => runtime.GetOrAdd(fileName, name => new Lazy<RideRailProfile>(() =>
        Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "Rides", name))))).Value;

    public void Append(TrackPart part, int lod, bool hasChainLift)
    {
        foreach (var shape in Lods[lod].Shapes) {
            if (shape.ChainLiftOnly && !hasChainLift) continue;

            Append(part, shape, shape.X);
            if (shape.Mirror && shape.X != 0.0f)
                Append(part, shape, -shape.X);
        }
    }

    private static void Append(TrackPart part, RailShape shape, float x)
    {
        void Apply(TrackRailProfileShape profile) {
            profile.Swatch = shape.Swatch;
            if (shape.Swatch == TrackRailSwatch.None)
                profile.Color = RailShape.ParseColor(shape.Color);
            profile.Specular = new TrackRailSpecularData(shape.Roughness, shape.Metalness);
        }

        if (shape.Type == RailShapeType.Circle)
            part.AppendRailPart.Circle(x, shape.Y, shape.Radius!.Value, shape.Segments!.Value, Apply);
        else
            part.AppendRailPart.Box(x, shape.Y, shape.Width!.Value * 0.5f, shape.Height!.Value * 0.5f, Apply);
    }

    public void Validate()
    {
        if (Version != 1)
            throw new InvalidDataException($"Unsupported ride rail profile version {Version}; expected 1.");
        if (Lods is null || Lods.Count != TrackLod.Count)
            throw new InvalidDataException($"A ride rail profile must define exactly {TrackLod.Count} LODs.");
        foreach (var lod in Lods) {
            if (lod?.Shapes is null)
                throw new InvalidDataException("Every LOD must define a shape list.");
            foreach (var shape in lod.Shapes) {
                if (shape is null)
                    throw new InvalidDataException("A rail shape cannot be null.");
                shape.Validate();
            }
        }
    }

    public static RideRailProfile Parse(string json)
    {
        var profile = JsonSerializer.Deserialize<RideRailProfile>(json, jsonOptions)
            ?? throw new InvalidDataException("A ride rail profile must contain an object.");
        profile.Validate();
        return profile;
    }

    public string Serialize() => JsonSerializer.Serialize(this, jsonOptions);

    public void Save(string path)
    {
        Validate();
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(temporaryPath, Serialize() + Environment.NewLine);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}
