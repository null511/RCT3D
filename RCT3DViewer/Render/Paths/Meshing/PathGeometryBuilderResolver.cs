using RCT3D.Render.Paths.Builders;
using RCT3D.Render.Terrain;

namespace RCT3D.Render.Paths.Meshing;

internal static class PathGeometryBuilderResolver
{
    private static readonly uint ConcreteHash = TerrainMaterialLibrary.HashObjectId("rct2.footpath_railings.concrete");
    private static readonly uint ConcreteGreenHash = TerrainMaterialLibrary.HashObjectId("rct2.footpath_railings.concrete_green");
    private static readonly uint SpaceHash = TerrainMaterialLibrary.HashObjectId("rct2.footpath_railings.space");
    private static readonly uint BambooBlackHash = TerrainMaterialLibrary.HashObjectId(BlackBambooPathGeometryBuilder.ObjectId);
    private static readonly uint BambooBrownHash = TerrainMaterialLibrary.HashObjectId(BrownBambooPathGeometryBuilder.ObjectId);
    private static readonly uint LegacyBambooBlackHash = TerrainMaterialLibrary.HashObjectId("rct2.railings.bambooblack");
    private static readonly uint LegacyBambooBrownHash = TerrainMaterialLibrary.HashObjectId("rct2.railings.bamboobrown");


    public static PathTypeGeometryBuilder Resolve(PathMaterialLibrary materials, uint railingsIdHash)
    {
        railingsIdHash = materials.ResolveRailingId(railingsIdHash);

        if (railingsIdHash == ConcreteHash || railingsIdHash == ConcreteGreenHash)
            return new ConcretePathGeometryBuilder(materials);

        if (railingsIdHash == BambooBlackHash || railingsIdHash == LegacyBambooBlackHash)
            return new BlackBambooPathGeometryBuilder(materials);

        if (railingsIdHash == BambooBrownHash || railingsIdHash == LegacyBambooBrownHash)
            return new BrownBambooPathGeometryBuilder(materials);

        if (railingsIdHash == SpaceHash)
            return new SpacePathGeometryBuilder(materials);

        return new WoodenPathGeometryBuilder(materials);
    }
}
