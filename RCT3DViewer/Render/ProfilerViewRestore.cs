using RCT3D.Camera;
using System.Numerics;
using System.Text.Json;

namespace RCT3D.Render;

internal readonly record struct ProfilerRestoredView(
    CameraViewState Camera, string? ParkName, uint Width, uint Height, float FieldOfView);

internal static class ProfilerViewRestore
{
    public static ProfilerRestoredView Read(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));

        try {
            var root = document.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != 2)
                throw new InvalidDataException("This profile predates restorable camera views or has an unsupported schema. Export a new snapshot.");
            
            var context = root.GetProperty("context");
            var view = context.GetProperty("cameraView");
            var modeName = view.GetProperty("mode").GetString();
            if (!Enum.TryParse<CameraMode>(modeName, out var mode) || !Enum.IsDefined(mode))
                throw new InvalidDataException("The saved camera mode is invalid.");

            var rotationValues = view.GetProperty("baseRotation").EnumerateArray().Select(value => value.GetSingle()).ToArray();
            if (rotationValues.Length != 9)
                throw new InvalidDataException("The saved camera base rotation is invalid.");

            var rotation = new Matrix4x4(rotationValues[0], rotationValues[1], rotationValues[2], 0,
                rotationValues[3], rotationValues[4], rotationValues[5], 0,
                rotationValues[6], rotationValues[7], rotationValues[8], 0, 0, 0, 0, 1);

            var camera = new CameraViewState(mode, ReadVector(view.GetProperty("position")),
                view.GetProperty("yaw").GetSingle(), view.GetProperty("pitch").GetSingle(), rotation,
                ReadVector(view.GetProperty("orbitTarget")), view.GetProperty("orbitDistance").GetSingle());

            CameraManager.ValidateView(camera);
            var resolution = context.GetProperty("resolution");
            var width = resolution.GetProperty("width").GetUInt32();
            var height = resolution.GetProperty("height").GetUInt32();
            var fieldOfView = view.GetProperty("fieldOfViewDegrees").GetSingle();
            if (width == 0 || height == 0 || !float.IsFinite(fieldOfView) || fieldOfView <= 0 || fieldOfView >= 180)
                throw new InvalidDataException("The saved view resolution or field of view is invalid.");

            var parkElement = context.GetProperty("parkName");
            var park = parkElement.ValueKind == JsonValueKind.Null ? null : parkElement.GetString();
            return new ProfilerRestoredView(camera, park, width, height, fieldOfView);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or OverflowException) {
            throw new InvalidDataException("The profile does not contain a valid restorable camera view.", ex);
        }
    }

    private static Vector3 ReadVector(JsonElement value) => new(
        value.GetProperty("x").GetSingle(), value.GetProperty("y").GetSingle(), value.GetProperty("z").GetSingle());
}
