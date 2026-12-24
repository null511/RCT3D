using RCT3D.Render.Rides.Vehicle;
using System.Numerics;

namespace RCT3D.Camera;

internal sealed class PeepCameraController(CameraManager camera, CameraOrientation orientation, FirstPersonSpeed speed)
{
    private bool rideCameraAttached;
    private bool rideCameraInitialized;
    private ushort rideCameraVehicleId;
    private ushort rideCameraRideId;
    private float rideLookAheadYaw;
    private float rideLookAheadPitch;
    private float savedRideYaw;
    private float savedRidePitch;
    private float savedRideLookAheadYaw;
    private float savedRideLookAheadPitch;


    public void HandleMouse(Vector2 delta) => orientation.HandleLook(camera, delta, clampYaw: rideCameraAttached);

    public void HandleScroll(float scrollDelta) => speed.HandleScroll(scrollDelta);

    public void SelectVehicle(ushort vehicleId, ushort rideId)
    {
        if (rideCameraInitialized && (rideCameraVehicleId != vehicleId || rideCameraRideId != rideId))
            ClearRideCamera();
    }

    public void UpdateVehicle(ushort vehicleId, ushort rideId, byte seatIndex, in VehiclePose pose, float lookAheadDistance, float nativeDistance)
    {
        var rotation = pose.Rotation;

        if (lookAheadDistance > 0.0f && pose.LookAheadDistanceNative == nativeDistance
            && pose.LookAheadOffset is { } offset
            && float.IsFinite(offset.LengthSquared()) && offset.LengthSquared() > 0.000001f) {
            var forward = Vector3.Normalize(offset);
            var up = Vector3.TransformNormal(Vector3.UnitY, rotation);
            var side = Vector3.Cross(up, forward);

            if (side.LengthSquared() < 0.000001f) {
                side = Vector3.TransformNormal(Vector3.UnitX, rotation);
                side -= forward * Vector3.Dot(side, forward);
            }

            if (float.IsFinite(side.LengthSquared()) && side.LengthSquared() > 0.000001f) {
                side = Vector3.Normalize(side);
                up = Vector3.Normalize(Vector3.Cross(forward, side));

                rotation = new Matrix4x4(
                    side.X, side.Y, side.Z, 0.0f,
                    up.X, up.Y, up.Z, 0.0f,
                    forward.X, forward.Y, forward.Z, 0.0f,
                    0.0f, 0.0f, 0.0f, 1.0f);

                rotation = Matrix4x4.CreateRotationY(pose.BodyYawRadians) * rotation;
            }
        }

        var firstAttachment = !rideCameraInitialized;

        if (!rideCameraAttached) {
            orientation.Yaw = rideCameraInitialized ? savedRideYaw : 90.0f;
            orientation.Pitch = rideCameraInitialized ? savedRidePitch : 0.0f;
            rideLookAheadYaw = rideCameraInitialized ? savedRideLookAheadYaw : 0.0f;
            rideLookAheadPitch = rideCameraInitialized ? savedRideLookAheadPitch : 0.0f;
            rideCameraInitialized = true;
            rideCameraVehicleId = vehicleId;
            rideCameraRideId = rideId;
        }

        var seat = seatIndex < pose.Definition.Seats.Length ? pose.Definition.Seats[seatIndex] : default;
        var seatLocalRotation = seat.RotationMatrix * pose.Definition.ModelRotation;
        var seatRotation = seat.RotationMatrix * pose.ModelRotation;
        var lookForward = Vector3.TransformNormal(Vector3.UnitZ, seatLocalRotation * rotation);
        var localForward = Vector3.TransformNormal(lookForward, Matrix4x4.Transpose(seatRotation));
        var lookAheadYaw = MathF.Atan2(localForward.X, localForward.Z) * 180.0f / MathF.PI;
        var lookAheadPitch = MathF.Asin(Math.Clamp(localForward.Y, -1.0f, 1.0f)) * 180.0f / MathF.PI;

        if (!firstAttachment) {
            var yawDelta = MathF.IEEERemainder(lookAheadYaw - rideLookAheadYaw, 360.0f);
            orientation.Yaw = Math.Clamp(orientation.Yaw - yawDelta, 0.0f, 180.0f);
            orientation.Pitch = Math.Clamp(orientation.Pitch + lookAheadPitch - rideLookAheadPitch, -89.0f, 89.0f);
            rideLookAheadYaw = lookAheadYaw;
            rideLookAheadPitch = lookAheadPitch;
        }

        orientation.BaseRotation = seatRotation;
        orientation.Update(camera);
        rideCameraAttached = true;
        camera.Position = pose.GetCameraPosition(seat.Position);
    }

    public void SuspendRideCamera()
    {
        if (!rideCameraAttached) return;

        savedRideYaw = orientation.Yaw;
        savedRidePitch = orientation.Pitch;
        savedRideLookAheadYaw = rideLookAheadYaw;
        savedRideLookAheadPitch = rideLookAheadPitch;

        ClearBaseRotation();
        rideCameraAttached = false;
    }

    public void ClearRideCamera()
    {
        if (rideCameraAttached)
            ClearBaseRotation();

        rideCameraAttached = false;
        rideCameraInitialized = false;
    }

    private void ClearBaseRotation()
    {
        var worldFront = camera.Front;
        orientation.BaseRotation = Matrix4x4.Identity;
        orientation.Yaw = MathF.Atan2(worldFront.Z, worldFront.X) * 180.0f / MathF.PI;
        orientation.Pitch = MathF.Asin(Math.Clamp(worldFront.Y, -1.0f, 1.0f)) * 180.0f / MathF.PI;
        orientation.Update(camera);
    }
}
