using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

[StructLayout(LayoutKind.Sequential)]
public struct RctVehiclePathSample
{
    public uint PathId;
    public int X;
    public int Y;
    public int Z;
    public float PitchRadians;
    public float RollRadians;
    public ushort RideId;
    public byte Orientation;
    public byte TrackSubposition;
    public int TrackLocationX;
    public int TrackLocationY;
    public int TrackLocationZ;
    public ushort TrackProgress;
    public ushort TrackProgressTotal;
    public ushort TrackTypeAndDirection;
}
