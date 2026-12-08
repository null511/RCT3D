using System.Numerics;
using RCT3D.Simulation;
using Silk.NET.Vulkan;

namespace RCT3D.Render.Peep;

internal sealed class PeepSceneRenderer(VulkanRenderResources shared, Park.ParkRenderTargetResources targets) : IDisposable
{
    private const float SpriteHeightOffsetPixels = 3.0f;
    private readonly Dictionary<uint, SpriteLocation> sprites = new();
    private readonly Dictionary<uint, SpriteLocation> accessories = new();
    private readonly List<Page> pages = new();

    private long generation = -1;
    private ulong catalogVersion;
    private bool disposed;


    public void UpdateAssets(PeepSpriteCatalog catalog, PeepPalette palette)
    {
        ObjectDisposedException.ThrowIf(disposed, this);

        if (catalog.ParkGeneration != palette.ParkGeneration)
            throw new InvalidOperationException("Peep sprite and palette generations differ.");

        if (generation == catalog.ParkGeneration && catalogVersion == catalog.CatalogVersion)
            return;

        var context = shared.DeviceContext!;
        context.Api.GetPhysicalDeviceProperties(context.PhysicalDevice, out var properties);
        var pageSize = checked((int)Math.Min(properties.Limits.MaxImageDimension2D, 2048u));
        if (pageSize < 256)
            throw new NotSupportedException("The selected device cannot support the peep sprite atlas.");

        var ordered = catalog.Sprites.ToArray();
        Array.Sort(ordered, (a, b) => b.Height.CompareTo(a.Height));
        var layouts = new List<PageLayout>();
        var itemLayout = new PageLayout(pageSize);
        var locations = new Dictionary<uint, SpriteLocation>();
        var itemLocations = new Dictionary<uint, SpriteLocation>();
        PageLayout? layout = null;
        foreach (var sprite in ordered) {
            if (sprite.Width <= 0 || sprite.Height <= 0 || sprite.Width > pageSize || sprite.Height > pageSize
                || sprite.Indices.Length != sprite.Width * sprite.Height || sprite.Coverage.Length != sprite.Indices.Length)
                throw new InvalidDataException($"Peep sprite {sprite.SpriteId} has invalid or unsupported dimensions.");

            if (sprite.IsAccessory) {
                if (!itemLayout.TryAdd(sprite, out var itemPosition))
                    throw new InvalidDataException("Peep accessory sprites do not fit the accessory atlas.");
                if (!itemLocations.TryAdd(sprite.SpriteId, new SpriteLocation(0,
                    new Vector4(itemPosition.X, itemPosition.Y, sprite.Width, sprite.Height), sprite.OffsetX, sprite.OffsetY)))
                    throw new InvalidDataException($"Duplicate peep accessory sprite ID {sprite.SpriteId}.");
                continue;
            }

            if (layout is null || !layout.TryAdd(sprite, out var position)) {
                layout = new PageLayout(pageSize);
                layouts.Add(layout);
                if (!layout.TryAdd(sprite, out position))
                    throw new InvalidDataException($"Peep sprite {sprite.SpriteId} does not fit the atlas.");
            }

            if (!locations.TryAdd(sprite.SpriteId, new SpriteLocation(layouts.Count - 1,
                new Vector4(position.X, position.Y, sprite.Width, sprite.Height), sprite.OffsetX, sprite.OffsetY)))
                throw new InvalidDataException($"Duplicate peep sprite ID {sprite.SpriteId}.");
        }

        var (itemWidth, itemHeight, itemIndices, itemCoverage) = BuildAtlas(itemLayout);
        var rgba = BuildPalette(palette);
        var replacements = new List<Page>();

        try {
            foreach (var pageLayout in layouts) {
                var (width, height, indices, coverage) = BuildAtlas(pageLayout);
                var renderer = new PeepBillboardRenderer(context, targets.DeferredTargets!.GBufferRenderPass,
                    targets.DeferredTargets.ShadowTargets!.RenderPass, targets.UniformBufferResources!.DescriptorSetLayout,
                    shared.CommandPool, VulkanRenderResources.MaxFramesInFlight);

                replacements.Add(new Page(renderer));
                renderer.UploadAtlas(width, height, indices, coverage, itemWidth, itemHeight, itemIndices, itemCoverage, palette.ColourCount, rgba);
            }

            if (context.Api.DeviceWaitIdle(context.LogicalDevice) != Result.Success)
                throw new InvalidOperationException("Could not wait for the Vulkan device before replacing peep sprites.");

            foreach (var page in pages)
                page.Renderer.Dispose();

            pages.Clear();
            pages.AddRange(replacements);
            replacements.Clear();
            sprites.Clear();
            accessories.Clear();

            foreach (var entry in locations)
                sprites.Add(entry.Key, entry.Value);
            foreach (var entry in itemLocations)
                accessories.Add(entry.Key, entry.Value);

            generation = catalog.ParkGeneration;
            catalogVersion = catalog.CatalogVersion;
        }
        finally {
            foreach (var page in replacements)
                page.Renderer.Dispose();
        }
    }

    public void UpdateInstances(PeepRenderSnapshot? snapshot, ushort? hiddenPeep, Vector3 camera, float renderDistance,
        in ViewFrustum frustum, ReadOnlySpan<ViewFrustum> shadowFrusta, uint frame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);

        foreach (var page in pages) {
            page.Instances.Clear();
            foreach (var shadow in page.Shadows) shadow.Clear();
        }

        if (snapshot is not null && snapshot.ParkGeneration == generation && snapshot.CatalogVersion == catalogVersion) {
            foreach (var peep in snapshot.Peeps.Span) {
                if (peep.IsGuest != 0 && peep.EntityId == hiddenPeep) continue;
                var world = new Vector3(peep.X * WorldUnits.NativeUnit,
                    (peep.Z + SpriteHeightOffsetPixels) * WorldUnits.NativeUnit, peep.Y * WorldUnits.NativeUnit);
                if (renderDistance > 0.0f && Vector3.DistanceSquared(camera, world) > renderDistance * renderDistance) continue;
                var dx = camera.X - world.X;
                var dz = camera.Z - world.Z;
                var rotation = dz >= 0 ? (dx >= 0 ? 0 : 1) : (dx < 0 ? 2 : 3);
                var spriteId = rotation switch { 0 => peep.SpriteId0, 1 => peep.SpriteId1, 2 => peep.SpriteId2, _ => peep.SpriteId3 };
                var itemId = rotation switch { 0 => peep.AccessoryId0, 1 => peep.AccessoryId1, 2 => peep.AccessoryId2, _ => peep.AccessoryId3 };
                if (spriteId == uint.MaxValue) continue;
                if (!sprites.TryGetValue(spriteId, out var sprite))
                    throw new InvalidDataException($"Peep sprite {spriteId} is missing from its catalog.");

                SpriteLocation item = default;
                if (itemId != uint.MaxValue && !accessories.TryGetValue(itemId, out item))
                    throw new InvalidDataException($"Peep accessory sprite {itemId} is missing from its catalog.");
                var left = (float)sprite.OffsetX;
                var top = (float)sprite.OffsetY;
                var right = left + sprite.Rect.Z;
                var bottom = top + sprite.Rect.W;
                if (itemId != uint.MaxValue) {
                    left = MathF.Min(left, item.OffsetX);
                    top = MathF.Min(top, item.OffsetY);
                    right = MathF.Max(right, item.OffsetX + item.Rect.Z);
                    bottom = MathF.Max(bottom, item.OffsetY + item.Rect.W);
                }
                var pixelSize = new Vector2(right - left, bottom - top);
                var size = pixelSize * WorldUnits.NativeUnit;
                var anchor = new Vector2(-left, -top) * WorldUnits.NativeUnit;
                var horizontalRadius = MathF.Max(MathF.Abs(anchor.X), MathF.Abs(size.X - anchor.X));
                var bounds = new AxisAlignedBounds(
                    world + new Vector3(-horizontalRadius, anchor.Y - size.Y, -horizontalRadius),
                    world + new Vector3(horizontalRadius, anchor.Y, horizontalRadius));
                var colours = (uint)(peep.PrimaryColour | (peep.SecondaryColour << 8) | (peep.AccessoryColour << 16));
                var instance = new PeepBillboardInstance(world, sprite.Rect, item.Rect, size, anchor, pixelSize,
                    new Vector2(sprite.OffsetX - left, sprite.OffsetY - top),
                    new Vector2(item.OffsetX - left, item.OffsetY - top), colours);
                var page = pages[sprite.Page];
                if (frustum.Intersects(bounds)) page.Instances.Add(instance);
                for (var cascade = 0; cascade < shadowFrusta.Length; cascade++)
                    if (shadowFrusta[cascade].Intersects(bounds)) page.Shadows[cascade].Add(instance);
            }
        }

        foreach (var page in pages) {
            page.Combined.Clear();
            page.Combined.AddRange(page.Instances);
            for (var cascade = 0; cascade < page.Shadows.Length; cascade++) {
                page.ShadowStarts[cascade] = checked((uint)page.Combined.Count);
                page.Combined.AddRange(page.Shadows[cascade]);
            }
            page.Renderer.UploadInstances(frame, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(page.Combined));
        }
    }

    public void Draw(CommandBuffer commandBuffer, DescriptorSet uniforms, RendererFrameProfile profile)
    {
        foreach (var page in pages) {
            var count = checked((uint)page.Instances.Count);
            page.Renderer.Draw(commandBuffer, uniforms, 0, count);

            if (count != 0)
                profile.CountDraw(RendererWorkCategory.Peeps, 6, count);
        }
    }

    public void DrawShadow(CommandBuffer commandBuffer, DescriptorSet uniforms, RendererFrameProfile profile, int cascade)
    {
        foreach (var page in pages) {
            var count = checked((uint)page.Shadows[cascade].Count);
            page.Renderer.Draw(commandBuffer, uniforms, page.ShadowStarts[cascade], count, cascade);
            if (count != 0) profile.CountDraw(RendererWorkCategory.Peeps, 6, count);
        }
    }

    private static (int Width, int Height, byte[] Indices, byte[] Coverage) BuildAtlas(PageLayout layout)
    {
        var width = Math.Max(1, layout.Width);
        var height = Math.Max(1, layout.Height);
        var indices = new byte[checked(width * height)];
        var coverage = new byte[indices.Length];
        foreach (var entry in layout.Entries) {
            var sprite = entry.Sprite;
            for (var y = 0; y < sprite.Height; y++) {
                var destination = (entry.Y + y) * width + entry.X;
                sprite.Indices.Span.Slice(y * sprite.Width, sprite.Width).CopyTo(indices.AsSpan(destination, sprite.Width));
                sprite.Coverage.Span.Slice(y * sprite.Width, sprite.Width).CopyTo(coverage.AsSpan(destination, sprite.Width));
            }
        }
        return (width, height, indices, coverage);
    }

    private static byte[] BuildPalette(PeepPalette palette)
    {
        if (palette.ColourCount <= 0 || palette.Palette.Length != 256 || palette.SecondaryBaseRemap.Length != 256
            || palette.Remaps.Length != checked(palette.ColourCount * 256))
            throw new InvalidDataException("Invalid OpenRCT2 peep palette or remap table.");

        var rgba = new byte[checked(palette.Remaps.Length * 8)];
        for (var row = 0; row < palette.ColourCount * 2; row++) {
            for (var index = 0; index < 256; index++) {
                var colourRow = row % palette.ColourCount;
                var mapped = row < palette.ColourCount || (index >= 243 && index <= 254)
                    ? palette.Remaps.Span[colourRow * 256 + index]
                    : palette.SecondaryBaseRemap.Span[index];
                var colour = palette.Palette.Span[mapped];
                var dest = (row * 256 + index) * 4;
                rgba[dest] = colour.Red;
                rgba[dest + 1] = colour.Green;
                rgba[dest + 2] = colour.Blue;
                rgba[dest + 3] = mapped == 0 ? (byte)0 : (byte)255;
            }
        }
        return rgba;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;

        if (pages.Count != 0 && shared.Vk!.DeviceWaitIdle(shared.LogicalDevice) != Result.Success)
            throw new InvalidOperationException("Could not wait for the Vulkan device before disposing peep sprites.");

        foreach (var page in pages)
            page.Renderer.Dispose();

        pages.Clear();
        sprites.Clear();
        accessories.Clear();
    }

    private readonly record struct SpriteLocation(int Page, Vector4 Rect, short OffsetX, short OffsetY);

    private sealed record Page(PeepBillboardRenderer Renderer)
    {
        public List<PeepBillboardInstance> Instances { get; } = new();
        public List<PeepBillboardInstance>[] Shadows { get; } = Enumerable.Range(0, (int)Shaders.ShadowRenderTargets.CascadeCount)
            .Select(_ => new List<PeepBillboardInstance>()).ToArray();
        public uint[] ShadowStarts { get; } = new uint[Shaders.ShadowRenderTargets.CascadeCount];
        public List<PeepBillboardInstance> Combined { get; } = new();
    }

    private sealed class PageLayout(int maximumSize)
    {
        private int x, y, rowHeight;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public List<(PeepSprite Sprite, int X, int Y)> Entries { get; } = new();


        public bool TryAdd(PeepSprite sprite, out (int X, int Y) position)
        {
            var nextX = x;
            var nextY = y;
            var nextRowHeight = rowHeight;

            if (nextX + sprite.Width > maximumSize) {
                nextX = 0;
                nextY += nextRowHeight;
                nextRowHeight = 0;
            }

            if (nextY + sprite.Height > maximumSize) {
                position = default;
                return false;
            }

            position = (nextX, nextY);
            Entries.Add((sprite, nextX, nextY));
            Width = Math.Max(Width, nextX + sprite.Width);
            Height = Math.Max(Height, nextY + sprite.Height);
            x = nextX + sprite.Width;
            y = nextY;
            rowHeight = Math.Max(nextRowHeight, sprite.Height);
            return true;
        }
    }
}
