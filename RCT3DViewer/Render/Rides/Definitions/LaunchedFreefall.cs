using RCT3D.Interop.Models;
using RCT3D.Render.Rides.TrackDefinitions;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class LaunchedFreefall : RideDefinition
{
    public LaunchedFreefall() : base(RctRideType.LaunchedFreefall)
    {
        DirectMeshBuilder = new LaunchedFreefallTowerMeshBuilder();
    }
}
