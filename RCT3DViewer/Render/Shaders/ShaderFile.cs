using ShaderDefinitions.Internal;

namespace RCT3D.Render.Shaders;

internal class ShaderFile
{
    public static string Get(string shaderName, string extension)
    {
        var stage = ShaderCatalog.Get(shaderName, extension);
        return Path.Combine(AppContext.BaseDirectory, "Shaders", stage.OutputPath(stage.Features));
    }

    public static string GetVariant(string shaderName, string stage, ShaderFeatures features) =>
        Path.Combine(AppContext.BaseDirectory, "Shaders", ShaderCatalog.Get(shaderName, stage).OutputPath(features));
}
