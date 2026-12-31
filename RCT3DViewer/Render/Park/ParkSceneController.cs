using RCT3D.Camera;
using RCT3D.Interop.Models;
using RCT3D.Loading;
using RCT3D.Render.Lighting;
using RCT3D.Render.Paths;
using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Peep;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Entrances;
using RCT3D.Render.Rides.Maze;
using RCT3D.Render.Rides.Stalls;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Vehicle;
using RCT3D.Render.Scenery;
using RCT3D.Render.Terrain;
using RCT3D.Render.UI;
using RCT3D.Simulation;
using Serilog;
using Silk.NET.Vulkan;
using System.Diagnostics;
using System.Numerics;

namespace RCT3D.Render.Park;

internal sealed class ParkSceneController(
    SimulationBridge simulation,
    VulkanRenderResources shared,
    ParkRenderTargetResources targets,
    ParkGeometryResources geometry,
    ParkModelResources models,
    ViewerUiController ui,
    CameraManager camera,
    FrameRenderer frameRenderer) : IDisposable
{
    private readonly TerrainMeshBuilder terrainMeshBuilder = new(geometry.TerrainMaterials);
    private readonly PathAccessoryMeshBuilder pathAccessoryMeshBuilder = new(geometry.PathAccessoryAssets);
    private readonly TreeSceneryMeshBuilder treeSceneryMeshBuilder = new(geometry.TreeSceneryAssets);
    private readonly SmallSceneryMeshBuilder smallSceneryMeshBuilder = new(geometry.SmallSceneryAssets);
    private readonly WallSceneryMeshBuilder wallSceneryMeshBuilder = new(geometry.WallSceneryAssets);
    private readonly BoundaryFenceMeshBuilder boundaryFenceMeshBuilder = new(geometry.WallSceneryAssets);
    private readonly TrackMeshBuilder trackMeshBuilder = new();
    private readonly TunnelLayoutBuilder tunnelLayoutBuilder = new();
    private readonly RideEntranceModelBuilder rideEntranceModelBuilder = new();
    private readonly StallModelBuilder stallModelBuilder = new(geometry.StallAssets);
    private readonly VehiclePoseResolver vehiclePoseResolver = new();
    private readonly VehicleRenderer vehicleRenderer = new();
    private readonly RideViewpointRenderer rideViewpoints = new();
    private readonly PeepSceneRenderer peepRenderer = new(shared, targets);

    private Func<ushort, bool>? usesSmoothMovement;
    private TryGetCenterlinePoseDelegate? tryGetCenterlinePose;
    private Task<PeepSpriteCatalog>? peepCatalogTask;
    private long peepGeneration = -1;
    private ulong peepCatalogVersion;
    private long requestedPeepGeneration;

    private Task<ParkLoadResult>? parkLoadTask;
    private ParkLoadResult? pendingParkLoadResult;
    private ParkLoadWork? uploadWork;
    private ParkLoadTaskProgress? finalizationProgress;
    private Task<VehicleModel[]>? vehicleModelLoadTask;
    private ParkLoadProgress loadProgress = null!;
    private int loadedMapWidth;
    private int loadedMapHeight;
    private Dictionary<(int TileX, int TileY), RctTrackElementData[]> trackElementsByTile = new();
    private RctPaletteEntry[] vehiclePalette = [];
    private Dictionary<ushort, VehiclePose> vehiclePoses = new();
    private HashSet<ushort> smoothMovementRideIds = [];
    private TrackCenterlineIndex rideCenterlines = TrackCenterlineIndex.Empty;
    private TrackMeshData? vehiclePathMesh;
    private readonly Dictionary<RenderRegionCoordinate, ParkRenderRegion> renderRegionsByCoordinate = new();
    private bool isDisposed;

    public TerrainMeshData? TerrainMesh { get; private set; }
    public PathMeshData? PathMesh { get; private set; }
    public WaterMeshData? WaterMesh { get; private set; }
    public WaterMeshData? TrackWaterMesh { get; private set; }
    public Vector4 WaterColour { get; private set; }
    public TrackMeshData? TrackMesh { get; private set; }
    public RideSupportMeshData? RideSupportMesh { get; private set; }
    public RideEntranceExitMeshData? RideEntranceExitMesh { get; private set; }
    public ParkRenderRegion[] RenderRegions { get; private set; } = [];
    public PathNavigation? Navigation { get; private set; }
    public RctRideEntranceData[] RideEntrances { get; private set; } = [];
    internal SimulationBridge Simulation => simulation;
    public float? GameTimeOfDayHours => simulation.GameTimeOfDayHours;
    public bool? IsPaused => simulation.IsPaused;
    public ParkStatusSnapshot? ParkStatus => simulation.ParkStatus;
    public bool IsReady { get; private set; }
    public string? LoadError { get; private set; }

    public void TogglePause() => simulation.TogglePause();

    public IReadOnlyList<RctTrackElementData> GetTrackElementsAtTile(int tileX, int tileY) =>
        trackElementsByTile.TryGetValue((tileX, tileY), out var elements) ? elements : Array.Empty<RctTrackElementData>();

    public bool TryGetVehiclePose(ushort entityId, ushort rideId, out VehiclePose pose) =>
        vehiclePoses.TryGetValue(entityId, out pose) && pose.RideId == rideId;

    public bool UsesSmoothMovement(ushort rideId) =>
        SmoothMovementSettings.EnableSmoothMovement && smoothMovementRideIds.Contains(rideId);

    public bool TryGetCenterlinePose(
        in RctVehicleData previous,
        in RctVehicleData current,
        float amount,
        out Vector3 position,
        out TrackCenterlineFrame frame) =>
        TrackCenterlinePoseResolver.TryInterpolate(previous, current, amount, rideCenterlines, out position, out frame);


    public void LoadPark(string parkPath, float terrainSkirtFloor, ParkLoadProgress progress)
    {
        if (parkLoadTask is not null || pendingParkLoadResult is not null)
            throw new InvalidOperationException("A park load is already in progress.");

        CompleteVehicleModelLoad(upload: false);
        IsReady = false;
        LoadError = null;
        frameRenderer.InvalidateWeatherMap();
        ResetVehicleState();
        targets.Lights?.Upload(LightGrid.Build([], null, 8, false));
        vehiclePalette = [];
        treeSceneryMeshBuilder.ClearCaches();
        loadProgress = progress;
        parkLoadTask = BuildParkMeshesAsync(parkPath, terrainSkirtFloor);
    }

    private async Task<ParkLoadResult> BuildParkMeshesAsync(string parkPath, float terrainSkirtFloor)
    {
        var progress = loadProgress;
        try {
            var snapshot = await simulation.LoadParkAsync(parkPath, progress);
            var vehicles = simulation.VehicleSnapshots?.Current.Vehicles ?? ReadOnlyMemory<RctVehicleData>.Empty;

            var meshData = await Task.Run(() => {
                const int taskCount = 16;
                var task = progress.BeginTask(ParkLoadPhase.Scene, 0, taskCount, "Preparing map occupancy...");
                var occupancy = new MapOccupancyMap(snapshot.SurfaceData, snapshot.Width, snapshot.Height);
                foreach (var obstacle in snapshot.ObstacleData)
                    occupancy.AddObstacle(obstacle);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 1, taskCount, "Generating ride tracks and supports...");
                var tracks = trackMeshBuilder.Build(snapshot.TrackData, snapshot.PathData, snapshot.RideEntranceData,
                    snapshot.SurfaceData, occupancy, snapshot.Width, snapshot.Height, snapshot.PaletteData, task.Report);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 2, taskCount, "Preparing tunnels...");
                var tunnelLayout = tunnelLayoutBuilder.Build(occupancy, terrainSkirtFloor);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 3, taskCount, "Generating terrain and water...");
                var terrain = terrainMeshBuilder.Build(snapshot.SurfaceData, snapshot.Width, snapshot.Height, terrainSkirtFloor, snapshot.PaletteData, tunnelLayout, task.Report);
                task.Complete();

                var rideEntranceExitMeshBuilder = new RideEntranceExitMeshBuilder(snapshot.Width, snapshot.Height);
                task = progress.BeginTask(ParkLoadPhase.Scene, 4, taskCount, "Preparing stalls...");
                var stalls = stallModelBuilder.Build(tracks.VisibleTrackElements, snapshot.Width, snapshot.Height, snapshot.ObjectIdentities, snapshot.PaletteData);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 5, taskCount, "Loading path materials...");
                var pathMaterials = geometry.PathMaterials.ForPark(snapshot.ObjectIdentities);
                var visiblePathSurfaces = PathMeshBuilder.GetVisibleSurfaces(pathMaterials, snapshot.PathData, snapshot.SurfaceData, snapshot.Width, snapshot.Height);
                var pathSurfaceMaterials = PathSurfaceMaterials.Load(Path.Combine(AppContext.BaseDirectory, "Assets"), visiblePathSurfaces, snapshot.ObjectIdentities);
                var pathMeshBuilder = new PathMeshBuilder(pathMaterials, pathSurfaceMaterials);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 6, taskCount, "Preparing terrain height...");
                var centerHeight = occupancy.GetTerrainHeight(snapshot.Width / 2, snapshot.Height / 2,
                    (snapshot.Width % 2) * 0.5f, (snapshot.Height % 2) * 0.5f);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 7, taskCount, "Generating paths...");
                var paths = pathMeshBuilder.Build(snapshot.PathData, tracks.VisibleTrackElements, snapshot.RideEntranceData,
                    snapshot.SurfaceData, occupancy, snapshot.Width, snapshot.Height, task.Report);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 8, taskCount, "Preparing path navigation...");
                var navigation = new PathNavigation(snapshot.PathData);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 9, taskCount, "Generating path accessories...");
                var pathAccessories = pathAccessoryMeshBuilder.Build(snapshot.PathData, snapshot.Width, snapshot.Height, snapshot.ObjectIdentities, task.Report);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 10, taskCount, "Generating trees...");
                var trees = treeSceneryMeshBuilder.Build(snapshot.TreeData, snapshot.Width, snapshot.Height, task.Report);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 11, taskCount, "Generating small scenery...");
                var smallScenery = smallSceneryMeshBuilder.Build(snapshot.SmallSceneryData, snapshot.PaletteData, snapshot.Width, snapshot.Height, snapshot.ObjectIdentities, task.Report);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 12, taskCount, "Generating walls...");
                var sceneryWalls = wallSceneryMeshBuilder.Build(snapshot.WallSceneryData, snapshot.PaletteData, snapshot.Width, snapshot.Height, snapshot.ObjectIdentities, task.Report);
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 13, taskCount, "Generating boundary fences...");
                var walls = sceneryWalls.Concat(boundaryFenceMeshBuilder.Build(snapshot.SurfaceData, snapshot.Width, snapshot.Height, task.Report)).ToArray();
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 14, taskCount, "Loading vehicle models...");
                var vehicleDefinitions = vehicles.ToArray()
                    .Where(vehicle => RideVehicleDefinitions.Resolve(vehicle).ShouldRender(vehicle))
                    .Select(vehicle => RideVehicleDefinitions.Resolve(vehicle)).Distinct().ToArray();
                var vehicleModels = new VehicleModel[vehicleDefinitions.Length];
                task.Report(0, vehicleModels.Length);
                for (var i = 0; i < vehicleModels.Length; i++) {
                    vehicleModels[i] = VehicleModel.Load(vehicleDefinitions[i]);
                    task.Report(i + 1, vehicleModels.Length);
                }
                task.Complete();

                task = progress.BeginTask(ParkLoadPhase.Scene, 15, taskCount, "Generating ride entrances...");
                var rideEntrances = rideEntranceExitMeshBuilder.Build(stalls.Placeholders);
                var mazeModels = new MazeMeshBuilder().Build(tracks.VisibleTrackElements, snapshot.Width, snapshot.Height);
                var rideEntranceModels = rideEntranceModelBuilder.Build(snapshot.RideEntranceData, snapshot.Width, snapshot.Height)
                    .Concat(stalls.Models).Concat(mazeModels).ToArray();
                task.Complete();

                var lights = pathAccessoryMeshBuilder.Lights.Concat(smallSceneryMeshBuilder.Lights)
                    .Concat(stalls.Lights).Concat(rideEntranceModelBuilder.Lights).ToArray();
                var gridMin = Vector3.Zero;
                var gridMax = new Vector3(snapshot.Width * WorldUnits.TileSize, 0, snapshot.Height * WorldUnits.TileSize);

                foreach (var region in terrain.Terrain.Regions) {
                    gridMin = Vector3.Min(gridMin, region.Bounds.Min);
                    gridMax = Vector3.Max(gridMax, region.Bounds.Max);
                }

                foreach (var vertex in tracks.Tracks.Vertices) {
                    gridMin = Vector3.Min(gridMin, vertex.Position);
                    gridMax = Vector3.Max(gridMax, vertex.Position);
                }

                var domain = LightGrid.Expand(LightGrid.CreateDomain(gridMin, gridMax), lights);
                var staticLights = LightGrid.Build(lights, domain, 8, true);

                return (Terrain: terrain, CenterHeight: centerHeight,
                    PathSurfaceMaterials: pathSurfaceMaterials, Paths: paths, Navigation: navigation,
                    PathAccessories: pathAccessories, Trees: trees, SmallScenery: smallScenery, Walls: walls, Tracks: tracks,
                    Vehicles: vehicleModels, RideEntrances: rideEntrances, RideEntranceModels: rideEntranceModels, StaticLights: staticLights);
            });

            return new ParkLoadResult(
                parkPath, snapshot.Width, snapshot.Height, meshData.CenterHeight,
                meshData.Terrain.Terrain, meshData.Terrain.Water, meshData.Tracks.Water, meshData.Paths, meshData.PathSurfaceMaterials, meshData.Navigation, meshData.PathAccessories,
                meshData.Tracks.Tracks, meshData.Tracks.RideSupports, meshData.RideEntrances, meshData.RideEntranceModels, meshData.Trees, meshData.SmallScenery, meshData.Walls, meshData.Tracks.TrackElements, snapshot.RideEntranceData,
                meshData.Tracks.Centerlines, snapshot.PaletteData, snapshot.WaterColour, meshData.Vehicles) { StaticLights = meshData.StaticLights };
        }
        catch (Exception ex) {
            throw new InvalidOperationException($"Failed to load '{parkPath}': {ex.Message}", ex);
        }
    }

    private ParkLoadWork CreateUploadWork(ParkLoadResult result)
    {
        var steps = new List<ParkLoadStep> {
            new("Preparing GPU uploads...", () => {
                if (shared.Vk!.DeviceWaitIdle(shared.LogicalDevice) != Result.Success)
                    throw new InvalidOperationException("Could not wait for the Vulkan device before replacing terrain buffers.");
                targets.Lights!.Upload(result.StaticLights);
            }),
        };

        steps.AddRange(geometry.GetUploadSteps(result.Terrain, result.Paths, result.Water, result.Tracks,
            result.RideSupports, result.RideEntrances, result.PathSurfaceMaterials, targets));

        steps.Add(new("Uploading track water...", () => geometry.UploadTrackWater(result.TrackWater)));

        steps.Add(new("Uploading native vehicle debug paths...", () => {
            vehiclePathMesh = VehiclePathDebugRenderer.Build(simulation.VehiclePathSamples.Span);
            geometry.CreateVehiclePathGraphicsResources(targets);
            geometry.VehiclePathGraphicsResources!.UploadMesh(vehiclePathMesh);
        }));

        steps.Add(new("Preparing park model uploads...", () => models.ClearParkModels(vehicleRenderer)));

        steps.AddRange(models.GetUploadSteps(result.Vehicles, vehicleRenderer, result.PathAccessories,
            result.RideEntranceModels, result.Trees, result.SmallScenery, result.Walls));

        return new ParkLoadWork(loadProgress, ParkLoadPhase.Upload, steps);
    }

    public void Update()
    {
        if (parkLoadTask is { IsCompleted: true } completedTask) {
            parkLoadTask = null;

            try {
                pendingParkLoadResult = completedTask.GetAwaiter().GetResult();
                uploadWork = CreateUploadWork(pendingParkLoadResult);
                uploadWork.Advance();
            }
            catch (Exception ex) {
                ClearParkState(ex.Message);
            }
            return;
        }

        if (pendingParkLoadResult is { } result) {
            try {
                if (uploadWork is { } work) {
                    if (!work.Advance()) return;
                    uploadWork = null;
                    models.ModelTextureHeap!.LogUsage();
                    finalizationProgress = loadProgress.BeginTask(ParkLoadPhase.Activation, 0, 2, "Finalizing park scene...");
                    return;
                }

                TerrainMesh = result.Terrain;
                PathMesh = result.Paths;
                Navigation = result.Navigation;
                WaterMesh = result.Water;
                TrackWaterMesh = result.TrackWater;
                WaterColour = new Vector4(result.WaterColour.Red / 255.0f, result.WaterColour.Green / 255.0f,
                    result.WaterColour.Blue / 255.0f, 1.0f);
                TrackMesh = result.Tracks;
                RideSupportMesh = result.RideSupports;
                RideEntranceExitMesh = result.RideEntrances;
                RideEntrances = result.RideEntranceData;
                rideCenterlines = new TrackCenterlineIndex(result.Centerlines);
                vehiclePalette = result.PaletteData;
                trackElementsByTile = result.TrackElements
                    .GroupBy(track => (track.TileX, track.TileY))
                    .ToDictionary(group => group.Key, group => group.ToArray());

                var smoothRideTypes = TrackRideConfigurations.All
                    .Where(configuration => configuration.SmoothMovement)
                    .Select(configuration => configuration.RideType)
                    .ToHashSet();

                smoothMovementRideIds = result.TrackElements
                    .Where(track => smoothRideTypes.Contains(track.RideType))
                    .Select(track => track.RideId)
                    .ToHashSet();
                vehiclePoseResolver.DinghyRideIds = result.TrackElements
                    .Where(track => track.RideType == RctRideType.DinghySlide)
                    .Select(track => track.RideId)
                    .ToHashSet();

                loadedMapWidth = result.Width;
                loadedMapHeight = result.Height;
                RebuildRenderRegions();

                camera.InitializeOrbit(new Vector3(result.Width * WorldUnits.TileSize * 0.5f, result.CenterHeight,
                    result.Height * WorldUnits.TileSize * 0.5f), Math.Max(result.Width, result.Height) * WorldUnits.TileSize);
                frameRenderer.InvalidateHistory();
                pendingParkLoadResult = null;
                finalizationProgress!.Complete();
                finalizationProgress = null;
                IsReady = true;
            }
            catch (Exception ex) {
                ClearParkState($"Failed to upload meshes for '{result.ParkPath}': {ex.Message}");
            }
        }

        if (ui.IsParkLoading) return;
        PrepareVehiclePoses();
        if (IsReady && ui.ShowPeeps) {
            try {
                PreparePeepAssets();
            }
            catch (Exception ex) {
                ClearParkState($"Failed to prepare peep sprites: {ex.Message}");
            }
        }
    }

    private void PreparePeepAssets()
    {
        var snapshot = simulation.PeepRender;
        var palette = simulation.PeepPalette;
        if (snapshot is null || palette is null || snapshot.ParkGeneration != palette.ParkGeneration) return;

        if (peepCatalogTask is { IsCompleted: true } task) {
            peepCatalogTask = null;
            PeepSpriteCatalog? catalog = null;
            try {
                catalog = task.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) {
                Log.Debug("Peep sprite catalog request was cancelled when rendering was disabled");
            }
            catch (Exception ex) when (requestedPeepGeneration != snapshot.ParkGeneration) {
                Log.Warning(ex, "Park changed before the peep sprite catalog request completed");
            }
            if (catalog is not null && catalog.ParkGeneration == snapshot.ParkGeneration && catalog.CatalogVersion == snapshot.CatalogVersion) {
                peepRenderer.UpdateAssets(catalog, palette);
                peepGeneration = catalog.ParkGeneration;
                peepCatalogVersion = catalog.CatalogVersion;
            }
        }

        if (peepCatalogTask is null && (peepGeneration != snapshot.ParkGeneration || peepCatalogVersion != snapshot.CatalogVersion)) {
            requestedPeepGeneration = snapshot.ParkGeneration;
            peepCatalogTask = simulation.ReadPeepCatalogAsync(requestedPeepGeneration);
        }
    }

    private void ClearParkState(string failure)
    {
        IsReady = false;
        TerrainMesh = null;
        PathMesh = null;
        WaterMesh = null;
        TrackWaterMesh = null;
        WaterColour = default;
        TrackMesh = null;
        RideSupportMesh = null;
        RideEntranceExitMesh = null;
        Navigation = null;
        RideEntrances = [];
        trackElementsByTile.Clear();
        vehiclePalette = [];
        ResetVehicleState();
        targets.Lights?.Upload(LightGrid.Build([], null, 8, false));
        smoothMovementRideIds.Clear();
        vehiclePoseResolver.DinghyRideIds.Clear();
        rideCenterlines = TrackCenterlineIndex.Empty;
        vehiclePathMesh = null;
        renderRegionsByCoordinate.Clear();
        RenderRegions = [];
        loadedMapWidth = 0;
        loadedMapHeight = 0;
        treeSceneryMeshBuilder.ClearCaches();
        frameRenderer.InvalidateHistory();
        frameRenderer.InvalidateWeatherMap();
        pendingParkLoadResult = null;
        parkLoadTask = null;
        uploadWork = null;
        finalizationProgress = null;

        try {
            CompleteVehicleModelLoad(upload: false);
            if (shared.Vk is not null && shared.LogicalDevice.Handle != 0) {
                if (shared.Vk.DeviceWaitIdle(shared.LogicalDevice) != Result.Success)
                    throw new InvalidOperationException("Could not wait for the Vulkan device before clearing park meshes.");

                models.ClearParkModels(vehicleRenderer);
                geometry.ClearParkMeshes();
                ClearVehicleInstances();
            }
        }
        catch (Exception clearException) {
            failure += $" Park graphics could not be fully cleared: {clearException.Message}";
        }

        ui.ClearParkAfterLoadFailure(failure);
        LoadError = failure;
    }

    private void RebuildRenderRegions()
    {
        ResetVehicleState();
        renderRegionsByCoordinate.Clear();

        if (TerrainMesh is { } terrain) {
            foreach (var range in terrain.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.Terrain = range;
                region.IncludeStaticBounds(range.Bounds);
            }
        }

        if (WaterMesh is { } water) {
            foreach (var range in water.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.Water = range;
                region.IncludeStaticBounds(range.Bounds);
            }
        }

        if (TrackWaterMesh is { } trackWater) {
            foreach (var range in trackWater.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.TrackWater = range;
                region.IncludeStaticBounds(range.Bounds);
            }
        }

        if (PathMesh is { } paths) {
            foreach (var range in paths.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.Paths = range;
                region.IncludeStaticBounds(range.Bounds);
            }

            foreach (var range in paths.Surfaces.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.PathSurfaces = range;
                region.IncludeStaticBounds(range.Bounds);
            }

            foreach (var range in paths.Supports.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.PathSupports = range;
                region.IncludeStaticBounds(range.Bounds);
            }

            foreach (var range in paths.Railings.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.PathRailings = range;
                region.IncludeStaticBounds(range.Bounds);
            }
        }

        if (TrackMesh is { } tracks) {
            foreach (var trackRegion in tracks.LodRegions ?? []) {
                var region = GetOrCreateRenderRegion(trackRegion.Coordinate);
                region.Tracks = trackRegion.LodRanges;
                foreach (var range in trackRegion.LodRanges) {
                    if (range is { IsEmpty: false } value)
                        region.IncludeStaticBounds(value.Bounds);
                }
            }
        }

        if (vehiclePathMesh is { } vehiclePaths) {
            foreach (var range in vehiclePaths.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.VehiclePaths = range;
                region.IncludeStaticBounds(range.Bounds);
            }
        }

        if (RideSupportMesh is { } supports) {
            foreach (var supportRegion in supports.LodRegions ?? []) {
                var region = GetOrCreateRenderRegion(supportRegion.Coordinate);
                region.RideSupports = supportRegion.LodRanges;
                foreach (var range in supportRegion.LodRanges) {
                    if (range is { IsEmpty: false } value)
                        region.IncludeStaticBounds(value.Bounds);
                }
            }
        }

        if (RideEntranceExitMesh is { } entrances) {
            foreach (var range in entrances.Regions) {
                if (range.IsEmpty) continue;
                var region = GetOrCreateRenderRegion(range.Region);
                region.RideEntrances = range;
                region.IncludeStaticBounds(range.Bounds);
            }
        }

        foreach (var modelResources in models.RideEntranceModelResources) {
            foreach (var batch in modelResources.RegionBatches) {
                if (batch.InstanceCount == 0) continue;
                var region = GetOrCreateRenderRegion(batch.Region);
                region.RideEntranceModels.Add(new RenderRegionModelBatch(modelResources, batch));
                region.IncludeStaticBounds(batch.Bounds);
            }
        }

        foreach (var (_, modelResources) in models.PathAccessoryGraphicsResources) {
            foreach (var batch in modelResources.RegionBatches) {
                if (batch.InstanceCount == 0) continue;
                var region = GetOrCreateRenderRegion(batch.Region);
                region.PathAccessories.Add(new RenderRegionModelBatch(modelResources, batch));
                region.IncludeStaticBounds(batch.Bounds);
            }
        }

        foreach (var (_, modelResources) in models.TreeSceneryGraphicsResources) {
            foreach (var batch in modelResources.RegionBatches) {
                if (batch.InstanceCount == 0) continue;
                var region = GetOrCreateRenderRegion(batch.Region);
                region.Trees.Add(new RenderRegionModelBatch(modelResources, batch));
                region.IncludeStaticBounds(batch.Bounds);
            }
        }

        foreach (var modelResources in models.SmallSceneryGraphicsResources) {
            foreach (var batch in modelResources.RegionBatches) {
                if (batch.InstanceCount == 0) continue;
                var region = GetOrCreateRenderRegion(batch.Region);
                region.SmallScenery.Add(new RenderRegionModelBatch(modelResources, batch));
                region.IncludeStaticBounds(batch.Bounds);
            }
        }

        if (models.VegetationGraphicsResources is { } vegetation) {
            foreach (var batch in vegetation.Regions) {
                if (batch.InstanceCount == 0) continue;
                var region = GetOrCreateRenderRegion(batch.Region);
                region.Vegetation = batch;
                region.IncludeStaticBounds(batch.Bounds);
            }
        }

        foreach (var modelResources in models.WallGraphicsResources) {
            foreach (var batch in modelResources.RegionBatches) {
                if (batch.InstanceCount == 0) continue;
                var region = GetOrCreateRenderRegion(batch.Region);
                region.Walls.Add(new RenderRegionModelBatch(modelResources, batch));
                region.IncludeStaticBounds(batch.Bounds);
            }
        }

        foreach (var modelResources in models.TranslucentSceneryGraphicsResources) {
            foreach (var batch in modelResources.RegionBatches) {
                if (batch.InstanceCount == 0) continue;
                var region = GetOrCreateRenderRegion(batch.Region);
                region.TranslucentScenery.Add(new RenderRegionModelBatch(modelResources, batch));
                region.IncludeStaticBounds(batch.Bounds);
            }
        }

        RenderRegions = renderRegionsByCoordinate.Values.ToArray();
    }

    private ParkRenderRegion GetOrCreateRenderRegion(RenderRegionCoordinate coordinate)
    {
        if (!renderRegionsByCoordinate.TryGetValue(coordinate, out var region)) {
            region = new ParkRenderRegion(coordinate);
            renderRegionsByCoordinate.Add(coordinate, region);
        }

        return region;
    }

    private void PrepareVehiclePoses()
    {
        foreach (var previousRegion in vehicleRenderer.Regions.Keys) {
            if (renderRegionsByCoordinate.TryGetValue(previousRegion, out var region))
                region.ClearDynamicContents();
        }

        foreach (var (coordinate, _) in rideViewpoints.Bounds) {
            if (renderRegionsByCoordinate.TryGetValue(coordinate, out var region))
                region.ClearDynamicContents();
        }

        rideViewpoints.ClearFrame();

        var snapshots = IsReady && parkLoadTask is null && pendingParkLoadResult is null
            ? simulation.VehicleSnapshots : null;

        vehiclePoses = vehiclePoseResolver.ResolveFrame(
            snapshots, Stopwatch.GetTimestamp(),
            usesSmoothMovement ??= UsesSmoothMovement, tryGetCenterlinePose ??= TryGetCenterlinePose);

        try {
            if (vehicleModelLoadTask is { IsCompleted: true })
                CompleteVehicleModelLoad(upload: true);

            if (IsReady && vehicleModelLoadTask is null) {
                var missingDefinitions = vehiclePoses.Values
                    .Where(pose => pose.IsVisible && !vehicleRenderer.HasModel(pose.Definition))
                    .Select(pose => pose.Definition).Distinct().ToArray();
                if (missingDefinitions.Length > 0)
                    vehicleModelLoadTask = Task.Run(() => missingDefinitions.Select(VehicleModel.Load).ToArray());
            }
        }
        catch (Exception ex) {
            ClearParkState($"Failed to prepare vehicle models: {ex.Message}");
            return;
        }

        vehicleRenderer.PrepareRegions(vehiclePoses, loadedMapWidth, loadedMapHeight);
        var previousRegionCount = renderRegionsByCoordinate.Count;
        foreach (var (coordinate, bounds) in vehicleRenderer.Regions) {
            var region = GetOrCreateRenderRegion(coordinate);
            region.IncludeDynamicBounds(bounds);
        }

        if (ui.RideViewpoints) {
            rideViewpoints.Prepare(vehiclePoses.Values, loadedMapWidth, loadedMapHeight);
            foreach (var (coordinate, bounds) in rideViewpoints.Bounds)
                GetOrCreateRenderRegion(coordinate).IncludeDynamicBounds(bounds);
        }

        if (renderRegionsByCoordinate.Count != previousRegionCount)
            RenderRegions = renderRegionsByCoordinate.Values.ToArray();
    }

    private void CompleteVehicleModelLoad(bool upload)
    {
        if (vehicleModelLoadTask is not { } task) return;
        vehicleModelLoadTask = null;
        var loadedModels = task.GetAwaiter().GetResult();
        if (!upload) return;

        if (shared.Vk!.DeviceWaitIdle(shared.LogicalDevice) != Result.Success)
            throw new InvalidOperationException("Could not wait for the Vulkan device before uploading vehicle models.");

        foreach (var model in loadedModels)
            models.CreateVehicleResources(vehicleRenderer.AddModel(model));
        if (loadedModels.Length > 0)
            models.ModelTextureHeap!.LogUsage();
    }

    public void UpdateVehicleInstances(uint currentFrame)
    {
        targets.Lights!.Update(IsReady && ui.PointLightsEnabled ? vehicleRenderer.Lights : [], currentFrame);
        geometry.RideViewpointBuffer!.Upload(
            ui.RideViewpoints ? rideViewpoints.GetVisibleVertices(renderRegionsByCoordinate) : ReadOnlySpan<TrackVertex>.Empty,
            currentFrame);

        vehicleRenderer.BeginMotionFrame(ui.TaaEnabled);

        foreach (var (model, meshes) in models.VehicleGraphicsResources) {
            model.BuildInstances(renderRegionsByCoordinate, vehiclePalette);

            foreach (var mesh in meshes) {
                mesh.UploadInstances(model.Instances, model.RegionBatches, currentFrame);

                foreach (var batch in mesh.RegionBatches)
                    renderRegionsByCoordinate[batch.Region].Vehicles.Add(new RenderRegionModelBatch(mesh, batch));
            }
        }
    }

    public void UpdatePeepInstances(uint currentFrame, ViewFrustum frustum, ReadOnlySpan<ViewFrustum> shadowFrusta) =>
        peepRenderer.UpdateInstances(IsReady ? simulation.PeepRender : null,
            camera.Mode == CameraMode.Peep ? simulation.ActivePeepEntityId : null, camera.Position, ui.PeepsRenderDistance, in frustum, shadowFrusta, currentFrame);

    public void DrawPeeps(CommandBuffer commandBuffer, DescriptorSet uniforms) => peepRenderer.Draw(commandBuffer, uniforms, frameRenderer.Profile);

    public void DrawPeepShadows(CommandBuffer commandBuffer, DescriptorSet uniforms, int cascade) =>
        peepRenderer.DrawShadow(commandBuffer, uniforms, frameRenderer.Profile, cascade);

    public void FrameSubmitted() => vehicleRenderer.CommitMotionFrame();

    public void InvalidateVehicleMotionHistory() => vehicleRenderer.ClearMotionHistory();

    private void ResetVehicleState()
    {
        vehicleRenderer.ClearMotionHistory();

        foreach (var vehicleRegion in vehicleRenderer.Regions.Keys) {
            if (renderRegionsByCoordinate.TryGetValue(vehicleRegion, out var region))
                region.ClearDynamicContents();
        }

        foreach (var (coordinate, _) in rideViewpoints.Bounds) {
            if (renderRegionsByCoordinate.TryGetValue(coordinate, out var region))
                region.ClearDynamicContents();
        }

        rideViewpoints.Clear();
        vehiclePoseResolver.Clear();
        vehiclePoses.Clear();
        vehicleRenderer.ClearInstances();
        ClearVehicleInstances();
    }

    private void ClearVehicleInstances()
    {
        foreach (var (_, meshes) in models.VehicleGraphicsResources)
        foreach (var resources1 in meshes)
            resources1.ClearInstances();
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;

        try {
            parkLoadTask?.GetAwaiter().GetResult();
            CompleteVehicleModelLoad(upload: false);
        }
        catch (Exception ex) {
            Log.Error(ex, "Park loading failed during shutdown");
        }

        parkLoadTask = null;
        pendingParkLoadResult = null;
        uploadWork = null;
        finalizationProgress = null;
        ResetVehicleState();
        vehicleRenderer.Clear();

        Cleanup.Aggregate(o => o
            .Run(peepRenderer.Dispose)
            .Run(simulation.Dispose));
    }

    private sealed record ParkLoadResult(
        string ParkPath, int Width, int Height, float CenterHeight, TerrainMeshData Terrain, WaterMeshData Water, WaterMeshData TrackWater, PathMeshData Paths,
        PathSurfaceMaterials PathSurfaceMaterials, PathNavigation Navigation, PathAccessoryBatch[] PathAccessories, TrackMeshData Tracks, RideSupportMeshData RideSupports,
        RideEntranceExitMeshData RideEntrances, RideEntranceModelBatch[] RideEntranceModels, TreeSceneryBatch[] Trees, SmallSceneryBatch[] SmallScenery, WallModelBatch[] Walls,
        RctTrackElementData[] TrackElements, RctRideEntranceData[] RideEntranceData,
        TrackCenterlinePiece[] Centerlines, RctPaletteEntry[] PaletteData, RctPaletteEntry WaterColour, VehicleModel[] Vehicles)
    {
        public LightData StaticLights { get; init; } = LightGrid.Build([], null, 8, true);
    }
}
