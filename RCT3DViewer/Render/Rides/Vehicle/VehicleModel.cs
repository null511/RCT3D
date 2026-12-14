using Serilog;
using System.Numerics;

namespace RCT3D.Render.Rides.Vehicle;

internal sealed record VehicleModel(RideVehicleCarDefinition Definition, ImportedModelData Data, bool IsFallback)
{
    public static VehicleModel Load(RideVehicleCarDefinition definition)
    {
        if (definition.Model is { } reference) {
            string? path = null;
            try {
                var directory = definition.AssetDirectory
                    ?? throw new InvalidDataException("Vehicle model has no asset directory.");
                if (string.IsNullOrWhiteSpace(reference) || Path.IsPathRooted(reference))
                    throw new InvalidDataException("Vehicle model must specify a nonempty relative path.");

                directory = Path.GetFullPath(directory);
                path = Path.GetFullPath(Path.Combine(directory, reference));
                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (!path.StartsWith(directory + Path.DirectorySeparatorChar, comparison))
                    throw new InvalidDataException("Vehicle model path must remain inside its vehicle asset folder.");

                var extension = Path.GetExtension(path);
                if (!extension.Equals(".glb", StringComparison.OrdinalIgnoreCase)
                    && !extension.Equals(".gltf", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Vehicle models must use the .glb or .gltf format.");

                var data = new SharpGltfModelLoader().Load(path, new ModelImportSettings(Scale: definition.ModelScale));
                var prefix = Path.GetFileNameWithoutExtension(path) + "_";
                if (!File.Exists(Path.Combine(directory, prefix + "color.png")))
                    prefix = "";
                if (File.Exists(Path.Combine(directory, prefix + "color.png"))) {
                    var textures = ExternalMaterialTextures.LoadUnpacked(directory, prefix);
                    data = data with { Meshes = data.Meshes.Select(mesh => mesh with {
                        Material = mesh.Material with {
                            BaseColorFactor = Vector4.One,
                            EmissiveFactor = Vector3.Zero,
                            BaseColorTexture = textures.Color,
                            EmissiveTexture = null,
                            NormalTexture = textures.Normal,
                            OcclusionTexture = null,
                            MetallicRoughnessTexture = textures.Specular,
                            DisplacementTexture = null,
                            MetallicFactor = 0.0f,
                            RoughnessFactor = 1.0f,
                            NormalScale = 1.0f,
                            OcclusionStrength = 1.0f,
                            HasPackedPbrTextures = true,
                            RecolourMaskTexture = textures.Mask,
                            PreservePackedPbrAlpha = true
                        }
                    }).ToArray() };
                }
                return new VehicleModel(definition, data, false);
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException) {
                Log.Error(exception, "Failed to load vehicle model {Model} at {ModelPath}; using its fallback cube", reference, path);
            }
        }

        var mesh = VehicleCubeRenderer.CreateMesh(definition.Size);
        var halfSize = definition.Size * 0.5f;
        return new VehicleModel(definition, new ImportedModelData([mesh], -halfSize, halfSize), true);
    }
}