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
        const float beamHalfWidth = 0.28f;
        const float beamHalfHeight = 0.32f;

        const float beamHeight = beamHalfHeight * 2f;

        return new TrackPart {
            RailProfiles = [
            new TrackRailProfileShape([
                new Vector2( beamHalfWidth, -beamHalfHeight),
                new Vector2( beamHalfWidth, -0.10f),
                new Vector2( beamHalfWidth, -0.05f),
                new Vector2( beamHalfWidth - 0.05f,  0.00f),
                new Vector2( beamHalfWidth - 0.10f,  0.00f),
                new Vector2(-beamHalfWidth + 0.10f,  0.00f),
                new Vector2(-beamHalfWidth + 0.05f,  0.00f),
                new Vector2(-beamHalfWidth, -0.05f),
                new Vector2(-beamHalfWidth, -0.10f),
                new Vector2(-beamHalfWidth, -beamHalfHeight),
            ], false) {
                Swatch = TrackRailSwatch.Main,
                Specular = new TrackRailSpecularData(180, 0),
            },
            new TrackRailProfileShape([
                new Vector2(-beamHalfWidth, -beamHalfHeight),
                new Vector2(-beamHalfWidth, -beamHeight + 0.04f),
                new Vector2(-beamHalfWidth, -beamHeight + 0.02f),
                new Vector2(-beamHalfWidth + 0.02f, -beamHeight),
                new Vector2(-beamHalfWidth + 0.04f, -beamHeight),
                new Vector2( beamHalfWidth - 0.04f, -beamHeight),
                new Vector2( beamHalfWidth - 0.02f, -beamHeight),
                new Vector2( beamHalfWidth, -beamHeight + 0.02f),
                new Vector2( beamHalfWidth, -beamHeight + 0.04f),
                new Vector2( beamHalfWidth, -beamHalfHeight),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = new TrackRailSpecularData(240, 0),
            },
            ],
        };
    }
}
