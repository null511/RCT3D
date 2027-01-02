using ImGuiNET;
using RCT3D.Render.Rides;
using System.Numerics;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private bool braceFaceMode;
    private readonly HashSet<int> braceSelectedFaces = [];
    private float braceExtrusion = 0.1f;

    private void SyncBraceFaceVertices(BraceMesh mesh)
    {
        rebuild = true;
        braceSelectedVertices.Clear();

        foreach (var index in braceSelectedFaces) {
            var t = mesh.Triangles[index];
            braceSelectedVertices.UnionWith([t.A, t.B, t.C]);
        }

        if (braceSelectedVertices.Count > 0) braceVertexIndex = braceSelectedVertices.Min();
    }

    private void SelectBraceFace(BraceMesh mesh, int index, bool add, bool single)
    {
        TryFileOperation(mesh.Validate);
        if (error is not null) return;

        if (!add) braceSelectedFaces.Clear();
        braceTriangleIndex = index;
        var seed = mesh.Triangles[index];
        var normal = BraceFaceNormal(mesh, seed);
        if (normal.LengthSquared() <= 1e-12f) return;

        normal = Vector3.Normalize(normal);
        var origin = mesh.Vertices[seed.A].Position;
        var region = new HashSet<int> { index };
        var queue = new Queue<int>();
        queue.Enqueue(index);

        while (!single && queue.TryDequeue(out var current)) {
            var t = mesh.Triangles[current];
            var vertices = new[] { t.A, t.B, t.C };

            for (var i = 0; i < mesh.Triangles.Count; i++) {
                if (region.Contains(i)) continue;

                var candidate = mesh.Triangles[i];
                var points = new[] { candidate.A, candidate.B, candidate.C };
                if (points.Count(vertices.Contains) < 2) continue;

                var n = BraceFaceNormal(mesh, candidate);
                if (n.LengthSquared() <= 1e-12f || Vector3.Dot(Vector3.Normalize(n), normal) < 0.9999f ||
                    points.Any(p => MathF.Abs(Vector3.Dot(mesh.Vertices[p].Position - origin, normal)) > 0.0001f)) continue;

                region.Add(i);
                queue.Enqueue(i);
            }
        }

        braceSelectedFaces.UnionWith(region);
        SyncBraceFaceVertices(mesh);
    }

    private void PickBraceFace(BraceMesh mesh, int view, Func<Vector3, Vector2> screen, Vector2 mouse, bool add, bool single)
    {
        var selected = -1;
        var depth = float.NegativeInfinity;

        for (var i = 0; i < mesh.Triangles.Count; i++) {
            var t = mesh.Triangles[i];
            if (t.A < 0 || t.B < 0 || t.C < 0 || t.A >= mesh.Vertices.Count || t.B >= mesh.Vertices.Count || t.C >= mesh.Vertices.Count) continue;
            var a = mesh.Vertices[t.A].Position; var b = mesh.Vertices[t.B].Position; var c = mesh.Vertices[t.C].Position;
            var pa = screen(a); var pb = screen(b); var pc = screen(c);
            var ab = pb - pa; var ac = pc - pa; var ap = mouse - pa;
            var area = ab.X * ac.Y - ab.Y * ac.X;
            if (MathF.Abs(area) < 0.001f) continue;
            var u = (ap.X * ac.Y - ap.Y * ac.X) / area;
            var v = (ab.X * ap.Y - ab.Y * ap.X) / area;
            if (u < 0 || v < 0 || u + v > 1) continue;
            var p = a + (b - a) * u + (c - a) * v;
            var d = view == 0 ? p.X : view == 1 ? p.Y : p.Z;
            if (d <= depth) continue;
            depth = d;
            selected = i;
        }

        if (selected >= 0) SelectBraceFace(mesh, selected, add, single);
        else if (!add) {
            braceSelectedFaces.Clear();
            SyncBraceFaceVertices(mesh);
        }
    }

    private void DrawBraceFaceToolbar()
    {
        if (rideEditMode != 1) return;

        ImGui.SameLine(0, 24);
        if (ImGui.RadioButton("Vertices", !braceFaceMode)) { braceFaceMode = false; ResetBraceSelection(braceSelectionMesh); }
        ImGui.SameLine();
        if (ImGui.RadioButton("Faces", braceFaceMode)) { braceFaceMode = true; ResetBraceSelection(braceSelectionMesh); }
    }

    private void DrawBraceExtrusionControls()
    {
        if (!braceFaceMode) return;

        ImGui.SeparatorText("Face selection");
        ImGui.TextUnformatted($"{braceSelectedFaces.Count} triangles selected");
        ImGui.TextWrapped("Click a face in a view to select its connected planar region. Ctrl/Shift adds; Alt selects one triangle. Delete removes selected faces.");
        ImGui.InputFloat("Extrusion distance", ref braceExtrusion, 0.01f, 0.1f, "%.3f");
        ImGui.BeginDisabled(braceSelectedFaces.Count == 0);
        if (ImGui.Button("Extrude Face")) ExtrudeBraceFaces();
        if (ImGui.Button("Delete Selected Faces")) DeleteBraceFaces();
        ImGui.EndDisabled();
    }

    private void DeleteBraceFaces()
    {
        if (!CanSelectBraceVertices || !braceFaceMode || braceSelectedFaces.Count == 0) return;

        TryFileOperation(() => {
            var mesh = rideDocument.Edited!.Braces!.Meshes[braceMeshIndex];
            mesh.Validate();
            var count = braceSelectedFaces.Count;
            foreach (var index in braceSelectedFaces.OrderDescending())
                mesh.Triangles.RemoveAt(index);
            braceTriangleIndex = Math.Clamp(braceTriangleIndex, 0, Math.Max(0, mesh.Triangles.Count - 1));
            ResetBraceSelection(mesh);
            rebuild = true;
            status = $"Deleted {count} selected triangles.";
        });
    }

    private void ExtrudeBraceFaces()
    {
        if (!CanSelectBraceVertices || braceSelectedFaces.Count == 0) return;

        TryFileOperation(() => {
            if (!float.IsFinite(braceExtrusion) || braceExtrusion <= 0)
                throw new InvalidDataException("Extrusion distance must be finite and positive.");
            var mesh = rideDocument.Edited!.Braces!.Meshes[braceMeshIndex];
            mesh.Validate();
            var first = mesh.Triangles[braceSelectedFaces.Min()];
            var normal = Vector3.Normalize(BraceFaceNormal(mesh, first));
            var origin = mesh.Vertices[first.A].Position;
            var edges = new Dictionary<(int, int), (int A, int B, int Count)>();
            var capVertices = new HashSet<int>();
            foreach (var index in braceSelectedFaces) {
                var t = mesh.Triangles[index];
                if (Vector3.Dot(Vector3.Normalize(BraceFaceNormal(mesh, t)), normal) < 0.9999f)
                    throw new InvalidDataException("Select a planar face region with consistent outward normals to extrude.");
                foreach (var vertex in new[] { t.A, t.B, t.C }) {
                    if (MathF.Abs(Vector3.Dot(mesh.Vertices[vertex].Position - origin, normal)) > 0.0001f)
                        throw new InvalidDataException("Selected faces must lie in the same plane.");
                    capVertices.Add(vertex);
                }
                foreach (var (a, b) in new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) }) {
                    var key = a < b ? (a, b) : (b, a);
                    if (edges.TryGetValue(key, out var edge)) {
                        if (edge.Count != 1 || edge.A != b || edge.B != a)
                            throw new InvalidDataException("Selected faces must have a consistently wound manifold boundary.");
                        edges[key] = (edge.A, edge.B, 2);
                    }
                    else edges[key] = (a, b, 1);
                }
            }
            var boundary = edges.Values.Where(e => e.Count == 1).ToArray();
            if (boundary.Length == 0) throw new InvalidDataException("Selected faces have no boundary to extrude.");
            var edited = mesh.Clone();
            var moved = new Dictionary<int, int>();
            foreach (var vertex in capVertices) {
                var p = mesh.Vertices[vertex].Position + normal * braceExtrusion;
                moved[vertex] = edited.Vertices.Count;
                edited.Vertices.Add(new BracePoint { X = p.X, Y = p.Y, Z = p.Z });
            }
            foreach (var index in braceSelectedFaces) {
                var t = edited.Triangles[index];
                t.A = moved[t.A]; t.B = moved[t.B]; t.C = moved[t.C];
            }
            foreach (var (a, b, _) in boundary) {
                edited.Triangles.Add(new BraceTriangle { A = a, B = b, C = moved[b] });
                edited.Triangles.Add(new BraceTriangle { A = a, B = moved[b], C = moved[a] });
            }
            var used = edited.Triangles.SelectMany(t => new[] { t.A, t.B, t.C }).ToHashSet();
            for (var i = edited.Vertices.Count - 1; i >= 0; i--) {
                if (!capVertices.Contains(i) || used.Contains(i)) continue;
                edited.Vertices.RemoveAt(i);
                foreach (var t in edited.Triangles) {
                    if (t.A > i) t.A--; if (t.B > i) t.B--; if (t.C > i) t.C--;
                }
            }
            edited.Validate();
            mesh.Vertices = edited.Vertices;
            mesh.Triangles = edited.Triangles;
            SyncBraceFaceVertices(mesh);
            braceDragOrigins.Clear();
            braceDragView = braceMarqueeView = -1;
            rebuild = true;
            status = "Extruded selected faces.";
        });
    }

    private static Vector3 BraceFaceNormal(BraceMesh mesh, BraceTriangle t) => Vector3.Cross(
        mesh.Vertices[t.C].Position - mesh.Vertices[t.A].Position,
        mesh.Vertices[t.B].Position - mesh.Vertices[t.A].Position);
}
