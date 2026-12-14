using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

[StructLayout(LayoutKind.Sequential)]
public struct RctVehicleData
{
    public ushort EntityId;
    public int X;
    public int Y;
    public int Z;
    public byte Orientation;
    public byte Pitch;
    public byte Roll;
    public byte BodyPaletteIndex;
    public float PitchRadians;
    public float RollRadians;
    public ushort RideId;
    public ushort TrainHeadEntityId;
    public byte CurrentStation;
    public byte Status;
    public int TrackLocationX;
    public int TrackLocationY;
    public int TrackLocationZ;
    public ushort TrackProgress;
    public ushort TrackProgressTotal;
    public ushort TrackTypeAndDirection;
    public byte TrackSubposition;
    public byte TrimPaletteIndex;
    public short SwingPosition;
    public uint ObjectIdHash;
    public byte VehicleType;
    public byte PaintStyle;
    public ushort RotationFrameMask;
    public byte SpinPosition;
    public byte HasIndependentSpin;
    public byte IsReversed;
    public byte TertiaryPaletteIndex;
}
