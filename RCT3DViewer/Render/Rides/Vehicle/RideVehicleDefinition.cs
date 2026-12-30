using RCT3D.Interop.Models;
using RCT3D.Render.Lighting;
using System.Numerics;

namespace RCT3D.Render.Rides.Vehicle;

internal class RideVehicleCarDefinition
{
    public string? Model { get; set; }

    public string? AssetDirectory { get; set; }

    public float ModelScale { get; set; } = 1.0f;

    public Matrix4x4 ModelRotation { get; set; } = Matrix4x4.Identity;

    /// <summary>
    /// The track-local Y offset to apply to the vehicle position.
    /// </summary>
    public float LocalOffset {get; set;} = 0.0f;

    /// <summary>
    /// The world Y offset to apply to vehicle positioning.
    /// </summary>
    public float WorldOffset {get; set;} = 0.0f;

    public RideVehicleSeat[] Seats { get; set; } = [new(Vector3.Zero, Vector3.Zero)];

    public LightMetadata[] Lights { get; init; } = [];

    /// <summary>
    /// Full fallback cube dimensions in world units along local X (width), Y (height), and Z (length).
    /// </summary>
    public Vector3 Size { get; set; } = new(0.75f);

    public byte? PaintStyle { get; set; }

    public bool ShouldRender(in RctVehicleData vehicle) =>
        PaintStyle is not { } style || vehicle.PaintStyle != style || vehicle.RotationFrameMask != 0;
}

internal readonly record struct RideVehicleSeat(Vector3 Position, Vector3 Rotation)
{
    public Matrix4x4 RotationMatrix => Matrix4x4.CreateFromYawPitchRoll(
        Rotation.X * (MathF.PI / 180.0f), Rotation.Y * (MathF.PI / 180.0f), Rotation.Z * (MathF.PI / 180.0f));
}
