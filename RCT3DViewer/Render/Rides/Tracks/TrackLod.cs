namespace RCT3D.Render.Rides.Tracks;

internal static class TrackLod
{
    public const int Count = 3;
    public static int SubdivisionsPerTile(int lod) => lod switch {
        0 => TrackCenterlineGeometry.CurveSubdivisionsPerTile,
        1 => 5,
        2 => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(lod))
    };

    public static int MinimumSubdivisions(int lod, int highDetailMinimum) => lod switch {
        0 => highDetailMinimum,
        1 => (highDetailMinimum * 5 + 7) / 8,
        2 => (highDetailMinimum + 3) / 4,
        _ => throw new ArgumentOutOfRangeException(nameof(lod))
    };

    public static int Select(float distanceSquared, int minimumLevel, float lod1Distance, float lod2Distance)
    {
        var lod = distanceSquared < lod1Distance * lod1Distance ? 0
            : distanceSquared < lod2Distance * lod2Distance ? 1
            : 2;

        return Math.Max(lod, Math.Clamp(minimumLevel, 0, Count - 1));
    }
}
