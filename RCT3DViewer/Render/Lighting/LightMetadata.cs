using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace RCT3D.Render.Lighting;

// Color is packed sRGB as 0x00RRGGBB.
internal sealed record LightMetadata(Vector3 Offset, uint Color, float Range)
{
    public static LightMetadata? Read(JsonElement root)
    {
        if (root.EnumerateObject().Count(property => property.NameEquals("light")) > 1)
            throw new InvalidDataException("The light property must not be repeated.");
        if (!root.TryGetProperty("light", out var light)) return null;
        if (light.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Light metadata must be an object.");
        return ReadEmitter(light, "offset");
    }

    public static LightMetadata[] ReadVehicleLights(JsonElement car)
    {
        if (car.EnumerateObject().Count(property => property.NameEquals("lights")) > 1)
            throw new InvalidDataException("The lights property must not be repeated.");
        if (!car.TryGetProperty("lights", out var lights)) return [];
        if (lights.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Car 'lights' must be an array.");
        return lights.EnumerateArray().Select(light => ReadEmitter(light, "position")).ToArray();
    }

    private static LightMetadata ReadEmitter(JsonElement light, string positionProperty)
    {
        if (light.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Light metadata must be an object.");
        var properties = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in light.EnumerateObject()) {
            if ((property.Name != positionProperty && property.Name is not ("color" or "range")) || !properties.Add(property.Name))
                throw new InvalidDataException($"Unknown or repeated light property '{property.Name}'.");
        }
        if (!light.TryGetProperty(positionProperty, out var offset)
            || offset.ValueKind != JsonValueKind.Array || offset.GetArrayLength() != 3
            || !light.TryGetProperty("color", out var color) || color.ValueKind != JsonValueKind.String
            || !light.TryGetProperty("range", out var range) || !range.TryGetSingle(out var radius))
            throw new InvalidDataException($"Light metadata requires {positionProperty}, color, and range.");

        var values = offset.EnumerateArray().Select(value => value.GetSingle()).ToArray();
        var hex = color.GetString();
        if (values.Any(value => !float.IsFinite(value)) || !float.IsFinite(radius) || radius <= 0
            || !float.IsFinite(radius * radius)
            || hex is null || hex.Length != 7 || hex[0] != '#'
            || !uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            throw new InvalidDataException("Light offset, #RRGGBB color, or positive range is invalid.");

        return new LightMetadata(new Vector3(values[0], values[1], values[2]), rgb, radius);
    }

    public static LightMetadata? Load(string directory) => LoadFile(Path.Combine(directory, "data.json"));

    public static LightMetadata? LoadFile(string path)
    {
        if (!File.Exists(path)) return null;
        try {
            using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The metadata root must be an object.");
            return Read(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or FormatException or IOException or UnauthorizedAccessException) {
            throw new InvalidDataException($"Invalid asset metadata '{path}': {ex.Message}", ex);
        }
    }
}

internal readonly record struct PointLight(Vector3 Position, uint Color, float Range);
