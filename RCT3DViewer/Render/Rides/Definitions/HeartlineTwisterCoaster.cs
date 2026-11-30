using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class HeartlineTwisterCoaster : RideDefinition
{
    public HeartlineTwisterCoaster() : base(RCTRideType.HeartlineTwisterCoaster)
    {
        CenterlineHeightOffset = 1.0f;

        // TODO: support type = mine ride

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RCTTrackElementData track)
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
