using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class Monorail : RideDefinition
{
    public Monorail() : base(RctRideType.Monorail)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.8f;

        SupportStyle = RideSupportStyle.MetalBoxed;
        SupportTrackOffset = -0.3f;

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.75f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track)
    {
        return new TrackPart {
            RailProfiles = [
            new TrackRailProfileShape([
                new Vector2( 0.20f, -0.20f),
                new Vector2( 0.20f, -0.10f),
                new Vector2( 0.20f, -0.05f),
                new Vector2( 0.15f,  0.00f),
                new Vector2( 0.10f,  0.00f),
                new Vector2(-0.10f,  0.00f),
                new Vector2(-0.15f,  0.00f),
                new Vector2(-0.20f, -0.05f),
                new Vector2(-0.20f, -0.10f),
                new Vector2(-0.20f, -0.20f),
            ], false) {
                Swatch = TrackRailSwatch.Main,
                Specular = new TrackRailSpecularData(180, 0),
            },
            new TrackRailProfileShape([
                new Vector2(-0.20f, -0.20f),
                new Vector2(-0.20f, -0.51f),
                new Vector2(-0.20f, -0.53f),
                new Vector2(-0.18f, -0.55f),
                new Vector2(-0.16f, -0.55f),
                new Vector2( 0.16f, -0.55f),
                new Vector2( 0.18f, -0.55f),
                new Vector2( 0.20f, -0.53f),
                new Vector2( 0.20f, -0.51f),
                new Vector2( 0.20f, -0.20f),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = new TrackRailSpecularData(240, 0),
            },
            ],
        };
    }
}
