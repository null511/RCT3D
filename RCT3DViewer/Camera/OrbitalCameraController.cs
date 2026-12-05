using System.Numerics;

namespace RCT3D.Camera;

internal sealed class OrbitalCameraController(CameraManager camera, CameraOrientation orientation)
{
    private const float DefaultPitch = -26.57f;
    private const float MinimumPitch = -89.0f;
    private const float MaximumPitch = -1.0f;
    private const float MinimumDistance = 4.0f;
    private const float MaximumDistance = 400.0f;
    private const float PanScale = 0.0025f;
    private const float ScrollFactor = 1.1f;

    private float distance = 100.0f;

    public Vector3 Target { get; private set; }
    public float Distance => distance;

    public static bool IsValidDistance(float value) => float.IsFinite(value) && value >= MinimumDistance && value <= MaximumDistance;
    public static bool IsValidPitch(float value) => value >= MinimumPitch && value <= MaximumPitch;

    public void Restore(Vector3 target, float restoredDistance)
    {
        Target = target;
        distance = restoredDistance;
    }

    public void Initialize(Vector3 target, float initialDistance)
    {
        Target = target;
        distance = Math.Clamp(initialDistance, MinimumDistance, MaximumDistance);

        orientation.BaseRotation = Matrix4x4.Identity;
        orientation.Pitch = DefaultPitch;
        orientation.Yaw = 45.0f;

        Update();
    }

    public void Enter()
    {
        orientation.BaseRotation = Matrix4x4.Identity;
        orientation.Yaw = MathF.Atan2(camera.Front.Z, camera.Front.X) * 180.0f / MathF.PI;
        orientation.Pitch = Math.Clamp(MathF.Asin(Math.Clamp(camera.Front.Y, -1.0f, 1.0f)) * 180.0f / MathF.PI,
            MinimumPitch, MaximumPitch);
        orientation.Update(camera);

        distance = Math.Clamp((camera.Position.Y - Target.Y) / -camera.Front.Y, MinimumDistance, MaximumDistance);
        Target = camera.Position + camera.Front * distance;
    }

    public void Focus(Vector3 target, float newDistance)
    {
        Target = target;
        distance = Math.Clamp(newDistance, MinimumDistance, MaximumDistance);

        Update();
    }

    public void HandleMouse(Vector2 delta, bool rotate)
    {
        if (rotate) {
            orientation.Yaw = MathF.IEEERemainder(orientation.Yaw - delta.X * CameraManager.MouseSensitivity, 360.0f);
            orientation.Pitch = Math.Clamp(orientation.Pitch + delta.Y * CameraManager.MouseSensitivity, MinimumPitch, MaximumPitch);
        }
        else
            Target -= (-camera.HorizontalRight * delta.X + camera.HorizontalForward * delta.Y) * (distance * PanScale);

        Update();
    }

    public void HandleScroll(float scrollDelta)
    {
        distance = Math.Clamp(distance * MathF.Pow(ScrollFactor, -scrollDelta), MinimumDistance, MaximumDistance);

        Update();
    }

    private void Update()
    {
        orientation.Update(camera);

        camera.Position = Target - camera.Front * distance;
    }
}
