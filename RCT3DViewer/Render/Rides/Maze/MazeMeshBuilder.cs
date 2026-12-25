using System.Numerics;
using RCT3D.Interop.Models;
using RCT3D.Render.Paths;
using RCT3D.Render.Rides.Entrances;
using Serilog;

namespace RCT3D.Render.Rides.Maze;

internal sealed class MazeMeshBuilder
{
    private const float Split = 8f / 64f;
    private const float FloorOffset = 0.01f;
    private const float FloorThickness = 0.1f;
    private const float WallThickness = 4f;
    private const float WallHeight = (24f * WorldUnits.NativeUnit - FloorOffset) * 0.8f;
    private static readonly float[] Coordinates = [0, WallThickness / 2f, 16f - WallThickness / 2f, 16f + WallThickness / 2f, 32f - WallThickness / 2f, 32f];
    private static readonly string[] Styles = ["bricks", "hedge", "ice", "wood"];
    private static readonly string[] TextureNames = ["color", "mask", "normal", "occlusion", "height", "roughness", "metalness", "sss", "emission"];

    public RideEntranceModelBatch[] Build(ReadOnlySpan<RctTrackElementData> tracks, int mapWidth, int mapHeight)
    {
        var tiles = new Dictionary<(ushort RideId, int X, int Z, byte Height), Tile>();
        foreach (ref readonly var track in tracks) {
            if (track.Part != RctTrackElementType.Maze || track.IsInvisible) continue;
            if ((uint)track.TileX >= (uint)mapWidth || (uint)track.TileY >= (uint)mapHeight)
                throw new InvalidDataException($"Maze tile is outside the {mapWidth}x{mapHeight} map.");

            if (track.Direction > 3)
                throw new InvalidDataException($"Invalid maze direction {track.Direction} at ({track.TileX}, {track.TileY}).");
            var shift = track.Direction * 4;
            var entry = (ushort)((track.MazeEntry << shift) | (track.MazeEntry >> (16 - shift)));
            var style = track.MazeStyle;
            if (style >= Styles.Length)
                throw new InvalidDataException($"Invalid maze style {style} at ({track.TileX}, {track.TileY}).");

            var key = (track.RideId, track.TileX, track.TileY, track.BaseHeight);
            if (!tiles.TryAdd(key, new Tile(track.RideId, track.TileX, track.TileY, track.BaseHeight, style, MakeCells(entry))))
                throw new InvalidDataException($"Multiple maze tiles for ride {track.RideId} occupy ({track.TileX}, {track.TileY}) at height {track.BaseHeight}.");
        }
        if (tiles.Count == 0) return [];

        var wallTiles = new Dictionary<(ushort RideId, int X, int Z, byte Height), Tile>(tiles);
        foreach (var tile in tiles.Values) {
            for (var dz = -1; dz <= 1; dz++) for (var dx = -1; dx <= 1; dx++) {
                if (Math.Abs(dx) + Math.Abs(dz) != 1) continue;
                var x = tile.X + dx;
                var z = tile.Z + dz;
                if ((uint)x >= (uint)mapWidth || (uint)z >= (uint)mapHeight) continue;
                var key = (tile.RideId, x, z, tile.Height);
                wallTiles.TryAdd(key, new Tile(tile.RideId, x, z, tile.Height, tile.Style, 0));
            }
        }

        foreach (var (key, tile) in wallTiles.ToArray()) {
            var cells = tile.Cells;
            if (HasCorner(tiles, tile, -1, 0, 4, 0) && HasCorner(tiles, tile, 0, -1, 0, 4)) cells |= 1UL;
            if (HasCorner(tiles, tile, 1, 0, 0, 0) && HasCorner(tiles, tile, 0, -1, 4, 4)) cells |= 1UL << 4;
            if (HasCorner(tiles, tile, -1, 0, 4, 4) && HasCorner(tiles, tile, 0, 1, 0, 0)) cells |= 1UL << 20;
            if (HasCorner(tiles, tile, 1, 0, 0, 4) && HasCorner(tiles, tile, 0, 1, 4, 0)) cells |= 1UL << 24;
            wallTiles[key] = tile with { Cells = cells };
        }

        var assetRoot = Path.Combine(AppContext.BaseDirectory, "Assets");
        var floorPath = Path.Combine(assetRoot, "terrain_surface", "rct2.dirt.png");
        var floorColor = ExternalMaterialTextures.Load(floorPath);
        var floorPacked = ExternalMaterialTextures.LoadPacked(floorPath, floorColor.Width, floorColor.Height);
        var floorMaterial = Material(floorColor, floorPacked.Normal, floorPacked.Specular);
        var floorMesh = BuildFloor(floorMaterial);
        var floorRegions = new Dictionary<RenderRegionCoordinate, MeshWriter>();
        var styleMaterials = new Dictionary<byte, ImportedModelMaterial>();
        var wallRegions = new Dictionary<(byte Style, RenderRegionCoordinate Region), MeshWriter>();

        foreach (var tile in tiles.Values) {
            var region = new RenderRegionCoordinate(tile.X / RenderRegionLayout.RegionSizeInTiles, tile.Z / RenderRegionLayout.RegionSizeInTiles);
            var position = new Vector3(tile.X * WorldUnits.TileSize, tile.Height * WorldUnits.HeightPerBaseUnit, tile.Z * WorldUnits.TileSize);
            if (!floorRegions.TryGetValue(region, out var floor)) {
                floor = new MeshWriter();
                floorRegions.Add(region, floor);
            }
            floor.Append(floorMesh, position);
            AddFloorSides(floor, tile, tiles, position);
        }

        foreach (var tile in wallTiles.Values) {
            if (tile.Cells == 0) continue;
            var region = new RenderRegionCoordinate(tile.X / RenderRegionLayout.RegionSizeInTiles, tile.Z / RenderRegionLayout.RegionSizeInTiles);
            var position = new Vector3(tile.X * WorldUnits.TileSize, tile.Height * WorldUnits.HeightPerBaseUnit, tile.Z * WorldUnits.TileSize);
            var west = Edge(wallTiles, tile.RideId, tile.X - 1, tile.Z, tile.Height, 4, true);
            var east = Edge(wallTiles, tile.RideId, tile.X + 1, tile.Z, tile.Height, 0, true);
            var north = Edge(wallTiles, tile.RideId, tile.X, tile.Z - 1, tile.Height, 4, false);
            var south = Edge(wallTiles, tile.RideId, tile.X, tile.Z + 1, tile.Height, 0, false);
            if (!styleMaterials.TryGetValue(tile.Style, out var material)) {
                material = LoadWallMaterial(assetRoot, tile.Style);
                styleMaterials.Add(tile.Style, material);
            }
            var key = (tile.Style, region);
            if (!wallRegions.TryGetValue(key, out var walls)) {
                walls = new MeshWriter();
                wallRegions.Add(key, walls);
            }
            walls.Append(BuildWalls(tile.Cells, west, east, north, south, material), position);
        }

        var batches = new List<RideEntranceModelBatch>(floorRegions.Count + wallRegions.Count);
        foreach (var (region, mesh) in floorRegions)
            AddBatch(mesh.Build("maze floor", floorMaterial), region);
        foreach (var (key, mesh) in wallRegions)
            AddBatch(mesh.Build("maze walls", styleMaterials[key.Style]), key.Region);
        return batches.ToArray();

        void AddBatch(ImportedModelMesh mesh, RenderRegionCoordinate region)
        {
            var batch = new PathAccessoryMeshBuilder.BatchBuilder(mesh);
            batch.AddInstance(region, Matrix4x4.Identity);
            var data = batch.Regions[region];
            batches.Add(new RideEntranceModelBatch(mesh, [new ModelRegionBatch(region, data.Bounds, data.Instances.ToArray())]));
        }
    }

    private static ImportedModelMaterial LoadWallMaterial(string assetRoot, byte style)
    {
        var directory = Path.Combine(assetRoot, "ride", "rct2.hmaze", Styles[style]);
        var colorPath = Path.Combine(directory, "color.png");
        var textures = ExternalMaterialTextures.LoadUnpacked(directory);
        if (TextureNames.Any(name => File.Exists(Path.Combine(directory, name + ".png")))
            && (textures.Normal.Height != 64 || textures.Normal.Width < 2))
            throw new InvalidDataException($"Maze textures in '{directory}' must be 64 pixels high and at least 2 pixels wide; all maps must match.");

        var color = textures.Color;
        if (!File.Exists(colorPath)) {
            Log.Warning("Missing maze texture {Path}; using the missing texture", colorPath);
            color = ExternalMaterialTextures.Load(Path.Combine(assetRoot, "terrain_surface", "missing.png"));
        }
        return new ImportedModelMaterial(Vector4.One, Vector3.Zero, color, null, false,
            NormalTexture: textures.Normal, MetallicRoughnessTexture: textures.Specular,
            HasPackedPbrTextures: true, RecolourMaskTexture: textures.Mask, PreservePackedPbrAlpha: true);
    }

    private static ImportedModelMaterial Material(ImportedModelTexture color, ImportedModelTexture normal, ImportedModelTexture specular) =>
        new(Vector4.One, Vector3.Zero, color, null, false, NormalTexture: normal,
            MetallicRoughnessTexture: specular, HasPackedPbrTextures: true);

    // The mask has already been rotated by the track direction for world camera rotation zero.
    private static ulong MakeCells(ushort entry)
    {
        ulong cells = 0;
        void Set(int x, int z, int flags) { if ((entry & flags) != 0) cells |= 1UL << (z * 5 + x); }
        static int F(int bit) => 1 << bit;
        Set(1, 1, F(3)); Set(1, 3, F(7)); Set(3, 3, F(11)); Set(3, 1, F(15));
        Set(1, 0, F(0)); Set(3, 0, F(13)); Set(1, 4, F(5)); Set(3, 4, F(8));
        Set(0, 1, F(1)); Set(0, 3, F(4)); Set(4, 1, F(12)); Set(4, 3, F(9));
        Set(1, 2, F(2)); Set(3, 2, F(10)); Set(2, 1, F(14)); Set(2, 3, F(6));
        Set(0, 0, F(0) | F(1)); Set(0, 4, F(4) | F(5));
        Set(4, 4, F(8) | F(9)); Set(4, 0, F(12) | F(13));
        Set(2, 0, F(0) | F(13) | F(14)); Set(2, 4, F(5) | F(6) | F(8));
        Set(0, 2, F(1) | F(2) | F(4)); Set(4, 2, F(9) | F(10) | F(12));
        Set(2, 2, F(2) | F(6) | F(10) | F(14));
        return cells;
    }

    private static bool HasCorner(Dictionary<(ushort RideId, int X, int Z, byte Height), Tile> tiles,
        Tile tile, int dx, int dz, int x, int z) =>
        tiles.TryGetValue((tile.RideId, tile.X + dx, tile.Z + dz, tile.Height), out var neighbor)
        && Occupied(neighbor.Cells, x, z);

    private static byte Edge(Dictionary<(ushort RideId, int X, int Z, byte Height), Tile> tiles, ushort rideId, int x, int z, byte height, int fixedCoordinate, bool vertical)
    {
        if (!tiles.TryGetValue((rideId, x, z, height), out var tile)) return 0;
        byte bits = 0;
        for (var i = 0; i < 5; i++)
            if (Occupied(tile.Cells, vertical ? fixedCoordinate : i, vertical ? i : fixedCoordinate)) bits |= (byte)(1 << i);
        return bits;
    }

    private static bool Occupied(ulong cells, int x, int z) => (cells & (1UL << (z * 5 + x))) != 0;

    private static ImportedModelMesh BuildFloor(ImportedModelMaterial material)
    {
        var mesh = new MeshWriter();
        var s = WorldUnits.TileSize;
        mesh.Quad(new(0, FloorOffset, 0), new(s, FloorOffset, 0), new(s, FloorOffset, s), new(0, FloorOffset, s),
            Vector3.UnitY, new(0, 0), new(1, 0), new(1, 1), new(0, 1));
        var bottom = FloorOffset - FloorThickness;
        mesh.Quad(new(0, bottom, 0), new(0, bottom, s), new(s, bottom, s), new(s, bottom, 0),
            -Vector3.UnitY, new(0, 0), new(0, 1), new(1, 1), new(1, 0));
        return mesh.Build("maze floor", material);
    }

    private static void AddFloorSides(MeshWriter mesh, Tile tile,
        Dictionary<(ushort RideId, int X, int Z, byte Height), Tile> tiles, Vector3 position)
    {
        var x0 = position.X;
        var x1 = x0 + WorldUnits.TileSize;
        var z0 = position.Z;
        var z1 = z0 + WorldUnits.TileSize;
        var y1 = position.Y + FloorOffset;
        var y0 = y1 - FloorThickness;
        var v = FloorThickness / WorldUnits.TileSize;

        if (!tiles.ContainsKey((tile.RideId, tile.X, tile.Z - 1, tile.Height)))
            mesh.Quad(new(x0, y0, z0), new(x1, y0, z0), new(x1, y1, z0), new(x0, y1, z0), -Vector3.UnitZ,
                new(0, v), new(1, v), new(1, 0), new(0, 0));
        if (!tiles.ContainsKey((tile.RideId, tile.X, tile.Z + 1, tile.Height)))
            mesh.Quad(new(x1, y0, z1), new(x0, y0, z1), new(x0, y1, z1), new(x1, y1, z1), Vector3.UnitZ,
                new(1, v), new(0, v), new(0, 0), new(1, 0));
        if (!tiles.ContainsKey((tile.RideId, tile.X - 1, tile.Z, tile.Height)))
            mesh.Quad(new(x0, y0, z1), new(x0, y0, z0), new(x0, y1, z0), new(x0, y1, z1), -Vector3.UnitX,
                new(1, v), new(0, v), new(0, 0), new(1, 0));
        if (!tiles.ContainsKey((tile.RideId, tile.X + 1, tile.Z, tile.Height)))
            mesh.Quad(new(x1, y0, z0), new(x1, y0, z1), new(x1, y1, z1), new(x1, y1, z0), Vector3.UnitX,
                new(0, v), new(1, v), new(1, 0), new(0, 0));
    }

    private static ImportedModelMesh BuildWalls(ulong cells, byte west, byte east, byte north, byte south, ImportedModelMaterial material)
    {
        var mesh = new MeshWriter();
        var texture = material.BaseColorTexture!;
        var uPad = 0.5f / texture.Width;
        var vPad = 0.5f / texture.Height;
        float U(float x) => uPad + (1f - 2f * uPad) * x / 32f;
        var topLow = vPad;
        var topHigh = Split - vPad;
        var sideTop = Split + vPad;
        var sideBottom = 1f - vPad;
        var y0 = FloorOffset;
        var y1 = FloorOffset + WallHeight;
        for (var z = 0; z < 5; z++) for (var x = 0; x < 5; x++) {
            if (!Occupied(cells, x, z)) continue;
            var xa = Coordinates[x]; var xb = Coordinates[x + 1];
            var za = Coordinates[z]; var zb = Coordinates[z + 1];
            var x0 = xa * WorldUnits.NativeUnit; var x1 = xb * WorldUnits.NativeUnit;
            var z0 = za * WorldUnits.NativeUnit; var z1 = zb * WorldUnits.NativeUnit;
            var alongX = xb - xa >= zb - za;
            mesh.Quad(new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z1), new(x0, y1, z1), Vector3.UnitY,
                alongX ? new(U(xa), topLow) : new(U(za), topLow),
                alongX ? new(U(xb), topLow) : new(U(za), topHigh),
                alongX ? new(U(xb), topHigh) : new(U(zb), topHigh),
                alongX ? new(U(xa), topHigh) : new(U(zb), topLow));
            if (!(z > 0 ? Occupied(cells, x, z - 1) : (north & (1 << x)) != 0))
                mesh.Quad(new(x0,y0,z0), new(x1,y0,z0), new(x1,y1,z0), new(x0,y1,z0), -Vector3.UnitZ,
                    new(U(xa),sideBottom), new(U(xb),sideBottom), new(U(xb),sideTop), new(U(xa),sideTop));
            if (!(z < 4 ? Occupied(cells, x, z + 1) : (south & (1 << x)) != 0))
                mesh.Quad(new(x1,y0,z1), new(x0,y0,z1), new(x0,y1,z1), new(x1,y1,z1), Vector3.UnitZ,
                    new(U(xb),sideBottom), new(U(xa),sideBottom), new(U(xa),sideTop), new(U(xb),sideTop));
            if (!(x > 0 ? Occupied(cells, x - 1, z) : (west & (1 << z)) != 0))
                mesh.Quad(new(x0,y0,z1), new(x0,y0,z0), new(x0,y1,z0), new(x0,y1,z1), -Vector3.UnitX,
                    new(U(zb),sideBottom), new(U(za),sideBottom), new(U(za),sideTop), new(U(zb),sideTop));
            if (!(x < 4 ? Occupied(cells, x + 1, z) : (east & (1 << z)) != 0))
                mesh.Quad(new(x1,y0,z0), new(x1,y0,z1), new(x1,y1,z1), new(x1,y1,z0), Vector3.UnitX,
                    new(U(za),sideBottom), new(U(zb),sideBottom), new(U(zb),sideTop), new(U(za),sideTop));
        }
        return mesh.Build("maze walls", material);
    }

    private sealed class MeshWriter
    {
        private readonly List<ImportedModelVertex> vertices = [];
        private readonly List<uint> indices = [];

        public void Append(ImportedModelMesh mesh, Vector3 offset)
        {
            var first = (uint)vertices.Count;
            foreach (var source in mesh.Vertices) {
                var vertex = source;
                vertex.Position += offset;
                vertices.Add(vertex);
            }
            foreach (var index in mesh.Indices)
                indices.Add(first + index);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            var first = (uint)vertices.Count;
            vertices.Add(new(a, normal, ua)); vertices.Add(new(b, normal, ub));
            vertices.Add(new(c, normal, uc)); vertices.Add(new(d, normal, ud));
            indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }
        public ImportedModelMesh Build(string name, ImportedModelMaterial material) => new(name, vertices.ToArray(), indices.ToArray(), material);
    }

    private readonly record struct Tile(ushort RideId, int X, int Z, byte Height, byte Style, ulong Cells);
}
