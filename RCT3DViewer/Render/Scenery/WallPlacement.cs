using System.Numerics;

namespace RCT3D.Render.Scenery;

internal static class WallPlacement
{
    private const float TileEdgeInset = 0.0625f;
    private const float TileCenter = WorldUnits.TileSize * 0.5f;
    private const float TileFarEdge = WorldUnits.TileSize - TileEdgeInset;


    public static WallTileEdge FromNativeDirection(byte direction) => direction switch {
        0 => WallTileEdge.West,
        1 => WallTileEdge.South,
        2 => WallTileEdge.East,
        3 => WallTileEdge.North,
        _ => throw new InvalidDataException($"Invalid native wall direction {direction}.")
    };

    public static (Vector3 Position, float Yaw) GetEdgePlacement(int tileX, int tileY, WallTileEdge edge) =>
        edge switch {
            WallTileEdge.North => (new Vector3(tileX * WorldUnits.TileSize + TileCenter, 0f, tileY * WorldUnits.TileSize + TileEdgeInset), 0.0f),
            WallTileEdge.East => (new Vector3(tileX * WorldUnits.TileSize + TileFarEdge, 0f, tileY * WorldUnits.TileSize + TileCenter), -MathF.PI * 0.5f),
            WallTileEdge.South => (new Vector3(tileX * WorldUnits.TileSize + TileCenter, 0f, tileY * WorldUnits.TileSize + TileFarEdge), 0.0f),
            WallTileEdge.West => (new Vector3(tileX * WorldUnits.TileSize + TileEdgeInset, 0f, tileY * WorldUnits.TileSize + TileCenter), -MathF.PI * 0.5f),
            _ => throw new ArgumentOutOfRangeException(nameof(edge))
        };

    public static Matrix4x4 CreateTransform(int tileX, int tileY, WallTileEdge edge, float worldY, bool reverseDiagonal)
    {
        var (position, yaw) = GetEdgePlacement(tileX, tileY, edge);

        if (reverseDiagonal) yaw += MathF.PI;

        position.Y = worldY;

        return Matrix4x4.CreateRotationY(yaw) *
               Matrix4x4.CreateTranslation(position);
    }
}

internal enum WallTileEdge
{
    North,
    East,
    South,
    West
}
