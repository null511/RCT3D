using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;
using Serilog;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.Rides.Tracks;

internal sealed class TrackMeshBuilder
{
    private readonly Dictionary<RctRideType, TrackRideConfiguration> rideConfigurations;
    private readonly TrackPieceBuilderCatalog pieceBuilders = TrackPieceBuilderCatalog.Shared;
    private readonly RidePlatformBuilder ridePlatformBuilder = new();


    public TrackMeshBuilder(IEnumerable<TrackRideConfiguration>? rideConfigurations = null)
    {
        this.rideConfigurations = (rideConfigurations ?? TrackRideConfigurations.All)
            .ToDictionary(configuration => configuration.RideType);
    }

    private static bool TryValidateTrackElement(
        in RctTrackElementData track,
        int mapWidth,
        int mapHeight,
        out string reason)
    {
        if ((uint)track.TileX >= (uint)mapWidth || (uint)track.TileY >= (uint)mapHeight) {
            reason = $"tile ({track.TileX}, {track.TileY}) is outside the {mapWidth}x{mapHeight} map";
            return false;
        }

        if (track.Direction > 3) {
            reason = $"direction {track.Direction} is invalid";
            return false;
        }

        if (track.SequenceCount == 0 || track.Sequence >= track.SequenceCount) {
            reason = $"sequence {track.Sequence} is invalid for sequence count {track.SequenceCount}";
            return false;
        }

        if (track.IsRidePlatformBase > 1) {
            reason = $"ride platform marker {track.IsRidePlatformBase} is invalid";
            return false;
        }

        var bottomHeight = track.BaseHeight * WorldUnits.HeightPerBaseUnit;
        var topHeight = track.ClearanceHeight * WorldUnits.HeightPerBaseUnit;
        if (!float.IsFinite(bottomHeight) || !float.IsFinite(topHeight) || topHeight < bottomHeight) {
            reason = $"obstacle height interval is invalid (base {track.BaseHeight}, clearance {track.ClearanceHeight})";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public TrackMeshBuildData Build(
        ReadOnlySpan<RctTrackElementData> trackElements,
        ReadOnlySpan<RctTilePathData> pathElements,
        ReadOnlySpan<RctRideEntranceData> entrances,
        ReadOnlySpan<RctTileSurfaceData> surfaces,
        MapOccupancyMap occupancy,
        int mapWidth,
        int mapHeight,
        ReadOnlySpan<RctPaletteEntry> palette,
        Action<int, int>? reportProgress = null)
    {
        if (mapWidth < 0 || mapHeight < 0)
            throw new ArgumentOutOfRangeException(nameof(mapWidth));

        if (surfaces.Length < checked(mapWidth * mapHeight))
            throw new InvalidDataException("OpenRCT2 returned fewer terrain surfaces than the map dimensions require.");

        if (occupancy.Width != mapWidth || occupancy.Height != mapHeight)
            throw new InvalidDataException("The occupancy map dimensions do not match the terrain map.");

        var validTrackElements = new List<RctTrackElementData>(trackElements.Length);
        foreach (ref readonly var track in trackElements) {
            if (!TryValidateTrackElement(track, mapWidth, mapHeight, out var reason)) {
                Log.Warning(
                    "Skipping invalid track element: {Reason}; ride ID {RideId}, ride type {RideType}, part {Part}, tile ({TileX}, {TileY}), direction {Direction}, sequence {Sequence}/{SequenceCount}, base {BaseHeight}, clearance {ClearanceHeight}",
                    reason, track.RideId, track.RideType, track.Part, track.TileX, track.TileY, track.Direction,
                    track.Sequence, track.SequenceCount, track.BaseHeight, track.ClearanceHeight);

                continue;
            }

            validTrackElements.Add(track);
        }

        var filteredTrackElements = CollectionsMarshal.AsSpan(validTrackElements);
        var visibility = new TrackPieceVisibility(filteredTrackElements);

        foreach (ref readonly var path in pathElements) {
            if ((uint)path.TileX >= (uint)mapWidth || (uint)path.TileY >= (uint)mapHeight)
                throw new InvalidDataException($"OpenRCT2 returned a path outside the {mapWidth}x{mapHeight} map.");

            occupancy.AddPath(path);
        }

        foreach (ref readonly var track in filteredTrackElements)
            occupancy.AddTrack(track);

        var entranceSideOpenings = BuildEntranceSideOpenings(filteredTrackElements, entrances);
        var pieces = new Dictionary<TrackPieceKey, List<RctTrackElementData>>();

        foreach (ref readonly var track in filteredTrackElements) {
            if (!rideConfigurations.TryGetValue(track.RideType, out var configuration)) continue;

            if (configuration.DirectMeshBuilder is { } directBuilder
                ? !directBuilder.Supports(track.Part)
                : !pieceBuilders.TryResolve(track.Part, out _)) continue;

            var key = TrackPieceKey.FromTrack(track);

            if (!pieces.TryGetValue(key, out var pieceElements)) {
                pieceElements = new List<RctTrackElementData>(track.SequenceCount);
                pieces.Add(key, pieceElements);
            }

            pieceElements.Add(track);
        }

        var pieceLocations = pieces
            .Where(piece => piece.Value.Any(track => track.Sequence == 0))
            .Select(piece => new TrackPieceLocation(
                piece.Key.RideId, piece.Key.RideType, piece.Key.TrackType,
                piece.Key.OriginTileX, piece.Key.OriginTileY, piece.Key.OriginBaseHeight))
            .ToHashSet();

        var lodGeometry = new TrackMeshGeometry[TrackLod.Count];
        for (var lod = 0; lod < lodGeometry.Length; lod++)
            lodGeometry[lod] = new TrackMeshGeometry();
        var geometry = lodGeometry[0];
        var waterGeometry = new WaterPlaneMeshGeometry();
        var supportGeometry = new RideSupportMeshGeometry[TrackLod.Count];
        for (var lod = 0; lod < supportGeometry.Length; lod++)
            supportGeometry[lod] = new RideSupportMeshGeometry();
        var rideCenterlines = new List<TrackCenterlinePiece>();
        var piecesByRegion = new Dictionary<RenderRegionCoordinate, List<(TrackPieceKey Key, TrackRideConfiguration Configuration, List<RctTrackElementData> Elements)>>();
        var incompletePieceCount = 0;
        var incompletePieceSamples = new List<string>(3);
        var skippedSupportCount = 0;

        foreach (var (key, pieceElements) in pieces) {
            pieceElements.Sort((left, right) => left.Sequence.CompareTo(right.Sequence));
            var configuration = rideConfigurations[key.RideType];
            var requiresCompletePiece = configuration.DirectMeshBuilder is not null
                || pieceBuilders.TryResolve(key.TrackType, out var pieceBuilder) && pieceBuilder.RequiresCompletePiece;

            if (requiresCompletePiece && !HasCompletePieceSequences(pieceElements)) {
                incompletePieceCount++;
                if (incompletePieceSamples.Count < 3)
                    incompletePieceSamples.Add($"{key.TrackType} for ride {key.RideId} at ({key.OriginTileX}, {key.OriginTileY}), {pieceElements.Count}/{pieceElements[0].SequenceCount} elements");
            }

            var region = new RenderRegionCoordinate(
                Math.Clamp(key.OriginTileX / RenderRegionLayout.RegionSizeInTiles, 0, Math.Max(0, RenderRegionLayout.GetRegionCount(mapWidth) - 1)),
                Math.Clamp(key.OriginTileY / RenderRegionLayout.RegionSizeInTiles, 0, Math.Max(0, RenderRegionLayout.GetRegionCount(mapHeight) - 1)));
            
            if (!piecesByRegion.TryGetValue(region, out var regionPieces)) {
                regionPieces = new List<(TrackPieceKey, TrackRideConfiguration, List<RctTrackElementData>)>();
                piecesByRegion.Add(region, regionPieces);
            }

            regionPieces.Add((key, configuration, pieceElements));
        }

        var platformTilesByRegion = ridePlatformBuilder.BuildTilesByRegion(
            filteredTrackElements, entrances, rideConfigurations, visibility, mapWidth, mapHeight);
        var mazeTilesByRegion = validTrackElements
            .Where(track => track.Part == RctTrackElementType.Maze && visibility.IsVisible(track))
            .GroupBy(track => new RenderRegionCoordinate(
                track.TileX / RenderRegionLayout.RegionSizeInTiles,
                track.TileY / RenderRegionLayout.RegionSizeInTiles))
            .ToDictionary(group => group.Key, group => group.ToArray());
        var mazeSupportBuilder = RideSupportMeshBuilders.Resolve(RideSupportStyle.WoodenTruss)!;
        var mazeSupportPlacements = new List<TrackSupportPlacement>();

        var regionCount = RenderRegionLayout.GetRegionCount(mapWidth) * RenderRegionLayout.GetRegionCount(mapHeight);
        var completedRegions = 0;
        reportProgress?.Invoke(0, regionCount);
        foreach (var region in RenderRegionLayout.Enumerate(mapWidth, mapHeight)) {
            if (!piecesByRegion.TryGetValue(region, out var regionPieces))
                regionPieces = [];
            if (!platformTilesByRegion.TryGetValue(region, out var platformTiles))
                platformTiles = [];
            if (!mazeTilesByRegion.TryGetValue(region, out var mazeTiles))
                mazeTiles = [];
            if (regionPieces.Count == 0 && platformTiles.Count == 0 && mazeTiles.Length == 0) {
                reportProgress?.Invoke(++completedRegions, regionCount);
                continue;
            }

            foreach (var mesh in lodGeometry)
                mesh.BeginRegion(region);
            waterGeometry.BeginRegion(region);
            foreach (var mesh in supportGeometry)
                mesh.BeginRegion(region);

            foreach (var track in mazeTiles) {
                var surface = surfaces[checked(track.TileY * mapWidth + track.TileX)];
                var trackBaseHeight = track.BaseHeight * WorldUnits.HeightPerBaseUnit;
                var bottomHeight = GetLowestSurfaceCornerHeight(surface);
                var position = new Vector3((track.TileX + 0.5f) * WorldUnits.TileSize, trackBaseHeight,
                    (track.TileY + 0.5f) * WorldUnits.TileSize);
                var anchor = new TrackSupportAnchor(position, TrackCenterlineGeometry.GetDirection(track.Direction), track.TileX, track.TileY);
                if (occupancy.TryGetHighestIntersection(track.TileX, track.TileY, bottomHeight, trackBaseHeight, track, out var highestObstacleTop))
                    anchor = anchor with { SupportBaseHeight = highestObstacleTop };
                mazeSupportBuilder.GetDefaultSupportPlacements(track, mazeSupportPlacements);
                foreach (var placement in mazeSupportPlacements) {
                    var color = GetPaletteColor(track.SupportPaletteIndex, palette);
                    for (var lod = 0; lod < supportGeometry.Length; lod++)
                        mazeSupportBuilder.AddSupport(track, placement, anchor, supportGeometry[lod], surface, color, 0f, lod);
                }
            }

            foreach (ref readonly var platformTile in CollectionsMarshal.AsSpan(platformTiles)) {
                var track = platformTile.Track;
                var surfaceIndex = checked(track.TileY * mapWidth + track.TileX);
                foreach (var mesh in lodGeometry)
                    ridePlatformBuilder.AddTile(platformTile, mesh);
                for (var lod = 0; lod < supportGeometry.Length; lod++) {
                    ridePlatformBuilder.AddWoodenTrussSupport(
                        platformTile,
                        supportGeometry[lod],
                        surfaces[surfaceIndex],
                        GetPaletteColor(track.SupportPaletteIndex, palette), lod);
                }
            }

            foreach (var (key, configuration, piece) in regionPieces) {
                var track = piece[0];
                var pieceSpan = CollectionsMarshal.AsSpan(piece);
                var isVisible = visibility.IsVisible(track);
                if (configuration.DirectMeshBuilder is { } directBuilder) {
                    if (isVisible) {
                        foreach (var mesh in lodGeometry)
                            directBuilder.AddPiece(pieceSpan, pieceLocations, mesh, palette);
                    }
                    continue;
                }

                pieceBuilders.TryResolve(track.Part, out var pieceBuilder);
                var hasSupportPlacements = configuration.HasSupportPlacements;
                var invertedVariant = track.IsInvertedVariant != 0;
                var verticalOffset = configuration.CenterlineHeightOffset
                    + (invertedVariant ? configuration.InvertedAnchorHeightOffset : 0.0f);
                var pieceGeometry = isVisible ? geometry : new TrackMeshGeometry();
                pieceGeometry.SetVerticalOffset(verticalOffset);
                pieceGeometry.CenterlineVerticalOffset = configuration.CenterlineVerticalOffset;
                pieceGeometry.InvertedAnchorHeightOffset = configuration.InvertedAnchorHeightOffset;
                pieceGeometry.SetTrackBankAngleDegrees(configuration.TrackBankAngleDegrees);
                pieceGeometry.InvertedVariant = invertedVariant;
                pieceGeometry.BeginCenterlineCapture();

                try {
                    pieceBuilder.AddPiece(pieceSpan, pieceGeometry, configuration.PartGenerators, palette, 0);
                }
                finally {
                    pieceGeometry.SetVerticalOffset(0.0f);
                    pieceGeometry.CenterlineVerticalOffset = 0.0f;
                    pieceGeometry.InvertedAnchorHeightOffset = 0.0f;
                    pieceGeometry.InvertedVariant = false;
                }

                if (isVisible) {
                    for (var lod = 1; lod < lodGeometry.Length; lod++) {
                        var mesh = lodGeometry[lod];
                        mesh.SetVerticalOffset(verticalOffset);
                        mesh.CenterlineVerticalOffset = configuration.CenterlineVerticalOffset;
                        mesh.InvertedAnchorHeightOffset = configuration.InvertedAnchorHeightOffset;
                        mesh.SetTrackBankAngleDegrees(configuration.TrackBankAngleDegrees);
                        mesh.InvertedVariant = invertedVariant;
                        try {
                            pieceBuilder.AddPiece(pieceSpan, mesh, configuration.PartGenerators, palette, lod);
                        }
                        finally {
                            mesh.SetVerticalOffset(0.0f);
                            mesh.CenterlineVerticalOffset = 0.0f;
                            mesh.InvertedAnchorHeightOffset = 0.0f;
                            mesh.InvertedVariant = false;
                        }
                    }
                }

                foreach (ref readonly var stationTrack in pieceSpan) {
                    if (!isVisible || !stationTrack.Part.IsStationPlatform() || stationTrack.IsRidePlatformBase != 0) continue;
                    if (configuration.StationBuilder is not { } stationBuilder) continue;

                    var supportColor = GetPaletteColor(stationTrack.SupportPaletteIndex, palette);
                    foreach (var mesh in lodGeometry) {
                        stationBuilder.AddStationTile(
                            stationTrack.Part,
                            stationTrack.TileX,
                            stationTrack.TileY,
                            stationTrack.Direction,
                            stationTrack.BaseHeight,
                            mesh,
                            supportColor,
                            entranceSideOpenings.GetValueOrDefault((
                                stationTrack.RideId,
                                stationTrack.TileX,
                                stationTrack.TileY,
                                stationTrack.BaseHeight)));
                    }
                    if (configuration.StationSupportMeshBuilder is { } stationSupportBuilder) {
                        var surfaceIndex = checked(stationTrack.TileY * mapWidth + stationTrack.TileX);
                        for (var lod = 0; lod < supportGeometry.Length; lod++) {
                            stationBuilder.AddStationSupports(stationTrack, stationSupportBuilder, supportGeometry[lod],
                                surfaces[surfaceIndex], occupancy, supportColor, lod);
                        }
                    }
                }

                var centerlines = pieceGeometry.EndCenterlineCapture();
                var occupancyPaths = centerlines.Select(centerline => centerline.Points).ToArray();
                foreach (ref readonly var sequenceTrack in pieceSpan)
                    occupancy.AddTrackCenterlines(sequenceTrack, occupancyPaths);

                if (isVisible)
                    pieceBuilder.AddWaterPiece(pieceSpan, waterGeometry);

                if (isVisible && configuration.GetWaterPlane?.Invoke(track) is { } waterPlane) {
                    var buildVertex = configuration.GetWaterVertexBuilder?.Invoke(track);
                    foreach (var centerline in centerlines)
                        waterGeometry.AddSweptPolyline(waterPlane, centerline, buildVertex, lod: 0);
                }

                if (configuration.SmoothMovement && centerlines.Length > 0) {
                    var sequences = new TrackCenterlineSequence[centerlines.Length];
                    for (var i = 0; i < centerlines.Length; i++) {
                        var sequenceTrack = pieceSpan[0];
                        foreach (ref readonly var candidate in pieceSpan) {
                            if (candidate.Sequence != centerlines[i].Sequence) continue;
                            sequenceTrack = candidate;
                            break;
                        }

                        sequences[i] = new TrackCenterlineSequence(
                            sequenceTrack.TileX, sequenceTrack.TileY, sequenceTrack.BaseHeight, centerlines[i]);
                    }

                    rideCenterlines.Add(new TrackCenterlinePiece(
                        key.RideId,
                        track.RideType,
                        track.Part,
                        key.OriginTileX,
                        key.OriginTileY,
                        key.Direction,
                        key.OriginBaseHeight,
                        sequences));
                }

                if (isVisible && hasSupportPlacements && configuration.SupportMeshBuilder is { } supportMeshBuilder) {
                    if (centerlines.Length == 0) {
                        foreach (ref readonly var supportTrack in pieceSpan) {
                            if (!supportTrack.Part.IsStationPlatform()) skippedSupportCount++;
                        }
                        continue;
                    }

                    var placements = new List<TrackSupportPlacement>();

                    foreach (ref readonly var supportTrack in pieceSpan) {
                        if (supportTrack.Part.IsStationPlatform()) continue;

                        var attachment = configuration.GetSupportAttachment(supportTrack);
                        if (supportMeshBuilder.PlacementMode == TrackSupportPlacementMode.TrackBased) {
                            placements.Clear();
                            var centerlineLength = TryGetCenterlineForSequence(supportTrack.Sequence, centerlines, out var centerline)
                                ? GetCenterlineLength(centerline.Points) : 0f;
                            if (!float.IsFinite(centerlineLength) || centerlineLength <= float.Epsilon) {
                                skippedSupportCount++;
                                continue;
                            }

                            foreach (var progress in TrackBasedSupportProgressMap.GetProgresses(supportTrack)) {
                                var turn = attachment.OffsetByTurn
                                    ? TrackCenterlineGeometry.GetHorizontalTurnDirection(centerline.Points, progress) : 0;
                                var lateralOffset = attachment.ColumnLateralOffset * (turn < 0 ? -1.0f : 1.0f);
                                placements.Add(TrackSupportPlacement.OnTrack(lateralOffset, trackProgress: progress));
                            }
                        }
                        else {
                            configuration.PopulateSupportPlacements(supportTrack, placements);
                        }

                        var trackHeightOffset = configuration.SupportTrackOffset;

                        var supportColor = GetPaletteColor(supportTrack.SupportPaletteIndex, palette);
                        foreach (var placement in placements) {
                            if (!TryResolveSupportAnchor(
                                supportTrack, placement, supportMeshBuilder.PlacementMode, centerlines,
                                mapWidth, mapHeight, out var anchor)) {
                                skippedSupportCount++;
                                continue;
                            }

                            if (supportMeshBuilder.PlacementMode == TrackSupportPlacementMode.TrackBased) {
                                var profileOffset = Vector3.Zero;
                                if (attachment.ProfileOffset is { } localOffset) {
                                    if (!TryGetCenterlineForSequence(supportTrack.Sequence, centerlines, out var path)
                                        || !TrackCenterlinePoseResolver.TrySample(path, placement.TrackProgress, out _, out var frame)) {
                                        skippedSupportCount++;
                                        continue;
                                    }
                                    profileOffset = frame.Side * localOffset.X + frame.Up * localOffset.Y;
                                }

                                var position = anchor.Position + profileOffset + Vector3.UnitY * attachment.WorldHeightOffset;
                                var columnPosition = anchor.ColumnPosition + profileOffset + Vector3.UnitY * attachment.WorldHeightOffset;
                                var tileX = Math.Clamp((int)MathF.Floor(columnPosition.X / WorldUnits.TileSize), 0, mapWidth - 1);
                                var tileY = Math.Clamp((int)MathF.Floor(columnPosition.Z / WorldUnits.TileSize), 0, mapHeight - 1);
                                anchor = anchor with { Position = position, ColumnPosition = columnPosition, SurfaceTileX = tileX, SurfaceTileY = tileY };
                            }

                            var surfaceIndex = checked(anchor.SurfaceTileY * mapWidth + anchor.SurfaceTileX);
                            var surface = surfaces[surfaceIndex];
                            var trackBaseHeight = supportTrack.BaseHeight * WorldUnits.HeightPerBaseUnit;
                            if ((supportMeshBuilder.PlacementMode == TrackSupportPlacementMode.TileBased || attachment.ProfileOffset is null)
                                && IsSurfaceLevelWithTrackBase(surface, trackBaseHeight)) continue;

                            var supportBottom = GetLowestSurfaceCornerHeight(surface);
                            var supportTop = supportMeshBuilder.PlacementMode == TrackSupportPlacementMode.TrackBased
                                ? anchor.Position.Y + placement.HeightExtra * WorldUnits.HeightPerBaseUnit / 8.0f + trackHeightOffset
                                : trackBaseHeight + placement.HeightExtra * WorldUnits.HeightPerBaseUnit / 8.0f;
                            if (supportMeshBuilder.PlacementMode == TrackSupportPlacementMode.TrackBased) {
                                var u = anchor.ColumnPosition.X / WorldUnits.TileSize - anchor.SurfaceTileX;
                                var v = anchor.ColumnPosition.Z / WorldUnits.TileSize - anchor.SurfaceTileY;
                                var terrainHeight = occupancy.GetTerrainHeight(anchor.SurfaceTileX, anchor.SurfaceTileY, u, v);
                                if (!occupancy.TryResolveTrackSupportBase(
                                    anchor.SurfaceTileX, anchor.SurfaceTileY, anchor.ColumnPosition, supportBottom, terrainHeight,
                                    supportTop, supportTrack, out var sceneryBaseHeight))
                                    continue;
                                anchor = anchor with { SupportBaseHeight = sceneryBaseHeight };
                            }
                            else if (occupancy.TryGetHighestIntersection(
                                anchor.SurfaceTileX, anchor.SurfaceTileY, supportBottom, supportTop,
                                supportTrack, out var highestObstacleTop)) {
                                anchor = anchor with { SupportBaseHeight = highestObstacleTop };
                            }

                            for (var lod = 0; lod < supportGeometry.Length; lod++)
                                supportMeshBuilder.AddSupport(supportTrack, placement, anchor, supportGeometry[lod], surface, supportColor, trackHeightOffset, lod);
                        }
                    }
                }
            }

            foreach (var mesh in lodGeometry)
                mesh.EndRegion();
            waterGeometry.EndRegion();
            foreach (var mesh in supportGeometry)
                mesh.EndRegion();
            reportProgress?.Invoke(++completedRegions, regionCount);
        }

        if (incompletePieceCount > 0 || skippedSupportCount > 0)
            Log.Warning(
                "Track generation retained {IncompletePieceCount} incomplete pieces; skipped {SkippedSupportCount} unresolved support sequences or placements. Incomplete piece samples: {Samples}",
                incompletePieceCount, skippedSupportCount, string.Join("; ", incompletePieceSamples));

        return new TrackMeshBuildData(
            TrackMeshData.CombineLods(lodGeometry.Select(mesh => mesh.Build()).ToArray()),
            RideSupportMeshData.CombineLods(supportGeometry.Select(mesh => mesh.Build()).ToArray()),
            waterGeometry.Build(), rideCenterlines.ToArray(),
            validTrackElements.ToArray(), validTrackElements.Where(track => visibility.IsVisible(track)).ToArray());
    }

    private static bool TryResolveSupportAnchor(
        in RctTrackElementData track,
        TrackSupportPlacement placement,
        TrackSupportPlacementMode placementMode,
        ReadOnlySpan<TrackCenterlinePath> centerlines,
        int mapWidth,
        int mapHeight,
        out TrackSupportAnchor anchor)
    {
        anchor = default;
        Vector3 position;
        Vector3 tangent;

        if (placementMode == TrackSupportPlacementMode.TrackBased) {
            if (!TryGetCenterlineForSequence(track.Sequence, centerlines, out var centerline)
                || !TryFindCenterlinePointAtProgress(centerline.Points, placement.TrackProgress, out position, out tangent))
                return false;
        }
        else {
            position = new Vector3(
                (track.TileX + placement.TileOffsetX) * WorldUnits.TileSize,
                0.0f,
                (track.TileY + placement.TileOffsetZ) * WorldUnits.TileSize);
            tangent = TrackCenterlineGeometry.GetTrackDirection(track.Direction);
        }

        var supportPosition = position;
        if (placementMode == TrackSupportPlacementMode.TrackBased && placement.TrackLateralOffset != 0.0f) {
            var leftDirection = TrackCenterlineGeometry.GetTrackLeftDirection(tangent, track.Direction);
            supportPosition += leftDirection * placement.TrackLateralOffset;
        }

        var surfaceTileX = Math.Clamp((int)MathF.Floor(supportPosition.X / WorldUnits.TileSize), 0, mapWidth - 1);
        var surfaceTileY = Math.Clamp((int)MathF.Floor(supportPosition.Z / WorldUnits.TileSize), 0, mapHeight - 1);
        anchor = new TrackSupportAnchor(position, tangent, surfaceTileX, surfaceTileY) { ColumnPosition = supportPosition };
        return true;
    }

    private static float GetLowestSurfaceCornerHeight(RctTileSurfaceData surface)
    {
        var lowestCornerHeight = Math.Min(
            Math.Min(surface.NorthCornerHeight, surface.EastCornerHeight),
            Math.Min(surface.SouthCornerHeight, surface.WestCornerHeight));
        return surface.BaseZ * WorldUnits.HeightPerBaseUnit + lowestCornerHeight * 1.5f;
    }

    private static bool TryGetCenterlineForSequence(byte sequence, ReadOnlySpan<TrackCenterlinePath> centerlines,
        out TrackCenterlinePath result)
    {
        if (centerlines.Length == 1) {
            result = centerlines[0];
            return true;
        }

        foreach (ref readonly var centerline in centerlines) {
            if (centerline.Sequence != sequence) continue;
            result = centerline;
            return true;
        }

        result = default;
        return false;
    }

    private static float GetCenterlineLength(ReadOnlySpan<Vector3> points)
    {
        var totalLength = 0.0f;
        for (var i = 0; i < points.Length - 1; i++)
            totalLength += Vector3.Distance(points[i], points[i + 1]);

        return totalLength;
    }

    private static bool TryFindCenterlinePointAtProgress(
        ReadOnlySpan<Vector3> points,
        float progress,
        out Vector3 position,
        out Vector3 tangent)
    {
        position = default;
        tangent = default;
        if (!float.IsFinite(progress) || progress < 0.0f || progress > 1.0f)
            throw new InvalidDataException("A track-based support placement has invalid centerline progress.");

        var totalLength = GetCenterlineLength(points);
        if (points.Length < 2 || !float.IsFinite(totalLength) || totalLength <= float.Epsilon)
            return false;

        var targetDistance = totalLength * progress;
        var traversedDistance = 0.0f;
        for (var i = 0; i < points.Length - 1; i++) {
            var segment = points[i + 1] - points[i];
            var segmentLength = segment.Length();
            if (segmentLength <= float.Epsilon) continue;

            if (targetDistance <= traversedDistance + segmentLength || i == points.Length - 2) {
                var segmentProgress = Math.Clamp((targetDistance - traversedDistance) / segmentLength, 0.0f, 1.0f);
                position = Vector3.Lerp(points[i], points[i + 1], segmentProgress);
                tangent = segment / segmentLength;
                return true;
            }

            traversedDistance += segmentLength;
        }

        return false;
    }

    private static bool IsSurfaceLevelWithTrackBase(RctTileSurfaceData surface, float trackBaseHeight)
    {
        var baseHeight = surface.BaseZ * WorldUnits.HeightPerBaseUnit;
        return baseHeight + surface.NorthCornerHeight * 1.5f == trackBaseHeight
            && baseHeight + surface.EastCornerHeight * 1.5f == trackBaseHeight
            && baseHeight + surface.SouthCornerHeight * 1.5f == trackBaseHeight
            && baseHeight + surface.WestCornerHeight * 1.5f == trackBaseHeight;
    }

    private static TrackRgba8 GetPaletteColor(byte paletteIndex, ReadOnlySpan<RctPaletteEntry> palette)
    {
        if (paletteIndex >= palette.Length)
            throw new InvalidDataException($"OpenRCT2 returned invalid support palette index {paletteIndex}.");

        var entry = palette[paletteIndex];
        return new TrackRgba8(entry.Red, entry.Green, entry.Blue, entry.Alpha);
    }

    private static Dictionary<(ushort RideId, int TileX, int TileY, byte BaseHeight), StationSideOpenings>
        BuildEntranceSideOpenings(
            ReadOnlySpan<RctTrackElementData> trackElements,
            ReadOnlySpan<RctRideEntranceData> entrances)
    {
        var tracksByTile = new Dictionary<(int X, int Y), List<RctTrackElementData>>();
        foreach (ref readonly var track in trackElements) {
            if (!tracksByTile.TryGetValue((track.TileX, track.TileY), out var tileTracks)) {
                tileTracks = new List<RctTrackElementData>();
                tracksByTile.Add((track.TileX, track.TileY), tileTracks);
            }
            tileTracks.Add(track);
        }

        var openings = new Dictionary<(ushort RideId, int TileX, int TileY, byte BaseHeight), StationSideOpenings>();
        foreach (ref readonly var entrance in entrances) {
            if (entrance.Direction > 3)
                throw new InvalidDataException($"OpenRCT2 returned an invalid ride entrance direction {entrance.Direction}.");

            var (offsetX, offsetY) = entrance.Direction switch {
                0 => (-1, 0),
                1 => (0, 1),
                2 => (1, 0),
                3 => (0, -1),
                _ => throw new InvalidDataException($"OpenRCT2 returned invalid ride entrance direction {entrance.Direction}.")
            };
            if (!tracksByTile.TryGetValue((entrance.TileX + offsetX, entrance.TileY + offsetY), out var tileTracks))
                continue;

            foreach (var track in tileTracks) {
                if (track.RideId != entrance.RideId
                    || track.BaseHeight != entrance.BaseHeight
                    || !track.Part.IsStationPlatform())
                    continue;

                // OpenRCT2 uses (entrance direction - reverse track direction) & 3
                // to identify the entrance side; relative directions 1 and 3 are
                // the two lateral sides of the track.
                var relativeDirection = (entrance.Direction - ((track.Direction + 2) & 3)) & 3;
                var sideOpening = relativeDirection switch {
                    1 => StationSideOpenings.PositiveSide,
                    3 => StationSideOpenings.NegativeSide,
                    _ => StationSideOpenings.None
                };
                if (sideOpening == StationSideOpenings.None)
                    continue;

                var key = (track.RideId, track.TileX, track.TileY, track.BaseHeight);
                openings[key] = openings.GetValueOrDefault(key) | sideOpening;
            }
        }

        return openings;
    }

    private static bool HasCompletePieceSequences(List<RctTrackElementData> elements)
    {
        var expectedCount = elements[0].SequenceCount;
        if (elements.Count != expectedCount || elements.Any(element => element.SequenceCount != expectedCount))
            return false;

        for (var sequence = 0; sequence < expectedCount; sequence++) {
            if (elements[sequence].Sequence != sequence)
                return false;
        }

        return true;
    }
}
