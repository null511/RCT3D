using System.Text.Json;

namespace RCT3D.Render.Scenery;

internal enum SceneryRenderLayer
{
    Solid,
    Cutout,
    Translucent
}

internal sealed record SceneryRenderMetadata(SceneryRenderLayer Layer)
{
    public static SceneryRenderMetadata Load(string assetDirectory)
    {
        var path = Path.Combine(assetDirectory, "data.json");
        if (!File.Exists(path)) return new(SceneryRenderLayer.Solid);

        try {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The metadata root must be a JSON object.");

            var layer = SceneryRenderLayer.Solid;
            var layerDefined = false;
            foreach (var property in document.RootElement.EnumerateObject()) {
                if (property.Name != "layer")
                    throw new InvalidDataException($"Unknown metadata property '{property.Name}'.");
                if (layerDefined)
                    throw new InvalidDataException("The 'layer' property must not be repeated.");
                if (property.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("The 'layer' property must be a string.");

                layer = property.Value.GetString() switch {
                    "solid" => SceneryRenderLayer.Solid,
                    "cutout" => SceneryRenderLayer.Cutout,
                    "translucent" => SceneryRenderLayer.Translucent,
                    var value => throw new InvalidDataException($"Unknown layer '{value}'; expected 'solid', 'cutout', or 'translucent'.")
                };
                layerDefined = true;
            }

            return new(layer);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException) {
            throw new InvalidDataException($"Invalid scenery metadata '{path}': {exception.Message}", exception);
        }
    }
}
