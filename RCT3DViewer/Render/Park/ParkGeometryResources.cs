using RCT3D.Loading;
using RCT3D.Render.Buffers;
using RCT3D.Render.Paths;
using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Rides.Entrances;
using RCT3D.Render.Rides.Stalls;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Vehicle;
using RCT3D.Render.Scenery;
using RCT3D.Render.Terrain;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render.Park;

internal sealed class ParkGeometryResources : IDisposable
{
    private readonly VulkanRenderResources shared;

    private bool isDisposed;
    private bool isDisposedBeforeShadowGraphics;
    private bool isDisposedAfterShadowGraphics;
    private PathSurfaceMaterials? pathSurfaceMaterials;
    private PathSurfaceMeshData? pathSurfaceMesh;
    private WaterMeshData? waterMesh;
    private WaterMeshData? trackWaterMesh;

    public TerrainMaterialLibrary TerrainMaterials { get; }
    public PathMaterialLibrary PathMaterials { get; }
    public PathAccessoryAssetLibrary PathAccessoryAssets { get; }
    public VegetationBuilder TreeSceneryAssets { get; }
    public WallSceneryAssetLibrary WallSceneryAssets { get; }
    public SmallSceneryAssetLibrary SmallSceneryAssets { get; }
    public StallAssetLibrary StallAssets { get; }
    public IndexedIndirectBuffer? TerrainIndirectBuffer { get; private set; }
    public IndexedIndirectBuffer? SceneryIndirectBuffer { get; private set; }
    public IndexedIndirectBuffer? ShadowRegionIndirectBuffer { get; private set; }
    public RideViewpointBuffer? RideViewpointBuffer { get; private set; }
    public TerrainGraphicsResources? TerrainGraphicsResources { get; private set; }
    public TerrainGraphicsResources? PathGraphicsResources { get; private set; }
    public PathSurfaceGraphicsResources? PathSurfaceGraphicsResources { get; private set; }
    public TerrainGraphicsResources? PathRailingGraphicsResources { get; private set; }
    public TerrainGraphicsResources? PathSupportGraphicsResources { get; private set; }
    public TerrainGraphicsResources? TrackGraphicsResources { get; private set; }
    public TerrainGraphicsResources? VehiclePathGraphicsResources { get; private set; }
    public TerrainGraphicsResources? RideSupportGraphicsResources { get; private set; }
    public TerrainGraphicsResources? RideEntranceGraphicsResources { get; private set; }
    public WaterGraphicsResources? WaterGraphicsResources { get; private set; }
    public PipelineLayout PipelineLayout => TerrainGraphicsResources?.PipelineLayout ?? default;
    public DescriptorSet TerrainDescriptorSet => TerrainGraphicsResources?.DescriptorSet ?? default;
    public Buffer VertexBuffer => TerrainGraphicsResources?.VertexBuffer ?? default;
    public Buffer IndexBuffer => TerrainGraphicsResources?.IndexBuffer ?? default;

    public ParkGeometryResources(VulkanRenderResources shared,
        TerrainMaterialLibrary terrainMaterials,
        PathMaterialLibrary pathMaterials,
        PathAccessoryAssetLibrary pathAccessoryAssets,
        VegetationBuilder treeSceneryAssets,
        WallSceneryAssetLibrary wallSceneryAssets,
        SmallSceneryAssetLibrary smallSceneryAssets, StallAssetLibrary stallAssets)
    {
        this.shared = shared;
        TerrainMaterials = terrainMaterials;
        PathMaterials = pathMaterials;
        PathAccessoryAssets = pathAccessoryAssets;
        TreeSceneryAssets = treeSceneryAssets;
        WallSceneryAssets = wallSceneryAssets;
        SmallSceneryAssets = smallSceneryAssets;
        StallAssets = stallAssets;

        try {
            var device = shared.DeviceContext!;

            if (device.SupportsMultiDrawIndirect) {
                TerrainIndirectBuffer = new IndexedIndirectBuffer(device);
                ShadowRegionIndirectBuffer = new IndexedIndirectBuffer(device);
            }

            if (device.SupportsMultiDrawIndirect && device.SupportsIndirectFirstInstance)
                SceneryIndirectBuffer = new IndexedIndirectBuffer(device);

            RideViewpointBuffer = new RideViewpointBuffer(device, VulkanRenderResources.MaxFramesInFlight);
        }
        catch (Exception initializationFailure) {
            try {
                Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Park geometry initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    public void InitializeTerrainGraphics(ParkRenderTargetResources targets)
    {
        TerrainGraphicsResources = new TerrainGraphicsResources(shared.DeviceContext!, targets.DeferredTargets!.GBufferRenderPass,
            targets.UniformBufferResources!.DescriptorSetLayout,
            MaterialTextureArrayData.From(TerrainMaterials), shaderNameOverride: Path.Combine("object", "terrain"),
            createWireframePipeline: true, colorAttachmentCount: 4);
        TerrainGraphicsResources.CreatePipeline();
    }

    public void InitializePathGraphics(ParkRenderTargetResources targets)
    {
        PathGraphicsResources = CreatePathGraphics(targets);
        PathGraphicsResources.CreatePipeline();
    }

    public void InitializePathRailingGraphics(ParkRenderTargetResources targets)
    {
        PathRailingGraphicsResources = CreatePathGraphics(targets);
        PathRailingGraphicsResources.CreatePipeline();
    }

    public void InitializePathSupportGraphics(ParkRenderTargetResources targets)
    {
        PathSupportGraphicsResources = CreatePathGraphics(targets);
        PathSupportGraphicsResources.CreatePipeline();
    }

    private TerrainGraphicsResources CreatePathGraphics(ParkRenderTargetResources targets) =>
        new(shared.DeviceContext!, targets.DeferredTargets!.GBufferRenderPass, targets.UniformBufferResources!.DescriptorSetLayout,
            MaterialTextureArrayData.From(PathMaterials), shaderNameOverride: Path.Combine("object", "pathStructure"),
            createWireframePipeline: true, colorAttachmentCount: 4, usePathStructureVertex: true);

    public void InitializeWaterGraphics(ParkRenderTargetResources targets) =>
        WaterGraphicsResources = CreateWaterGraphicsResources(targets);

    public IReadOnlyList<ParkLoadStep> GetUploadSteps(TerrainMeshData terrain, PathMeshData paths, WaterMeshData water, TrackMeshData tracks,
        RideSupportMeshData rideSupports, RideEntranceExitMeshData rideEntrances, PathSurfaceMaterials materials,
        ParkRenderTargetResources targets) =>
    [
        new("Uploading terrain and tunnels...", () => {
            TerrainGraphicsResources!.ClearMesh();
            TerrainGraphicsResources.UploadMesh(terrain);
        }),
        new("Uploading path structures...", () => {
            PathGraphicsResources!.ClearMesh();
            PathGraphicsResources.UploadMesh(paths);
        }),
        new("Uploading path surfaces...", () => CreatePathSurfaceGraphicsResources(materials, paths.Surfaces, targets)),
        new("Uploading path railings...", () => {
            PathRailingGraphicsResources!.ClearMesh();
            PathRailingGraphicsResources.UploadMesh(paths.Railings);
        }),
        new("Uploading path supports...", () => {
            PathSupportGraphicsResources!.ClearMesh();
            PathSupportGraphicsResources.UploadMesh(paths.Supports);
        }),
        new("Uploading water...", () => {
            waterMesh = water;
            WaterGraphicsResources!.UploadMesh(water);
        }),
        new("Uploading ride tracks...", () => {
            CreateTrackGraphicsResources(targets);
            TrackGraphicsResources!.UploadMesh(tracks);
        }),
        new("Uploading ride supports...", () => {
            CreateRideSupportGraphicsResources(targets);
            RideSupportGraphicsResources!.UploadMesh(rideSupports);
        }),
        new("Uploading ride entrances...", () => {
            CreateRideEntranceGraphicsResources(targets);
            RideEntranceGraphicsResources!.UploadMesh(rideEntrances);
        })
    ];

    public void UploadTrackWater(WaterMeshData mesh)
    {
        trackWaterMesh = mesh;
        WaterGraphicsResources!.UploadTrackMesh(mesh);
    }

    public void ClearParkMeshes()
    {
        try {
            Cleanup.Aggregate(o => o
                .Run(() => TerrainGraphicsResources?.ClearMesh())
                .Run(() => PathGraphicsResources?.ClearMesh())
                .Run(ClearPathSurfaceGraphicsResources)
                .Run(() => PathRailingGraphicsResources?.ClearMesh())
                .Run(() => PathSupportGraphicsResources?.ClearMesh())
                .Run(() => WaterGraphicsResources?.ClearMesh())
                .Run(() => TrackGraphicsResources?.ClearMesh())
                .Run(() => VehiclePathGraphicsResources?.ClearMesh())
                .Run(() => RideSupportGraphicsResources?.ClearMesh())
                .Run(() => RideEntranceGraphicsResources?.ClearMesh()));
        }
        finally {
            waterMesh = null;
            trackWaterMesh = null;
        }
    }

    public void CreateVehiclePathGraphicsResources(ParkRenderTargetResources targets)
    {
        var previousResources = VehiclePathGraphicsResources;
        VehiclePathGraphicsResources = null;
        previousResources?.Dispose();

        var lineResources = new TerrainGraphicsResources(shared.DeviceContext!, targets.DeferredTargets!.GBufferRenderPass,
            targets.UniformBufferResources!.DescriptorSetLayout, MaterialTextureArrayData.From(TerrainMaterials),
            shaderNameOverride: Path.Combine("object", "vehiclePathDebug"), colorAttachmentCount: 4,
            useTrackVertexColor: true, topology: PrimitiveTopology.LineList);

        try {
            lineResources.CreatePipeline();
            VehiclePathGraphicsResources = lineResources;
        }
        catch (Exception initializationFailure) {
            try {
                lineResources.Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Vehicle path initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    public void CreatePathSurfaceGraphicsResources(PathSurfaceMaterials materials, PathSurfaceMeshData mesh, ParkRenderTargetResources targets)
    {
        ClearPathSurfaceGraphicsResources();
        PathSurfaceGraphicsResources = CreatePathSurfaceResources(materials, mesh, targets);
        pathSurfaceMaterials = materials;
        pathSurfaceMesh = mesh;
    }

    private PathSurfaceGraphicsResources CreatePathSurfaceResources(PathSurfaceMaterials materials, PathSurfaceMeshData mesh,
        ParkRenderTargetResources targets)
    {
        var surfaceResources = new PathSurfaceGraphicsResources(materials, shared.DeviceContext!, targets.DeferredTargets!.GBufferRenderPass,
            targets.DeferredTargets.ShadowTargets!.RenderPass, targets.UniformBufferResources!.DescriptorSetLayout,
            shared.CommandPool, colorAttachmentCount: 4);

        try {
            surfaceResources.UploadMesh(mesh.Vertices, mesh.Indices);
            return surfaceResources;
        }
        catch (Exception initializationFailure) {
            try {
                surfaceResources.Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Path surface initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    public (IDisposable? Water, IDisposable? PathSurface) ReplaceShadowDependentResources(ParkRenderTargetResources targets)
    {
        WaterGraphicsResources? replacementWater = null;
        PathSurfaceGraphicsResources? replacementPathSurface = null;

        try {
            replacementWater = CreateWaterGraphicsResources(targets);

            if (pathSurfaceMaterials is { } materials && pathSurfaceMesh is { } mesh)
                replacementPathSurface = CreatePathSurfaceResources(materials, mesh, targets);
        }
        catch (Exception replacementFailure) {
            try {
                Cleanup.Aggregate(o => o
                    .Run(() => replacementPathSurface?.Dispose())
                    .Run(() => replacementWater?.Dispose()));
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Shadow geometry replacement and cleanup failed.", replacementFailure, cleanupFailure);
            }

            throw;
        }

        var previousWater = WaterGraphicsResources;
        var previousPathSurface = PathSurfaceGraphicsResources;
        WaterGraphicsResources = replacementWater;

        if (pathSurfaceMaterials is not null)
            PathSurfaceGraphicsResources = replacementPathSurface;

        return (previousWater, previousPathSurface);
    }

    public void DisposeReplacedShadowDependentResources((IDisposable? Water, IDisposable? PathSurface) previous)
    {
        Cleanup.Aggregate(o => o
            .Run(() => previous.Water?.Dispose())
            .Run(() => previous.PathSurface?.Dispose()));
    }

    private WaterGraphicsResources CreateWaterGraphicsResources(ParkRenderTargetResources targets)
    {
        var waterResources = new WaterGraphicsResources(shared.DeviceContext!, targets.DeferredTargets!.WaterRenderPass,
            targets.UniformBufferResources!.DescriptorSetLayout, targets.SkyTargets!, targets.DeferredTargets.ShadowTargets!);
        
        try {
            waterResources.CreatePipeline();

            if (waterMesh is { } mesh)
                waterResources.UploadMesh(mesh);
            if (trackWaterMesh is { } trackMesh)
                waterResources.UploadTrackMesh(trackMesh);

            return waterResources;
        }
        catch (Exception initializationFailure) {
            try {
                waterResources.Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Water initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    public void ClearPathSurfaceGraphicsResources()
    {
        var resources = PathSurfaceGraphicsResources;
        PathSurfaceGraphicsResources = null;
        pathSurfaceMaterials = null;
        pathSurfaceMesh = null;
        resources?.Dispose();
    }

    public void CreateTrackGraphicsResources(ParkRenderTargetResources targets)
    {
        var previousResources = TrackGraphicsResources;
        TrackGraphicsResources = null;
        previousResources?.Dispose();
        TrackGraphicsResources = CreateTrackStyleResources(targets);
    }

    public void CreateRideSupportGraphicsResources(ParkRenderTargetResources targets)
    {
        var previousResources = RideSupportGraphicsResources;
        RideSupportGraphicsResources = null;
        previousResources?.Dispose();
        RideSupportGraphicsResources = CreateTrackStyleResources(targets);
    }

    public void CreateRideEntranceGraphicsResources(ParkRenderTargetResources targets)
    {
        var previousResources = RideEntranceGraphicsResources;
        RideEntranceGraphicsResources = null;
        previousResources?.Dispose();
        RideEntranceGraphicsResources = CreateTrackStyleResources(targets);
    }

    private TerrainGraphicsResources CreateTrackStyleResources(ParkRenderTargetResources targets)
    {
        var resources = new TerrainGraphicsResources(shared.DeviceContext!, targets.DeferredTargets!.GBufferRenderPass,
            targets.UniformBufferResources!.DescriptorSetLayout, MaterialTextureArrayData.From(TerrainMaterials),
            shaderNameOverride: Path.Combine("object", "track"), createWireframePipeline: true,
            colorAttachmentCount: 4, useTrackVertexColor: true);

        try {
            resources.CreatePipeline();
            resources.CreateTextureResources(shared.CommandPool);
            return resources;
        }
        catch (Exception initializationFailure) {
            try {
                resources.Dispose();
            }
            catch (Exception cleanupFailure) {
                throw new AggregateException("Track graphics initialization and cleanup failed.", initializationFailure, cleanupFailure);
            }

            throw;
        }
    }

    public void DisposeBeforeShadowGraphics()
    {
        if (isDisposedBeforeShadowGraphics) return;
        isDisposedBeforeShadowGraphics = true;

        try {
            Cleanup.Aggregate(o => o
                .Run(() => WaterGraphicsResources?.Dispose())
                .Run(() => TrackGraphicsResources?.Dispose())
                .Run(() => VehiclePathGraphicsResources?.Dispose())
                .Run(() => RideViewpointBuffer?.Dispose())
                .Run(() => RideSupportGraphicsResources?.Dispose())
                .Run(() => RideEntranceGraphicsResources?.Dispose())
                .Run(() => PathSupportGraphicsResources?.Dispose())
                .Run(() => PathRailingGraphicsResources?.Dispose())
                .Run(ClearPathSurfaceGraphicsResources));
        }
        finally {
            WaterGraphicsResources = null;
            waterMesh = null;
            trackWaterMesh = null;
            TrackGraphicsResources = null;
            VehiclePathGraphicsResources = null;
            RideViewpointBuffer = null;
            RideSupportGraphicsResources = null;
            RideEntranceGraphicsResources = null;
            PathSupportGraphicsResources = null;
            PathRailingGraphicsResources = null;
        }
    }

    public void DisposeAfterShadowGraphics()
    {
        if (isDisposedAfterShadowGraphics) return;
        isDisposedAfterShadowGraphics = true;

        try {
            Cleanup.Aggregate(o => o
                .Run(() => PathGraphicsResources?.Dispose())
                .Run(() => TerrainGraphicsResources?.Dispose())
                .Run(() => TerrainIndirectBuffer?.Dispose())
                .Run(() => SceneryIndirectBuffer?.Dispose())
                .Run(() => ShadowRegionIndirectBuffer?.Dispose()));
        }
        finally {
            PathGraphicsResources = null;
            TerrainGraphicsResources = null;
            TerrainIndirectBuffer = null;
            SceneryIndirectBuffer = null;
            ShadowRegionIndirectBuffer = null;
        }
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;

        Cleanup.Aggregate(o => o
            .Run(DisposeBeforeShadowGraphics)
            .Run(DisposeAfterShadowGraphics));
    }
}
