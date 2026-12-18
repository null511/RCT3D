using RCT3D.Render.Rides.Supports.Builders;

namespace RCT3D.Render.Rides.Supports;

internal enum RideSupportStyle
{
    None,
    MetalBoxed,
    MetalFork,
    MetalTubes,
    MetalTubesInverted,
    WoodenTruss,
    MetalStick,
}

internal static class RideSupportMeshBuilders
{
    public static IRideSupportMeshBuilder? Resolve(RideSupportStyle style) => style switch {
        RideSupportStyle.MetalBoxed => new MetalBoxedSupportMeshBuilder(),
        RideSupportStyle.MetalFork => new MetalForkSupportMeshBuilder(),
        RideSupportStyle.MetalTubes => new MetalTubesSupportMeshBuilder(),
        RideSupportStyle.MetalTubesInverted => new MetalTubesInvertedSupportMeshBuilder(),
        RideSupportStyle.WoodenTruss => new WoodenTrussSupportMeshBuilder(),
        RideSupportStyle.MetalStick => new MetalStickSupportMeshBuilder(),
        RideSupportStyle.None => null,
        _ => throw new ArgumentOutOfRangeException(nameof(style), style, "Unknown ride support style."),
    };
}