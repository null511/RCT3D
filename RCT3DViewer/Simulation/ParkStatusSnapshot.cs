using RCT3D.Interop.Models;

namespace RCT3D.Simulation;

public sealed record ParkStatusSnapshot(RctParkStatus Status, string DateText);
