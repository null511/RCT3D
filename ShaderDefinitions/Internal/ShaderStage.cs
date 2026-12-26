namespace ShaderDefinitions.Internal;

public sealed record ShaderStage(string Name, string Stage, string EntryPoint, IReadOnlyList<ShaderFeatures>? SupportedVariants = null)
{
    public string SourcePath => Name.Replace('/', Path.DirectorySeparatorChar) + ".slang";
    public IReadOnlyList<ShaderFeatures> Variants => SupportedVariants ?? [ShaderFeatures.None];
    public ShaderFeatures Features => Variants.Aggregate(ShaderFeatures.None, (all, value) => all | value);

    public string OutputPath(ShaderFeatures features)
    {
        if (!Variants.Contains(features)) throw new ArgumentOutOfRangeException(nameof(features), $"Unsupported shader variant for {Name}.{Stage}.");
        
        var disabled = ShaderCatalog.Features
            .Where(feature => (Features & feature.Flag) != 0 && (features & feature.Flag) == 0)
            .Select(feature => feature.Name);

        var suffix = string.Join("-", disabled);
        return Name.Replace('/', Path.DirectorySeparatorChar) + (suffix.Length == 0 ? "" : ".no-" + suffix) + "." + Stage + ".spv";
    }
}
