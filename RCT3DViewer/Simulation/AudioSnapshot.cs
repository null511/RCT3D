using RCT3D.Interop.Models;

namespace RCT3D.Simulation;

public sealed record AudioSnapshot(long ParkGeneration, RCTVehicleAudio[] Vehicles, RCTRideAudio[] Rides);

public sealed record SoundAsset(byte[] Data, uint Kind, uint SampleIndex, int Modifier);
