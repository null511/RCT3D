using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;

namespace RCT3D.Render.Rides;

internal sealed class JsonTrackDefinition(string fileName, Func<RctTrackElementData, int, TrackPart>? buildStructure = null)
{
    public string FileName { get; } = fileName;

    public TrackPart Build(RctTrackElementData track, int lod, RideRailProfile? profile = null)
    {
        var part = buildStructure is null ? new TrackPart() : buildStructure(track, lod);
        profile ??= RideRailProfile.GetRuntime(FileName);
        var isStation = track.Part.IsStationPlatform();
        var hasChainLift = track.HasChainLift != 0;
        profile.Append(part, lod, hasChainLift, isStation);
        profile.Braces?.Apply(part, lod, isStation, hasChainLift);
        return part;
    }
}
