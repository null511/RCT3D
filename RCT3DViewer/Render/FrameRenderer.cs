using RCT3D.Camera;
using RCT3D.Render.Buffers;
using RCT3D.Render.Park;
using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Rides.Entrances;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Shaders;
using RCT3D.Render.Terrain;
using RCT3D.Render.UI;
using Silk.NET.Maths;
using Silk.NET.Vulkan;
using System.Numerics;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render;

internal delegate void UpdatePeepInstances(uint frame, ViewFrustum cameraFrustum, ReadOnlySpan<ViewFrustum> shadowFrusta);

internal sealed unsafe partial class FrameRenderer(
    VulkanRenderResources shared,
    ParkRenderTargetResources resources,
    ParkGeometryResources geometry,
    ParkModelResources models,
    ViewerUiController ui,
    CameraManager camera)
{
    private const float MoonShadowSunYThreshold = 0.0f;
    private const float WeatherReferenceHeight = 112.0f;
    private const float WeatherMapMinimumHeight = -32.0f;
    private const float WeatherMapMaximumHeight = 256.0f;
    private const float WeatherMapExtent = 192.0f;

    private readonly List<ParkRenderRegion> visibleWaterRegions = new();
    private readonly WaterRegionDepthComparer waterRegionDepthComparer = new();
    private readonly List<RenderRegionModelBatch> visibleTranslucentScenery = new();
    private readonly TranslucentSceneryDepthComparer translucentSceneryDepthComparer = new();
    private readonly Dictionary<RenderRegionCoordinate, ParkRenderRegion> regionsByCoordinate = new();
    private readonly RegionQuadtree regionQuadtree = new();
    private DrawIndexedIndirectCommand[] sceneryCommands = [];
    private DrawIndexedIndirectCommand[] shadowRegionCommands = [];
    private readonly bool[] primaryInitialized = new bool[2];
    private readonly bool[] taaHistoryInitialized = new bool[2];

    private uint frameCounter;
    private Vector3 cameraPositionLast;
    private Matrix4x4 viewRotationLast = Matrix4x4.Identity;
    private Matrix4x4 projectionLast = Matrix4x4.Identity;
    private bool taaHistoryValid;
    private bool taaEnabledLastFrame = true;
    private bool pointLightsEnabledLastFrame = true;
    private bool shadowsEnabledLastFrame = true;
    private bool weatherOcclusionEnabledLastFrame = true;
    private bool bloomInitialized;
    private int primaryReadIndex;
    private int taaHistoryReadIndex = 1;
    private int? recordedTaaHistoryWriteIndex;
    private bool shadowMapInitialized;
    private bool skyViewInitialized;
    private ulong taaFrameIndex;
    private Vector3 cameraPositionCurrent;
    private Matrix4x4 viewRotationCurrent = Matrix4x4.Identity;
    private Matrix4x4 projectionCurrent = Matrix4x4.Identity;
    private Matrix4x4 viewProjectionLast = Matrix4x4.Identity;
    private Matrix4x4 viewProjectionCurrent = Matrix4x4.Identity;
    private ParkRenderRegion[]? cachedParkRegions;
    private bool weatherDepthInitialized;
    private bool weatherMapCommitted;
    private int weatherMapTileX;
    private int weatherMapTileY;
    private Vector2 weatherMapSlope;
    private Vector2 weatherMapCenter;
    private Matrix4x4 weatherMapViewProjection = Matrix4x4.Identity;
    private bool pendingWeatherMap;
    private int pendingWeatherMapTileX;
    private int pendingWeatherMapTileY;
    private Vector2 pendingWeatherMapSlope;
    private Vector2 pendingWeatherMapCenter;
    private Matrix4x4 pendingWeatherMapViewProjection;

    private Vk Vk => shared.Vk!;
    /// <summary>
    /// Record starts a pending sample; DrawPresentation adds its draw; FrameSubmitted publishes it.
    /// Read the cached summaries or Completed on the rendering thread. Call Profile.Reset for skipped frames that
    /// never reach this renderer; swapchain/history invalidation and park-region replacement reset here.
    /// </summary>
    public RendererFrameProfile Profile { get; } = new();
    public (int Visible, int Total) SectionMetrics { get; private set; }
    public VisibilityQueryMetrics CameraVisibilityMetrics { get; private set; }
    public VisibilityQueryMetrics[] ShadowVisibilityMetrics { get; } = new VisibilityQueryMetrics[(int)ShadowRenderTargets.CascadeCount];


    public void Record(
        CommandBuffer commandBuffer,
        uint imageIndex,
        uint currentFrame,
        TerrainMeshData? terrainMesh,
        PathMeshData? pathMesh,
        WaterMeshData? waterMesh,
        Vector4 waterColour,
        TrackMeshData? trackMesh,
        RideSupportMeshData? rideSupportMesh,
        RideEntranceExitMeshData? rideEntranceExitMesh,
        ParkRenderRegion[] parkRegions,
        Action<uint> updateVehicleInstances,
        UpdatePeepInstances updatePeepInstances,
        Action<CommandBuffer, DescriptorSet> drawPeeps,
        Action<CommandBuffer, DescriptorSet, int> drawPeepShadows)
    {
        pendingWeatherMap = false;
        if (!ReferenceEquals(cachedParkRegions, parkRegions)) {
            Profile.Reset();
            weatherMapCommitted = false;
        }

        Profile.BeginFrame(ui.PerformanceStatistics?.Enabled == true, ui.ShadowMappingEnabled);
        Profile.SetScenerySubmissionMode(geometry.SceneryIndirectBuffer is not null);
        var recordingStart = Profile.Timestamp();
        SectionMetrics = (0, 0);
        recordedTaaHistoryWriteIndex = null;

        if (taaEnabledLastFrame != ui.TaaEnabled || pointLightsEnabledLastFrame != ui.PointLightsEnabled
            || shadowsEnabledLastFrame != ui.ShadowMappingEnabled || weatherOcclusionEnabledLastFrame != ui.WeatherOcclusionEnabled) {
            taaHistoryValid = false;
            taaEnabledLastFrame = ui.TaaEnabled;
            pointLightsEnabledLastFrame = ui.PointLightsEnabled;
            shadowsEnabledLastFrame = ui.ShadowMappingEnabled;
            weatherOcclusionEnabledLastFrame = ui.WeatherOcclusionEnabled;
        }

        var extent = resources.SwapchainExtent;
        var deferredTargets = resources.DeferredTargets!;
        var ssaoEnabled = ui.SsaoEnabled && deferredTargets.Ssao is not null;
        var pointLightsEnabled = ui.PointLightsEnabled;
        var shadowsEnabled = ui.ShadowMappingEnabled;
        var weatherOcclusionEnabled = ui.WeatherOcclusionEnabled;
        var deferredPassResources = resources.DeferredPassResources!;
        var aspect = (float)extent.Width / extent.Height;
        var view = camera.GetViewMatrix();
        var projection = camera.GetProjectionMatrix(aspect);
        var viewProjection = view * projection;

        if (!Matrix4x4.Invert(projection, out var projectionInverse))
            throw new InvalidOperationException("The camera projection matrix is not invertible.");

        if (!Matrix4x4.Invert(view, out var viewInverse))
            throw new InvalidOperationException("The camera view matrix is not invertible.");

        CalculateSunDirection(out _, out var sunDirection);
        var shadowLightDirection = sunDirection.Y < MoonShadowSunYThreshold
            ? -sunDirection : sunDirection;

        var cameraPosition = camera.Position;
        var viewRotation = view;
        viewRotation.M41 = 0.0f;
        viewRotation.M42 = 0.0f;
        viewRotation.M43 = 0.0f;
        var previousViewRotation = frameCounter == 0 ? viewRotation : viewRotationLast;
        var previousProjection = frameCounter == 0 ? projection : projectionLast;
        var previousCameraPosition = frameCounter == 0 ? cameraPosition : cameraPositionLast;

        if (!Matrix4x4.Invert(viewRotation, out var inverseViewRotation))
            throw new InvalidOperationException("The camera view rotation matrix is not invertible.");

        var previousCameraDeltaInView = Vector3.TransformNormal(previousCameraPosition - cameraPosition, viewRotation);
        var currentViewToPreviousView = Matrix4x4.CreateTranslation(-previousCameraDeltaInView)
            * inverseViewRotation
            * previousViewRotation;
        var currentViewToPreviousClip = currentViewToPreviousView * previousProjection;
        var visibilityStart = Profile.Timestamp();
        var (shadowViewProjections, shadowProjections, cascadeSplits) = CreateShadowViewProjections(camera, aspect, shadowLightDirection, ui.ShadowRadius,
            ui.ShadowResolution);

        Span<ViewFrustum> shadowFrusta = stackalloc ViewFrustum[(int)ShadowRenderTargets.CascadeCount];

        if (ui.ShadowMappingEnabled) {
            for (var cascade = 0; cascade < shadowFrusta.Length; cascade++)
                shadowFrusta[cascade] = ViewFrustum.FromViewProjection(shadowViewProjections[cascade]);
        }

        var viewFrustum = ViewFrustum.FromViewProjection(viewProjection);
        regionQuadtree.EnsureTopology(parkRegions);
        regionQuadtree.Refit();

        foreach (var region in parkRegions) {
            region.CameraVisible = false;
            region.ShadowVisible = false;
            region.WeatherVisible = false;
            region.ShadowVisibilityMask = 0;
        }

        CameraVisibilityMetrics = regionQuadtree.Query(in viewFrustum);
        Array.Clear(ShadowVisibilityMetrics);

        if (ui.ShadowMappingEnabled) {
            for (var cascade = 0; cascade < shadowFrusta.Length; cascade++)
                ShadowVisibilityMetrics[cascade] = regionQuadtree.Query(in shadowFrusta[cascade], cascade);
        }

        var ridesDistance = ui.RidesRenderDistance;
        var rideVehiclesDistance = ui.RideVehiclesRenderDistance;
        var supportsDistance = ui.SupportsRenderDistance;
        var sceneryDistance = ui.SceneryRenderDistance;

        foreach (var region in parkRegions) {
            var distanceSquared = region.HasBounds
                ? Vector3.DistanceSquared(cameraPosition, region.Bounds.Center)
                : float.PositiveInfinity;
            region.TrackLod = TrackLod.Select(distanceSquared, ui.MinimumTrackLod, ui.Lod1Distance, ui.Lod2Distance);
            region.RidesInRange = ridesDistance == 0.0f || distanceSquared <= ridesDistance * ridesDistance;
            region.RideVehiclesInRange = rideVehiclesDistance == 0.0f || distanceSquared <= rideVehiclesDistance * rideVehiclesDistance;
            region.SupportsInRange = supportsDistance == 0.0f || distanceSquared <= supportsDistance * supportsDistance;
            region.SceneryInRange = sceneryDistance == 0.0f || distanceSquared <= sceneryDistance * sceneryDistance;
            region.VehicleInstancesVisible = region.HasDynamicBounds && region.RideVehiclesInRange
                && (region.CameraVisible || region.ShadowVisibilityMask != 0);
        }

        EnsureRegionLookup(parkRegions);
        var weatherMap = PlanWeatherMap(cameraPosition,
            ui.EffectivePrecipitation > 0.0001f || ui.EffectiveWetness > 0.0001f || ui.SurfaceSnow > 0.0001f, out var weatherSlope);
        if (weatherMap.Refresh) {
            var weatherFrustum = ViewFrustum.FromViewProjection(weatherMap.ViewProjection);
            foreach (var region in parkRegions)
                region.WeatherVisible = region.HasStaticBounds && weatherFrustum.Intersects(region.StaticBounds);
        }
        Profile.CaptureVisibility(parkRegions, CameraVisibilityMetrics, ShadowVisibilityMetrics);
        Profile.SetVisibilityTime(visibilityStart);
        var vehiclesStart = Profile.Timestamp();
        updateVehicleInstances(currentFrame);
        Profile.SetVehicleTime(vehiclesStart);
        if (ui.ShowPeeps) {
            var peepsStart = Profile.Timestamp();
            updatePeepInstances(currentFrame, viewFrustum, ui.ShadowMappingEnabled ? shadowFrusta : ReadOnlySpan<ViewFrustum>.Empty);
            Profile.SetPeepUpdateTime(peepsStart);
        }

        var renderDimensions = new Vector2D<uint>(extent.Width, extent.Height);
        var uniformDescriptorSet = resources.UniformBufferResources!.GetDescriptorSet(currentFrame);
        CameraUniforms cameraUniforms = new() {
            CameraPosition = new Vector4(cameraPosition, 1.0f),
            View = view,
            Projection = projection,
            ViewProjection = viewProjection,
            ProjectionInverse = projectionInverse,
            ViewInverse = viewInverse,
        };

        var taaJitter = ui.TaaEnabled ? GetR2Jitter(taaFrameIndex + 1) : Vector2.Zero;
        TemporalUniforms temporalUniforms = new() {
            CurrentViewToPreviousClip = currentViewToPreviousClip,
            PreviousViewProjection = frameCounter == 0 ? viewProjection : viewProjectionLast,
            TaaHistoryValid = taaHistoryValid ? 1u : 0u,
        };

        SceneUniforms sceneUniforms = new() {
            RenderDimensions = renderDimensions,
            TaaJitter = taaJitter,
            SunDirection = new Vector4(sunDirection, 0.0f),
            SkyLightDirection = new Vector4(sunDirection.Y > 0.0f ? sunDirection : -sunDirection, 0.0f),
            WaterColour = waterColour,
            FrameCounter = frameCounter,
            TaaSharpen = ui.Sharpening,
            MipBias = ui.MipBias,
            DebugView = ui.DebugView,
            ShadowMappingEnabled = ui.ShadowMappingEnabled ? 1u : 0u,
            TaaEnabled = ui.TaaEnabled ? 1u : 0u,
            BloomStrength = ui.BloomStrength,
            SsaoEnabled = ssaoEnabled ? 1u : 0u,
            WaterOffset = ui.WaterOffset,
            WaterFlowPhase = ui.WaterFlowPhase,
        };

        ShadowUniforms shadowUniforms = new() {
            CascadeSplits = cascadeSplits,
            Resolution = ui.ShadowResolution,
        };

        WeatherUniforms weatherUniforms = new() {
            Precipitation = ui.EffectivePrecipitation,
            Gloom = ui.EffectiveGloom,
            SnowFraction = ui.EffectiveSnowFraction,
            MapReady = ui.WeatherOcclusionEnabled && weatherMap.Ready ? 1.0f : 0.0f,
            MapViewProjection = weatherMap.ViewProjection,
            WindSlope = weatherSlope,
            TexturePhase = ui.WeatherTexturePhase,
            MapParameters = new Vector4(WeatherMapExtent, weatherMap.Center.X, weatherMap.Center.Y, WeatherReferenceHeight),
            SheetParameters = new Vector4(WeatherReferenceHeight, WeatherGraphicsResources.SheetGridSize, 64.0f, 30.0f),
            Wetness = ui.EffectiveWetness,
            WindAnimation = ui.WindAnimation,
            WindStrength = ui.WindStrength,
            SurfaceSnow = ui.SurfaceSnow,
        };

        for (var cascade = 0; cascade < ShadowRenderTargets.CascadeCount; cascade++) {
            shadowUniforms.ShadowViewProjection[cascade] = shadowViewProjections[cascade];
            shadowUniforms.ShadowProjection[cascade] = shadowProjections[cascade];
        }

        resources.UniformBufferResources.Update(currentFrame, cameraUniforms, temporalUniforms, sceneUniforms, shadowUniforms, weatherUniforms);
        if (weatherMap.Refresh)
            RecordWeatherDepth(commandBuffer, uniformDescriptorSet, terrainMesh, pathMesh, waterMesh, trackMesh,
                rideSupportMesh, rideEntranceExitMesh, parkRegions);

        var skyImageOldLayout = skyViewInitialized ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.Undefined;

        RecordImageBarrier(commandBuffer, resources.SkyTargets!.SkyViewImage, skyImageOldLayout, ImageLayout.General,
            skyViewInitialized ? PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit : PipelineStageFlags.TopOfPipeBit,
            skyViewInitialized ? AccessFlags.ShaderReadBit : AccessFlags.None,
            PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit);

        deferredPassResources.SkyView.Dispatch(commandBuffer, 0, uniformDescriptorSet, new Vector2D<uint>(256, 256));

        RecordImageBarrier(commandBuffer, resources.SkyTargets.SkyViewImage, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit,
            PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit, AccessFlags.ShaderReadBit);

        skyViewInitialized = true;

        var irradianceAccess = AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit;
        RecordImageBarrier(commandBuffer, resources.SkyTargets.SkyIrradianceImage, ImageLayout.General, ImageLayout.General,
            PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit, irradianceAccess,
            PipelineStageFlags.ComputeShaderBit, irradianceAccess);

        deferredPassResources.SkyIrradiance.Dispatch(commandBuffer, 0, uniformDescriptorSet, new Vector2D<uint>(16, 16));

        RecordImageBarrier(commandBuffer, resources.SkyTargets.SkyIrradianceImage, ImageLayout.General, ImageLayout.General,
            PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit,
            PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit, AccessFlags.ShaderReadBit);

        var mainGeometryStart = Profile.Timestamp();
        var clearValues = stackalloc ClearValue[5];
        clearValues[0] = new ClearValue {
            Color = new ClearColorValue(0.0f, 0.0f, 0.0f, 0.0f),
        };
        clearValues[1] = new ClearValue {
            Color = new ClearColorValue(0.0f, 0.0f, 0.0f, 0.0f),
        };
        clearValues[2] = new ClearValue {
            Color = new ClearColorValue(0.0f, 0.0f, 0.0f, 0.0f),
        };
        clearValues[3] = new ClearValue {
            Color = new ClearColorValue(0.0f, 0.0f, 0.0f, 0.0f),
        };
        clearValues[4] = new ClearValue {
            DepthStencil = new ClearDepthStencilValue {
                Depth = 1.0f,
                Stencil = 0,
            },
        };

        RenderPassBeginInfo renderPassInfo = new() {
            SType = StructureType.RenderPassBeginInfo,
            RenderPass = deferredTargets.GBufferRenderPass,
            Framebuffer = deferredTargets.GBufferFramebuffer,
            RenderArea = new Rect2D(new Offset2D(0, 0), extent),
            ClearValueCount = 5,
            PClearValues = clearValues
        };

        Vk.CmdBeginRenderPass(commandBuffer, in renderPassInfo, SubpassContents.Inline);
        var terrainResources = geometry.TerrainGraphicsResources!;
        var terrainPipeline = ui.WireframeEnabled ? terrainResources.WireframePipeline : terrainResources.Pipeline;
        Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, terrainPipeline);

        Viewport viewport = new() {
            X = 0.0f,
            Y = 0.0f,
            Width = extent.Width,
            Height = extent.Height,
            MinDepth = 0.0f,
            MaxDepth = 1.0f,
        };

        Rect2D scissor = new() {
            Offset = new Offset2D(0, 0),
            Extent = extent,
        };

        Vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);
        Vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);

        var terrainDescriptorSet = geometry.TerrainDescriptorSet;
        var terrainDescriptorSets = stackalloc DescriptorSet[2];
        terrainDescriptorSets[0] = uniformDescriptorSet;
        terrainDescriptorSets[1] = terrainDescriptorSet;
        Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, geometry.PipelineLayout, 0, 2, terrainDescriptorSets, 0, null);

        ulong offset = 0;
        if (terrainMesh is { Vertices.Length: > 0, Indices.Length: > 0 } && geometry.VertexBuffer.Handle != 0 && geometry.IndexBuffer.Handle != 0) {
            var vertexBuffer = geometry.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in vertexBuffer, in offset);
            Vk.CmdBindIndexBuffer(commandBuffer, geometry.IndexBuffer, 0, IndexType.Uint32);
            var visibleSections = 0;
            var indirect = geometry.TerrainIndirectBuffer;
            foreach (var region in parkRegions) {
                if (region.Terrain is { } range && region.CameraVisible) {
                    visibleSections++;
                    if (indirect is null)
                        Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Terrain, range.IndexCount);
                }
            }
            var terrainApiCommands = indirect is null ? (uint)visibleSections
                : indirect.Draw(commandBuffer, currentFrame, parkRegions);
            Profile.SetTerrainSubmission(terrainApiCommands, indirect is not null);
            SectionMetrics = (visibleSections, terrainMesh.Regions.Length);
        }

        if (rideSupportMesh is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.RideSupportGraphicsResources is { IndexCount: > 0 } supportResources) {
            var supportPipeline = ui.WireframeEnabled ? supportResources.WireframePipeline : supportResources.Pipeline;
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, supportPipeline);
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, supportResources.PipelineLayout,
                0, 1, &uniformDescriptorSet, 0, null);

            var supportVertexBuffer = supportResources.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in supportVertexBuffer, in offset);
            Vk.CmdBindIndexBuffer(commandBuffer, supportResources.IndexBuffer, 0, IndexType.Uint32);

            foreach (var region in parkRegions) {
                if (region.SelectedRideSupportRange is { } range && region.CameraVisible && region.SupportsInRange) {
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Supports, range.IndexCount);
                }
            }
        }

        if (trackMesh is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.TrackGraphicsResources is { IndexCount: > 0 } trackResources) {
            var trackPipeline = ui.WireframeEnabled ? trackResources.WireframePipeline : trackResources.Pipeline;
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, trackPipeline);

            if (trackResources.UsesTrackVertexColor) {
                Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, trackResources.PipelineLayout,
                    0, 1, &uniformDescriptorSet, 0, null);
            }
            else {
                var trackDescriptorSets = stackalloc DescriptorSet[2];
                trackDescriptorSets[0] = uniformDescriptorSet;
                trackDescriptorSets[1] = trackResources.DescriptorSet;
                Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, trackResources.PipelineLayout,
                    0, 2, trackDescriptorSets, 0, null);
            }

            var trackVertexBuffer = trackResources.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in trackVertexBuffer, in offset);
            Vk.CmdBindIndexBuffer(commandBuffer, trackResources.IndexBuffer, 0, IndexType.Uint32);

            foreach (var region in parkRegions) {
                if (region.SelectedTrackRange is { } range && region.CameraVisible && region.RidesInRange) {
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Tracks, range.IndexCount);
                }
            }
        }

        if (rideEntranceExitMesh is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.RideEntranceGraphicsResources is { IndexCount: > 0 } rideEntranceResources) {
            var entrancePipeline = ui.WireframeEnabled ? rideEntranceResources.WireframePipeline : rideEntranceResources.Pipeline;
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, entrancePipeline);
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, rideEntranceResources.PipelineLayout,
                0, 1, &uniformDescriptorSet, 0, null);

            var entranceVertexBuffer = rideEntranceResources.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in entranceVertexBuffer, in offset);
            Vk.CmdBindIndexBuffer(commandBuffer, rideEntranceResources.IndexBuffer, 0, IndexType.Uint32);

            foreach (var region in parkRegions) {
                if (region.RideEntrances is { } range && region.CameraVisible && region.RidesInRange) {
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Other, range.IndexCount);
                }
            }
        }

        var modelDescriptorsBound = false;
        foreach (var region in parkRegions) {
            if (!region.CameraVisible) continue;

            if (region.RideVehiclesInRange) {
                foreach (var vehicleBatch in region.Vehicles) {
                    vehicleBatch.Resources.DrawInstanced(commandBuffer, uniformDescriptorSet, vehicleBatch.Batch, ref modelDescriptorsBound);
                    if (vehicleBatch.Resources.IndexCount != 0 && vehicleBatch.Batch.InstanceCount != 0)
                        Profile.CountDraw(RendererWorkCategory.Vehicles, vehicleBatch.Resources.IndexCount, vehicleBatch.Batch.InstanceCount);
                }
            }

            if (!region.RidesInRange) continue;
            foreach (var batch in region.RideEntranceModels) {
                batch.Resources.DrawInstanced(commandBuffer, uniformDescriptorSet, batch.Batch, ref modelDescriptorsBound, ui.WireframeEnabled);
                if (batch.Resources.IndexCount != 0 && batch.Batch.InstanceCount != 0)
                    Profile.CountDraw(RendererWorkCategory.Other, batch.Resources.IndexCount, batch.Batch.InstanceCount);
            }
        }

        if (pathMesh is { Vertices.Length: > 0, Indices.Length: > 0 } && geometry.PathGraphicsResources is { IndexCount: > 0 } pathResources) {
            var pathPipeline = ui.WireframeEnabled ? pathResources.WireframePipeline : pathResources.Pipeline;
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pathPipeline);
            
            var pathDescriptorSet = pathResources.DescriptorSet;
            var pathDescriptorSets = stackalloc DescriptorSet[2];
            pathDescriptorSets[0] = uniformDescriptorSet;
            pathDescriptorSets[1] = pathDescriptorSet;
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, pathResources.PipelineLayout, 0, 2, pathDescriptorSets, 0, null);
            modelDescriptorsBound = false;

            var pathVertexBuffer = pathResources.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in pathVertexBuffer, in offset);
            Vk.CmdBindIndexBuffer(commandBuffer, pathResources.IndexBuffer, 0, IndexType.Uint32);

            foreach (var region in parkRegions) {
                if (region.Paths is { } range && region.CameraVisible) {
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Paths, range.IndexCount);
                }
            }
        }

        if (pathMesh is { } pathsWithSurfaces
            && pathsWithSurfaces.Surfaces is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.PathSurfaceGraphicsResources is { IndexCount: > 0 } surfaceResources) {
            surfaceResources.BindVisible(commandBuffer, uniformDescriptorSet, ui.WireframeEnabled);
            modelDescriptorsBound = false;
            foreach (var region in parkRegions) {
                if (region.PathSurfaces is { } range && region.CameraVisible) {
                    surfaceResources.DrawRange(commandBuffer, range.FirstIndex, range.IndexCount);
                    if (range.IndexCount != 0)
                        Profile.CountDraw(RendererWorkCategory.Paths, range.IndexCount);
                }
            }
        }

        if (pathMesh is { } pathsWithSupports
            && pathsWithSupports.Supports is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.PathSupportGraphicsResources is { IndexCount: > 0 } pathSupportResources) {
            var supportPipeline = ui.WireframeEnabled ? pathSupportResources.WireframePipeline : pathSupportResources.Pipeline;
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, supportPipeline);
            var structureSets = stackalloc DescriptorSet[2] { uniformDescriptorSet, geometry.PathGraphicsResources!.DescriptorSet };
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, pathSupportResources.PipelineLayout,
                0, 2, structureSets, 0, null);
            modelDescriptorsBound = false;

            var supportVertexBuffer = pathSupportResources.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in supportVertexBuffer, in offset);
            Vk.CmdBindIndexBuffer(commandBuffer, pathSupportResources.IndexBuffer, 0, IndexType.Uint32);

            foreach (var region in parkRegions) {
                if (region.PathSupports is { } range && region.CameraVisible && region.SupportsInRange) {
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Supports, range.IndexCount);
                }
            }
        }

        if (pathMesh is { } pathsWithRailings
            && pathsWithRailings.Railings is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.PathRailingGraphicsResources is { IndexCount: > 0 } railingResources) {
            var railingPipeline = ui.WireframeEnabled ? railingResources.WireframePipeline : railingResources.Pipeline;
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, railingPipeline);
            var structureSets = stackalloc DescriptorSet[2] { uniformDescriptorSet, geometry.PathGraphicsResources!.DescriptorSet };
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, railingResources.PipelineLayout,
                0, 2, structureSets, 0, null);
            modelDescriptorsBound = false;

            var railingVertexBuffer = railingResources.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in railingVertexBuffer, in offset);
            Vk.CmdBindIndexBuffer(commandBuffer, railingResources.IndexBuffer, 0, IndexType.Uint32);

            foreach (var region in parkRegions) {
                if (region.PathRailings is { } range && region.CameraVisible && region.SupportsInRange) {
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Supports, range.IndexCount);
                }
            }
        }

        var sceneryStart = Profile.Timestamp();
        var sceneryIndirect = geometry.SceneryIndirectBuffer;

        if (sceneryIndirect is not null) {
            PrepareSceneryIndirect(sceneryIndirect, currentFrame);
            var typeStart = Profile.BeginSceneryType(SceneryProfileType.Accessories);
            
            foreach (var (_, model) in models.PathAccessoryGraphicsResources)
                DrawIndirectScenery(commandBuffer, currentFrame, uniformDescriptorSet, model, sceneryIndirect, ref modelDescriptorsBound);
            
            Profile.EndSceneryType(typeStart);
        }

        foreach (var region in parkRegions) {
            if (!region.CameraVisible || !region.SceneryInRange) continue;

            if (sceneryIndirect is null && region.PathAccessories.Count > 0) {
                var typeStart = Profile.BeginSceneryType(SceneryProfileType.Accessories);

                foreach (var batch in region.PathAccessories) {
                    batch.Resources.DrawInstanced(commandBuffer, uniformDescriptorSet, batch.Batch, ref modelDescriptorsBound);
                    if (batch.Resources.IndexCount != 0 && batch.Batch.InstanceCount != 0) {
                        Profile.CountDraw(RendererWorkCategory.Scenery, batch.Resources.IndexCount, batch.Batch.InstanceCount);
                        Profile.CountSceneryBindings(batch.Resources);
                        Profile.CountSceneryApiCommands(1);
                    }
                }

                Profile.EndSceneryType(typeStart);
            }

            if (region.Trees.Count > 0) {
                var typeStart = Profile.BeginSceneryType(SceneryProfileType.Vegetation);

                foreach (var batch in region.Trees) {
                    batch.Resources.DrawInstanced(commandBuffer, uniformDescriptorSet, batch.Batch, ref modelDescriptorsBound, ui.WireframeEnabled);
                    if (batch.Resources.IndexCount != 0 && batch.Batch.InstanceCount != 0) {
                        Profile.CountDraw(RendererWorkCategory.Scenery, batch.Resources.IndexCount, batch.Batch.InstanceCount);
                        Profile.CountSceneryBindings(batch.Resources);
                    }
                }

                Profile.EndSceneryType(typeStart);
            }

            if (sceneryIndirect is null && region.SmallScenery.Count > 0) {
                var typeStart = Profile.BeginSceneryType(SceneryProfileType.SmallScenery);

                foreach (var batch in region.SmallScenery) {
                    batch.Resources.DrawInstanced(commandBuffer, uniformDescriptorSet, batch.Batch, ref modelDescriptorsBound, ui.WireframeEnabled);
                    if (batch.Resources.IndexCount != 0 && batch.Batch.InstanceCount != 0) {
                        Profile.CountDraw(RendererWorkCategory.Scenery, batch.Resources.IndexCount, batch.Batch.InstanceCount);
                        Profile.CountSceneryBindings(batch.Resources);
                        Profile.CountSceneryApiCommands(1);
                    }
                }

                Profile.EndSceneryType(typeStart);
            }

            if (sceneryIndirect is null && region.Walls.Count > 0) {
                var typeStart = Profile.BeginSceneryType(SceneryProfileType.Walls);

                foreach (var batch in region.Walls) {
                    batch.Resources.DrawInstanced(commandBuffer, uniformDescriptorSet, batch.Batch, ref modelDescriptorsBound, ui.WireframeEnabled);
                    
                    if (batch.Resources.IndexCount != 0 && batch.Batch.InstanceCount != 0) {
                        Profile.CountDraw(RendererWorkCategory.Scenery, batch.Resources.IndexCount, batch.Batch.InstanceCount);
                        Profile.CountSceneryBindings(batch.Resources);
                        Profile.CountSceneryApiCommands(1);
                    }
                }

                Profile.EndSceneryType(typeStart);
            }
        }

        if (sceneryIndirect is not null) {
            var typeStart = Profile.BeginSceneryType(SceneryProfileType.SmallScenery);

            foreach (var model in models.SmallSceneryGraphicsResources)
                DrawIndirectScenery(commandBuffer, currentFrame, uniformDescriptorSet, model, sceneryIndirect, ref modelDescriptorsBound, wireframe: ui.WireframeEnabled);

            Profile.EndSceneryType(typeStart);
            typeStart = Profile.BeginSceneryType(SceneryProfileType.Walls);
            foreach (var model in models.WallGraphicsResources)
                DrawIndirectScenery(commandBuffer, currentFrame, uniformDescriptorSet, model, sceneryIndirect, ref modelDescriptorsBound, wireframe: ui.WireframeEnabled);

            Profile.EndSceneryType(typeStart);
        }

        if (models.VegetationGraphicsResources is { } vegetation) {
            var typeStart = Profile.BeginSceneryType(SceneryProfileType.Vegetation);
            var apiCommands = vegetation.Draw(commandBuffer, currentFrame, parkRegions, Profile, uniformDescriptorSet, wireframe: ui.WireframeEnabled);
            Profile.SetVegetationSubmission(apiCommands);
            modelDescriptorsBound = false;
            Profile.EndSceneryType(typeStart);
        }
        Profile.SetSceneryTime(sceneryStart);

        if (ui.DebugTrackPaths && geometry.VehiclePathGraphicsResources is { IndexCount: > 0 } lineResources) {
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, lineResources.Pipeline);
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, lineResources.PipelineLayout,
                0, 1, in uniformDescriptorSet, 0, null);
            var lineVertexBuffer = lineResources.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in lineVertexBuffer, in offset);
            Vk.CmdBindIndexBuffer(commandBuffer, lineResources.IndexBuffer, 0, IndexType.Uint32);
            foreach (var region in parkRegions) {
                if (region.VehiclePaths is { } range && region.CameraVisible && region.RidesInRange) {
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Other, range.IndexCount, triangleList: false);
                }
            }
        }

        if (ui.RideViewpoints && geometry.RideViewpointBuffer is { VertexCount: > 0 } viewpoints
            && geometry.VehiclePathGraphicsResources is { } viewpointPipeline) {
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, viewpointPipeline.Pipeline);
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, viewpointPipeline.PipelineLayout,
                0, 1, in uniformDescriptorSet, 0, null);
            var viewpointVertexBuffer = viewpoints.VertexBuffer;
            Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in viewpointVertexBuffer, in offset);
            Vk.CmdDraw(commandBuffer, viewpoints.VertexCount, 1, 0, 0);
            Profile.CountDraw(RendererWorkCategory.Other, viewpoints.VertexCount, triangleList: false);
        }

        if (ui.ShowPeeps) {
            var peepsStart = Profile.Timestamp();
            drawPeeps(commandBuffer, uniformDescriptorSet);
            Profile.SetPeepDrawTime(peepsStart);
        }
        Vk.CmdEndRenderPass(commandBuffer);

        Profile.AddMainGeometryTime(mainGeometryStart);
        if (ssaoEnabled)
            deferredPassResources.Ssao!.Record(commandBuffer, uniformDescriptorSet);

        if (ui.ShadowMappingEnabled || !shadowMapInitialized) {
            var shadowsStart = Profile.Timestamp();
            RecordShadowPass(commandBuffer, uniformDescriptorSet, currentFrame, terrainMesh, pathMesh, trackMesh,
                rideSupportMesh, rideEntranceExitMesh, parkRegions, ui.ShadowMappingEnabled, drawPeepShadows);
            Profile.SetShadowTime(shadowsStart);
        }

        primaryReadIndex = 0;
        var compositeOutput = deferredTargets.Primary(primaryReadIndex).Image;
        BeginPostWrite(commandBuffer, compositeOutput, primaryInitialized[primaryReadIndex], PrimaryReaderStages);
        var weatherDepthSet = resources.WeatherGraphicsResources!.DepthDescriptorSet;
        Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Compute, deferredPassResources.Composite.PipelineLayout,
            2, 1, in weatherDepthSet, 0, null);
        var staticLightSet = resources.StaticLights!.DescriptorSet;
        Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Compute, deferredPassResources.Composite.PipelineLayout,
            3, 1, in staticLightSet, 0, null);
        deferredPassResources.Composite.DispatchWithFeatures(commandBuffer, ssaoEnabled ? 1 : 0, uniformDescriptorSet, renderDimensions, pointLightsEnabled, shadowsEnabled, weatherOcclusionEnabled);
        EndPostWrite(commandBuffer, compositeOutput, PrimaryReaderStages);
        primaryInitialized[primaryReadIndex] = true;

        // Keep opaque depth paired with G-buffer vehicle motion for TAA; the forward pass writes its own copy.
        RecordImageBarrier(commandBuffer, deferredTargets.DepthImage, ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
            PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit,
            AccessFlags.ShaderReadBit | AccessFlags.DepthStencilAttachmentWriteBit,
            PipelineStageFlags.TransferBit, AccessFlags.TransferReadBit, deferredTargets.DepthAspects);
        RecordImageBarrier(commandBuffer, deferredTargets.ForwardDepthImage, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
            PipelineStageFlags.TransferBit | PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit,
            AccessFlags.TransferWriteBit | AccessFlags.DepthStencilAttachmentWriteBit,
            PipelineStageFlags.TransferBit, AccessFlags.TransferWriteBit, deferredTargets.DepthAspects);
        var depthCopy = new ImageCopy {
            SrcSubresource = new ImageSubresourceLayers(ImageAspectFlags.DepthBit, 0, 0, 1),
            DstSubresource = new ImageSubresourceLayers(ImageAspectFlags.DepthBit, 0, 0, 1),
            Extent = new Extent3D(extent.Width, extent.Height, 1),
        };
        Vk.CmdCopyImage(commandBuffer, deferredTargets.DepthImage, ImageLayout.TransferSrcOptimal,
            deferredTargets.ForwardDepthImage, ImageLayout.TransferDstOptimal, 1, &depthCopy);
        RecordImageBarrier(commandBuffer, deferredTargets.DepthImage, ImageLayout.TransferSrcOptimal, ImageLayout.DepthStencilReadOnlyOptimal,
            PipelineStageFlags.TransferBit, AccessFlags.TransferReadBit,
            PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit, AccessFlags.ShaderReadBit, deferredTargets.DepthAspects);
        RecordImageBarrier(commandBuffer, deferredTargets.ForwardDepthImage, ImageLayout.TransferDstOptimal, ImageLayout.DepthStencilAttachmentOptimal,
            PipelineStageFlags.TransferBit, AccessFlags.TransferWriteBit,
            PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit,
            AccessFlags.DepthStencilAttachmentReadBit | AccessFlags.DepthStencilAttachmentWriteBit, deferredTargets.DepthAspects);

        mainGeometryStart = Profile.Timestamp();
        RenderPassBeginInfo waterRenderPassInfo = new() {
            SType = StructureType.RenderPassBeginInfo,
            RenderPass = deferredTargets.WaterRenderPass,
            Framebuffer = deferredTargets.WaterFramebuffer,
            RenderArea = new Rect2D(new Offset2D(0, 0), extent),
            ClearValueCount = 0,
            PClearValues = null
        };

        Vk.CmdBeginRenderPass(commandBuffer, in waterRenderPassInfo, SubpassContents.Inline);
        // The shadow pass uses its own viewport and scissor. Dynamic state persists
        // across render passes, so restore the frame-sized state before drawing water.
        Vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);
        Vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);

        if (waterMesh is not null && geometry.WaterGraphicsResources is { } waterResources
            && (waterResources.IndexCount > 0 || waterResources.TrackIndexCount > 0)) {
            Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pointLightsEnabled ? waterResources.Pipeline : waterResources.PipelineWithoutPointLights);

            var waterDescriptorSets = stackalloc DescriptorSet[3];
            waterDescriptorSets[0] = uniformDescriptorSet;
            waterDescriptorSets[1] = waterResources.SkyDescriptorSet;
            waterDescriptorSets[2] = resources.StaticLights!.DescriptorSet;
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, waterResources.PipelineLayout, 0, 3, waterDescriptorSets, 0, null);

            // Terrain water cannot visibly overlap itself or appear in front of track water.
            if (waterResources.IndexCount > 0) {
                var waterVertexBuffer = waterResources.VertexBuffer;
                Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in waterVertexBuffer, in offset);
                Vk.CmdBindIndexBuffer(commandBuffer, waterResources.IndexBuffer, 0, IndexType.Uint32);

                foreach (var region in parkRegions) {
                    if (region.CameraVisible && region.Water is { } range) {
                        Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                        Profile.CountDraw(RendererWorkCategory.Other, range.IndexCount);
                    }
                }
            }

            if (waterResources.TrackIndexCount > 0) {
                visibleWaterRegions.Clear();
                foreach (var region in parkRegions) {
                    if (region.CameraVisible && region.RidesInRange && region.TrackWater.HasValue)
                        visibleWaterRegions.Add(region);
                }

                waterRegionDepthComparer.CameraPosition = cameraPosition;
                visibleWaterRegions.Sort(waterRegionDepthComparer);

                var trackWaterVertexBuffer = waterResources.TrackVertexBuffer;
                Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in trackWaterVertexBuffer, in offset);
                Vk.CmdBindIndexBuffer(commandBuffer, waterResources.TrackIndexBuffer, 0, IndexType.Uint32);

                foreach (var region in visibleWaterRegions) {
                    var range = region.TrackWater!.Value;
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    Profile.CountDraw(RendererWorkCategory.Other, range.IndexCount);
                }
            }
        }

        visibleTranslucentScenery.Clear();
        foreach (var region in parkRegions) {
            if (region.CameraVisible && region.SceneryInRange)
                visibleTranslucentScenery.AddRange(region.TranslucentScenery);
        }
        if (visibleTranslucentScenery.Count > 0) {
            translucentSceneryDepthComparer.CameraPosition = cameraPosition;
            visibleTranslucentScenery.Sort(translucentSceneryDepthComparer);
            var forwardSets = stackalloc DescriptorSet[2];
            forwardSets[0] = geometry.WaterGraphicsResources!.SkyDescriptorSet;
            forwardSets[1] = resources.StaticLights!.DescriptorSet;
            var pipelineLayout = visibleTranslucentScenery[0].Resources.PipelineLayout;
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, pipelineLayout, 3, 2, forwardSets, 0, null);
            var translucentDescriptorsBound = false;
            foreach (var batch in visibleTranslucentScenery) {
                batch.Resources.DrawTranslucent(commandBuffer, uniformDescriptorSet, batch.Batch, ref translucentDescriptorsBound, ui.WireframeEnabled, pointLightsEnabled, shadowsEnabled);
                if (batch.Resources.IndexCount != 0 && batch.Batch.InstanceCount != 0) {
                    Profile.CountDraw(RendererWorkCategory.Scenery, batch.Resources.IndexCount, batch.Batch.InstanceCount);
                    Profile.CountSceneryBindings(batch.Resources);
                    Profile.CountSceneryApiCommands(1);
                }
            }
        }
        if (ui.EffectivePrecipitation > 0.0001f && ui.EffectiveSnowFraction > 0.0001f) {
            resources.WeatherGraphicsResources!.Draw(commandBuffer, uniformDescriptorSet, extent, true, deferredPassResources.RainScene.DescriptorSet, staticLightSet, pointLightsEnabled, shadowsEnabled, weatherOcclusionEnabled);
            Profile.CountDraw(RendererWorkCategory.Other, 6, WeatherGraphicsResources.SheetCount);
        }
        Vk.CmdEndRenderPass(commandBuffer);

        Profile.AddMainGeometryTime(mainGeometryStart);
        if (ui.VolumetricEnabled) {
            var volumetricOutput = deferredTargets.Primary(0).Image;
            RecordImageBarrier(commandBuffer, volumetricOutput, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.General,
                PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.ColorAttachmentOutputBit,
                AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit | AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit);
            deferredPassResources.Volumetric.DispatchWithFeatures(commandBuffer, 0, uniformDescriptorSet, renderDimensions, false, shadowsEnabled, false);
            RecordImageBarrier(commandBuffer, volumetricOutput, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit,
                PrimaryReaderStages, AccessFlags.ShaderReadBit);
        }

        if (ui.EffectivePrecipitation > 0.0001f && ui.EffectiveSnowFraction < 0.9999f) {
            deferredPassResources.RainScene.Record(commandBuffer, uniformDescriptorSet);
            RecordImageBarrier(commandBuffer, deferredTargets.ForwardDepthImage,
                ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.DepthStencilAttachmentOptimal,
                PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit,
                AccessFlags.ShaderReadBit | AccessFlags.DepthStencilAttachmentWriteBit,
                PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit,
                AccessFlags.DepthStencilAttachmentReadBit | AccessFlags.DepthStencilAttachmentWriteBit, deferredTargets.DepthAspects);
            var rainStart = Profile.Timestamp();
            Vk.CmdBeginRenderPass(commandBuffer, in waterRenderPassInfo, SubpassContents.Inline);
            resources.WeatherGraphicsResources!.Draw(commandBuffer, uniformDescriptorSet, extent, false, deferredPassResources.RainScene.DescriptorSet, default, false, shadowsEnabled, weatherOcclusionEnabled);
            Profile.CountDraw(RendererWorkCategory.Other, 6, WeatherGraphicsResources.SheetCount);
            Vk.CmdEndRenderPass(commandBuffer);
            Profile.AddMainGeometryTime(rainStart);
        }

        if (ui.TaaEnabled)
            RecordTaa(commandBuffer, uniformDescriptorSet, renderDimensions, deferredTargets, deferredPassResources);

        if (ui.BloomEnabled && ui.BloomStrength > 0.0f && deferredTargets.Bloom!.LevelCount > 0)
            RecordBloom(commandBuffer, uniformDescriptorSet, renderDimensions, deferredTargets, deferredPassResources);

        RecordPostPass(commandBuffer, uniformDescriptorSet, renderDimensions, deferredTargets,
            deferredPassResources.Tonemap, primaryReadIndex);

        if (ui.DebugView != 0)
            RecordPostPass(commandBuffer, uniformDescriptorSet, renderDimensions, deferredTargets,
                deferredPassResources.Debug, primaryReadIndex + (ssaoEnabled ? 2 : 0));
        else if (ui.TaaEnabled)
            RecordPostPass(commandBuffer, uniformDescriptorSet, renderDimensions, deferredTargets,
                deferredPassResources.TaaSharpen, primaryReadIndex);

        cameraPositionCurrent = cameraPosition;
        viewRotationCurrent = viewRotation;
        projectionCurrent = projection;
        viewProjectionCurrent = viewProjection;
        Profile.EndRecording(recordingStart);
    }

    public void DrawPresentation(CommandBuffer commandBuffer, uint currentFrame)
    {
        var presentationStart = Profile.Timestamp();
        var uniformDescriptorSet = resources.UniformBufferResources!.GetDescriptorSet(currentFrame);
        resources.DeferredPassResources!.Final.Draw(commandBuffer, primaryReadIndex, uniformDescriptorSet);
        Profile.CountDraw(RendererWorkCategory.Other, 3);
        Profile.SetPresentationTime(presentationStart);
    }

    public void FrameSubmitted()
    {
        if (pendingWeatherMap) {
            weatherMapTileX = pendingWeatherMapTileX;
            weatherMapTileY = pendingWeatherMapTileY;
            weatherMapSlope = pendingWeatherMapSlope;
            weatherMapCenter = pendingWeatherMapCenter;
            weatherMapViewProjection = pendingWeatherMapViewProjection;
            weatherMapCommitted = true;
            weatherDepthInitialized = true;
            pendingWeatherMap = false;
        }
        cameraPositionLast = cameraPositionCurrent;
        viewRotationLast = viewRotationCurrent;
        projectionLast = projectionCurrent;
        viewProjectionLast = viewProjectionCurrent;
        frameCounter = frameCounter == uint.MaxValue ? 1u : frameCounter + 1u;
        taaFrameIndex++;
        taaHistoryValid = recordedTaaHistoryWriteIndex.HasValue;
        if (recordedTaaHistoryWriteIndex is int historyWrite)
            taaHistoryReadIndex = historyWrite;
        Profile.CompleteFrame(ui.PerformanceStatistics?.Enabled == true);
    }

    public void ResetForSwapchain(bool extentChanged)
    {
        Profile.Reset();
        frameCounter = 0;
        taaHistoryValid = false;
        if (!extentChanged) return;

        Array.Clear(primaryInitialized);
        Array.Clear(taaHistoryInitialized);
        bloomInitialized = false;
        taaHistoryReadIndex = 1;
    }

    public void InvalidateHistory()
    {
        Profile.Reset();
        taaHistoryValid = false;
    }

    public void InvalidateShadowMap()
    {
        shadowMapInitialized = false;
    }

    public void InvalidateWeatherMap() => weatherMapCommitted = false;

    private void RecordTaa(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, Vector2D<uint> renderDimensions,
        DeferredRenderTargets deferredTargets, DeferredPassResources deferredPassResources)
    {
        var historyWrite = taaHistoryReadIndex ^ 1;
        var historyOutput = deferredTargets.TaaHistory(historyWrite).Image;
        BeginPostWrite(commandBuffer, historyOutput, taaHistoryInitialized[historyWrite], PipelineStageFlags.ComputeShaderBit);

        var set = DeferredPassResources.TaaResolveSetIndex(primaryReadIndex, historyWrite, taaHistoryValid);
        RecordPostPass(commandBuffer, uniformDescriptorSet, renderDimensions, deferredTargets, deferredPassResources.TaaResolve, set);

        EndPostWrite(commandBuffer, historyOutput, PipelineStageFlags.ComputeShaderBit);
        taaHistoryInitialized[historyWrite] = true;
        recordedTaaHistoryWriteIndex = historyWrite;
    }

    private void RecordBloom(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, Vector2D<uint> renderDimensions,
        DeferredRenderTargets targets, DeferredPassResources passes)
    {
        var bloom = targets.Bloom!;
        for (var level = 0; level < bloom.LevelCount; level++) {
            RecordBloomBarrier(commandBuffer, bloom.Image, level,
                bloomInitialized ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.Undefined, ImageLayout.General,
                bloomInitialized ? PipelineStageFlags.ComputeShaderBit : PipelineStageFlags.TopOfPipeBit,
                bloomInitialized ? AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit : AccessFlags.None,
                AccessFlags.ShaderWriteBit);
            passes.BloomDown!.Dispatch(commandBuffer, level == 0 ? primaryReadIndex : level + 1, uniformDescriptorSet, bloom.Extent(level));
            RecordBloomBarrier(commandBuffer, bloom.Image, level, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit, AccessFlags.ShaderReadBit);
        }

        for (var level = bloom.LevelCount - 1; level > 0; level--) {
            RecordBloomBarrier(commandBuffer, bloom.Image, level - 1, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.General,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit,
                AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit);
            passes.BloomUp!.Dispatch(commandBuffer, level - 1, uniformDescriptorSet, bloom.Extent(level - 1));
            RecordBloomBarrier(commandBuffer, bloom.Image, level - 1, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit, AccessFlags.ShaderReadBit);
        }

        bloomInitialized = true;
        RecordPostPass(commandBuffer, uniformDescriptorSet, renderDimensions, targets, passes.BloomComposite!, primaryReadIndex);
    }

    private void RecordBloomBarrier(CommandBuffer commandBuffer, Image image, int level, ImageLayout oldLayout, ImageLayout newLayout,
        PipelineStageFlags sourceStage, AccessFlags sourceAccess, AccessFlags destinationAccess)
    {
        var barrier = new ImageMemoryBarrier {
            SType = StructureType.ImageMemoryBarrier,
            OldLayout = oldLayout,
            NewLayout = newLayout,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, (uint)level, 1, 0, 1),
            SrcAccessMask = sourceAccess,
            DstAccessMask = destinationAccess,
        };
        Vk.CmdPipelineBarrier(commandBuffer, sourceStage, PipelineStageFlags.ComputeShaderBit, 0, 0, null, 0, null, 1, &barrier);
    }

    private const PipelineStageFlags PrimaryReaderStages = PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit;

    private void RecordPostPass(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, Vector2D<uint> renderDimensions,
        DeferredRenderTargets targets, ComputePassResources pass, int descriptorSetIndex)
    {
        var writeIndex = primaryReadIndex ^ 1;
        var output = targets.Primary(writeIndex).Image;
        BeginPostWrite(commandBuffer, output, primaryInitialized[writeIndex], PrimaryReaderStages);
        pass.Dispatch(commandBuffer, descriptorSetIndex, uniformDescriptorSet, renderDimensions);
        EndPostWrite(commandBuffer, output, PrimaryReaderStages);
        primaryInitialized[writeIndex] = true;
        primaryReadIndex = writeIndex;
    }

    private void BeginPostWrite(CommandBuffer commandBuffer, Image image, bool initialized, PipelineStageFlags readers)
    {
        RecordImageBarrier(commandBuffer, image, initialized ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.Undefined,
            ImageLayout.General, initialized ? readers : PipelineStageFlags.TopOfPipeBit,
            initialized ? AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit : AccessFlags.None,
            PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit);
    }

    private void EndPostWrite(CommandBuffer commandBuffer, Image image, PipelineStageFlags readers)
    {
        RecordImageBarrier(commandBuffer, image, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.ComputeShaderBit, AccessFlags.ShaderWriteBit, readers, AccessFlags.ShaderReadBit);
    }

    private static Vector2 GetR2Jitter(ulong sampleIndex)
    {
        const double generator = 1.324717957244746;
        const double alphaX = 1.0 / generator;
        const double alphaY = 1.0 / (generator * generator);
        var sample = (double)sampleIndex;

        return new Vector2(
            (float)(0.5 + sample * alphaX - Math.Floor(0.5 + sample * alphaX)) - 0.5f,
            (float)(0.5 + sample * alphaY - Math.Floor(0.5 + sample * alphaY)) - 0.5f);
    }

    private void RecordShadowPass(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, uint currentFrame,
        TerrainMeshData? terrainMesh, PathMeshData? pathMesh, TrackMeshData? trackMesh,
        RideSupportMeshData? rideSupportMesh, RideEntranceExitMeshData? rideEntranceExitMesh,
        ParkRenderRegion[] parkRegions, bool renderGeometry, Action<CommandBuffer, DescriptorSet, int> drawPeepShadows)
    {
        var targets = resources.DeferredTargets!.ShadowTargets!;
        var shadowResources = resources.ShadowGraphicsResources!;
        RecordImageBarrier(commandBuffer, targets.Image,
            shadowMapInitialized ? ImageLayout.DepthStencilReadOnlyOptimal : ImageLayout.Undefined,
            ImageLayout.DepthStencilAttachmentOptimal,
            shadowMapInitialized ? PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit : PipelineStageFlags.TopOfPipeBit,
            shadowMapInitialized ? AccessFlags.ShaderReadBit : AccessFlags.None,
            PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit,
            AccessFlags.DepthStencilAttachmentWriteBit,
            ImageAspectFlags.DepthBit,
            ShadowRenderTargets.CascadeCount);

        for (var cascade = 0; cascade < ShadowRenderTargets.CascadeCount; cascade++) {
            Profile.BeginCascade(cascade);
            if (models.VegetationGraphicsResources is not null)
                Profile.SetVegetationSubmission(0);
            var cascadeStart = Profile.Timestamp();
            var hasVisibleRegions = false;
            if (renderGeometry) {
                foreach (var region in parkRegions) {
                    region.ShadowVisible = (region.ShadowVisibilityMask & (1u << cascade)) != 0;
                    hasVisibleRegions |= region.ShadowVisible;
                }
            }

            DrawShadowCascade(commandBuffer, uniformDescriptorSet, currentFrame, terrainMesh, pathMesh, trackMesh,
                rideSupportMesh, rideEntranceExitMesh, parkRegions, targets, shadowResources, cascade, renderGeometry, hasVisibleRegions, drawPeepShadows);
            Profile.EndCascade(cascadeStart);
        }

        shadowMapInitialized = true;
    }

    private void DrawShadowCascade(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet, uint currentFrame,
        TerrainMeshData? terrainMesh, PathMeshData? pathMesh, TrackMeshData? trackMesh,
        RideSupportMeshData? rideSupportMesh, RideEntranceExitMeshData? rideEntranceExitMesh,
        ParkRenderRegion[] parkRegions, ShadowRenderTargets targets, ShadowGraphicsResources shadowResources, int cascade, bool renderGeometry,
        bool hasVisibleRegions, Action<CommandBuffer, DescriptorSet, int> drawPeepShadows)
    {
        var clearValue = new ClearValue {
            DepthStencil = new ClearDepthStencilValue { Depth = 1.0f, Stencil = 0 }
        };
        var beginInfo = new RenderPassBeginInfo {
            SType = StructureType.RenderPassBeginInfo,
            RenderPass = targets.RenderPass,
            Framebuffer = targets.CascadeFramebuffers[cascade],
            RenderArea = new Rect2D(new Offset2D(0, 0), targets.Extent),
            ClearValueCount = 1,
            PClearValues = &clearValue
        };

        Vk.CmdBeginRenderPass(commandBuffer, in beginInfo, SubpassContents.Inline);

        if (!renderGeometry) {
            Vk.CmdEndRenderPass(commandBuffer);
            return;
        }

        var viewport = new Viewport {
            X = 0.0f,
            Y = 0.0f,
            Width = targets.Extent.Width,
            Height = targets.Extent.Height,
            MinDepth = 0.0f,
            MaxDepth = 1.0f
        };

        var scissor = new Rect2D {
            Offset = new Offset2D(0, 0),
            Extent = targets.Extent
        };

        Vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);
        Vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);
        var shadowDescriptorSets = stackalloc DescriptorSet[3];
        shadowDescriptorSets[0] = uniformDescriptorSet;
        shadowDescriptorSets[1] = models.ModelTextureHeap!.DescriptorSet;
        shadowDescriptorSets[2] = models.ModelTextureHeap.SamplerDescriptorSet;
        Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, shadowResources.PipelineLayout,
            0, 3, shadowDescriptorSets, 0, null);
        var cascadeIndex = (uint)cascade;
        Vk.CmdPushConstants(commandBuffer, shadowResources.PipelineLayout, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
            sizeof(uint), sizeof(uint), &cascadeIndex);

        // Six structural categories and path surfaces each emit at most one command per region.
        geometry.ShadowRegionIndirectBuffer?.BeginPass(currentFrame, checked(parkRegions.Length * 7), cascade);
        if (geometry.ShadowRegionIndirectBuffer is not null && shadowRegionCommands.Length < parkRegions.Length)
            Array.Resize(ref shadowRegionCommands, parkRegions.Length);

        if (terrainMesh is { Vertices.Length: > 0, Indices.Length: > 0 } && geometry.TerrainGraphicsResources is { IndexCount: > 0 } terrainResources)
            DrawShadowTerrain(commandBuffer, currentFrame, cascade, shadowResources.TerrainPipeline,
                terrainResources.VertexBuffer, terrainResources.IndexBuffer, parkRegions);

        if (trackMesh is { Vertices.Length: > 0, Indices.Length: > 0 } && geometry.TrackGraphicsResources is { IndexCount: > 0 } trackResources)
            DrawShadowRegions(commandBuffer, currentFrame, cascade, shadowResources.TrackPipeline, trackResources.VertexBuffer, trackResources.IndexBuffer,
                parkRegions, ShadowRegionCategory.Tracks);

        if (rideSupportMesh is { Vertices.Length: > 0, Indices.Length: > 0 } && geometry.RideSupportGraphicsResources is { IndexCount: > 0 } supportResources)
            DrawShadowRegions(commandBuffer, currentFrame, cascade, shadowResources.TrackPipeline, supportResources.VertexBuffer, supportResources.IndexBuffer,
                parkRegions, ShadowRegionCategory.RideSupports);

        if (rideEntranceExitMesh is { Vertices.Length: > 0, Indices.Length: > 0 } && geometry.RideEntranceGraphicsResources is { IndexCount: > 0 } entranceResources)
            DrawShadowRegions(commandBuffer, currentFrame, cascade, shadowResources.TrackPipeline, entranceResources.VertexBuffer, entranceResources.IndexBuffer,
                parkRegions, ShadowRegionCategory.RideEntrances);

        foreach (var (_, meshes) in models.VehicleGraphicsResources)
        foreach (var vehicleResources in meshes)
            DrawShadowModels(commandBuffer, shadowResources.ModelPipeline, shadowResources.PipelineLayout,
                vehicleResources, regionsByCoordinate, (uint)cascade, ShadowRegionCategory.Vehicles);

        foreach (var modelResources in models.RideEntranceModelResources)
            DrawShadowModels(commandBuffer, shadowResources.ModelPipeline, shadowResources.PipelineLayout, modelResources, regionsByCoordinate, (uint)cascade, ShadowRegionCategory.RideEntrances);

        if (hasVisibleRegions) {
            var sceneryStart = Profile.Timestamp();
            var sceneryIndirect = geometry.SceneryIndirectBuffer;
            if (sceneryIndirect is not null)
                PrepareSceneryIndirect(sceneryIndirect, currentFrame, cascade);
            var descriptorsBound = true;
            var typeStart = Profile.BeginSceneryType(SceneryProfileType.Accessories);
            foreach (var (_, modelResources) in models.PathAccessoryGraphicsResources) {
                if (sceneryIndirect is not null)
                    DrawIndirectScenery(commandBuffer, currentFrame, uniformDescriptorSet, modelResources, sceneryIndirect, ref descriptorsBound, cascade);
                else
                    DrawShadowModels(commandBuffer, shadowResources.ModelPipeline, shadowResources.PipelineLayout, modelResources, regionsByCoordinate, (uint)cascade, ShadowRegionCategory.Scenery);
            }
            Profile.EndSceneryType(typeStart);

            typeStart = Profile.BeginSceneryType(SceneryProfileType.Vegetation);
            foreach (var (_, modelResources) in models.TreeSceneryGraphicsResources)
                DrawShadowModels(commandBuffer, shadowResources.ModelPipeline, shadowResources.PipelineLayout, modelResources, regionsByCoordinate, (uint)cascade, ShadowRegionCategory.Scenery);
            Profile.EndSceneryType(typeStart);

            typeStart = Profile.BeginSceneryType(SceneryProfileType.SmallScenery);
            foreach (var modelResources in models.SmallSceneryGraphicsResources) {
                if (sceneryIndirect is not null)
                    DrawIndirectScenery(commandBuffer, currentFrame, uniformDescriptorSet, modelResources, sceneryIndirect, ref descriptorsBound, cascade);
                else
                    DrawShadowModels(commandBuffer, shadowResources.ModelPipeline, shadowResources.PipelineLayout, modelResources, regionsByCoordinate, (uint)cascade, ShadowRegionCategory.Scenery);
            }
            Profile.EndSceneryType(typeStart);

            typeStart = Profile.BeginSceneryType(SceneryProfileType.Walls);
            foreach (var modelResources in models.WallGraphicsResources) {
                if (sceneryIndirect is not null)
                    DrawIndirectScenery(commandBuffer, currentFrame, uniformDescriptorSet, modelResources, sceneryIndirect, ref descriptorsBound, cascade);
                else
                    DrawShadowModels(commandBuffer, shadowResources.ModelPipeline, shadowResources.PipelineLayout, modelResources, regionsByCoordinate, (uint)cascade, ShadowRegionCategory.Scenery);
            }
            Profile.EndSceneryType(typeStart);

            foreach (var modelResources in models.TranslucentSceneryGraphicsResources)
                DrawShadowModels(commandBuffer, shadowResources.ModelPipeline, shadowResources.PipelineLayout,
                    modelResources, regionsByCoordinate, (uint)cascade, ShadowRegionCategory.Scenery);

            if (models.VegetationGraphicsResources is { } vegetation) {
                typeStart = Profile.BeginSceneryType(SceneryProfileType.Vegetation);
                var apiCommands = vegetation.Draw(commandBuffer, currentFrame, parkRegions, Profile, uniformDescriptorSet,
                    shadowResources.VegetationPipeline, cascade);
                Profile.SetVegetationSubmission(apiCommands);
                Profile.EndSceneryType(typeStart);
            }
            Profile.SetSceneryTime(sceneryStart);
        }

        if (pathMesh is { } && geometry.PathGraphicsResources is { } pathAtlas) {
            var structureSets = stackalloc DescriptorSet[2] { uniformDescriptorSet, pathAtlas.DescriptorSet };
            Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, shadowResources.PathStructurePipelineLayout,
                0, 2, structureSets, 0, null);
            Vk.CmdPushConstants(commandBuffer, shadowResources.PathStructurePipelineLayout, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit,
                sizeof(uint), sizeof(uint), &cascadeIndex);

            if (pathMesh is { Vertices.Length: > 0, Indices.Length: > 0 } && pathAtlas.IndexCount > 0)
                DrawShadowRegions(commandBuffer, currentFrame, cascade, shadowResources.PathStructurePipeline, pathAtlas.VertexBuffer, pathAtlas.IndexBuffer,
                    parkRegions, ShadowRegionCategory.Paths);

            if (pathMesh.Supports is { Vertices.Length: > 0, Indices.Length: > 0 }
                && geometry.PathSupportGraphicsResources is { IndexCount: > 0 } pathSupportResources)
                DrawShadowRegions(commandBuffer, currentFrame, cascade, shadowResources.PathStructurePipeline, pathSupportResources.VertexBuffer, pathSupportResources.IndexBuffer,
                    parkRegions, ShadowRegionCategory.PathSupports);

            if (pathMesh.Railings is { Vertices.Length: > 0, Indices.Length: > 0 }
                && geometry.PathRailingGraphicsResources is { IndexCount: > 0 } railingResources)
                DrawShadowRegions(commandBuffer, currentFrame, cascade, shadowResources.PathStructurePipeline, railingResources.VertexBuffer, railingResources.IndexBuffer,
                    parkRegions, ShadowRegionCategory.PathRailings);
        }

        if (pathMesh is { } pathsWithSurfaces
            && pathsWithSurfaces.Surfaces is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.PathSurfaceGraphicsResources is { IndexCount: > 0 } surfaceResources) {
            surfaceResources.BindShadow(commandBuffer, uniformDescriptorSet, cascadeIndex);
            var indirect = geometry.ShadowRegionIndirectBuffer;
            var count = 0;
            foreach (var region in parkRegions) {
                if (region.PathSurfaces is { } range && region.ShadowVisible) {
                    if (indirect is null)
                        surfaceResources.DrawRange(commandBuffer, range.FirstIndex, range.IndexCount);
                    else if (range.IndexCount != 0) {
                        if (range.FirstIndex > surfaceResources.IndexCount || range.IndexCount > surfaceResources.IndexCount - range.FirstIndex)
                            throw new ArgumentOutOfRangeException(nameof(range));
                        shadowRegionCommands[count++] = new DrawIndexedIndirectCommand {
                            IndexCount = range.IndexCount, InstanceCount = 1, FirstIndex = range.FirstIndex
                        };
                    }
                    if (range.IndexCount != 0)
                        Profile.CountDraw(RendererWorkCategory.Paths, range.IndexCount);
                }
            }
            indirect?.AppendAndDraw(commandBuffer, currentFrame, shadowRegionCommands.AsSpan(0, count), cascade);
        }

        if (ui.ShowPeeps) drawPeepShadows(commandBuffer, uniformDescriptorSet, cascade);
        Vk.CmdEndRenderPass(commandBuffer);
    }

    private void DrawShadowTerrain(CommandBuffer commandBuffer, uint currentFrame, int cascade, Pipeline pipeline,
        Silk.NET.Vulkan.Buffer vertexBuffer, Silk.NET.Vulkan.Buffer indexBuffer, ParkRenderRegion[] regions)
    {
        Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        ulong offset = 0;
        Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in vertexBuffer, in offset);
        Vk.CmdBindIndexBuffer(commandBuffer, indexBuffer, 0, IndexType.Uint32);

        var indirect = geometry.TerrainIndirectBuffer;
        uint directCalls = 0;
        foreach (var region in regions) {
            if (region.ShadowVisible && region.Terrain is { } range) {
                if (indirect is null) {
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                    directCalls++;
                }
                Profile.CountDraw(RendererWorkCategory.Terrain, range.IndexCount);
            }
        }
        var apiCommands = indirect is null ? directCalls : indirect.Draw(commandBuffer, currentFrame, regions, cascade);
        Profile.SetShadowTerrainSubmission(cascade, apiCommands, indirect is not null);
    }

    private void DrawShadowRegions(CommandBuffer commandBuffer, uint currentFrame, int cascade, Pipeline pipeline, Buffer vertexBuffer, Buffer indexBuffer,
        ParkRenderRegion[] regions, ShadowRegionCategory category)
    {
        Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        ulong offset = 0;
        Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in vertexBuffer, in offset);
        Vk.CmdBindIndexBuffer(commandBuffer, indexBuffer, 0, IndexType.Uint32);

        var indirect = geometry.ShadowRegionIndirectBuffer;
        var count = 0;
        foreach (var region in regions) {
            if (region.ShadowVisible && IsShadowCategoryInRange(region, category) && GetShadowRange(region, category, cascade) is { } range) {
                if (indirect is null)
                    Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
                else if (range.IndexCount != 0)
                    shadowRegionCommands[count++] = new DrawIndexedIndirectCommand {
                        IndexCount = range.IndexCount, InstanceCount = 1, FirstIndex = range.FirstIndex
                    };
                Profile.CountDraw(GetProfileCategory(category), range.IndexCount);
            }
        }
        indirect?.AppendAndDraw(commandBuffer, currentFrame, shadowRegionCommands.AsSpan(0, count), cascade);
    }

    private void PrepareSceneryIndirect(IndexedIndirectBuffer indirect, uint currentFrame, int cascade = -1)
    {
        var capacity = 0;
        foreach (var (_, model) in models.PathAccessoryGraphicsResources)
            capacity = checked(capacity + model.RegionBatches.Length);
        foreach (var model in models.SmallSceneryGraphicsResources)
            capacity = checked(capacity + model.RegionBatches.Length);
        foreach (var model in models.WallGraphicsResources)
            capacity = checked(capacity + model.RegionBatches.Length);
        indirect.BeginPass(currentFrame, capacity, cascade);
    }

    private void DrawIndirectScenery(CommandBuffer commandBuffer, uint currentFrame, DescriptorSet uniformDescriptorSet,
        ModelGraphicsResources model, IndexedIndirectBuffer indirect, ref bool descriptorsBound, int cascade = -1, bool wireframe = false)
    {
        if (model.IndexCount == 0 || model.RegionBatches.Length == 0 || model.InstanceBuffer.Handle == 0) return;
        if (sceneryCommands.Length < model.RegionBatches.Length)
            Array.Resize(ref sceneryCommands, model.RegionBatches.Length);
        var count = 0;
        foreach (var batch in model.RegionBatches) {
            if (batch.InstanceCount == 0 || !regionsByCoordinate.TryGetValue(batch.Region, out var region)
                || !region.SceneryInRange || !(cascade < 0 ? region.CameraVisible : region.ShadowVisible)) continue;
            sceneryCommands[count++] = new DrawIndexedIndirectCommand {
                IndexCount = model.IndexCount, InstanceCount = batch.InstanceCount, FirstInstance = batch.FirstInstance
            };
            Profile.CountDraw(RendererWorkCategory.Scenery, model.IndexCount, batch.InstanceCount);
        }
        if (count == 0) return;
        if (cascade < 0)
            model.BindInstanced(commandBuffer, uniformDescriptorSet, ref descriptorsBound, wireframe);
        else {
            var shadow = resources.ShadowGraphicsResources!;
            BindShadowModel(commandBuffer, shadow.ModelPipeline, shadow.PipelineLayout, model, (uint)cascade);
        }
        Profile.CountSceneryBindings(model);
        Profile.CountSceneryApiCommands(indirect.AppendAndDraw(commandBuffer, currentFrame, sceneryCommands.AsSpan(0, count), cascade));
    }

    private void DrawShadowModels(CommandBuffer commandBuffer, Pipeline pipeline, PipelineLayout pipelineLayout,
        ModelGraphicsResources modelResources, Dictionary<RenderRegionCoordinate, ParkRenderRegion> regionsByCoordinate, uint cascadeIndex,
        ShadowRegionCategory category)
    {
        if (modelResources.IndexCount == 0 || modelResources.RegionBatches.Length == 0 || modelResources.InstanceBuffer.Handle == 0)
            return;

        BindShadowModel(commandBuffer, pipeline, pipelineLayout, modelResources, cascadeIndex);
        if (category == ShadowRegionCategory.Scenery)
            Profile.CountSceneryBindings(modelResources);

        foreach (var batch in modelResources.RegionBatches) {
            if (batch.InstanceCount > 0
                && regionsByCoordinate.TryGetValue(batch.Region, out var region)
                && region.ShadowVisible && IsShadowCategoryInRange(region, category)) {
                Vk.CmdDrawIndexed(commandBuffer, modelResources.IndexCount, batch.InstanceCount, 0, 0, batch.FirstInstance);
                Profile.CountDraw(GetProfileCategory(category), modelResources.IndexCount, batch.InstanceCount);
                if (category == ShadowRegionCategory.Scenery)
                    Profile.CountSceneryApiCommands(1);
            }
        }
    }

    private void BindShadowModel(CommandBuffer commandBuffer, Pipeline pipeline, PipelineLayout pipelineLayout,
        ModelGraphicsResources modelResources, uint cascadeIndex)
    {
        Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        var baseTextureIndex = modelResources.BaseTextureIndex;
        Vk.CmdPushConstants(commandBuffer, pipelineLayout, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit, 0, sizeof(uint), &baseTextureIndex);
        Vk.CmdPushConstants(commandBuffer, pipelineLayout, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit, sizeof(uint), sizeof(uint), &cascadeIndex);
        var vertexBuffers = stackalloc Silk.NET.Vulkan.Buffer[2];
        vertexBuffers[0] = modelResources.VertexBuffer;
        vertexBuffers[1] = modelResources.InstanceBuffer;
        var offsets = stackalloc ulong[2];
        offsets[0] = 0;
        offsets[1] = 0;
        Vk.CmdBindVertexBuffers(commandBuffer, 0, 2, vertexBuffers, offsets);
        Vk.CmdBindIndexBuffer(commandBuffer, modelResources.IndexBuffer, 0, IndexType.Uint32);
    }

    private static RendererWorkCategory GetProfileCategory(ShadowRegionCategory category) => category switch {
        ShadowRegionCategory.Terrain => RendererWorkCategory.Terrain,
        ShadowRegionCategory.Paths => RendererWorkCategory.Paths,
        ShadowRegionCategory.Tracks => RendererWorkCategory.Tracks,
        ShadowRegionCategory.RideSupports or ShadowRegionCategory.PathSupports or ShadowRegionCategory.PathRailings => RendererWorkCategory.Supports,
        ShadowRegionCategory.Scenery => RendererWorkCategory.Scenery,
        ShadowRegionCategory.Vehicles => RendererWorkCategory.Vehicles,
        _ => RendererWorkCategory.Other
    };

    private static bool IsShadowCategoryInRange(ParkRenderRegion region, ShadowRegionCategory category) => category switch {
        ShadowRegionCategory.Tracks or ShadowRegionCategory.RideEntrances => region.RidesInRange,
        ShadowRegionCategory.Vehicles => region.RideVehiclesInRange,
        ShadowRegionCategory.RideSupports or ShadowRegionCategory.PathSupports or ShadowRegionCategory.PathRailings => region.SupportsInRange,
        ShadowRegionCategory.Scenery => region.SceneryInRange,
        _ => true
    };

    private static RenderRegionIndexRange? GetShadowRange(ParkRenderRegion region, ShadowRegionCategory category, int cascade)
    {
        if (cascade >= 2 && category is ShadowRegionCategory.Tracks or ShadowRegionCategory.RideSupports) {
            var ranges = category == ShadowRegionCategory.Tracks ? region.Tracks : region.RideSupports;
            var lod = Math.Max(region.TrackLod, cascade - 1);
            for (; lod < ranges.Length; lod++) {
                if (ranges[lod] is { IsEmpty: false } range)
                    return range;
            }
            return null;
        }

        return category switch {
            ShadowRegionCategory.Terrain => region.Terrain,
            ShadowRegionCategory.Paths => region.Paths,
            ShadowRegionCategory.PathSupports => region.PathSupports,
            ShadowRegionCategory.PathRailings => region.PathRailings,
            ShadowRegionCategory.Tracks => region.SelectedTrackRange,
            ShadowRegionCategory.RideSupports => region.SelectedRideSupportRange,
            ShadowRegionCategory.RideEntrances => region.RideEntrances,
            _ => null
        };
    }

    private void EnsureRegionLookup(ParkRenderRegion[] parkRegions)
    {
        if (ReferenceEquals(cachedParkRegions, parkRegions)) return;

        regionsByCoordinate.Clear();
        foreach (var region in parkRegions)
            regionsByCoordinate.Add(region.Coordinate, region);

        cachedParkRegions = parkRegions;
    }

    private enum ShadowRegionCategory
    {
        Terrain,
        Paths,
        PathSupports,
        PathRailings,
        Tracks,
        RideSupports,
        RideEntrances,
        Vehicles,
        Scenery
    }

    private sealed class WaterRegionDepthComparer : IComparer<ParkRenderRegion>
    {
        public Vector3 CameraPosition { get; set; }

        public int Compare(ParkRenderRegion? left, ParkRenderRegion? right)
        {
            var leftCenter = left!.TrackWater!.Value.Bounds.Center;
            var rightCenter = right!.TrackWater!.Value.Bounds.Center;
            return Vector3.DistanceSquared(CameraPosition, rightCenter)
                .CompareTo(Vector3.DistanceSquared(CameraPosition, leftCenter));
        }
    }

    private sealed class TranslucentSceneryDepthComparer : IComparer<RenderRegionModelBatch>
    {
        public Vector3 CameraPosition { get; set; }

        public int Compare(RenderRegionModelBatch left, RenderRegionModelBatch right) =>
            Vector3.DistanceSquared(CameraPosition, right.Batch.Bounds.Center)
                .CompareTo(Vector3.DistanceSquared(CameraPosition, left.Batch.Bounds.Center));
    }

    private static (Matrix4x4[] ViewProjections, Matrix4x4[] Projections, Vector4 Splits) CreateShadowViewProjections(CameraManager camera, float aspect,
        Vector3 sunDirection, float shadowRadius, uint shadowResolution)
    {
        const float nearestCascadeDistance = 10.0f;
        const float splitLambda = 0.5f;
        var nearDistance = CameraManager.NearPlane;
        var farDistance = MathF.Min(CameraManager.FarPlane, shadowRadius);
        var projection = camera.GetProjectionMatrix(aspect);
        var viewProjection = camera.GetViewMatrix() * projection;
        if (!Matrix4x4.Invert(viewProjection, out var inverseViewProjection))
            throw new InvalidOperationException("The camera view-projection matrix is not invertible.");

        var cameraForward = Vector3.Normalize(camera.Front);
        var rayDirections = new Vector3[4];
        var cornerIndex = 0;
        for (var y = 0; y < 2; y++) {
            for (var x = 0; x < 2; x++) {
                var clip = Vector4.Transform(new Vector4(x == 0 ? -1.0f : 1.0f, y == 0 ? -1.0f : 1.0f, 1.0f, 1.0f), inverseViewProjection);
                var farPoint = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
                rayDirections[cornerIndex++] = Vector3.Normalize(farPoint - camera.Position);
            }
        }

        var splitValues = new float[ShadowRenderTargets.CascadeCount];
        var viewProjections = new Matrix4x4[ShadowRenderTargets.CascadeCount];
        var projections = new Matrix4x4[ShadowRenderTargets.CascadeCount];
        var previousSplit = nearDistance;
        for (var cascade = 0; cascade < ShadowRenderTargets.CascadeCount; cascade++) {
            var fraction = cascade / (ShadowRenderTargets.CascadeCount - 1.0f);
            var logarithmicSplit = nearestCascadeDistance * MathF.Pow(farDistance / nearestCascadeDistance, fraction);
            var uniformSplit = nearestCascadeDistance + (farDistance - nearestCascadeDistance) * fraction;
            var split = splitLambda * logarithmicSplit + (1.0f - splitLambda) * uniformSplit;
            splitValues[cascade] = split;

            var corners = new Vector3[8];
            for (var corner = 0; corner < 4; corner++) {
                var forwardDot = Vector3.Dot(rayDirections[corner], cameraForward);
                corners[corner] = camera.Position + rayDirections[corner] * (previousSplit / forwardDot);
                corners[corner + 4] = camera.Position + rayDirections[corner] * (split / forwardDot);
            }

            (viewProjections[cascade], projections[cascade]) = CreateCascadeViewProjection(corners, sunDirection, shadowRadius, shadowResolution);
            previousSplit = split;
        }

        return (viewProjections, projections, new Vector4(splitValues[0], splitValues[1], splitValues[2], splitValues[3]));
    }

    private static (Matrix4x4 ViewProjection, Matrix4x4 Projection) CreateCascadeViewProjection(Vector3[] corners, Vector3 sunDirection, float shadowRadius, uint shadowResolution)
    {
        var up = MathF.Abs(Vector3.Dot(sunDirection, Vector3.UnitY)) > 0.98f ? Vector3.UnitZ : Vector3.UnitY;
        var lightView = Matrix4x4.CreateLookAt(Vector3.Zero, -sunDirection, up)
            * Matrix4x4.CreateScale(-1.0f, 1.0f, 1.0f);
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var corner in corners) {
            var lightCorner = Vector3.Transform(corner, lightView);
            min = Vector3.Min(min, lightCorner);
            max = Vector3.Max(max, lightCorner);
        }

        var texelSize = new Vector2(max.X - min.X, max.Y - min.Y) / shadowResolution;
        var left = MathF.Floor(min.X / texelSize.X) * texelSize.X;
        var right = MathF.Ceiling(max.X / texelSize.X) * texelSize.X;
        var bottom = MathF.Floor(min.Y / texelSize.Y) * texelSize.Y;
        var top = MathF.Ceiling(max.Y / texelSize.Y) * texelSize.Y;
        // Light-view forward is -Z; retain depth padding for off-screen shadow casters.
        var nearPlane = -max.Z - shadowRadius;
        var farPlane = -min.Z + shadowRadius;
        var lightProjection = Matrix4x4.CreateOrthographicOffCenter(left, right, bottom, top, nearPlane, farPlane);
        lightProjection *= Matrix4x4.CreateScale(1.0f, -1.0f, 1.0f);
        return (lightView * lightProjection, lightProjection);
    }

    private void RecordImageBarrier(CommandBuffer commandBuffer, Image image, ImageLayout oldLayout, ImageLayout newLayout,
        PipelineStageFlags sourceStage, AccessFlags sourceAccess, PipelineStageFlags destinationStage, AccessFlags destinationAccess,
        ImageAspectFlags aspect = ImageAspectFlags.ColorBit, uint layerCount = 1)
    {
        var barrier = new ImageMemoryBarrier {
            SType = StructureType.ImageMemoryBarrier,
            OldLayout = oldLayout,
            NewLayout = newLayout,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image,
            SubresourceRange = new ImageSubresourceRange(aspect, 0, 1, 0, layerCount),
            SrcAccessMask = sourceAccess,
            DstAccessMask = destinationAccess
        };

        Vk.CmdPipelineBarrier(commandBuffer, sourceStage, destinationStage, 0, 0, null, 0, null, 1, &barrier);
    }

    private void CalculateSunDirection(out float sunElevation, out Vector3 sunDirection)
    {
        var timeOfDayHours = ui.EffectiveTimeOfDayHours % 24.0f;
        if (timeOfDayHours < 0.0f) timeOfDayHours += 24.0f;

        var timeAngle = (timeOfDayHours - 6.0f) * (MathF.Tau / 24.0f);
        var sunAzimuth = ui.AzimuthDegrees * (MathF.PI / 180.0f);
        var zenithAngle = ui.ZenithDegrees * (MathF.PI / 180.0f);
        var sunriseDirection = new Vector3(MathF.Cos(sunAzimuth), 0.0f, MathF.Sin(sunAzimuth));

        var orbitDirection = new Vector3(
            -MathF.Sin(sunAzimuth) * MathF.Sin(zenithAngle),
            MathF.Cos(zenithAngle),
            MathF.Cos(sunAzimuth) * MathF.Sin(zenithAngle));

        sunDirection = Vector3.Normalize(sunriseDirection * MathF.Cos(timeAngle) + orbitDirection * MathF.Sin(timeAngle));
        sunElevation = sunDirection.Y;
    }
}
