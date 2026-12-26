using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Rides.Entrances;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Shaders;
using RCT3D.Render.Terrain;
using Silk.NET.Vulkan;
using System.Numerics;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace RCT3D.Render;

internal sealed unsafe partial class FrameRenderer
{
    private readonly record struct WeatherMapPlan(bool Ready, bool Refresh, Matrix4x4 ViewProjection, Vector2 Center);

    private WeatherMapPlan PlanWeatherMap(Vector3 cameraPosition, bool wet, out Vector2 slope)
    {
        slope = CalculateWeatherSlope(ui.WindDirectionDegrees, ui.WindStrength);
        if (!ui.WeatherOcclusionEnabled && weatherDepthInitialized) {
            weatherMapCommitted = false;
            return new WeatherMapPlan(false, false, weatherMapViewProjection, weatherMapCenter);
        }

        // Initialize the bound depth image once even when occlusion starts disabled.
        var projected = new Vector2(
            cameraPosition.X + (cameraPosition.Y - WeatherReferenceHeight) * slope.X,
            cameraPosition.Z + (cameraPosition.Y - WeatherReferenceHeight) * slope.Y);

        var tileX = (int)MathF.Floor(projected.X / WorldUnits.TileSize);
        var tileY = (int)MathF.Floor(projected.Y / WorldUnits.TileSize);

        if (!wet && weatherMapCommitted)
            return new WeatherMapPlan(true, false, weatherMapViewProjection, weatherMapCenter);

        var refresh = !weatherMapCommitted || tileX != weatherMapTileX || tileY != weatherMapTileY || slope != weatherMapSlope;
        if (!refresh)
            return new WeatherMapPlan(true, false, weatherMapViewProjection, weatherMapCenter);

        var center = new Vector2((tileX + 0.5f) * WorldUnits.TileSize, (tileY + 0.5f) * WorldUnits.TileSize);
        var viewProjection = CreateWeatherMapViewProjection(center, slope);

        pendingWeatherMap = true;
        pendingWeatherMapTileX = tileX;
        pendingWeatherMapTileY = tileY;
        pendingWeatherMapSlope = slope;
        pendingWeatherMapCenter = center;
        pendingWeatherMapViewProjection = viewProjection;

        return new WeatherMapPlan(true, true, viewProjection, center);
    }

    private static Vector2 CalculateWeatherSlope(float directionDegrees, float strength)
    {
        var windStrength = Math.Clamp(strength, 0.0f, 1.0f);
        if (windStrength == 0.0f) return Vector2.Zero;

        var direction = ((directionDegrees % 360.0f) + 360.0f) % 360.0f * (MathF.PI / 180.0f);
        var horizontalSlope = MathF.Tan(windStrength * (MathF.PI / 4.0f));
        return new Vector2(MathF.Cos(direction), MathF.Sin(direction)) * horizontalSlope;
    }

    private static Matrix4x4 CreateWeatherMapViewProjection(Vector2 center, Vector2 slope)
    {
        var scale = 2.0f / WeatherMapExtent;
        var heightRange = WeatherMapMaximumHeight - WeatherMapMinimumHeight;

        return new Matrix4x4(
            scale, 0.0f, 0.0f, 0.0f,
            scale * slope.X, scale * slope.Y, -1.0f / heightRange, 0.0f,
            0.0f, scale, 0.0f, 0.0f,
            -scale * (center.X + WeatherReferenceHeight * slope.X),
            -scale * (center.Y + WeatherReferenceHeight * slope.Y),
            WeatherMapMaximumHeight / heightRange, 1.0f);
    }

    private void RecordWeatherDepth(CommandBuffer commandBuffer, DescriptorSet uniformDescriptorSet,
        TerrainMeshData? terrainMesh, PathMeshData? pathMesh, WaterMeshData? waterMesh, TrackMeshData? trackMesh,
        RideSupportMeshData? rideSupportMesh, RideEntranceExitMeshData? rideEntranceExitMesh, ParkRenderRegion[] parkRegions)
    {
        var depthTargets = resources.WeatherDepthTargets!;
        var shadow = resources.ShadowGraphicsResources!;

        RecordImageBarrier(commandBuffer, depthTargets.Image,
            weatherDepthInitialized ? ImageLayout.DepthStencilReadOnlyOptimal : ImageLayout.Undefined,
            ImageLayout.DepthStencilAttachmentOptimal,
            weatherDepthInitialized ? PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit : PipelineStageFlags.TopOfPipeBit,
            weatherDepthInitialized ? AccessFlags.ShaderReadBit : AccessFlags.None,
            PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit,
            AccessFlags.DepthStencilAttachmentWriteBit, ImageAspectFlags.DepthBit);

        var clear = new ClearValue {
            DepthStencil = new ClearDepthStencilValue {
                Depth = 1.0f,
                Stencil = 0,
            },
        };

        var begin = new RenderPassBeginInfo {
            SType = StructureType.RenderPassBeginInfo,
            RenderPass = depthTargets.RenderPass,
            Framebuffer = depthTargets.Framebuffer,
            RenderArea = new Rect2D(new Offset2D(0, 0), depthTargets.Extent),
            ClearValueCount = 1,
            PClearValues = &clear,
        };

        Vk.CmdBeginRenderPass(commandBuffer, in begin, SubpassContents.Inline);

        var viewport = new Viewport {
            Width = WeatherDepthTargets.Resolution,
            Height = WeatherDepthTargets.Resolution,
            MinDepth = 0.0f,
            MaxDepth = 1.0f,
        };

        var scissor = new Rect2D {
            Extent = depthTargets.Extent,
        };

        Vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);
        Vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);

        var modelTextures = models.ModelTextureHeap!.DescriptorSet;
        var modelSamplers = models.ModelTextureHeap.SamplerDescriptorSet;
        var modelSets = stackalloc DescriptorSet[3] { uniformDescriptorSet, modelTextures, modelSamplers };

        if (terrainMesh is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.TerrainGraphicsResources is { IndexCount: > 0 } terrain) {
            DrawWeatherRanges(commandBuffer, shadow.WeatherTerrainPipeline, shadow.PipelineLayout, modelSets, 3,
                terrain.VertexBuffer, terrain.IndexBuffer, parkRegions, static region => region.Terrain);
        }

        if (trackMesh is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.TrackGraphicsResources is { IndexCount: > 0 } tracks) {
            DrawWeatherRanges(commandBuffer, shadow.WeatherTrackPipeline, shadow.PipelineLayout, modelSets, 3,
                tracks.VertexBuffer, tracks.IndexBuffer, parkRegions, static region => region.SelectedTrackRange);
        }
        if (rideSupportMesh is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.RideSupportGraphicsResources is { IndexCount: > 0 } supports) {
            DrawWeatherRanges(commandBuffer, shadow.WeatherTrackPipeline, shadow.PipelineLayout, modelSets, 3,
                supports.VertexBuffer, supports.IndexBuffer, parkRegions, static region => region.SelectedRideSupportRange);
        }
        if (rideEntranceExitMesh is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.RideEntranceGraphicsResources is { IndexCount: > 0 } entrances) {
            DrawWeatherRanges(commandBuffer, shadow.WeatherTrackPipeline, shadow.PipelineLayout, modelSets, 3,
                entrances.VertexBuffer, entrances.IndexBuffer, parkRegions, static region => region.RideEntrances);
        }

        if (waterMesh is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.WaterGraphicsResources is { IndexCount: > 0 } water) {
            DrawWeatherRanges(commandBuffer, shadow.WeatherWaterPipeline, shadow.PipelineLayout, modelSets, 3,
                water.VertexBuffer, water.IndexBuffer, parkRegions, static region => region.Water);
        }
        if (geometry.WaterGraphicsResources is { TrackIndexCount: > 0 } trackWater) {
            DrawWeatherRanges(commandBuffer, shadow.WeatherWaterPipeline, shadow.PipelineLayout, modelSets, 3,
                trackWater.TrackVertexBuffer, trackWater.TrackIndexBuffer, parkRegions, static region => region.TrackWater);
        }

        if (pathMesh is not null && geometry.PathGraphicsResources is { IndexCount: > 0 } pathStructures) {
            var pathSets = stackalloc DescriptorSet[2] { uniformDescriptorSet, pathStructures.DescriptorSet };
            DrawWeatherRanges(commandBuffer, shadow.WeatherPathStructurePipeline, shadow.PathStructurePipelineLayout,
                pathSets, 2, pathStructures.VertexBuffer, pathStructures.IndexBuffer, parkRegions, static region => region.Paths);
            if (pathMesh.Supports is { Vertices.Length: > 0, Indices.Length: > 0 }
                && geometry.PathSupportGraphicsResources is { IndexCount: > 0 } pathSupports) {
                DrawWeatherRanges(commandBuffer, shadow.WeatherPathStructurePipeline, shadow.PathStructurePipelineLayout,
                    pathSets, 2, pathSupports.VertexBuffer, pathSupports.IndexBuffer, parkRegions, static region => region.PathSupports);
            }
            if (pathMesh.Railings is { Vertices.Length: > 0, Indices.Length: > 0 }
                && geometry.PathRailingGraphicsResources is { IndexCount: > 0 } railings) {
                DrawWeatherRanges(commandBuffer, shadow.WeatherPathStructurePipeline, shadow.PathStructurePipelineLayout,
                    pathSets, 2, railings.VertexBuffer, railings.IndexBuffer, parkRegions, static region => region.PathRailings);
            }
        }

        if (pathMesh?.Surfaces is { Vertices.Length: > 0, Indices.Length: > 0 }
            && geometry.PathSurfaceGraphicsResources is { IndexCount: > 0 } surfaces) {
            surfaces.BindWeather(commandBuffer, uniformDescriptorSet);
            foreach (var region in parkRegions) {
                if (region.WeatherVisible && region.PathSurfaces is { } range)
                    surfaces.DrawRange(commandBuffer, range.FirstIndex, range.IndexCount);
            }
        }

        Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, shadow.PipelineLayout, 0, 3, modelSets, 0, null);
        DrawWeatherModelCollection(commandBuffer, models.RideEntranceModelResources, shadow.WeatherModelPipeline, shadow.PipelineLayout);

        foreach (var (_, model) in models.PathAccessoryGraphicsResources)
            DrawWeatherModels(commandBuffer, model, shadow.WeatherModelPipeline, shadow.PipelineLayout);

        foreach (var (_, model) in models.TreeSceneryGraphicsResources)
            DrawWeatherModels(commandBuffer, model, shadow.WeatherModelPipeline, shadow.PipelineLayout);

        DrawWeatherModelCollection(commandBuffer, models.SmallSceneryGraphicsResources, shadow.WeatherModelPipeline, shadow.PipelineLayout);
        DrawWeatherModelCollection(commandBuffer, models.WallGraphicsResources, shadow.WeatherModelPipeline, shadow.PipelineLayout);
        DrawWeatherModelCollection(commandBuffer, models.TranslucentSceneryGraphicsResources, shadow.WeatherModelPipeline, shadow.PipelineLayout);
        models.VegetationGraphicsResources?.DrawWeatherDepth(commandBuffer, parkRegions, shadow.WeatherVegetationPipeline, shadow.PipelineLayout);

        Vk.CmdEndRenderPass(commandBuffer);
    }

    private void DrawWeatherModelCollection(CommandBuffer commandBuffer, IEnumerable<ModelGraphicsResources> collection, Pipeline pipeline, PipelineLayout layout)
    {
        foreach (var model in collection)
            DrawWeatherModels(commandBuffer, model, pipeline, layout);
    }

    private void DrawWeatherModels(CommandBuffer commandBuffer, ModelGraphicsResources model, Pipeline pipeline, PipelineLayout layout)
    {
        if (model.IndexCount == 0 || model.RegionBatches.IsEmpty || model.InstanceBuffer.Handle == 0) return;

        var hasVisibleInstances = false;
        foreach (var batch in model.RegionBatches) {
            if (batch.InstanceCount > 0 && regionsByCoordinate.TryGetValue(batch.Region, out var region) && region.WeatherVisible) {
                hasVisibleInstances = true;
                break;
            }
        }

        if (!hasVisibleInstances) return;

        BindShadowModel(commandBuffer, pipeline, layout, model, WeatherGraphicsResources.DepthPassIndex);
        foreach (var batch in model.RegionBatches) {
            if (batch.InstanceCount == 0 || !regionsByCoordinate.TryGetValue(batch.Region, out var region) || !region.WeatherVisible) continue;
            Vk.CmdDrawIndexed(commandBuffer, model.IndexCount, batch.InstanceCount, 0, 0, batch.FirstInstance);
            Profile.CountDraw(RendererWorkCategory.Scenery, model.IndexCount, batch.InstanceCount);
        }
    }

    private void DrawWeatherRanges(CommandBuffer commandBuffer, Pipeline pipeline, PipelineLayout layout, DescriptorSet* descriptors,
        uint descriptorCount, Buffer vertexBuffer, Buffer indexBuffer, ParkRenderRegion[] parkRegions,
        Func<ParkRenderRegion, RenderRegionIndexRange?> getRange)
    {
        Vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, pipeline);
        Vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, layout, 0, descriptorCount, descriptors, 0, null);
        var push = stackalloc uint[2] { 0, WeatherGraphicsResources.DepthPassIndex };
        Vk.CmdPushConstants(commandBuffer, layout, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit, 0, 2 * sizeof(uint), push);
        ulong offset = 0;
        Vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in vertexBuffer, in offset);
        Vk.CmdBindIndexBuffer(commandBuffer, indexBuffer, 0, IndexType.Uint32);

        foreach (var region in parkRegions) {
            if (!region.WeatherVisible || getRange(region) is not { } range || range.IndexCount == 0) continue;

            Vk.CmdDrawIndexed(commandBuffer, range.IndexCount, 1, range.FirstIndex, 0, 0);
            Profile.CountDraw(RendererWorkCategory.Other, range.IndexCount);
        }
    }
}
