using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Supports;
using RCT3D.Render.Rides.Tracks;
using RCT3D.Render.Rides.Tracks.Builders;
using System.Collections.Concurrent;

namespace RCT3D.Render.Rides;

internal abstract class RideDefinition(RctRideType rideType)
{
    protected RideSupportStyle SupportStyle = RideSupportStyle.None;
    protected RidePlatformSurfaceType PlatformSurface = RidePlatformSurfaceType.Wood;
    protected RidePlatformRailingType PlatformRailing = RidePlatformRailingType.Chained;
    protected ITrackStationBuilder? StationBuilder;

    /// <summary>
    /// The vertical offset in world-space for the tracks generation.
    /// </summary>
    protected float CenterlineHeightOffset = 0.0f;
    protected float InvertedAnchorHeightOffset = 0.0f;

    /// <summary>
    /// The local profile-up displacement from the tile-centered vertical track reference.
    /// </summary>
    protected float CenterlineVerticalOffset = 0.0f;

    protected float TrackBankAngleDegrees = 45f;

    /// <summary>
    /// The offset from the support-top to the track-bottom.
    /// </summary>
    protected float SupportTrackOffset = 0.0f;
    protected TrackSupportAttachment SupportAttachment;

    protected bool HasSupportPlacement = false;
    protected IDirectTrackMeshBuilder? DirectMeshBuilder;

    /// <summary>
    /// Enables smoothing of vehicle movement by using the track centerline instead of the game-provided location/rotation.
    /// </summary>
    protected bool SmoothMovement = false;


    public TrackRideConfiguration Build()
    {
        var trackShapesByType = new ConcurrentDictionary<(RctTrackElementType TrackType, byte HasChainLift, int Lod), TrackPart>();

        TrackPart GetCachedTrackShape(RctTrackElementData track, int lod) {
            var trackData = track;
            return trackShapesByType.GetOrAdd(
                (track.Part, track.HasChainLift, lod),
                _ => GetTrackShape(trackData, lod));
        }

        IReadOnlyList<ITrackPartGenerator> partGenerators = DirectMeshBuilder is not null ? [] : new List<ITrackPartGenerator> {
            new SweptRailProfileGenerator((track, lod) => GetCachedTrackShape(track, lod).RailProfiles) {
                GetVertexBuilder = (track, lod) => GetCachedTrackShape(track, lod).BuildVertex,
            },
            new TrackBraceGenerator(GetCachedTrackShape),
        };

        return new TrackRideConfiguration(rideType, partGenerators, SupportStyle, CenterlineHeightOffset, CenterlineVerticalOffset, SupportTrackOffset,
            HasSupportPlacement ? GetSupportPlacements : null, SmoothMovement, StationBuilder, TrackBankAngleDegrees,
            PlatformSurface, PlatformRailing, DirectMeshBuilder is null ? track => GetCachedTrackShape(track, 0).WaterPlane : null, DirectMeshBuilder) {
            InvertedAnchorHeightOffset = InvertedAnchorHeightOffset,
            GetSupportAttachment = GetSupportAttachment,
            GetWaterVertexBuilder = DirectMeshBuilder is null ? track => GetCachedTrackShape(track, 0).BuildVertex : null,
        };
    }

    protected virtual TrackSupportAttachment GetSupportAttachment(RctTrackElementData track) => SupportAttachment;

    protected virtual TrackPart GetTrackShape(RctTrackElementData track, int lod) =>
        throw new InvalidOperationException("Swept-track rides must define their track shape.");

    protected virtual void GetSupportPlacements(RctTrackElementData track, List<TrackSupportPlacement> placements)
    {
        placements.Clear();
    }
}

internal enum RidePlatformSurfaceType
{
    Wood,
    Metal,
    Fiber,
}

internal enum RidePlatformRailingType
{
    Fenced,
    Chained,
}
