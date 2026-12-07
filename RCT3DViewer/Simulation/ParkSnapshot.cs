using RCT3D.Interop.Models;

namespace RCT3D.Simulation;

public sealed record ParkSnapshot(
    int Width,
    int Height,
    RctTileSurfaceData[] SurfaceData,
    RctTilePathData[] PathData,
    RctTreeSceneryData[] TreeData,
    RctTrackElementData[] TrackData,
    RctRideEntranceData[] RideEntranceData,
    RctPaletteEntry[] PaletteData,
    RctTileObstacleData[] ObstacleData);
