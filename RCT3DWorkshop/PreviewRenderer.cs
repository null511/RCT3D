using System.Numerics;
using RCT3D.Render;
using RCT3D.Render.Buffers;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Terrain;
using Silk.NET.Vulkan;

namespace RCT3D.Workshop;

internal sealed unsafe class PreviewRenderer(VulkanRenderResources resources) : IDisposable
{
    private TerrainGraphicsResources? graphics;
    private TerrainGraphicsResources? grid;
    private Vector3 target;
    private Vector3 meshCenter;
    private float radius = 15;
    private float distance = 45;
    private float yaw = 0.0f;
    private float pitch = 0.0f;

    public void Initialize()
    {
        graphics = new TerrainGraphicsResources(resources.DeviceContext!, resources.RenderPass,
            resources.UniformBuffers.DescriptorSetLayout,
            new MaterialTextureArrayData(1, 1, 1, [255, 255, 255, 255], null, null),
            shaderNameOverride: Path.Combine("object", "workshopTrack"),
            createWireframePipeline: true, colorAttachmentCount: 1, useTrackVertexColor: true);
        graphics.CreatePipeline();

        grid = new TerrainGraphicsResources(resources.DeviceContext!, resources.RenderPass,
            resources.UniformBuffers.DescriptorSetLayout,
            new MaterialTextureArrayData(1, 1, 1, [255, 255, 255, 255], null, null),
            shaderNameOverride: Path.Combine("object", "workshopTrack"),
            colorAttachmentCount: 1, useTrackVertexColor: true, topology: PrimitiveTopology.LineList);
        grid.CreatePipeline();
        grid.UploadMesh(BuildGrid());
    }

    // One world tile centered on the model origin.
    private static TrackMeshData BuildGrid()
    {
        const int cells = 3;
        const float minimum = -WorldUnits.TileSize / 2;
        const float maximum = WorldUnits.TileSize / 2;
        const float height = 0;
        var color = new TrackRgba8(110, 110, 110, 255);

        var vertices = new List<TrackVertex>();
        for (var i = 0; i <= cells; i++) {
            var offset = minimum + i * WorldUnits.TileSize / cells;
            vertices.Add(new TrackVertex(new Vector3(offset, height, minimum), Vector3.UnitY, color, 255, 0));
            vertices.Add(new TrackVertex(new Vector3(offset, height, maximum), Vector3.UnitY, color, 255, 0));
            vertices.Add(new TrackVertex(new Vector3(minimum, height, offset), Vector3.UnitY, color, 255, 0));
            vertices.Add(new TrackVertex(new Vector3(maximum, height, offset), Vector3.UnitY, color, 255, 0));
        }

        var indices = Enumerable.Range(0, vertices.Count).Select(index => (uint)index).ToArray();
        return new TrackMeshData(vertices.ToArray(), indices, []);
    }

    public void Upload(TrackMeshData mesh, bool frame)
    {
        WaitIdle();
        graphics!.ClearMesh();
        graphics.UploadMesh(mesh);
        var minimum = mesh.Vertices[0].Position;
        var maximum = minimum;
        foreach (var vertex in mesh.Vertices) {
            minimum = Vector3.Min(minimum, vertex.Position);
            maximum = Vector3.Max(maximum, vertex.Position);
        }
        meshCenter = (minimum + maximum) * 0.5f;
        radius = Math.Max(1, Vector3.Distance(minimum, maximum) * 0.5f);
        if (frame)
            Frame();
    }

    public void Frame()
    {
        target = meshCenter;
        distance = radius * 3.2f;
        yaw = 0.25f;
        pitch = 0.12f;
    }

    public void SideView()
    {
        yaw = 0;
        pitch = 0;
    }

    // Preview pieces start heading toward -X, so this looks along the direction of travel.
    public void TravelView()
    {
        yaw = MathF.PI / 2;
        pitch = 0;
    }

    public void Navigate(Vector2 drag, bool pan, float wheel)
    {
        if (pan) {
            var right = new Vector3(MathF.Cos(yaw), 0, -MathF.Sin(yaw));
            var up = new Vector3(-MathF.Sin(yaw) * MathF.Sin(pitch), MathF.Cos(pitch), -MathF.Cos(yaw) * MathF.Sin(pitch));
            target += (right * drag.X + up * drag.Y) * (distance * 0.0015f);
        }
        else {
            yaw -= drag.X * 0.008f;
            pitch = Math.Clamp(pitch + drag.Y * 0.008f, -1.5f, 1.5f);
        }
        distance = Math.Clamp(distance * MathF.Exp(-wheel * 0.12f), radius * 0.15f, radius * 20);
    }

    public void Draw(CommandBuffer commandBuffer, uint currentFrame, Vector2 position, Vector2 size, bool wireframe, bool showGrid)
    {
        position = Vector2.Max(position, Vector2.Zero);
        size = Vector2.Min(size, new Vector2(resources.SwapchainExtent.Width, resources.SwapchainExtent.Height) - position);
        if (graphics is not { IndexCount: > 0 } || size.X < 1 || size.Y < 1) return;
        var eye = target + distance * new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * Matrix4x4.CreateScale(-1, 1, 1);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, size.X / size.Y, 0.05f, radius * 50);
        projection.M22 *= -1;
        var camera = new CameraUniforms {
            CameraPosition = new Vector4(eye, 1), View = view, Projection = projection, ViewProjection = view * projection,
        };
        resources.UniformBuffers.Update(currentFrame, camera, default, default, default, default);
        var vk = resources.Vk!;
        var viewport = new Viewport(position.X, position.Y, size.X, size.Y, 0, 1);
        var scissor = new Rect2D(new Offset2D((int)position.X, (int)position.Y), new Extent2D((uint)size.X, (uint)size.Y));
        vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);
        vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics,
            wireframe && graphics.WireframePipeline.Handle != 0 ? graphics.WireframePipeline : graphics.Pipeline);
        var uniforms = resources.UniformBuffers.GetDescriptorSet(currentFrame);
        vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, graphics.PipelineLayout, 0, 1, in uniforms, 0, null);
        var vertices = graphics.VertexBuffer;
        ulong offset = 0;
        vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in vertices, in offset);
        vk.CmdBindIndexBuffer(commandBuffer, graphics.IndexBuffer, 0, IndexType.Uint32);
        vk.CmdDrawIndexed(commandBuffer, graphics.IndexCount, 1, 0, 0, 0);

        if (!showGrid) return;
        vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, grid!.Pipeline);
        vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, grid.PipelineLayout, 0, 1, in uniforms, 0, null);
        var floorVertices = grid.VertexBuffer;
        vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in floorVertices, in offset);
        vk.CmdBindIndexBuffer(commandBuffer, grid.IndexBuffer, 0, IndexType.Uint32);
        vk.CmdDrawIndexed(commandBuffer, grid.IndexCount, 1, 0, 0, 0);
    }

    private void WaitIdle()
    {
        var result = resources.Vk!.DeviceWaitIdle(resources.LogicalDevice);
        if (result != Result.Success)
            throw new InvalidOperationException($"Failed to synchronize Workshop preview buffers: {result}.");
    }

    public void Dispose()
    {
        if (graphics is null) return;
        WaitIdle();
        graphics.Dispose();
        graphics = null;
        grid?.Dispose();
        grid = null;
    }
}
