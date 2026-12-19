using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class Monorail : RideDefinition
{
    private static readonly TrackRailSpecularData SpecularMain = new(180, 0);
    private static readonly TrackRailSpecularData SpecularAlt = new(240, 0);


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

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float beamHalfWidth = 0.28f;
        const float beamHalfHeight = 0.32f;

        const float beamHeight = beamHalfHeight * 2f;

        var part = new TrackPart();

        if (lod == 0) {
            AppendMain([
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
            ]);

            AppendAlt([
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
            ]);
        }
        else {
            AppendMain([
                new Vector2( beamHalfWidth, -beamHalfHeight),
                new Vector2( beamHalfWidth, 0f),
            ]);
            AppendMain([
                new Vector2( beamHalfWidth, 0f),
                new Vector2(-beamHalfWidth, 0f),
            ]);
            AppendMain([
                new Vector2(-beamHalfWidth, 0f),
                new Vector2(-beamHalfWidth, -beamHalfHeight),
            ]);

            AppendAlt([
                new Vector2(-beamHalfWidth, -beamHalfHeight),
                new Vector2(-beamHalfWidth, -beamHeight),
            ]);
            AppendAlt([
                new Vector2(-beamHalfWidth, -beamHeight),
                new Vector2( beamHalfWidth, -beamHeight),
            ]);
            AppendAlt([
                new Vector2( beamHalfWidth, -beamHeight),
                new Vector2( beamHalfWidth, -beamHalfHeight),
            ]);
        }

        return part;

        void AppendMain(Vector2[] points) {
            part.RailProfiles.Add(
                new TrackRailProfileShape(points, false) {
                    Swatch = TrackRailSwatch.Main,
                    Specular = SpecularMain,
                });
        }

        void AppendAlt(Vector2[] points) {
            part.RailProfiles.Add(
                new TrackRailProfileShape(points, false) {
                    Swatch = TrackRailSwatch.Alternate,
                    Specular = SpecularAlt,
                });
        }
    }
}
