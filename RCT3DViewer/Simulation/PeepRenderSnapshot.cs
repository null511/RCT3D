using RCT3D.Interop.Models;

namespace RCT3D.Simulation;

public sealed record PeepRenderSnapshot(long ParkGeneration, ulong CatalogVersion, long Timestamp, ReadOnlyMemory<RctPeepRenderData> Peeps);

// Unlit StandardPalette; Remaps has ColourCount rows of 256 indices.
public sealed record PeepPalette(long ParkGeneration, ReadOnlyMemory<RctPaletteEntry> Palette, int ColourCount, ReadOnlyMemory<byte> Remaps, ReadOnlyMemory<byte> SecondaryBaseRemap);

// Pixels are row-major; coverage is 0 or 255. Both source and remapped index 0 are transparent.
public sealed record PeepSprite(uint SpriteId, short Width, short Height, short OffsetX, short OffsetY, bool IsAccessory, ReadOnlyMemory<byte> Indices, ReadOnlyMemory<byte> Coverage);

public sealed record PeepSpriteCatalog(long ParkGeneration, ulong CatalogVersion, ReadOnlyMemory<PeepSprite> Sprites);
