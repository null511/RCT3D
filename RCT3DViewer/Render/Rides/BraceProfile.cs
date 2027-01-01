using RCT3D.Render.Rides.Tracks;
using System.Numerics;
using System.Text.Json.Serialization;

namespace RCT3D.Render.Rides;

internal sealed class BracePoint
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }

    [JsonIgnore]
    public Vector3 Position => new(X, Y, Z);
    public BracePoint Clone() => (BracePoint)MemberwiseClone();
}

internal sealed class BraceTriangle
{
    public int A { get; set; }
    public int B { get; set; }
    public int C { get; set; }
    public BraceTriangle Clone() => (BraceTriangle)MemberwiseClone();
}

internal sealed class BraceMesh
{
    public string? Name { get; set; }
    public List<BracePoint> Vertices { get; set; } = [];
    public List<BraceTriangle> Triangles { get; set; } = [];
    public bool Smooth { get; set; }
    public TrackRailSwatch Swatch { get; set; } = TrackRailSwatch.Main;
    public string? Color { get; set; }
    public byte Roughness { get; set; } = 100;
    public byte Metalness { get; set; }
    public bool ChainLiftOnly { get; set; }
    public bool? Station { get; set; }
    public List<int>? LodLevels { get; set; }

    public BraceMesh Clone() => new() {
        Name = Name,
        Vertices = Vertices.Select(point => point.Clone()).ToList(),
        Triangles = Triangles.Select(triangle => triangle.Clone()).ToList(),
        Smooth = Smooth, Swatch = Swatch, Color = Color, Roughness = Roughness, Metalness = Metalness,
        ChainLiftOnly = ChainLiftOnly, Station = Station, LodLevels = LodLevels?.ToList(),
    };

    public void Validate()
    {
        if (Vertices is null || Triangles is null)
            throw new InvalidDataException("A brace mesh must have vertex and triangle lists.");

        RailShape.ValidateLodLevels(LodLevels);
        if (!Enum.IsDefined(Swatch))
            throw new InvalidDataException($"Unknown brace swatch {Swatch}.");

        if (Color is not null || Swatch == TrackRailSwatch.None)
            RailShape.ParseColor(Color);

        foreach (var point in Vertices) {
            if (point is null || !float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)
                || MathF.Abs(point.X) > RailShape.MaximumOffset || MathF.Abs(point.Y) > RailShape.MaximumOffset || MathF.Abs(point.Z) > RailShape.MaximumOffset)
                throw new InvalidDataException($"Brace coordinates must be finite and within +/-{RailShape.MaximumOffset}.");
        }

        foreach (var triangle in Triangles) {
            if (triangle is null || triangle.A < 0 || triangle.B < 0 || triangle.C < 0
                || triangle.A >= Vertices.Count || triangle.B >= Vertices.Count || triangle.C >= Vertices.Count)
                throw new InvalidDataException("Brace triangle indices must reference existing vertices.");

            if (FaceNormal(triangle).LengthSquared() <= 1e-12f)
                throw new InvalidDataException("Brace triangles must have nonzero area.");
        }
    }

    private Vector3 FaceNormal(BraceTriangle triangle) => Vector3.Cross(
        Vertices[triangle.C].Position - Vertices[triangle.A].Position,
        Vertices[triangle.B].Position - Vertices[triangle.A].Position);

    public TrackBracePart Build()
    {
        Validate();

        var vertices = new List<TrackBraceVertex>();
        var indices = new List<uint>();
        var sums = new Vector3[Vertices.Count];

        if (Smooth) {
            foreach (var triangle in Triangles) {
                var normal = FaceNormal(triangle);
                sums[triangle.A] += normal;
                sums[triangle.B] += normal;
                sums[triangle.C] += normal;
            }
        }

        foreach (var triangle in Triangles) {
            var normal = Vector3.Normalize(FaceNormal(triangle));

            foreach (var index in new[] { triangle.A, triangle.B, triangle.C }) {
                var sum = sums[index];
                var vertexNormal = Smooth && sum.LengthSquared() > 1e-12f ? Vector3.Normalize(sum) : normal;
                indices.Add((uint)vertices.Count);
                vertices.Add(new TrackBraceVertex(Vertices[index].Position, vertexNormal));
            }
        }

        return new TrackBracePart(vertices.ToArray(), indices.ToArray()) {
            Swatch = Swatch,
            Color = Swatch == TrackRailSwatch.None ? RailShape.ParseColor(Color) : TrackRgba8.White,
            Specular = new TrackRailSpecularData(Roughness, Metalness),
        };
    }
}

internal sealed class BraceProfile
{
    public float Interval { get; set; } = 0.6f;
    public List<BraceMesh> Meshes { get; set; } = [];

    public BraceProfile Clone() => new() {
        Interval = Interval,
        Meshes = Meshes.Select(mesh => mesh.Clone()).ToList()
    };

    public void Validate()
    {
        if (!float.IsFinite(Interval) || Interval < 0.01f || Interval > 100f)
            throw new InvalidDataException("Brace interval must be between 0.01 and 100.");

        if (Meshes is null)
            throw new InvalidDataException("A brace profile must have a mesh list.");

        foreach (var mesh in Meshes) {
            if (mesh is null) throw new InvalidDataException("A brace mesh cannot be null.");
            mesh.Validate();
        }
    }

    public void Apply(TrackPart part, int lod, bool isStation, bool hasChainLift)
    {
        if (lod < 0 || lod >= TrackLod.Count)
            throw new ArgumentOutOfRangeException(nameof(lod));
        Validate();

        part.BraceParts.Clear();
        part.BraceInterval = Interval;

        foreach (var mesh in Meshes)
            if ((mesh.LodLevels is null || mesh.LodLevels.Contains(lod)) && mesh.Triangles.Count != 0
                && (!mesh.ChainLiftOnly || hasChainLift) && (mesh.Station is not { } station || station == isStation))
                part.BraceParts.Add(mesh.Build());
    }
}