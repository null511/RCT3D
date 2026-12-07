using RCT3D.Interop.Models;

namespace RCT3D.Simulation;

public sealed record VehicleSnapshot(
    long Timestamp, ReadOnlyMemory<RctVehicleData> Vehicles, VehicleLookAheadSnapshot? LookAhead = null);

public sealed record VehicleLookAheadSnapshot(
    ushort EntityId, float NativeDistance, RctVehiclePathSample Start, RctVehiclePathSample End, float Amount);

public sealed record VehicleSnapshotPair(VehicleSnapshot? Previous, VehicleSnapshot Current);
