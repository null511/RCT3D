using System.Numerics;
using System.Text.Json;
using StbImageSharp;

namespace RCT3D.Render.UI;

internal sealed class UiSpriteAtlas
{
    private const int CellSize = 64;
    private const int Columns = 4;
    private static readonly string[] Required = ["pause", "pause-pressed", "file", "file-pressed", "view", "view-pressed", "next", "sunny", "partly-cloudy", "cloudy", "rain", "heavy-rain", "thunder", "snow", "heavy-snow", "blizzard", "rating-low", "rating-high"];
    private readonly Dictionary<string, Sprite> sprites;

    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RCT3DViewer", "ui-sprites");
    public IntPtr TextureId { get; set; }
    public byte[] Pixels { get; }
    public int Width { get; }
    public int Height { get; }

    private UiSpriteAtlas(ImageResult image, Dictionary<string, Sprite> sprites)
    {
        Pixels = image.Data;
        Width = image.Width;
        Height = image.Height;
        this.sprites = sprites;
    }

    public static UiSpriteAtlas Load()
    {
        var imagePath = Path.Combine(DirectoryPath, "ui-sprites.png");
        var metadataPath = Path.Combine(DirectoryPath, "ui-sprites.json");
        using var stream = File.OpenRead(imagePath);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        var expectedHeight = ((Required.Length + Columns - 1) / Columns) * CellSize;
        if (image.Width != Columns * CellSize || image.Height != expectedHeight)
            throw new InvalidDataException($"UI sprite atlas must be {Columns * CellSize} by {expectedHeight} pixels.");
        using var document = JsonDocument.Parse(File.ReadAllText(metadataPath));
        if (document.RootElement.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("Unsupported UI sprite atlas version.");
        var data = document.RootElement.GetProperty("sprites");
        var sprites = new Dictionary<string, Sprite>();
        foreach (var name in Required) {
            var item = data.GetProperty(name);
            var x = item.GetProperty("x").GetInt32();
            var y = item.GetProperty("y").GetInt32();
            var width = item.GetProperty("width").GetInt32();
            var height = item.GetProperty("height").GetInt32();
            var offsetX = item.GetProperty("offsetX").GetInt32();
            var offsetY = item.GetProperty("offsetY").GetInt32();
            if (x < 0 || y < 0 || width <= 0 || height <= 0 || width > 64 || height > 64
                || x > image.Width - width || y > image.Height - height || Math.Abs((long)offsetX) > 64 || Math.Abs((long)offsetY) > 64)
                throw new InvalidDataException($"Invalid UI sprite bounds for {name}.");
            sprites.Add(name, new Sprite(new Vector2(width, height), new Vector2(offsetX, offsetY),
                new Vector2((float)x / image.Width, (float)y / image.Height),
                new Vector2((float)(x + width) / image.Width, (float)(y + height) / image.Height)));
        }
        return new UiSpriteAtlas(image, sprites);
    }

    public Sprite this[string name] => sprites[name];
    public readonly record struct Sprite(Vector2 Size, Vector2 Offset, Vector2 UvMin, Vector2 UvMax);
}
