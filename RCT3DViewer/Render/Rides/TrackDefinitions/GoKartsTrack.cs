using RCT3D.Interop.Models;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Render.Rides.TrackDefinitions;

internal static class GoKartsTrack
{
    public static TrackPart Build(RctTrackElementData track, int lod)
    {
        return new TrackPart {
            RailProfiles = [
            // left-outside
            new TrackRailProfileShape([
                new Vector2(-1.40f, 0.3f),
                new Vector2(-1.40f, 0.0f),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = new TrackRailSpecularData(220, 0),
            },
            // left-top
            new TrackRailProfileShape([
                new Vector2(-1.30f, 0.3f),
                new Vector2(-1.40f, 0.3f),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = new TrackRailSpecularData(220, 0),
            },
            // left-inside
            new TrackRailProfileShape([
                new Vector2(-1.30f, 0.1f),
                new Vector2(-1.30f, 0.3f),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = new TrackRailSpecularData(220, 0),
            },
            // top
            new TrackRailProfileShape([
                new Vector2(1.30f, 0.1f),
                new Vector2(-1.30f, 0.1f),
            ], false) {
                Color = new TrackRgba8(30, 30, 30, 255),
                Specular = new TrackRailSpecularData(220, 0),
            },
            // right-inside
            new TrackRailProfileShape([
                new Vector2(1.30f, 0.3f),
                new Vector2(1.30f, 0.1f),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = new TrackRailSpecularData(220, 0),
            },
            // right-top
            new TrackRailProfileShape([
                new Vector2(1.40f, 0.3f),
                new Vector2(1.30f, 0.3f),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = new TrackRailSpecularData(220, 0),
            },
            // right-outside
            new TrackRailProfileShape([
                new Vector2(1.40f, 0.0f),
                new Vector2(1.40f, 0.3f),
            ], false) {
                Swatch = TrackRailSwatch.Alternate,
                Specular = new TrackRailSpecularData(220, 0),
            },
            ],
        };
    }
}
