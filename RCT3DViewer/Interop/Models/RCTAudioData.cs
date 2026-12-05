using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RCTVehicleAudio
{
    public ushort EntityId, RideId;
    public int X, Y, Z, Velocity;
    public ushort Sound2Flags;
    public byte Sound1Id, Sound1Volume, Sound1Class;
    public byte Sound2Id, Sound2Volume, Sound2Class;
    public sbyte DopplerShift;
    public byte FrequencyDoubled;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RCTRideAudio
{
    public ushort RideId, MusicObjectIndex;
    public uint MusicObjectIdHash, MusicPosition;
    public ulong TrackLength, BytesPerTick;
    public int StationX, StationY, StationZ, SampleRate;
    public uint TrackCount;
    public byte Status, MusicEnabled, TuneId, StationValid;
    public byte BreakdownPending, BrokenDown, BreakdownSoundModifier, MusicStoppedByBreakdown;
}
