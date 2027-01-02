using RCT3D.Render.Rides.Tracks;
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RCT3D.Render.Rides;

internal enum RailShapeType
{
    Circle,
    Box,
    Polyline,
}

internal sealed class RailPoint
{
    public required float X { get; set; }
    public required float Y { get; set; }

    public RailPoint Clone() => (RailPoint)MemberwiseClone();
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
    public const int MaximumPoints = 64;

    public string? Name { get; set; }
    public required RailShapeType Type { get; init; }
    public required float X { get; set; }
    public required float Y { get; set; }
    public float? Radius { get; set; }
    public int? Segments { get; set; }
    public float? Width { get; set; }
    public float? Height { get; set; }
    public float? CornerRadius { get; set; }
    public List<int>? LodLevels { get; set; }
    public List<int?>? LodSegments { get; set; }
    public List<float?>? LodCornerRadii { get; set; }
    /// <summary>
    /// Polyline vertices relative to X/Y. Faces point to the right of the direction of travel (+X right, +Y up),
    /// so a counter-clockwise loop faces outwards.
    /// </summary>
    public List<RailPoint>? Points { get; set; }
    public bool? Closed { get; set; }
    public TrackRailSwatch Swatch { get; set; } = TrackRailSwatch.Main;
    /// <summary>Fixed "#RRGGBB" color, used when the swatch is <see cref="TrackRailSwatch.None"/>.</summary>
    public string? Color { get; set; }
    public byte Roughness { get; set; } = 100;
    public byte Metalness { get; set; }
    /// <summary>Also emits a copy reflected across X = 0.</summary>
    public bool Mirror { get; set; }
    public bool ChainLiftOnly { get; set; }
    public bool? Station { get; set; }

    public RailShape Clone()
    {
        var copy = (RailShape)MemberwiseClone();
        copy.Points = Points?.Select(point => point.Clone()).ToList();
        copy.LodLevels = LodLevels?.ToList();
        copy.LodSegments = LodSegments?.ToList();
        copy.LodCornerRadii = LodCornerRadii?.ToList();
        return copy;
    }

    public static int MinimumPoints(bool closed) => closed ? 3 : 2;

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
                if (CornerRadius is { } cornerRadius && (!float.IsFinite(cornerRadius) || cornerRadius < 0 || cornerRadius >= MathF.Min(Width!.Value, Height!.Value) * 0.5f))
                    throw new InvalidDataException("Rail shape CornerRadius must be non-negative and less than half the smaller box dimension.");
                break;
            case RailShapeType.Polyline:
                ValidatePolyline();
                break;
            default:
                throw new InvalidDataException($"Unknown rail shape type {Type}.");
        }

        ValidateLodLevels(LodLevels);
        if (LodSegments is not null) {
            if (Type != RailShapeType.Circle)
                throw new InvalidDataException("LodSegments can only be used on circle shapes.");
            if (LodSegments.Count != TrackLod.Count)
                throw new InvalidDataException($"LodSegments must contain exactly {TrackLod.Count} entries.");
            foreach (var segments in LodSegments)
                if (segments is not null)
                    ValidateRange(segments, MinimumSegments, MaximumSegments, nameof(LodSegments));
        }
        if (LodCornerRadii is not null) {
            if (Type != RailShapeType.Box)
                throw new InvalidDataException("LodCornerRadii can only be used on box shapes.");
            if (LodCornerRadii.Count != TrackLod.Count)
                throw new InvalidDataException($"LodCornerRadii must contain exactly {TrackLod.Count} entries.");
            var limit = MathF.Min(Width!.Value, Height!.Value) * 0.5f;
            foreach (var radius in LodCornerRadii) {
                if (radius is { } value && (!float.IsFinite(value) || value < 0 || value >= limit))
                    throw new InvalidDataException("Rail shape LodCornerRadii entries must be non-negative and less than half the smaller box dimension.");
            }
        }

        if (!Enum.IsDefined(Swatch))
            throw new InvalidDataException($"Unknown rail swatch {Swatch}.");

        if (Color is not null || Swatch == TrackRailSwatch.None)
            ParseColor(Color);
    }

    public static void ValidateLodLevels(List<int>? levels)
    {
        if (levels is not null && levels.Any(level => level < 0 || level >= TrackLod.Count))
            throw new InvalidDataException($"LOD levels must be between 0 and {TrackLod.Count - 1}.");
    }

    private void ValidatePolyline()
    {
        if (Closed is not { } closed)
            throw new InvalidDataException("A polyline rail shape must define closed.");

        if (Points is null || Points.Count < MinimumPoints(closed) || Points.Count > MaximumPoints)
            throw new InvalidDataException($"A{(closed ? " closed" : "n open")} polyline rail shape needs {MinimumPoints(closed)} to {MaximumPoints} points.");

        for (var i = 0; i < Points.Count; i++) {
            if (Points[i] is not { } point)
                throw new InvalidDataException("A rail shape point cannot be null.");

            ValidateRange(point.X, -MaximumOffset, MaximumOffset, $"point {i + 1} X");
            ValidateRange(point.Y, -MaximumOffset, MaximumOffset, $"point {i + 1} Y");
        }

        // A zero-length edge has no normal.
        for (var i = 0; i < (closed ? Points.Count : Points.Count - 1); i++) {
            var next = (i + 1) % Points.Count;

            if (Points[i].X == Points[next].X && Points[i].Y == Points[next].Y)
                throw new InvalidDataException($"Rail shape points {i + 1} and {next + 1} must differ.");
        }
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

internal sealed class RailProfileVariant
{
    public required List<RailShape> Shapes { get; init; }
}

internal sealed class RideRailProfile
{
    public const string CorkscrewRollerCoasterFileName = "corkscrew-roller-coaster.json";

    private static readonly JsonSerializerOptions jsonOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Converters = {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
        },
    };

    private static readonly ConcurrentDictionary<string, Lazy<RideRailProfile>> runtime = new();

    public required int Version { get; init; }
    public required List<RailShape> Shapes { get; init; }
    public Dictionary<string, RailProfileVariant>? Variants { get; set; }
    public BraceProfile? Braces { get; set; }

    public static RideRailProfile GetRuntime(string fileName) => runtime.GetOrAdd(fileName, name => new Lazy<RideRailProfile>(() =>
        Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "Rides", name))))).Value;

    public void Append(TrackPart part, int lod, bool hasChainLift, bool isStation) => AppendLod(part, Shapes, lod, hasChainLift, isStation);

    /// <summary>Appends a named variant selected by the track builder; names are case-sensitive.</summary>
    public void Append(TrackPart part, int lod, bool hasChainLift, string variantName, bool isStation)
    {
        ArgumentNullException.ThrowIfNull(variantName);

        if (Variants is null || !Variants.TryGetValue(variantName, out var variant))
            throw new KeyNotFoundException($"Ride rail profile variant '{variantName}' does not exist.");

        AppendLod(part, variant.Shapes, lod, hasChainLift, isStation);
    }

    private static void AppendLod(TrackPart part, List<RailShape> shapes, int lod, bool hasChainLift, bool isStation)
    {
        if (lod < 0 || lod >= TrackLod.Count)
            throw new ArgumentOutOfRangeException(nameof(lod));

        foreach (var source in shapes) {
            if ((source.LodLevels is not null && !source.LodLevels.Contains(lod))
                || (source.ChainLiftOnly && !hasChainLift) || (source.Station is { } station && station != isStation)) continue;

            var shape = source.Clone();
            shape.Segments = source.LodSegments?[lod] ?? source.Segments;
            shape.CornerRadius = source.LodCornerRadii?[lod] ?? source.CornerRadius;
            Append(part, shape, mirrored: false);

            // A polyline can be asymmetric about its own origin, so it mirrors even at X = 0.
            if (shape.Mirror && (shape.X != 0.0f || shape.Type == RailShapeType.Polyline))
                Append(part, shape, mirrored: true);
        }
    }

    private static void Append(TrackPart part, RailShape shape, bool mirrored)
    {
        var x = mirrored ? -shape.X : shape.X;

        switch (shape.Type) {
            case RailShapeType.Circle:
                part.AppendRailPart.Circle(x, shape.Y, shape.Radius!.Value, shape.Segments!.Value, Apply);
                break;
            case RailShapeType.Box:
                if (shape.CornerRadius is > 0)
                    part.AppendRailPart.BoxRounded(x, shape.Y, shape.Width!.Value * 0.5f, shape.Height!.Value * 0.5f, shape.CornerRadius.Value, Apply);
                else
                    part.AppendRailPart.Box(x, shape.Y, shape.Width!.Value * 0.5f, shape.Height!.Value * 0.5f, Apply);
                break;
            case RailShapeType.Polyline:
                var sign = mirrored ? -1.0f : 1.0f;
                var vertices = shape.Points!.Select(point => new Vector2(x + point.X * sign, shape.Y + point.Y)).ToArray();
                // Reflection flips the facing; reversing the order restores it.
                if (mirrored) Array.Reverse(vertices);
                var polyline = new TrackRailProfileShape(vertices, shape.Closed!.Value);
                Apply(polyline);
                part.RailProfiles.Add(polyline);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }

        return;

        void Apply(TrackRailProfileShape profile) {
            profile.Swatch = shape.Swatch;

            if (shape.Swatch == TrackRailSwatch.None)
                profile.Color = RailShape.ParseColor(shape.Color);

            profile.Specular = new TrackRailSpecularData(shape.Roughness, shape.Metalness);
        }
    }

    public void Validate()
    {
        if (Version != 2)
            throw new InvalidDataException($"Unsupported ride rail profile version {Version}; expected 2.");

        ValidateShapes(Shapes);
        Braces?.Validate();

        if (Variants is null) return;

        foreach (var (name, variant) in Variants) {
            if (string.IsNullOrWhiteSpace(name) || name != name.Trim())
                throw new InvalidDataException("A rail profile variant name must not be empty or have surrounding whitespace.");

            if (variant is null)
                throw new InvalidDataException($"Rail profile variant '{name}' cannot be null.");

            ValidateShapes(variant.Shapes);
        }
    }

    private static void ValidateShapes(List<RailShape> shapes)
    {
        if (shapes is null)
            throw new InvalidDataException("A ride rail profile must define a shape list.");

        foreach (var shape in shapes) {
            if (shape is null)
                throw new InvalidDataException("A rail shape cannot be null.");

            shape.Validate();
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
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";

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
