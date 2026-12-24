using StbImageSharp;

namespace RCT3D.Render;

internal static class ExternalMaterialTextures
{
    public static ImportedModelTexture Load(string path)
    {
        using var stream = File.OpenRead(path);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);

        if (image.Width <= 0 || image.Height <= 0 || image.Data.Length != checked(image.Width * image.Height * 4))
            throw new InvalidDataException($"Texture '{path}' has invalid image data.");

        return new ImportedModelTexture(image.Width, image.Height, image.Data, path);
    }

    public static ImportedModelTexture CreateSolid(int width, int height, byte[] color)
    {
        var pixels = new byte[checked(width * height * 4)];

        for (var offset = 0; offset < pixels.Length; offset += 4)
            color.CopyTo(pixels, offset);

        return new ImportedModelTexture(width, height, pixels);
    }

    public static (ImportedModelTexture Normal, ImportedModelTexture Specular) LoadPacked(string basePath, int width, int height)
    {
        return (LoadCompanion("n", [128, 128, 255, 255]), LoadCompanion("s", [255, 0, 0, 0]));

        ImportedModelTexture LoadCompanion(string suffix, byte[] fallback)
        {
            var path = Path.Combine(Path.GetDirectoryName(basePath)!, $"{Path.GetFileNameWithoutExtension(basePath)}_{suffix}{Path.GetExtension(basePath)}");
            if (!File.Exists(path)) return CreateSolid(width, height, fallback);

            var texture = Load(path);

            if (texture.Width != width || texture.Height != height)
                throw new InvalidDataException($"Texture '{path}' has dimensions {texture.Width}x{texture.Height}; expected {width}x{height} to match '{basePath}'.");
            
            return texture;
        }
    }

    public static (ImportedModelTexture Color, ImportedModelTexture Mask, ImportedModelTexture Normal, ImportedModelTexture Specular) LoadUnpacked(string directory, string prefix = "")
    {
        var textures = new ImportedModelTexture?[names.Length];

        ImportedModelTexture? reference = null;
        for (var i = 0; i < names.Length; i++) {
            var path = Path.Combine(directory, prefix + names[i] + ".png");
            if (!File.Exists(path)) continue;

            var texture = Load(path);

            if (reference is not null && (texture.Width != reference.Width || texture.Height != reference.Height))
                throw new InvalidDataException($"Texture '{path}' has dimensions {texture.Width}x{texture.Height}; expected {reference.Width}x{reference.Height} to match '{reference.SourceIdentity}'.");
            
            reference ??= texture;
            textures[i] = texture;
        }

        var width = reference?.Width ?? 1;
        var height = reference?.Height ?? 1;

        var color = textures[0] ?? CreateSolid(width, height, [255, 255, 255, 255]);
        var mask = textures[1] ?? CreateSolid(width, height, [0, 0, 0, 255]);

        var normal = new byte[checked(width * height * 4)];
        var specular = new byte[normal.Length];

        for (var offset = 0; offset < normal.Length; offset += 4) {
            normal[offset] = textures[2]?.Pixels[offset] ?? 128;
            normal[offset + 1] = textures[2]?.Pixels[offset + 1] ?? 128;
            normal[offset + 2] = textures[3]?.Pixels[offset] ?? 255;
            normal[offset + 3] = textures[4]?.Pixels[offset] ?? 0;
            specular[offset] = textures[5]?.Pixels[offset] ?? 255;
            specular[offset + 1] = textures[6]?.Pixels[offset] ?? 0;
            specular[offset + 2] = textures[7]?.Pixels[offset] ?? 0;
            specular[offset + 3] = (byte)Math.Min((int)(textures[8]?.Pixels[offset] ?? 0), 254);
        }

        var normalTexture = new ImportedModelTexture(width, height, normal);
        var specularTexture = new ImportedModelTexture(width, height, specular);

        return (color, mask, normalTexture, specularTexture);
    }

    private static readonly string[] names = [
        "color",
        "mask",
        "normal",
        "occlusion",
        "height",
        "roughness",
        "metalness",
        "sss",
        "emission",
    ];
}
