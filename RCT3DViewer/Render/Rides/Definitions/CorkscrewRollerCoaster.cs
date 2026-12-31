using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Definitions.Shared;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks.Builders;

namespace RCT3D.Render.Rides.Definitions;

internal class CorkscrewRollerCoaster : RideDefinition
{
    public RideRailProfile? RailProfile { get; init; }

    public CorkscrewRollerCoaster() : base(RctRideType.CorkscrewRollerCoaster)
    {
        SmoothMovement = true;
        CenterlineHeightOffset = 0.5f;
        CenterlineVerticalOffset = -1.0f;
        InvertedAnchorHeightOffset = -1.5f;

        SupportStyle = RideSupportStyle.MetalTubes;
        SupportTrackOffset = -0.24f;

        StationBuilder = new DefaultTrackStationBuilder {
            PlatformHeight = 1.0f,
        };
    }

    protected override TrackPart GetTrackShape(RctTrackElementData track, int lod)
    {
        // Braces come from the shared definition; rails come from this ride's own data.
        var part = ArrowTubularTrack.Build(track, lod);
        var rails = RailProfile ?? RideRailProfile.GetRuntime(RideRailProfile.CorkscrewRollerCoasterFileName);
        part.RailProfiles.Clear();
        rails.Append(part, lod, track.HasChainLift != 0);
        return part;
    }
}
