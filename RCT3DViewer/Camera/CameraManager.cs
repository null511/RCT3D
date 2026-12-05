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

    public CameraViewState CaptureView() => new(Mode, Position, orientation.Yaw, orientation.Pitch,
        orientation.BaseRotation, orbital.Target, orbital.Distance);

    public static void ValidateView(CameraViewState state)
    {
        static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
        if (!Enum.IsDefined(state.Mode) || !Finite(state.Position) || !float.IsFinite(state.Yaw) || !float.IsFinite(state.Pitch)
            || !float.IsFinite(state.Yaw * MathF.PI / 180.0f) || state.Pitch < -89.0f || state.Pitch > 89.0f)
            throw new InvalidDataException("The saved camera position or rotation is invalid.");

        var rotation = state.BaseRotation;
        var x = new Vector3(rotation.M11, rotation.M12, rotation.M13);
        var y = new Vector3(rotation.M21, rotation.M22, rotation.M23);
        var z = new Vector3(rotation.M31, rotation.M32, rotation.M33);
        if (!Finite(x) || !Finite(y) || !Finite(z)
            || MathF.Abs(x.LengthSquared() - 1) > 0.01f || MathF.Abs(y.LengthSquared() - 1) > 0.01f || MathF.Abs(z.LengthSquared() - 1) > 0.01f
            || MathF.Abs(Vector3.Dot(x, y)) > 0.01f || MathF.Abs(Vector3.Dot(x, z)) > 0.01f || MathF.Abs(Vector3.Dot(y, z)) > 0.01f
            || Vector3.Dot(Vector3.Cross(x, y), z) < 0.99f)
            throw new InvalidDataException("The saved camera base rotation is invalid.");

        if (state.Mode == CameraMode.Orbital) {
            if (!Finite(state.OrbitTarget) || !OrbitalCameraController.IsValidDistance(state.OrbitDistance)
                || !OrbitalCameraController.IsValidPitch(state.Pitch) || rotation != Matrix4x4.Identity)
                throw new InvalidDataException("The saved orbital camera state is invalid.");
            var yaw = state.Yaw * MathF.PI / 180.0f;
            var pitch = state.Pitch * MathF.PI / 180.0f;
            var front = new Vector3(MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Sin(yaw) * MathF.Cos(pitch));
            var expectedPosition = state.OrbitTarget - front * state.OrbitDistance;
            if (!Finite(expectedPosition) || Vector3.DistanceSquared(state.Position, expectedPosition) > 0.0001f)
                throw new InvalidDataException("The saved orbital position does not match its target and distance.");
        }
    }

    public void RestoreView(CameraViewState state)
    {
        ValidateView(state);
        Mode = state.Mode == CameraMode.Peep ? CameraMode.FreeFly : state.Mode;
        orientation.Yaw = state.Yaw;
        orientation.Pitch = state.Pitch;
        orientation.BaseRotation = state.BaseRotation;
        orientation.Update(this);
        Position = state.Position;
        if (Mode == CameraMode.Orbital)
            orbital.Restore(state.OrbitTarget, state.OrbitDistance);
        ResetMouseTracking();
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

internal readonly record struct CameraViewState(
    CameraMode Mode, Vector3 Position, float Yaw, float Pitch, Matrix4x4 BaseRotation,
    Vector3 OrbitTarget, float OrbitDistance);

internal enum CameraMode
{
    Orbital,
    FreeFly,
    Peep
}
