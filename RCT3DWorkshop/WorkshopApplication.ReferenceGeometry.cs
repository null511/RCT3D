using ImGuiNET;
using RCT3D.Interop.Models;
using RCT3D.Render;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private RCT3D.Render.Rides.TrackPart BuildReferenceStructure()
    {
        var piece = previewPiece == 0
            ? (previewStation ? RctTrackElementType.MiddleStation : RctTrackElementType.Flat)
            : TrackPart.All[previewPiece - 1].Variants[previewVariant].Type;
        var track = new RctTrackElementData {
            Part = piece,
            RideType = rideDocument.Definition.PreviewRide,
            HasChainLift = previewChainLift ? (byte)1 : (byte)0,
        };
        var empty = new RideRailProfile { Version = 2, Shapes = [] };
        return rideDocument.Definition.Build(track, editLod, empty);
    }

    private IReadOnlyList<TrackRailProfileShape> GetReferenceRails(RideRailProfile profile)
    {
        var part = BuildReferenceStructure();
        var shapes = profile.Shapes.Select(shape => {
            var copy = shape.Clone();
            copy.Station = null;
            copy.ChainLiftOnly = false;
            return copy;
        }).ToList();
        var reference = new RideRailProfile { Version = 2, Shapes = shapes };
        reference.Append(part, editLod, true, false);
        return part.RailProfiles;
    }

    private void DrawReferenceBraces(ImDrawListPtr draw, RideRailProfile profile, Func<Vector3, Vector2> screen)
    {
        var color = ImGui.GetColorU32(new Vector4(0.7f, 0.75f, 0.8f, 0.25f));
        var edges = new HashSet<(Vector2, Vector2)>();
        var brace = profile.Braces;
        if (brace is not null) {
            foreach (var mesh in brace.Meshes) {
                if (!VisibleAtLod(mesh.LodLevels, editLod)) continue;
                foreach (var triangle in mesh.Triangles) {
                    if (triangle.A < 0 || triangle.B < 0 || triangle.C < 0 ||
                        triangle.A >= mesh.Vertices.Count || triangle.B >= mesh.Vertices.Count || triangle.C >= mesh.Vertices.Count) continue;
                    DrawTriangle(mesh.Vertices[triangle.A].Position, mesh.Vertices[triangle.B].Position, mesh.Vertices[triangle.C].Position);
                }
            }
        }
        else {
            foreach (var part in BuildReferenceStructure().BraceParts) {
                for (var i = 0; i + 2 < part.Indices.Length; i += 3) {
                    var a = part.Indices[i]; var b = part.Indices[i + 1]; var c = part.Indices[i + 2];
                    if (a >= part.Vertices.Length || b >= part.Vertices.Length || c >= part.Vertices.Length) continue;
                    DrawTriangle(part.Vertices[a].Position, part.Vertices[b].Position, part.Vertices[c].Position);
                }
            }
        }
        return;

        void DrawTriangle(Vector3 a, Vector3 b, Vector3 c) {
            var pa = screen(a); var pb = screen(b); var pc = screen(c);
            DrawReferenceEdge(draw, edges, pa, pb, color);
            DrawReferenceEdge(draw, edges, pb, pc, color);
            DrawReferenceEdge(draw, edges, pc, pa, color);
        }
    }

    private static void DrawReferenceRails(ImDrawListPtr draw, IReadOnlyList<TrackRailProfileShape> profiles, Func<Vector3, Vector2> screen, int view)
    {
        var color = ImGui.GetColorU32(new Vector4(0.7f, 0.75f, 0.8f, 0.3f));
        var edges = new HashSet<(Vector2, Vector2)>();
        var halfLength = WorldUnits.TileSize * 0.5f;
        foreach (var profile in profiles) {
            var points = profile.Vertices;
            for (var i = 0; i < points.Length; i++) {
                var p = points[i];
                var start = new Vector3(p.X, p.Y, -halfLength);
                var end = new Vector3(p.X, p.Y, halfLength);
                if (view != 2) DrawReferenceEdge(draw, edges, screen(start), screen(end), color);
                if (i + 1 >= points.Length && !profile.Closed) continue;
                var next = points[(i + 1) % points.Length];
                DrawReferenceEdge(draw, edges, screen(start), screen(new Vector3(next.X, next.Y, -halfLength)), color);
                if (view != 2)
                    DrawReferenceEdge(draw, edges, screen(end), screen(new Vector3(next.X, next.Y, halfLength)), color);
            }
        }
    }

    private static void DrawReferenceEdge(ImDrawListPtr draw, HashSet<(Vector2, Vector2)> edges, Vector2 a, Vector2 b, uint color)
    {
        if (a == b) return;
        var edge = a.X < b.X || (a.X == b.X && a.Y < b.Y) ? (a, b) : (b, a);
        if (edges.Add(edge)) draw.AddLine(a, b, color);
    }
}
