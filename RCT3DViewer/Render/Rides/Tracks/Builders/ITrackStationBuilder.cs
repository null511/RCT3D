using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;

namespace RCT3D.Render.Rides.Tracks.Builders;

internal interface ITrackStationBuilder
{
    RideSupportStyle? SupportStyle { get; }

    void AddStationSupports(
        RctTrackElementData track,
        IRideSupportMeshBuilder supportBuilder,
        RideSupportMeshGeometry geometry,
        RctTileSurfaceData surface,
        MapOccupancyMap occupancy,
        TrackRgba8 supportColor);

    void AddStationTile(
        RctTrackElementType trackType,
        int tileX,
        int tileY,
        byte direction,
        byte baseHeight,
        TrackMeshGeometry geometry,
        TrackRgba8 supportColor,
        StationSideOpenings sideOpenings);
}

[Flags]
internal enum StationSideOpenings : byte
{
    None = 0,
    NegativeSide = 1,
    PositiveSide = 2,
}
