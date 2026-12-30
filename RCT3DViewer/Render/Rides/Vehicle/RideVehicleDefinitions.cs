using RCT3D.Interop.Models;
using RCT3D.Render.Lighting;
using Serilog;
using System.Numerics;
using System.Text.Json;

namespace RCT3D.Render.Rides.Vehicle;

internal static class RideVehicleDefinitions
{
    private static readonly RideVehicleCarDefinition defaultDefinition = new() { LocalOffset = 0.37f };
    private static Dictionary<(uint ObjectIdHash, byte VehicleType), RideVehicleCarDefinition> definitions = new();

    private static readonly JsonDocumentOptions jsonOptions = new() {
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static void Initialize(string assetRoot) =>
        definitions = CreateDefinitions(Path.Combine(assetRoot, "vehicle"));

    public static RideVehicleCarDefinition Resolve(in RctVehicleData vehicle) =>
        definitions.GetValueOrDefault((vehicle.ObjectIdHash, vehicle.VehicleType), defaultDefinition);


    private static Dictionary<(uint ObjectIdHash, byte VehicleType), RideVehicleCarDefinition> CreateDefinitions(string directory)
    {
        var result = new Dictionary<(uint ObjectIdHash, byte VehicleType), RideVehicleCarDefinition>();
        var objectHashes = new Dictionary<uint, (string Identifier, string File)>();

        foreach (var vehicleDirectory in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal)) {
            var file = Path.Combine(vehicleDirectory, "data.json");
            if (!File.Exists(file)) continue;

            try {
                using var document = JsonDocument.Parse(File.ReadAllText(file), jsonOptions);
                IEnumerable<string?> identifiers;

                if (document.RootElement.TryGetProperty("matches", out var matches)) {
                    if (matches.ValueKind != JsonValueKind.Array || matches.GetArrayLength() == 0)
                        throw new InvalidDataException("'matches' must contain at least one modern ride object ID.");

                    identifiers = matches.EnumerateArray().Select(match => match.GetString()).ToArray();
                }
                else {
                    var name = Path.GetFileName(vehicleDirectory);
                    var parts = name.Split('.');

                    if (parts.Length < 2 || parts[1] == "ride"
                        || parts.Any(string.IsNullOrWhiteSpace) || parts.Any(part => part.Any(char.IsWhiteSpace)))
                        throw new InvalidDataException("Vehicle folder must use shorthand <edition>.<object-name> when 'matches' is absent.");
                    
                    identifiers = [$"{parts[0]}.ride.{string.Join('.', parts.Skip(1))}"];
                }

                var carsElement = document.RootElement.GetProperty("cars");
                if (carsElement.ValueKind != JsonValueKind.Array || carsElement.GetArrayLength() is 0 or > 256)
                    throw new InvalidDataException("'cars' must contain between 1 and 256 car definitions.");

                var cars = carsElement.EnumerateArray().Select(car => ReadCar(car, vehicleDirectory)).ToArray();
                foreach (var identifier in identifiers) {
                    var parts = identifier?.Split('.');
                    var rideIndex = parts is null ? -1 : Array.IndexOf(parts, "ride");
                    if (parts is null || rideIndex < 1 || rideIndex == parts.Length - 1
                        || parts.Any(string.IsNullOrWhiteSpace) || parts.Any(part => part.Any(char.IsWhiteSpace)))
                        throw new InvalidDataException("Each match must be a modern ride object ID: <namespace>.ride.<name>.");

                    var objectHash = MaterialLibraryBuilder.HashObjectId(identifier!);
                    if (objectHash == 0)
                        throw new InvalidDataException($"Vehicle object ID '{identifier}' hashes to the reserved zero value.");
                    
                    if (objectHashes.TryGetValue(objectHash, out var previous)) {
                        Log.Warning("Vehicle ID collision: {ObjectId} in {AssetFile} shares hash {ObjectHash:X8} with {PreviousObjectId} in {PreviousAssetFile}; retaining the first asset",
                            identifier, file, objectHash, previous.Identifier, previous.File);
                        continue;
                    }

                    objectHashes.Add(objectHash, (identifier!, file));
                    for (var index = 0; index < cars.Length; index++)
                        result.Add((objectHash, checked((byte)index)), cars[index]);
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException
                or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException) {
                throw new InvalidDataException($"Invalid vehicle definition '{file}': {exception.Message}", exception);
            }
        }

        if (result.Count == 0)
            throw new InvalidDataException($"No vehicle definitions found in '{directory}'.");

        return result;
    }

    private static RideVehicleCarDefinition ReadCar(JsonElement element, string vehicleDirectory)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Each car definition must be an object.");

        if (element.TryGetProperty("cameraOffsets", out _) || element.TryGetProperty("cameraOffset", out _))
            throw new InvalidDataException("Use 'seats' instead of 'cameraOffsets' or 'cameraOffset'.");

        var definition = new RideVehicleCarDefinition {
            AssetDirectory = vehicleDirectory,
            Lights = LightMetadata.ReadVehicleLights(element),
        };

        if (TryReadVector3(element, out var newSize)) {
            definition.Size = newSize;
        }

        if (element.TryGetProperty("modelScale", out var scaleElement)) {
            definition.ModelScale = scaleElement.GetSingle();

            if (!float.IsFinite(definition.ModelScale) || definition.ModelScale <= 0.0f)
                throw new InvalidDataException("Car 'modelScale' must be finite and greater than zero.");
        }

        if (element.TryGetProperty("rotation", out var rotationElement)) {
            if (rotationElement.ValueKind != JsonValueKind.Array || rotationElement.GetArrayLength() != 3)
                throw new InvalidDataException("Car 'rotation' must contain three numbers.");

            var rotation = new Vector3(rotationElement[0].GetSingle(), rotationElement[1].GetSingle(), rotationElement[2].GetSingle());
            if (!float.IsFinite(rotation.X) || !float.IsFinite(rotation.Y) || !float.IsFinite(rotation.Z))
                throw new InvalidDataException("Car 'rotation' must be finite.");

            const float radiansPerDegree = MathF.PI / 180.0f;
            definition.ModelRotation = Matrix4x4.CreateFromYawPitchRoll(
                rotation.Y * radiansPerDegree, rotation.X * radiansPerDegree, rotation.Z * radiansPerDegree);
        }

        if (element.TryGetProperty("seats", out var seatsElement)) {
            if (seatsElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("'seats' must be an array.");

            var seats = new List<RideVehicleSeat>();
            foreach (var seat in seatsElement.EnumerateArray()) {
                if (seat.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Each seat must be an object.");

                seats.Add(new RideVehicleSeat(ReadSeatVector(seat, "position"), ReadSeatVector(seat, "rotation")));
            }

            definition.Seats = seats.ToArray();
        }

        if (element.TryGetProperty("model", out var modelElement))
            definition.Model = modelElement.GetString();

        if (element.TryGetProperty("paintStyle", out var paintStyle))
            definition.PaintStyle = paintStyle.GetByte();

        definition.LocalOffset = ReadOffset("localOffset", definition.LocalOffset);
        definition.WorldOffset = ReadOffset("worldOffset", definition.WorldOffset);

        return definition;

        float ReadOffset(string name, float fallback) {
            var value = element.TryGetProperty(name, out var property) ? property.GetSingle() : fallback;
            if (float.IsFinite(value)) return value;

            throw new InvalidDataException($"Car '{name}' must be finite.");
        }
    }

    private static Vector3 ReadSeatVector(JsonElement seat, string name)
    {
        if (!seat.TryGetProperty(name, out var element)) return Vector3.Zero;

        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() != 3)
            throw new InvalidDataException($"Seat '{name}' must contain three numbers.");

        var value = new Vector3(element[0].GetSingle(), element[1].GetSingle(), element[2].GetSingle());
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
            throw new InvalidDataException($"Seat '{name}' must be finite.");

        return value;
    }

    private static bool TryReadVector3(JsonElement parentElement, out Vector3 value)
    {
        if (!parentElement.TryGetProperty("size", out var childElement)) {
            value = default;
            return false;
        }

        if (childElement.ValueKind != JsonValueKind.Array || childElement.GetArrayLength() != 3)
            throw new InvalidDataException("Element must contain three numbers.");

        value = new Vector3(childElement[0].GetSingle(), childElement[1].GetSingle(), childElement[2].GetSingle());

        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) || value.X <= 0 || value.Y <= 0 || value.Z <= 0)
            throw new InvalidDataException("Car size must be finite and greater than zero.");

        return true;
    }
}
