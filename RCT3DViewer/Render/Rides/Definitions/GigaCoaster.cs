using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class GigaCoaster : RideDefinition
{
    private static readonly TrackRgba8 ChainColor = new(40, 40, 40, 255);
    private static readonly TrackRailSpecularData ChainSpecular = new(80, 255);
    private static readonly TrackRailSpecularData RailSpecular = new(80, 20);


    public GigaCoaster() : base(RctRideType.GigaCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.8f;

        SupportStyle = RideSupportStyle.MetalTubes;

        StationBuilder = new DefaultTrackStationBuilder();
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        var part = new TrackPart {
            BraceInterval = 0.5f,
        };

        // left
        part.AppendRailPart.Circle(-0.32f, -0.15f, 0.075f, 5, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = RailSpecular;
        });

        // right
        part.AppendRailPart.Circle( 0.32f, -0.15f, 0.075f, 5, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = RailSpecular;
        });

        // center
        part.AppendRailPart.Circle( 0.00f, -0.55f, 0.075f, 5, shape => {
            shape.Swatch = TrackRailSwatch.Alternate;
            shape.Specular = RailSpecular;
        });

        // top
        part.AppendBracePart.Cylinder(
            new Vector3(-0.32f, -0.15f, 0f),
            new Vector3( 0.32f, -0.15f, 0f),
            0.045f, 5, shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = RailSpecular;
            });

        // left
        part.AppendBracePart.Cylinder(
            new Vector3(-0.32f, -0.15f, 0f),
            new Vector3( 0.00f, -0.55f, 0f),
            0.045f, 5, shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = RailSpecular;
            });

        // right
        part.AppendBracePart.Cylinder(
            new Vector3( 0.32f, -0.15f, 0f),
            new Vector3( 0.00f, -0.55f, 0f),
            0.045f, 5, shape => {
                shape.Swatch = TrackRailSwatch.Main;
                shape.Specular = RailSpecular;
            });

        if (track.HasChainLift != 0) {
            var chainCenterX = 0f;
            var chainCenterY = -0.10f;
            var chainHalfWidth = 0.05f;
            var chainHalfHeight = 0.05f;

            // chain cover
            part.RailProfiles.Add(new TrackRailProfileShape([
                new Vector2(chainCenterX - chainHalfWidth, chainCenterY + chainHalfHeight),
                new Vector2(chainCenterX - chainHalfWidth, chainCenterY - chainHalfHeight),
                new Vector2(chainCenterX + chainHalfWidth, chainCenterY - chainHalfHeight),
                new Vector2(chainCenterX + chainHalfWidth, chainCenterY + chainHalfHeight),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = RailSpecular,
            });

            // chain
            part.RailProfiles.Add(new TrackRailProfileShape([
                new Vector2(chainCenterX + chainHalfWidth, chainCenterY + chainHalfHeight),
                new Vector2(chainCenterX - chainHalfWidth, chainCenterY + chainHalfHeight),
            ], false) {
                Color = ChainColor,
                Specular = ChainSpecular,
            });
        }

        return part;
    }
}
