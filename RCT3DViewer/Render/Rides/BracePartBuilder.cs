using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Render.Rides;

internal class BracePartBuilder(List<TrackBracePart> braces)
{
    public TrackBracePart Build(Action<BraceMeshBuilder> buildAction, Action<TrackBracePart>? partAction = null)
    {
        var builder = new BraceMeshBuilder();
        buildAction(builder);

        var part = builder.Build(partAction);
        braces.Add(part);
        return part;
    }

    public TrackBracePart Box(Vector3[] points, Action<TrackBracePart>? partAction = null)
    {
        ArgumentNullException.ThrowIfNull(points);

        if (points.Length != 8)
            throw new ArgumentException("A box requires exactly eight points.", nameof(points));

        return Build(builder => {
            builder.AppendQuad(points[0], points[3], points[2], points[1]);
            builder.AppendQuad(points[4], points[5], points[6], points[7]);
            builder.AppendQuad(points[0], points[1], points[5], points[4]);
            builder.AppendQuad(points[3], points[7], points[6], points[2]);
            builder.AppendQuad(points[0], points[4], points[7], points[3]);
            builder.AppendQuad(points[1], points[2], points[6], points[5]);
        }, partAction);
    }

    public TrackBracePart Box(Vector3 center, Vector3 halfSize, Action<TrackBracePart>? partAction = null)
    {
        var minX = center.X - halfSize.X;
        var maxX = center.X + halfSize.X;
        var minY = center.Y - halfSize.Y;
        var maxY = center.Y + halfSize.Y;
        var minZ = center.Z - halfSize.Z;
        var maxZ = center.Z + halfSize.Z;

        return Box([
            new Vector3(minX, minY, maxZ),
            new Vector3(minX, minY, minZ),
            new Vector3(maxX, minY, minZ),
            new Vector3(maxX, minY, maxZ),
            new Vector3(minX, maxY, maxZ),
            new Vector3(minX, maxY, minZ),
            new Vector3(maxX, maxY, minZ),
            new Vector3(maxX, maxY, maxZ),
        ], partAction);
    }

    public TrackBracePart Cylinder(Vector3 start, Vector3 end, float radius, int segmentCount, Action<TrackBracePart>? partAction = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(segmentCount, 3);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);

        var direction = end - start;
        if (direction.LengthSquared() <= float.Epsilon)
            throw new ArgumentException("Cylinder endpoints must be distinct.", nameof(end));

        var axis = Vector3.Normalize(direction);
        var reference = MathF.Abs(Vector3.Dot(axis, Vector3.UnitY)) < 0.99f ? Vector3.UnitY : Vector3.UnitZ;
        var radialY = Vector3.Normalize(reference - Vector3.Dot(reference, axis) * axis);
        var radialZ = Vector3.Cross(axis, radialY);

        var vertices = new TrackBraceVertex[segmentCount * 2];
        var indices = new uint[segmentCount * 6];

        for (var segment = 0; segment < segmentCount; segment++) {
            var angle = 2.0f * MathF.PI * segment / segmentCount;
            var normal = radialY * MathF.Cos(angle) + radialZ * MathF.Sin(angle);

            vertices[segment] = new TrackBraceVertex(start + radius * normal, normal);
            vertices[segment + segmentCount] = new TrackBraceVertex(end + radius * normal, normal);

            var next = (segment + 1) % segmentCount;
            var index = segment * 6;

            indices[index] = (uint)segment;
            indices[index + 1] = (uint)(segment + segmentCount);
            indices[index + 2] = (uint)(next + segmentCount);
            indices[index + 3] = (uint)segment;
            indices[index + 4] = (uint)(next + segmentCount);
            indices[index + 5] = (uint)next;
        }

        var part = new TrackBracePart(vertices, indices);
        partAction?.Invoke(part);
        braces.Add(part);
        return part;
    }
}
