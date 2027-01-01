namespace ShaderDefinitions.Internal;

public static class ShaderCatalog
{
    public static IReadOnlyList<ShaderFeature> Features { get; } = [
        new(ShaderFeatures.PointLights, "PointLightsEnabled", "point-lights"),
        new(ShaderFeatures.Shadows, "ShadowsEnabled", "shadows"),
        new(ShaderFeatures.WeatherOcclusion, "WeatherOcclusionEnabled", "weather-occlusion"),
    ];

    private static ShaderFeatures[] Variants(ShaderFeatures supported)
    {
        var variants = new List<ShaderFeatures> { ShaderFeatures.None };
        foreach (var feature in Features) {
            if ((supported & feature.Flag) != 0)
                variants.AddRange(variants.Select(value => value | feature.Flag).ToArray());
        }
        return variants.ToArray();
    }

    private static readonly string[] Graphics = [
        "imgui", "object/model", "object/path", "object/pathStructure", "object/peep",
        "object/scenery_translucent", "object/terrain", "object/track", "object/vegetation",
        "object/vehicle", "object/vehiclePathDebug", "object/water", "object/workshopTrack", "post/final", "post/workshop_final",
        "shadow/mesh", "shadow/model", "shadow/path", "shadow/pathStructure", "shadow/peep",
        "shadow/vegetation", "weather/rain", "weather/snow"
    ];

    private static readonly string[] Compute = [
        "post/bloom_composite", "post/bloom_down", "post/bloom_up", "post/composite", "post/debug",
        "post/rain_blur", "post/ssao_denoise", "post/ssao_depth", "post/ssao_evaluate", "post/ssao_reduce",
        "post/taa_resolve", "post/taa_sharpen", "post/tonemap", "post/volumetric", "post/workshop_lighting", "pre/sky_irradiance",
        "pre/sky_multiscatter", "pre/sky_transmit", "pre/sky_view"
    ];

    public static IReadOnlyList<ShaderStage> Stages { get; } = BuildStages();

    private static ShaderStage[] BuildStages() => [
        .. Graphics.SelectMany(name => new[] {
            new ShaderStage(name, "vert", "vertexMain"),
            new ShaderStage(name, "frag", "fragmentMain", Variants(name switch {
                "object/water" => ShaderFeatures.PointLights,
                "object/scenery_translucent" => ShaderFeatures.PointLights | ShaderFeatures.Shadows,
                "weather/snow" => ShaderFeatures.PointLights | ShaderFeatures.Shadows | ShaderFeatures.WeatherOcclusion,
                "weather/rain" => ShaderFeatures.Shadows | ShaderFeatures.WeatherOcclusion,
                _ => ShaderFeatures.None
            }))
        }),
        .. Compute.Select(name => new ShaderStage(name, "comp", "main", Variants(name switch {
            "post/composite" => ShaderFeatures.PointLights | ShaderFeatures.Shadows | ShaderFeatures.WeatherOcclusion,
            "post/volumetric" => ShaderFeatures.Shadows,
            _ => ShaderFeatures.None
        })))
    ];

    public static ShaderStage Get(string name, string stage) => Stages.SingleOrDefault(item => item.Name == name.Replace('\\', '/') && item.Stage == stage)
        ?? throw new InvalidOperationException($"Unknown shader stage '{name}.{stage}'.");
}
