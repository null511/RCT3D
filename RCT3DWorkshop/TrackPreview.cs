using RCT3D.Interop.Models;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Tracks;

namespace RCT3D.Workshop;

internal static class TrackPreview
{
    private static readonly RctPaletteEntry[] palette = [
        new() { Red = 220, Green = 100, Blue = 45, Alpha = 255 },
        new() { Red = 220, Green = 230, Blue = 240, Alpha = 255 },
    ];

    public static TrackMeshData Build(TrackPart part, TrackPieceShape shape, TrackVariant variant,
        TrackRideConfiguration ride, out int triangles)
    {
        shape.Validate();
        var tracks = CreatePiece(variant, ride.RideType);
        var geometry = new TrackMeshGeometry {
            CenterlineVerticalOffset = ride.CenterlineVerticalOffset,
            InvertedAnchorHeightOffset = ride.InvertedAnchorHeightOffset,
        };
        geometry.SetVerticalOffset(ride.CenterlineHeightOffset);
        geometry.SetTrackBankAngleDegrees(ride.TrackBankAngleDegrees);
        var builder = part.CreateBuilder(tracks[0].Part, shape);
        builder.AddPiece(tracks, geometry, ride.PartGenerators, palette, 0);
        var mesh = geometry.Build();
        triangles = mesh.Indices.Length / 3;
        if (triangles == 0)
            throw new InvalidDataException($"The {part.Name} piece produced no preview geometry.");

        return mesh;
    }

    private static RctTrackElementData[] CreatePiece(TrackVariant variant, RctRideType rideType)
    {
        var clearances = variant.Clearances;

        // Matches the adapter's /32 tile and /8 height conversion, relative to the first sequence.
        var origin = clearances[0];
        return clearances.Select((p, index) => new RctTrackElementData {
            TileX = 8 + p.X / 32,
            TileY = 8 + p.Y / 32,
            BaseHeight = checked((byte)(64 + p.Z / 8)),
            Part = variant.Type,
            Sequence = (byte)index,
            SequenceCount = (byte)clearances.Length,
            SequenceOffsetX = checked((sbyte)((p.X - origin.X) / 32)),
            SequenceOffsetY = checked((sbyte)((p.Y - origin.Y) / 32)),
            SequenceOffsetZ = checked((sbyte)((p.Z - origin.Z) / 8)),
            RotationBegin = 0,
            RotationEnd = variant.RotationEnd,
            SplineZBegin = checked((sbyte)(-origin.Z / 8)),
            SplineZEnd = checked((sbyte)((variant.EndZ - origin.Z) / 8)),
            RideType = rideType,
            MainPaletteIndex = 0,
            AdditionalPaletteIndex = 1,
        }).ToArray();
    }
}
