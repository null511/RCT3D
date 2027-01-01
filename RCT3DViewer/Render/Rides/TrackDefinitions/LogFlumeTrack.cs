using RCT3D.Interop.Models;
using System.Numerics;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal static class LogFlumeTrack
{
    private const float InnerTopHalfWidth = 1.00f;
    private const float InnerBottomHalfWidth = 0.90f;
    private const float InnerTopHeight = 0.25f;
    private const float InnerBottomHeight = -0.20f;
    private const float OuterHalfWidth = 1.02f;
    private const float ReverserDiameter = 3.0f;
    private const float WaterHeight = 0.10f;
    private const float WaterEdgeInset = 0.005f;
    private const float WaterHalfWidth = InnerBottomHalfWidth + (InnerTopHalfWidth - InnerBottomHalfWidth)
        * ((WaterHeight - InnerBottomHeight) / (InnerTopHeight - InnerBottomHeight)) - WaterEdgeInset;


    public static TrackPart BuildStructure(RctTrackElementData track, int lod)
    {
        var shape = new TrackPart {
            BuildVertex = track.Part == RctTrackElementType.LogFlumeReverser ? BuildReverserVertex : null,
            WaterPlane = [
                new Vector2(-WaterHalfWidth, WaterHeight),
                new Vector2( WaterHalfWidth, WaterHeight),
            ],
        };

        return shape;
    }

    private static void BuildReverserVertex(ref Vector3 position, ref Vector3 normal, float progress, int lod)
    {
        if (progress is <= 0.0f or >= 1.0f) return;

        const float amplitude = (ReverserDiameter / (2.0f * OuterHalfWidth) - 1.0f) * 0.5f;
        var (sin, cos) = MathF.SinCos(MathF.Tau * progress);
        var scale = 1.0f + amplitude * (1.0f - cos);
        var scaleSlope = (amplitude * MathF.Tau / WorldUnits.TileSize) * sin;

        // Transform the normal by the inverse transpose of the width deformation.
        normal.X /= scale;
        normal.Z -= position.X * scaleSlope * normal.X;
        position.X *= scale;
    }
}
