namespace RCT3D.Render.Paths.Meshing;

internal sealed class PathSurfaceCatalog
{
    private readonly Dictionary<uint, string> directories;

    private PathSurfaceCatalog(Dictionary<uint, string> directories)
    {
        this.directories = directories;
    }

    public static PathSurfaceCatalog Load(string assetRoot)
    {
        var pathDirectory = Path.Combine(assetRoot, "footpath_surface");
        var directories = new Dictionary<uint, string>();

        foreach (var directory in Directory.EnumerateDirectories(pathDirectory)) {
            var directoryName = Path.GetFileName(directory);
            var separator = directoryName.IndexOf('.');
            if (separator <= 0 || separator == directoryName.Length - 1)
                throw new InvalidDataException($"Path surface directory must be named <edition>.<object-name>: '{directoryName}'.");

            var objectId = $"{directoryName[..separator]}.footpath_surface.{directoryName[(separator + 1)..]}";
            var hash = MaterialLibraryBuilder.HashObjectId(objectId);

            if (!directories.TryAdd(hash, directory))
                throw new InvalidDataException($"Path surface object identifier hash collision: {objectId}");
        }

        return new PathSurfaceCatalog(directories);
    }

    public bool TryGetVariant(uint surfaceIdHash, int spriteIndex, out string texturePath)
    {
        if (spriteIndex is > 0 and <= 51 && directories.TryGetValue(surfaceIdHash, out var directory)) {
            var candidate = Path.Combine(directory, $"{spriteIndex:D2}.png");

            if (File.Exists(candidate)) {
                texturePath = candidate;
                return true;
            }
        }

        texturePath = string.Empty;
        return false;
    }
}
