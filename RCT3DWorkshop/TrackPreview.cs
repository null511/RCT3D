using RCT3D.Interop.Models;
using RCT3D.Render;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Workshop;

internal static class TrackPreview
{
    // Track data cannot hold negative heights, so pieces are built here and moved back to the origin.
    private const int BuildTile = 8;
    private const int BuildHeight = 64;

    private static readonly RctPaletteEntry[] palette = [
        new() { Red = 220, Green = 100, Blue = 45, Alpha = 255 },
        new() { Red = 220, Green = 230, Blue = 240, Alpha = 255 },
    ];

    public static TrackMeshData Build(TrackPart part, TrackPieceShape shape, TrackVariant variant,
        TrackRideConfiguration ride, out int triangles, int lod = 0, bool chainLift = false)
    {
        shape.Validate();
        var tracks = CreatePiece(variant, ride.RideType, chainLift);
        return Build(part.CreateBuilder(tracks[0].Part, shape), tracks, ride, lod, out triangles);
    }

    public static TrackMeshData BuildTurn(TrackTurnPreview turn, TrackVariant variant,
        TrackRideConfiguration ride, out int triangles, int lod, bool chainLift)
    {
        var tracks = CreatePiece(variant, ride.RideType, chainLift);
        if (turn.Banked) {
            var roll = variant.RotationEnd == 3 ? (sbyte)1 : (sbyte)-1;
            for (var i = 0; i < tracks.Length; i++) {
                tracks[i].RollBegin = roll;
                tracks[i].RollEnd = roll;
            }
        }
        TrackPieceMeshBuilder builder = turn.Banked
            ? new BankedCurveTrackPieceBuilder(variant.Type)
            : new CurveTrackPieceBuilder(variant.Type);
        return Build(builder, tracks, ride, lod, out triangles);
    }

    public static TrackRideConfiguration WithTrack(TrackRideConfiguration ride, Func<RctTrackElementData, int, RCT3D.Render.Rides.TrackPart> buildTrack)
    {
        var parts = new Dictionary<(RctTrackElementType Type, byte ChainLift, int Lod), RCT3D.Render.Rides.TrackPart>();

        RCT3D.Render.Rides.TrackPart GetPart(RctTrackElementData track, int lod)
        {
            var key = (track.Part, track.HasChainLift, lod);
            if (!parts.TryGetValue(key, out var part)) {
                part = buildTrack(track, lod);
                parts.Add(key, part);
            }
            return part;
        }

        ITrackPartGenerator[] generators = [
            new SweptRailProfileGenerator((track, lod) => GetPart(track, lod).RailProfiles) {
                GetVertexBuilder = (track, lod) => GetPart(track, lod).BuildVertex,
            },
            new TrackBraceGenerator(GetPart),
        ];
        return new TrackRideConfiguration(ride.RideType, generators, ride.SupportStyle, ride.CenterlineHeightOffset,
            ride.CenterlineVerticalOffset, ride.SupportTrackOffset, ride.GetSupportPlacements, ride.SmoothMovement,
            ride.StationBuilder, ride.TrackBankAngleDegrees, ride.PlatformSurface, ride.PlatformRailing,
            track => GetPart(track, 0).WaterPlane) {
            InvertedAnchorHeightOffset = ride.InvertedAnchorHeightOffset,
            GetSupportAttachment = ride.GetSupportAttachment,
            GetWaterVertexBuilder = track => GetPart(track, 0).BuildVertex,
        };
    }

    public static TrackMeshData BuildFlat(TrackRideConfiguration ride, out int triangles, int lod, bool chainLift, bool station)
    {
        RctTrackElementData[] tracks = [
            new() {
                TileX = BuildTile,
                TileY = BuildTile,
                BaseHeight = BuildHeight,
                Part = station ? RctTrackElementType.MiddleStation : RctTrackElementType.Flat,
                SequenceCount = 1,
                RideType = ride.RideType,
                HasChainLift = chainLift ? (byte)1 : (byte)0,
                MainPaletteIndex = 0,
                AdditionalPaletteIndex = 1,
            },
        ];
        return Build(new StraightTrackPieceBuilder(tracks[0].Part), tracks, ride, lod, out triangles);
    }

    private static TrackMeshData Build(TrackPieceMeshBuilder builder, RctTrackElementData[] tracks,
        TrackRideConfiguration ride, int lod, out int triangles)
    {
        // Ride height offsets are left out so the mesh can be measured against the model origin.
        var geometry = new TrackMeshGeometry();
        geometry.SetTrackBankAngleDegrees(ride.TrackBankAngleDegrees);
        builder.AddPiece(tracks, geometry, ride.PartGenerators, palette, lod);
        var mesh = geometry.Build();
        triangles = mesh.Indices.Length / 3;

        // The model origin is the center of the first tile at its base height.
        var tileCenter = (BuildTile + 0.5f) * WorldUnits.TileSize;
        var origin = new Vector3(tileCenter, BuildHeight * WorldUnits.HeightPerBaseUnit, tileCenter);
        for (var i = 0; i < mesh.Vertices.Length; i++)
            mesh.Vertices[i].Position -= origin;

        return mesh;
    }

    private static RctTrackElementData[] CreatePiece(TrackVariant variant, RctRideType rideType, bool chainLift)
    {
        var clearances = variant.Clearances;

        // Matches the adapter's /32 tile and /8 height conversion, relative to the first sequence.
        var origin = clearances[0];
        return clearances.Select((p, index) => new RctTrackElementData {
            TileX = BuildTile + p.X / 32,
            TileY = BuildTile + p.Y / 32,
            BaseHeight = checked((byte)(BuildHeight + p.Z / 8)),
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
            HasChainLift = chainLift ? (byte)1 : (byte)0,
            MainPaletteIndex = 0,
            AdditionalPaletteIndex = 1,
        }).ToArray();
    }
}
