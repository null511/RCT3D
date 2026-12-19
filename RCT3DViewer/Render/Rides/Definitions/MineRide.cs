using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal sealed class MineRide : RideDefinition
{
    private static readonly TrackRailSpecularData railSpecular = new(80, 20);


    public MineRide() : base(RctRideType.MineRide)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;

        SupportStyle = RideSupportStyle.MetalFork;

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 0.5f,
            SupportStyle = RideSupportStyle.MetalTubes,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float railSeparation = 0.42f;
        const float railRadius = 0.075f;

        var part = new TrackPart {
            BraceInterval = 0.6f,
        };

        var railQuality = Math.Max(5 - lod, 3);

        part.AppendRailPart.Circle(-railSeparation, 0f, railRadius, railQuality, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = railSpecular;
        });

        part.AppendRailPart.Circle( railSeparation, 0f, railRadius, railQuality, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = railSpecular;
        });

        part.AppendRailPart.Box(0f, 0f, 0.06f, 0.05f, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = railSpecular;
        });

        if (lod < 2) {
            var braceQuality = Math.Max(4 - lod, 3);

            part.AppendBracePart.Cylinder(
                new Vector3(-railSeparation, 0f, 0f),
                new Vector3( railSeparation, 0f, 0f),
                0.05f, braceQuality, shape => {
                    shape.Swatch = TrackRailSwatch.Main;
                    shape.Specular = railSpecular;
                });
        }

        return part;
    }
}
