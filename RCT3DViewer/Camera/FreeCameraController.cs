using Silk.NET.Input;
using System.Numerics;

namespace RCT3D.Camera;

internal sealed class FreeCameraController(CameraManager camera, CameraOrientation orientation, FirstPersonSpeed speed)
{
    public void HandleMouse(Vector2 delta) => orientation.HandleLook(camera, delta, clampYaw: false);

    public void HandleKeyboard(IKeyboard keyboard, float deltaTime)
    {
        var moveVelocity = speed.Value * deltaTime;
        var right = Vector3.Normalize(Vector3.Cross(camera.Up, camera.Front));

        if (keyboard.IsKeyPressed(Key.ShiftLeft)) moveVelocity *= 3.0f;
        if (keyboard.IsKeyPressed(Key.W)) camera.Position += camera.Front * moveVelocity;
        if (keyboard.IsKeyPressed(Key.S)) camera.Position -= camera.Front * moveVelocity;
        if (keyboard.IsKeyPressed(Key.A)) camera.Position -= right * moveVelocity;
        if (keyboard.IsKeyPressed(Key.D)) camera.Position += right * moveVelocity;
        if (keyboard.IsKeyPressed(Key.Space)) camera.Position += camera.Up * moveVelocity;
        if (keyboard.IsKeyPressed(Key.ControlLeft)) camera.Position -= camera.Up * moveVelocity;
    }

    public void HandleScroll(float scrollDelta) => speed.HandleScroll(scrollDelta);
}
