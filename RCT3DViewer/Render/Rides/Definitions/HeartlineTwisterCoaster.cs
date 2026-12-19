using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class HeartlineTwisterCoaster : RideDefinition
{
    public HeartlineTwisterCoaster() : base(RctRideType.HeartlineTwisterCoaster)
    {
        CenterlineHeightOffset = 1.0f;

        // TODO: support type = mine ride

        StationBuilder = new DefaultTrackStationBuilder { SupportStyle = RideSupportStyle.MetalTubes };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        var part = new TrackPart();

        // left
        part.AppendRailPart.Circle(-1.25f, 0f, 0.06f, 5, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = new TrackRailSpecularData(80, 80);
        });

        // right
        part.AppendRailPart.Circle( 1.25f, 0f, 0.06f, 5, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = new TrackRailSpecularData(80, 80);
        });

        return part;
    }
}
