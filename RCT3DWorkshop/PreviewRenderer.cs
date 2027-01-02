using RCT3D.Render;
using RCT3D.Render.Buffers;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Terrain;
using Silk.NET.Maths;
using Silk.NET.Vulkan;
using System.Numerics;

namespace RCT3D.Workshop;

internal sealed unsafe class PreviewRenderer(VulkanRenderResources resources) : IDisposable
{
    private readonly PreviewPostProcess post = new(resources);

    private TerrainGraphicsResources? graphics;
    private TerrainGraphicsResources? grid;
    private Matrix4x4 previousViewProjection = Matrix4x4.Identity;
    private TrackMeshData? pickMesh;
    private uint frameCounter;
    private bool previousWireframe;
    private bool previousGrid;
    private bool previousSsao;
    private bool previousTaa;
    private bool previousShowSsao;
    private Vector3 target;
    private Vector3 meshCenter;
    private float radius = 15;
    private float distance = 45;
    private float yaw;
    private float pitch;

    public bool SsaoSupported => post.SsaoSupported;
    public void InvalidateHistory() => post.InvalidateHistory();


    public void Initialize()
    {
        post.Initialize();

        graphics = new TerrainGraphicsResources(resources.DeviceContext!, post.RenderPass,
            resources.UniformBuffers.DescriptorSetLayout,
            new MaterialTextureArrayData(1, 1, 1, [255, 255, 255, 255], null, null),
            shaderNameOverride: Path.Combine("object", "track"),
            createWireframePipeline: true, useTrackVertexColor: true);

        graphics.CreatePipeline();

        grid = new TerrainGraphicsResources(resources.DeviceContext!, post.RenderPass,
            resources.UniformBuffers.DescriptorSetLayout,
            new MaterialTextureArrayData(1, 1, 1, [255, 255, 255, 255], null, null),
            shaderNameOverride: Path.Combine("object", "track"),
            useTrackVertexColor: true, topology: PrimitiveTopology.LineList);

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
        post.InvalidateHistory();
        graphics!.ClearMesh();

        pickMesh = mesh;
        if (mesh.Indices.Length == 0) return;

        graphics.UploadMesh(mesh);
        var minimum = mesh.Vertices[0].Position;
        var maximum = minimum;

        foreach (var vertex in mesh.Vertices) {
            minimum = Vector3.Min(minimum, vertex.Position);
            maximum = Vector3.Max(maximum, vertex.Position);
        }

        meshCenter = (minimum + maximum) * 0.5f;
        radius = Math.Max(1, Vector3.Distance(minimum, maximum) * 0.5f);

        if (frame) Frame();
    }

    public bool GetPickRay(Vector2 pixel, Vector2 size, out Vector3 origin, out Vector3 direction)
    {
        origin = direction = Vector3.Zero;
        if (size.X < 1 || size.Y < 1 || !Matrix4x4.Invert(previousViewProjection, out var inverse)) return false;
        var ndc = pixel / size * 2 - Vector2.One;
        var near = Vector4.Transform(new Vector4(ndc, 0, 1), inverse);
        var far = Vector4.Transform(new Vector4(ndc, 1, 1), inverse);
        origin = new Vector3(near.X, near.Y, near.Z) / near.W;
        var end = new Vector3(far.X, far.Y, far.Z) / far.W;
        direction = Vector3.Normalize(end - origin);
        return true;
    }

    public float PickDistance(Vector3 origin, Vector3 direction) => pickMesh is { } mesh
        ? PickDistance(mesh, origin, direction) : float.PositiveInfinity;

    public static float PickDistance(TrackMeshData mesh, Vector3 origin, Vector3 direction)
    {
        var nearest = float.PositiveInfinity;
        for (var i = 0; i + 2 < mesh.Indices.Length; i += 3) {
            var a = mesh.Vertices[mesh.Indices[i]].Position;
            var b = mesh.Vertices[mesh.Indices[i + 1]].Position;
            var c = mesh.Vertices[mesh.Indices[i + 2]].Position;
            var edge = b - a; var other = c - a;
            var cross = Vector3.Cross(direction, other);
            var determinant = Vector3.Dot(edge, cross);
            if (MathF.Abs(determinant) < 1e-8f) continue;
            var offset = origin - a;
            var u = Vector3.Dot(offset, cross) / determinant;
            if (u < 0 || u > 1) continue;
            var q = Vector3.Cross(offset, edge);
            var v = Vector3.Dot(direction, q) / determinant;
            if (v < 0 || u + v > 1) continue;
            var distance = Vector3.Dot(other, q) / determinant;
            if (distance >= 0) nearest = MathF.Min(nearest, distance);
        }
        return nearest;
    }

    public void Frame()
    {
        post.InvalidateHistory();
        target = meshCenter;
        distance = radius * 3.2f;
        yaw = 0.25f;
        pitch = 0.12f;
    }

    public void SideView()
    {
        post.InvalidateHistory();
        yaw = 0;
        pitch = 0;
    }

    // Preview pieces start heading toward -X, so this looks along the direction of travel.
    public void TravelView()
    {
        post.InvalidateHistory();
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
            yaw += drag.X * 0.008f;
            pitch = Math.Clamp(pitch + drag.Y * 0.008f, -1.5f, 1.5f);
        }

        distance = Math.Clamp(distance * MathF.Exp(-wheel * 0.12f), radius * 0.15f, radius * 20);
    }

    public void Record(CommandBuffer commandBuffer, uint currentFrame, Vector2 size, bool wireframe, bool showGrid,
        bool enableSsao, bool enableTaa, bool showSsao)
    {
        if (graphics is null || size.X < 1 || size.Y < 1) return;
        var extent = new Extent2D((uint)size.X, (uint)size.Y);
        post.EnsureSize(extent);
        if (wireframe != previousWireframe || showGrid != previousGrid || enableSsao != previousSsao
            || enableTaa != previousTaa || showSsao != previousShowSsao)
            post.InvalidateHistory();
        previousWireframe = wireframe;
        previousGrid = showGrid;
        previousSsao = enableSsao;
        previousTaa = enableTaa;
        previousShowSsao = showSsao;

        var eye = target + distance * new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * Matrix4x4.CreateScale(-1, 1, 1);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)extent.Width / extent.Height, 0.05f, radius * 50);
        projection.M22 *= -1;
        if (!Matrix4x4.Invert(projection, out var projectionInverse) || !Matrix4x4.Invert(view, out var viewInverse))
            throw new InvalidOperationException("The Workshop preview camera matrix is not invertible.");
        var viewProjection = view * projection;
        var taa = enableTaa && !showSsao;
        var camera = new CameraUniforms {
            CameraPosition = new Vector4(eye, 1), View = view, Projection = projection, ViewProjection = viewProjection,
            ProjectionInverse = projectionInverse, ViewInverse = viewInverse,
        };
        var temporal = new TemporalUniforms {
            CurrentViewToPreviousClip = viewInverse * previousViewProjection,
            PreviousViewProjection = previousViewProjection,
            TaaHistoryValid = post.HistoryValid ? 1u : 0u,
        };
        var scene = new SceneUniforms {
            RenderDimensions = new Vector2D<uint>(extent.Width, extent.Height),
            TaaJitter = taa ? Jitter(frameCounter + 1) : Vector2.Zero,
            FrameCounter = frameCounter,
            SunDirection = new Vector4(Vector3.Normalize(new Vector3(-0.4f, 0.8f, 0.5f)), 0),
            TaaEnabled = taa ? 1u : 0u,
            SsaoEnabled = enableSsao ? 1u : 0u,
            DebugView = showSsao ? 9u : 0u,
        };
        resources.UniformBuffers.Update(currentFrame, camera, temporal, scene, default, default);
        post.BeginGeometry(commandBuffer);
        var vk = resources.Vk!;
        var viewport = new Viewport(0, 0, extent.Width, extent.Height, 0, 1);
        var scissor = new Rect2D(new Offset2D(0, 0), extent);
        vk.CmdSetViewport(commandBuffer, 0, 1, &viewport);
        vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);
        var uniforms = resources.UniformBuffers.GetDescriptorSet(currentFrame);
        ulong offset = 0;
        if (graphics.IndexCount > 0) {
            vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics,
                wireframe && graphics.WireframePipeline.Handle != 0 ? graphics.WireframePipeline : graphics.Pipeline);
            vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, graphics.PipelineLayout, 0, 1, in uniforms, 0, null);
            var vertices = graphics.VertexBuffer;
            vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in vertices, in offset);
            vk.CmdBindIndexBuffer(commandBuffer, graphics.IndexBuffer, 0, IndexType.Uint32);
            vk.CmdDrawIndexed(commandBuffer, graphics.IndexCount, 1, 0, 0, 0);
        }

        if (showGrid) {
            vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, grid!.Pipeline);
            vk.CmdBindDescriptorSets(commandBuffer, PipelineBindPoint.Graphics, grid.PipelineLayout, 0, 1, in uniforms, 0, null);
            var floorVertices = grid.VertexBuffer;
            vk.CmdBindVertexBuffers(commandBuffer, 0, 1, in floorVertices, in offset);
            vk.CmdBindIndexBuffer(commandBuffer, grid.IndexBuffer, 0, IndexType.Uint32);
            vk.CmdDrawIndexed(commandBuffer, grid.IndexCount, 1, 0, 0, 0);
        }
        post.Record(commandBuffer, currentFrame, enableSsao, taa, showSsao);
        previousViewProjection = viewProjection;
        frameCounter = frameCounter == uint.MaxValue ? 1 : frameCounter + 1;
    }

    public void Draw(CommandBuffer commandBuffer, uint currentFrame, Vector2 position, Vector2 size)
    {
        position = Vector2.Max(position, Vector2.Zero);
        size = Vector2.Min(size, new Vector2(resources.SwapchainExtent.Width, resources.SwapchainExtent.Height) - position);
        if (size.X < 1 || size.Y < 1) return;
        var viewport = new Viewport(position.X, position.Y, size.X, size.Y, 0, 1);
        var scissor = new Rect2D(new Offset2D((int)position.X, (int)position.Y), new Extent2D((uint)size.X, (uint)size.Y));
        resources.Vk!.CmdSetViewport(commandBuffer, 0, 1, &viewport);
        resources.Vk.CmdSetScissor(commandBuffer, 0, 1, &scissor);
        post.Draw(commandBuffer, currentFrame);
    }

    private static Vector2 Jitter(uint sampleIndex)
    {
        const double generator = 1.324717957244746;
        var x = 0.5 + sampleIndex / generator;
        var y = 0.5 + sampleIndex / (generator * generator);
        return new Vector2((float)(x - Math.Floor(x)) - 0.5f, (float)(y - Math.Floor(y)) - 0.5f);
    }

    private void WaitIdle()
    {
        var result = resources.Vk!.DeviceWaitIdle(resources.LogicalDevice);
        if (result != Result.Success)
            throw new InvalidOperationException($"Failed to synchronize Workshop preview buffers: {result}.");
    }

    public void Dispose()
    {
        if (graphics is not null || grid is not null) WaitIdle();
        graphics?.Dispose();
        graphics = null;
        grid?.Dispose();
        grid = null;
        post.Dispose();
    }
}
