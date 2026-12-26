namespace ShaderDefinitions.Internal;

public sealed record ShaderFeature(ShaderFeatures Flag, string ConstantName, string Name);

[Flags]
public enum ShaderFeatures
{
    None = 0,
    PointLights = 1,
    Shadows = 2,
    WeatherOcclusion = 4,
}
