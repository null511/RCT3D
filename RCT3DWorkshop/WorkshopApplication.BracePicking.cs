using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private void PickBracePreviewFace(Vector2 mouse, bool add, bool single)
    {
        if (!preview.GetPickRay(mouse - previewPosition, previewSize, out var origin, out var direction)) return;

        TryFileOperation(() => {
            var profile = rideDocument.Edited!;
            var mesh = profile.Braces!.Meshes[braceMeshIndex];
            mesh.Validate();

            var definition = rideDocument.Definition;
            var baseRide = rides.First(item => item.RideType == definition.PreviewRide);
            var selected = -1;
            var nearest = float.PositiveInfinity;
            var visibleDistance = preview.PickDistance(origin, direction);

            // Use production placement/deformation so every repeated brace instance maps back to its source face.
            for (var i = 0; i < mesh.Triangles.Count; i++) {
                var part = mesh.Clone();
                part.Triangles = [mesh.Triangles[i].Clone()];

                var isolated = new RideRailProfile {
                    Version = 2,
                    Shapes = [],
                    Braces = new BraceProfile {
                        Interval = profile.Braces.Interval,
                        Meshes = [part],
                    },
                };

                var ride = TrackPreview.WithTrack(baseRide, (track, lod) => {
                    var trackPart = definition.Build(track, lod, isolated);
                    trackPart.RailProfiles.Clear();
                    return trackPart;
                });

                var geometry = BuildRidePreviewMesh(ride, out _);

                var distance = PreviewRenderer.PickDistance(geometry, origin, direction);
                if (float.IsFinite(distance) && distance < nearest && distance <= visibleDistance + 0.0001f) {
                    nearest = distance;
                    selected = i;
                }
            }

            if (selected >= 0) {
                SelectBraceFace(mesh, selected, add, single);
            }
            else if (!add) {
                braceSelectedFaces.Clear();
                SyncBraceFaceVertices(mesh);
            }
        });
    }

    private TrackMeshData HighlightBracePreviewFaces(TrackMeshData geometry)
    {
        if (!CanSelectBraceVertices || !braceFaceMode || braceSelectedFaces.Count == 0) return geometry;

        var profile = rideDocument.Edited!;
        var mesh = profile.Braces!.Meshes[braceMeshIndex];
        if (!ReferenceEquals(mesh, braceSelectionMesh)) return geometry;
        var selected = mesh.Clone();
        selected.Triangles = braceSelectedFaces.Order().Select(index => mesh.Triangles[index].Clone()).ToList();
        var isolated = new RideRailProfile {
            Version = 2, Shapes = [],
            Braces = new BraceProfile { Interval = profile.Braces.Interval, Meshes = [selected] },
        };
        var definition = rideDocument.Definition;
        var ride = TrackPreview.WithTrack(rides.First(item => item.RideType == definition.PreviewRide), (track, lod) => {
            var part = definition.Build(track, lod, isolated);
            part.RailProfiles.Clear();
            return part;
        });
        var selection = BuildRidePreviewMesh(ride, out _);
        var faces = new HashSet<(Vector3, Vector3, Vector3)>();
        for (var i = 0; i < selection.Indices.Length; i += 3)
            faces.Add((selection.Vertices[selection.Indices[i]].Position,
                selection.Vertices[selection.Indices[i + 1]].Position, selection.Vertices[selection.Indices[i + 2]].Position));

        // Match production-transformed faces, then split their vertices so adjacent faces keep their material.
        var vertices = geometry.Vertices.ToList();
        var indices = (uint[])geometry.Indices.Clone();
        for (var i = 0; i < indices.Length; i += 3) {
            if (!faces.Contains((geometry.Vertices[indices[i]].Position,
                geometry.Vertices[indices[i + 1]].Position, geometry.Vertices[indices[i + 2]].Position))) continue;
            for (var j = 0; j < 3; j++) {
                var vertex = geometry.Vertices[indices[i + j]];
                vertex.Color = new TrackRgba8(255, 190, 45, 255);
                vertex.Roughness = 180;
                vertex.Metalness = 0;
                indices[i + j] = (uint)vertices.Count;
                vertices.Add(vertex);
            }
        }
        return geometry with { Vertices = vertices.ToArray(), Indices = indices };
    }
}
