using RCT3D.Interop.Models;
using RCT3D.Render.Rides.TrackDefinitions;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class ObservationTower : RideDefinition
{
    public ObservationTower() : base(RctRideType.ObservationTower)
    {
        PlatformSurface = RidePlatformSurfaceType.Metal;
        PlatformRailing = RidePlatformRailingType.Fenced;

        DirectMeshBuilder = new ObservationTowerMeshBuilder();
    }
}
