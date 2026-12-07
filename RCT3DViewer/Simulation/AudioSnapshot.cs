using RCT3D.Interop.Models;

namespace RCT3D.Simulation;

public sealed record AudioSnapshot(long ParkGeneration, RctVehicleAudio[] Vehicles, RctRideAudio[] Rides);

public sealed record SoundAsset(byte[] Data, uint Kind, uint SampleIndex, int Modifier);
