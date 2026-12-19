using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Numerics;

namespace RCT3D.Render.Rides.Definitions;

internal class AlpineCoaster : RideDefinition
{
    private static readonly TrackRailSpecularData RailSpecular = new(80, 20);
    private static readonly TrackRailSpecularData MeshSpecular = new(120, 0);


    public AlpineCoaster() : base(RctRideType.AlpineCoaster)
    {
        SmoothMovement = true;
        TrackBankAngleDegrees = 25f;
        CenterlineHeightOffset = 0.4f;

        SupportStyle = RideSupportStyle.MetalFork;
        SupportTrackOffset = -0.2f;

        StationBuilder = new DefaultTrackStationBuilder { SupportStyle = RideSupportStyle.MetalBoxed };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        const float railSeparation = 0.3f;
        const float railRadius = 0.05f;

        var part = new TrackPart();

        const float railCenterY = -railRadius;

        // left
        part.AppendRailPart.Circle(-railSeparation, railCenterY, railRadius, 5, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = RailSpecular;
        });

        // right
        part.AppendRailPart.Circle( railSeparation, railCenterY, railRadius, 5, shape => {
            shape.Swatch = TrackRailSwatch.Main;
            shape.Specular = RailSpecular;
        });

        const float meshThickness = 0.025f;

        const float meshTopY = railCenterY + meshThickness;
        const float meshBottomY = railCenterY - meshThickness;

        // top
        part.RailProfiles.Add(new TrackRailProfileShape([
            new Vector2( railSeparation, meshTopY),
            new Vector2(          0.15f, meshTopY - 0.1f),
            new Vector2(         -0.15f, meshTopY - 0.1f),
            new Vector2(-railSeparation, meshTopY),
        ], false) {
            Swatch = TrackRailSwatch.Main,
            Specular = MeshSpecular,
        });

        // bottom
        part.RailProfiles.Add(new TrackRailProfileShape([
            new Vector2(-railSeparation, meshBottomY),
            new Vector2(         -0.15f, meshBottomY - 0.1f),
            new Vector2(          0.15f, meshBottomY - 0.1f),
            new Vector2( railSeparation, meshBottomY),
        ], false) {
            Swatch = TrackRailSwatch.Main,
            Specular = MeshSpecular,
        });

        return part;
    }
}
