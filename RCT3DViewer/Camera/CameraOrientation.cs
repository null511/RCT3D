using System.Numerics;

namespace RCT3D.Camera;

internal sealed class CameraOrientation
{
    public float Yaw = 90.0f;
    public float Pitch = -30.0f;
    public Matrix4x4 BaseRotation = Matrix4x4.Identity;

    public Vector3 HorizontalForward => Vector3.Normalize(Vector3.TransformNormal(
        new Vector3(MathF.Cos(Yaw * MathF.PI / 180.0f), 0.0f, MathF.Sin(Yaw * MathF.PI / 180.0f)), BaseRotation));


    public void HandleLook(CameraManager camera, Vector2 delta, bool clampYaw)
    {
        Yaw -= delta.X * CameraManager.MouseSensitivity;
        if (clampYaw) Yaw = Math.Clamp(Yaw, 0.0f, 180.0f);

        Pitch = Math.Clamp(Pitch - delta.Y * CameraManager.MouseSensitivity, -89.0f, 89.0f);

        Update(camera);
    }

    public void Update(CameraManager camera)
    {
        var yawRadians = Yaw * MathF.PI / 180.0f;
        var pitchRadians = Pitch * MathF.PI / 180.0f;

        var direction = new Vector3(
            MathF.Cos(yawRadians) * MathF.Cos(pitchRadians),
            MathF.Sin(pitchRadians),
            MathF.Sin(yawRadians) * MathF.Cos(pitchRadians));

        camera.Front = Vector3.Normalize(Vector3.TransformNormal(direction, BaseRotation));
        camera.Up = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, BaseRotation));

        if (Vector3.Cross(camera.Front, camera.Up).LengthSquared() < 0.000001f)
            camera.Up = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, BaseRotation));
    }
}
