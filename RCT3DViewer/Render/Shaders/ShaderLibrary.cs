using System.Buffers.Binary;
using Serilog;
using ShaderDefinitions.Internal;

namespace RCT3D.Render.Shaders;

internal sealed class ShaderLibrary
{
    private readonly Dictionary<string, byte[]> shaders;

    public ShaderLibrary(string directory)
    {
        var root = Path.GetFullPath(directory);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        shaders = new Dictionary<string, byte[]>(comparer);
        var rootPrefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;

        foreach (var path in File.ReadLines(Path.Combine(root, "manifest.txt"))) {
            var fullPath = Path.GetFullPath(Path.Combine(root, path));
            if (!fullPath.StartsWith(rootPrefix, comparison) || !fullPath.EndsWith(".spv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Invalid shader manifest entry: {path}");

            var bytes = File.ReadAllBytes(fullPath);
            if (bytes.Length < 20 || bytes.Length % sizeof(uint) != 0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0x07230203)
                throw new InvalidDataException($"Invalid SPIR-V shader: {fullPath}");

            shaders.Add(fullPath, bytes);
            Log.Information("Loaded SPIR-V shader: {ShaderPath}", fullPath);
        }

        if (shaders.Count == 0)
            throw new InvalidDataException($"No SPIR-V shaders found in {root}.");
        foreach (var stage in ShaderCatalog.Stages)
        foreach (var variant in stage.Variants) {
            var path = Path.GetFullPath(Path.Combine(root, stage.OutputPath(variant)));
            if (!shaders.ContainsKey(path))
                throw new InvalidDataException($"Required shader variant missing from manifest: {path}");
        }
    }

    public byte[] Get(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return shaders.TryGetValue(fullPath, out var shader)
            ? shader
            : throw new FileNotFoundException($"Shader binary was not loaded at startup: {fullPath}", fullPath);
    }
}
