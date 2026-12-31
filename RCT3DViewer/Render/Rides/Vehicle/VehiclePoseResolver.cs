using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Simulation;
using System.Diagnostics;
using System.Numerics;

namespace RCT3D.Render.Rides.Vehicle;

internal readonly record struct VehiclePose(
    ushort RideId, Vector3 Position, Matrix4x4 Rotation, byte BodyPaletteIndex, byte TrimPaletteIndex,
    RideVehicleCarDefinition Definition, bool IsVisible)
{
    public byte TertiaryPaletteIndex { get; init; }
    public ushort EntityId { get; init; }
    public bool IsReversed { get; init; }
    public Vector3? LookAheadOffset { get; init; }
    public float LookAheadDistanceNative { get; init; }
    public float BodyYawRadians { get; init; }

    public Matrix4x4 ModelRotation => Definition.ModelRotation * Rotation;

    public Vector3 GetCameraPosition(Vector3 offset) => Position + Vector3.TransformNormal(offset, ModelRotation);
}

internal sealed class VehiclePoseResolver
{
    private readonly Dictionary<ushort, VehiclePose> poses = new();
    private readonly Dictionary<ushort, RctVehicleData> previousVehicles = new();

    private VehicleSnapshot? previousSnapshot;

    public HashSet<ushort> DinghyRideIds { get; set; } = [];

    public Dictionary<ushort, VehiclePose> ResolveFrame(
        VehicleSnapshotPair? snapshots,
        long timestamp,
        Func<ushort, bool> usesSmoothMovement,
        TryGetCenterlinePoseDelegate tryGetCenterlinePose)
    {
        poses.Clear();
        if (snapshots is null) {
            Clear();
            return poses;
        }

        if (!ReferenceEquals(previousSnapshot, snapshots.Previous)) {
            previousVehicles.Clear();
            previousSnapshot = snapshots.Previous;
            if (previousSnapshot is not null) {
                foreach (var vehicle in previousSnapshot.Vehicles.Span)
                    previousVehicles.Add(vehicle.EntityId, vehicle);
            }
        }

        var previousTimestamp = snapshots.Previous?.Timestamp ?? snapshots.Current.Timestamp;
        var interval = snapshots.Current.Timestamp - previousTimestamp;
        var targetTimestamp = timestamp - Stopwatch.Frequency / 40;
        var amount = snapshots.Previous is null || interval <= 0
            ? 1.0f
            : Math.Clamp((float)(targetTimestamp - previousTimestamp) / interval, 0.0f, 1.0f);

        foreach (var current in snapshots.Current.Vehicles.Span) {
            var definition = RideVehicleDefinitions.Resolve(current);
            var position = ToWorldPosition(current);
            var orientation = GetOrientation(current);
            var swingPosition = (float)current.SwingPosition;
            var spinPosition = (float)current.SpinPosition;
            var previous = default(RctVehicleData);
            var canInterpolate = interval > 0
                && previousVehicles.TryGetValue(current.EntityId, out previous)
                && previous.RideId == current.RideId
                && previous.TrainHeadEntityId == current.TrainHeadEntityId
                && previous.ObjectIdHash == current.ObjectIdHash
                && previous.VehicleType == current.VehicleType
                && previous.TrackSubposition == current.TrackSubposition
                && previous.HasIndependentSpin == current.HasIndependentSpin
                && previous.IsReversed == current.IsReversed;

            if (canInterpolate) {
                position = Vector3.Lerp(ToWorldPosition(previous), position, amount);
                orientation = Quaternion.Slerp(GetOrientation(previous), orientation, amount);
                swingPosition = previous.SwingPosition + (current.SwingPosition - previous.SwingPosition) * amount;
                var spinDelta = ((current.SpinPosition - previous.SpinPosition + 128) & 255) - 128;
                spinPosition = previous.SpinPosition + spinDelta * amount;
            }

            var rotation = Matrix4x4.CreateFromQuaternion(orientation);
            var centerlineResolved = false;

            if (canInterpolate
                && usesSmoothMovement(current.RideId)
                && tryGetCenterlinePose(previous, current, amount, out var centerlinePosition, out var centerlineFrame)) {
                position = centerlinePosition;
                rotation = centerlineFrame.ToRotation();
                centerlineResolved = true;
            }

            rotation = GetSwingRotation(swingPosition, current.RideId) * rotation;

            var bodyYaw = 0.0f;
            if (current.HasIndependentSpin != 0) {
                // Native spin is an absolute heading; retain the movement frame's slope and banking.
                var movementYaw = MathF.Atan2(rotation.M31, rotation.M33);
                bodyYaw = spinPosition * (MathF.Tau / 256.0f) - MathF.PI / 2.0f - movementYaw;
                rotation = Matrix4x4.CreateRotationY(bodyYaw) * rotation;
            }

            if (current.IsReversed != 0) {
                rotation = Matrix4x4.CreateRotationY(MathF.PI) * rotation;
                bodyYaw += MathF.PI;
            }

            if (!centerlineResolved)
                position.Y += definition.WorldOffset;

            position += Vector3.TransformNormal(new Vector3(0.0f, definition.LocalOffset, 0.0f), rotation);
            var lookAhead = snapshots.Current.LookAhead;
            var lookAheadOffset = GetLookAheadOffset(current, definition, lookAhead);
            var previousLookAhead = snapshots.Previous?.LookAhead;
            var previousOffset = canInterpolate && previousLookAhead?.NativeDistance == lookAhead?.NativeDistance
                ? GetLookAheadOffset(previous, definition, previousLookAhead) : null;
            if (lookAheadOffset.HasValue && previousOffset.HasValue)
                lookAheadOffset = Vector3.Lerp(previousOffset.Value, lookAheadOffset.Value, amount);

            var previousSmoothOffset = Vector3.Zero;
            if (centerlineResolved && lookAheadOffset.HasValue
                && TryGetSmoothedLookAheadOffset(current, definition, lookAhead!, tryGetCenterlinePose, out var smoothOffset)
                && (!previousOffset.HasValue
                    || TryGetSmoothedLookAheadOffset(previous, definition, previousLookAhead!, tryGetCenterlinePose, out previousSmoothOffset))) {
                lookAheadOffset = previousOffset.HasValue
                    ? Vector3.Lerp(previousSmoothOffset, smoothOffset, amount) : smoothOffset;
            }

            poses[current.EntityId] = new VehiclePose(
                current.RideId, position, rotation, current.BodyPaletteIndex, current.TrimPaletteIndex, definition, definition.ShouldRender(current)) {
                TertiaryPaletteIndex = current.TertiaryPaletteIndex,
                EntityId = current.EntityId,
                IsReversed = current.IsReversed != 0,
                LookAheadOffset = lookAheadOffset,
                LookAheadDistanceNative = lookAhead?.NativeDistance ?? 0.0f,
                BodyYawRadians = bodyYaw
            };
        }

        return poses;
    }

    public void Clear()
    {
        poses.Clear();
        previousVehicles.Clear();
        previousSnapshot = null;
    }

    private Matrix4x4 GetSwingRotation(float swingPosition, ushort rideId)
    {
        var scale = DinghyRideIds.Contains(rideId) ? 2.25f : 1.125f;
        return Matrix4x4.CreateRotationZ(swingPosition * (MathF.Tau / 65536.0f) * scale);
    }

    private Vector3? GetLookAheadOffset(
        in RctVehicleData vehicle, RideVehicleCarDefinition definition, VehicleLookAheadSnapshot? lookAhead)
    {
        if (vehicle.HasIndependentSpin != 0
            || lookAhead is null || lookAhead.EntityId != vehicle.EntityId
            || lookAhead.Start.RideId != vehicle.RideId || lookAhead.End.RideId != vehicle.RideId)
            return null;

        var start = lookAhead.Start;
        var end = lookAhead.End;
        var target = Vector3.Lerp(new Vector3(start.X, start.Z, start.Y), new Vector3(end.X, end.Z, end.Y), lookAhead.Amount)
            * WorldUnits.NativeUnit;
        var orientation = Quaternion.Slerp(
            GetOrientation(start.Orientation, start.PitchRadians, start.RollRadians),
            GetOrientation(end.Orientation, end.PitchRadians, end.RollRadians), lookAhead.Amount);
        var swing = GetSwingRotation(vehicle.SwingPosition, vehicle.RideId);
        var targetRotation = swing * Matrix4x4.CreateFromQuaternion(orientation);
        var sourceRotation = swing * Matrix4x4.CreateFromQuaternion(GetOrientation(vehicle));
        var localOffset = new Vector3(0.0f, definition.LocalOffset, 0.0f);
        // The fixed world-height offset cancels; only the rotated attachment offset changes along the path.
        return target - ToWorldPosition(vehicle)
            + Vector3.TransformNormal(localOffset, targetRotation) - Vector3.TransformNormal(localOffset, sourceRotation);
    }

    private bool TryGetSmoothedLookAheadOffset(
        in RctVehicleData vehicle, RideVehicleCarDefinition definition, VehicleLookAheadSnapshot lookAhead,
        TryGetCenterlinePoseDelegate tryGetCenterlinePose, out Vector3 offset)
    {
        offset = default;
        var start = ToTrackVehicle(lookAhead.Start);
        var end = ToTrackVehicle(lookAhead.End);
        if (!tryGetCenterlinePose(vehicle, vehicle, 1.0f, out var source, out var sourceFrame)
            || !tryGetCenterlinePose(start, start, 1.0f, out _, out _)
            || !tryGetCenterlinePose(start, end, lookAhead.Amount, out var target, out var targetFrame))
            return false;

        var swing = GetSwingRotation(vehicle.SwingPosition, vehicle.RideId);
        var localOffset = new Vector3(0.0f, definition.LocalOffset, 0.0f);
        offset = target - source
            + Vector3.TransformNormal(localOffset, swing * targetFrame.ToRotation())
            - Vector3.TransformNormal(localOffset, swing * sourceFrame.ToRotation());
        return true;
    }

    private static RctVehicleData ToTrackVehicle(in RctVehiclePathSample sample) => new() {
        RideId = sample.RideId,
        TrackLocationX = sample.TrackLocationX,
        TrackLocationY = sample.TrackLocationY,
        TrackLocationZ = sample.TrackLocationZ,
        TrackProgress = sample.TrackProgress,
        TrackProgressTotal = sample.TrackProgressTotal,
        TrackTypeAndDirection = sample.TrackTypeAndDirection,
        TrackSubposition = sample.TrackSubposition,
    };

    private static Vector3 ToWorldPosition(in RctVehicleData vehicle) => new(
        vehicle.X * (WorldUnits.TileSize / 32.0f),
        vehicle.Z * (WorldUnits.HeightPerBaseUnit / 8.0f),
        vehicle.Y * (WorldUnits.TileSize / 32.0f));

    private static Quaternion GetOrientation(in RctVehicleData vehicle) =>
        GetOrientation(vehicle.Orientation, vehicle.PitchRadians, vehicle.RollRadians);

    internal static Quaternion GetOrientation(byte orientation, float pitchRadians, float rollRadians)
    {
        var yaw = orientation * (MathF.Tau / 32.0f) - MathF.PI / 2.0f;

        var rotation = Matrix4x4.CreateRotationZ(rollRadians)
            * Matrix4x4.CreateRotationX(-pitchRadians)
            * Matrix4x4.CreateRotationY(yaw);

        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rotation));
    }
}
