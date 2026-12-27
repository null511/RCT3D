namespace RCT3D.Configuration;

internal sealed record GraphicsOptionsSettings
{
    public bool TaaEnabled { get; init; } = false;
    public bool BloomEnabled { get; init; } = true;
    public bool VolumetricEnabled { get; init; } = true;
    public bool SsaoEnabled { get; init; } = true;
    public bool PointLightsEnabled { get; init; } = true;
    public bool WeatherOcclusionEnabled { get; init; } = true;
    public float BloomStrength { get; init; } = 2.0f;
    public bool PerformanceOverlay { get; init; } = false;
    public float FieldOfView { get; init; } = 45.0f;
    public float LookAheadDistance { get; init; } = 4.0f;
    public float Lod1Distance { get; init; } = 24.0f;
    public float Lod2Distance { get; init; } = 64.0f;
    public float Sharpening { get; init; } = 0.5f;
    public float MipBias { get; init; } = -1.0f;
    public float RidesRenderDistance { get; init; } = 100.0f;
    public float RideVehiclesRenderDistance { get; init; } = 120.0f;
    public float SupportsRenderDistance { get; init; } = 100.0f;
    public float SceneryRenderDistance { get; init; } = 100.0f;
    public float PeepsRenderDistance { get; init; } = 100.0f;
    public bool ShadowMappingEnabled { get; init; } = true;
    public uint ShadowResolution { get; init; } = 2048;
    public float ShadowRadius { get; init; } = 128.0f;


    public static GraphicsOptionsSettings Defaults { get; } = new();
}
