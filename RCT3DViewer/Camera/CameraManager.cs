using Silk.NET.Input;
using System.Numerics;

namespace RCT3D.Camera;

internal sealed class CameraManager
{
    public const float NearPlane = 0.1f;
    public const float FarPlane = 1000.0f;
    internal const float MouseSensitivity = 0.1f;

    private readonly CameraOrientation orientation = new();
    private readonly OrbitalCameraController orbital;
    private readonly FreeCameraController free;
    private readonly PeepCameraController peep;

    private Vector2 lastMousePosition;
    private bool firstMouse = true;

    public PeepCameraController Peep => peep;
    public Vector3 Position { get; set; } = new(192.0f, 120.0f, -120.0f);
    public Vector3 Front { get; internal set; } = Vector3.Normalize(new Vector3(0.0f, -0.5f, MathF.Sqrt(3.0f) * 0.5f));
    public Vector3 Up { get; internal set; } = Vector3.UnitY;
    public float FieldOfViewDegrees { get; set; } = 45.0f;
    public CameraMode Mode { get; private set; } = CameraMode.Orbital;
    public Vector3 OrbitTarget => orbital.Target;
    public Vector3 HorizontalForward => orientation.HorizontalForward;
    public Vector3 HorizontalRight => Vector3.Normalize(Vector3.Cross(Up, HorizontalForward));


    public CameraManager()
    {
        var firstPersonSpeed = new FirstPersonSpeed();
        orbital = new OrbitalCameraController(this, orientation);
        free = new FreeCameraController(this, orientation, firstPersonSpeed);
        peep = new PeepCameraController(this, orientation, firstPersonSpeed);
    }
    
    public void InitializeOrbit(Vector3 target, float distance)
    {
        Mode = CameraMode.Orbital;
        orbital.Initialize(target, distance);
        ResetMouseTracking();
    }

    public void SetMode(CameraMode mode)
    {
        if (Mode == mode) return;
        Mode = mode;

        if (mode == CameraMode.Orbital) orbital.Enter();

        ResetMouseTracking();
    }

    public void FocusOrbit(Vector3 target, float distance)
    {
        SetMode(CameraMode.Orbital);
        orbital.Focus(target, distance);
    }

    public Matrix4x4 GetViewMatrix()
    {
        var view = Matrix4x4.CreateLookAt(Position, Position + Vector3.Normalize(Front), Up);
        return view * Matrix4x4.CreateScale(-1.0f, 1.0f, 1.0f);
    }

    public Matrix4x4 GetProjectionMatrix(float aspectRatio)
    {
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(FieldOfViewDegrees * MathF.PI / 180.0f, aspectRatio, NearPlane, FarPlane);
        projection.M22 *= -1.0f;
        return projection;
    }

    public void HandleMouse(Vector2 position, bool rotate)
    {
        if (firstMouse) {
            lastMousePosition = position;
            firstMouse = false;
            return;
        }

        var delta = position - lastMousePosition;
        lastMousePosition = position;

        switch (Mode) {
            case CameraMode.Orbital:
                orbital.HandleMouse(delta, rotate);
                break;
            case CameraMode.FreeFly:
                free.HandleMouse(delta);
                break;
            case CameraMode.Peep:
                peep.HandleMouse(delta);
                break;
        }
    }

    public void HandleKeyboard(IKeyboard keyboard, float deltaTime)
    {
        if (Mode == CameraMode.FreeFly)
            free.HandleKeyboard(keyboard, deltaTime);
    }

    public void HandleScroll(float scrollDelta)
    {
        if (scrollDelta == 0.0f) return;

        switch (Mode) {
            case CameraMode.Orbital: orbital.HandleScroll(scrollDelta); break;
            case CameraMode.FreeFly: free.HandleScroll(scrollDelta); break;
            case CameraMode.Peep: peep.HandleScroll(scrollDelta); break;
        }
    }

    public void ResetMouseTracking() => firstMouse = true;
}

internal enum CameraMode
{
    Orbital,
    FreeFly,
    Peep
}
