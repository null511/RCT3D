namespace RCT3D.ShaderDefinitions;

[Flags]
public enum ShaderFeatures
{
    None = 0,
    PointLights = 1,
}

public sealed record ShaderFeature(ShaderFeatures Flag, string Define, string Name);

public sealed record ShaderStage(string Name, string Stage, string EntryPoint, IReadOnlyList<ShaderFeatures>? SupportedVariants = null)
{
    public string SourcePath => Name.Replace('/', Path.DirectorySeparatorChar) + ".slang";
    public IReadOnlyList<ShaderFeatures> Variants => SupportedVariants ?? [ShaderFeatures.None];
    public ShaderFeatures Features => Variants.Aggregate(ShaderFeatures.None, (all, value) => all | value);
    public string OutputPath(ShaderFeatures features)
    {
        if (!Variants.Contains(features)) throw new ArgumentOutOfRangeException(nameof(features), $"Unsupported shader variant for {Name}.{Stage}.");
        var disabled = ShaderCatalog.Features.Where(feature => (Features & feature.Flag) != 0 && (features & feature.Flag) == 0)
            .Select(feature => feature.Name);
        var suffix = string.Join("-", disabled);
        return Name.Replace('/', Path.DirectorySeparatorChar) + (suffix.Length == 0 ? "" : ".no-" + suffix) + "." + Stage + ".spv";
    }
}

public static class ShaderCatalog
{
    public static IReadOnlyList<ShaderFeature> Features { get; } = [new(ShaderFeatures.PointLights, "POINT_LIGHTS", "point-lights")];
    private static readonly ShaderFeatures[] PointLightVariants = [ShaderFeatures.None, ShaderFeatures.PointLights];
    private static readonly string[] Graphics = [
        "imgui", "object/model", "object/path", "object/pathStructure", "object/peep",
        "object/scenery_translucent", "object/terrain", "object/track", "object/vegetation",
        "object/vehicle", "object/vehiclePathDebug", "object/water", "post/final",
        "shadow/mesh", "shadow/model", "shadow/path", "shadow/pathStructure", "shadow/peep",
        "shadow/vegetation", "weather/rain", "weather/snow"
    ];
    private static readonly string[] Compute = [
        "post/bloom_composite", "post/bloom_down", "post/bloom_up", "post/composite", "post/debug",
        "post/rain_blur", "post/ssao_denoise", "post/ssao_depth", "post/ssao_evaluate", "post/ssao_reduce",
        "post/taa_resolve", "post/taa_sharpen", "post/tonemap", "post/volumetric", "pre/sky_irradiance",
        "pre/sky_multiscatter", "pre/sky_transmit", "pre/sky_view"
    ];
    public static IReadOnlyList<ShaderStage> Stages { get; } = BuildStages();

    private static ShaderStage[] BuildStages() => [
        .. Graphics.SelectMany(name => new[] {
            new ShaderStage(name, "vert", "vertexMain"),
            new ShaderStage(name, "frag", "fragmentMain", name is "object/water" or "object/scenery_translucent" ? PointLightVariants : null)
        }),
        .. Compute.Select(name => new ShaderStage(name, "comp", "main", name == "post/composite" ? PointLightVariants : null))
    ];

    public static ShaderStage Get(string name, string stage) => Stages.SingleOrDefault(item => item.Name == name.Replace('\\', '/') && item.Stage == stage)
        ?? throw new InvalidOperationException($"Unknown shader stage '{name}.{stage}'.");
}
