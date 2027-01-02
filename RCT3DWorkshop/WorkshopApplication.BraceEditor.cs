using ImGuiNET;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private int braceMeshIndex;
    private int braceVertexIndex;
    private int braceTriangleIndex;
    private int braceA;
    private int braceB = 1;
    private int braceC = 2;
    private float braceViewScale = 120f;
    private readonly Vector2[] braceViewPan = new Vector2[3];
    private int braceDragView = -1;
    private readonly HashSet<int> braceSelectedVertices = [];
    private readonly Dictionary<int, Vector3> braceDragOrigins = [];
    private BraceMesh? braceSelectionMesh;
    private int braceMarqueeView = -1;
    private Vector2 braceMarqueeStart;
    private bool braceMarqueeAdd;
    private int braceDragAxis;
    private Vector3 braceDragAnchor;
    private bool openBraceMeshPopup;
    private int newBraceShape;
    private Vector3 newBraceSize = new(0.3f, 0.2f, 0.1f);
    private Vector3 newBracePosition;
    private int newBraceEdges = 8;
    private string newBraceName = "";

    private bool CanSelectBraceVertices => editor == 1 && rideEditMode == 1 &&
        rideDocument.Edited?.Braces is { } braces && braceMeshIndex >= 0 && braceMeshIndex < braces.Meshes.Count;

    private void SetBraceVertexSelection(bool all)
    {
        if (!CanSelectBraceVertices) return;
        var mesh = rideDocument.Edited!.Braces!.Meshes[braceMeshIndex];
        if (!ReferenceEquals(braceSelectionMesh, mesh)) ResetBraceSelection(mesh);
        braceSelectedVertices.Clear();
        braceDragOrigins.Clear();
        braceDragView = braceMarqueeView = -1;
        braceDragAxis = 0;
        braceSelectedFaces.Clear();
        if (braceFaceMode) {
            if (all) for (var i = 0; i < mesh.Triangles.Count; i++) braceSelectedFaces.Add(i);
            SyncBraceFaceVertices(mesh);
        }
        else if (all) {
            for (var i = 0; i < mesh.Vertices.Count; i++) braceSelectedVertices.Add(i);
            braceVertexIndex = Math.Clamp(braceVertexIndex, 0, Math.Max(0, mesh.Vertices.Count - 1));
        }
    }

    private void MirrorBraceMesh(int axis)
    {
        if (!CanSelectBraceVertices) return;
        var mesh = rideDocument.Edited!.Braces!.Meshes[braceMeshIndex];
        foreach (var point in mesh.Vertices) {
            if (axis == 0) point.X = -point.X;
            else if (axis == 1) point.Y = -point.Y;
            else point.Z = -point.Z;
        }
        foreach (var triangle in mesh.Triangles) (triangle.B, triangle.C) = (triangle.C, triangle.B);
        braceDragOrigins.Clear();
        braceDragView = braceMarqueeView = -1;
        braceDragAxis = 0;
        rebuild = true;
        status = $"Mirrored mesh across {"XYZ"[axis]} = 0.";
    }

    private void HandleBraceSelectionShortcut()
    {
        var io = ImGui.GetIO();
        if (io.WantTextInput || ImGui.IsAnyItemActive() || discardAction is not null ||
            openDiscardPopup || openRepositoryPopup || openBraceMeshPopup ||
            ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)) return;
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.A, false)) SetBraceVertexSelection(true);
        if (!io.KeyCtrl && !io.KeyAlt && !io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Delete, false)) DeleteBraceFaces();
    }

    private void SelectBraceVertex(int index, bool add = false)
    {
        if (!add) braceSelectedVertices.Clear();
        braceSelectedVertices.Add(index);
        braceVertexIndex = index;
    }

    private void ResetBraceSelection(BraceMesh? mesh)
    {
        if (braceSelectedFaces.Count > 0) rebuild = true;
        braceSelectionMesh = mesh;
        braceSelectedVertices.Clear();
        braceSelectedFaces.Clear();
        braceDragOrigins.Clear();
        braceDragView = braceMarqueeView = -1;
        braceDragAxis = 0;
        if (!braceFaceMode && mesh is not null && mesh.Vertices.Count > 0) {
            braceVertexIndex = Math.Clamp(braceVertexIndex, 0, mesh.Vertices.Count - 1);
            braceSelectedVertices.Add(braceVertexIndex);
        }
    }

    private void DrawBraceControls(RideRailProfile profile)
    {
        var brace = profile.Braces;
        if (brace is null) {
            if (braceSelectionMesh is not null) ResetBraceSelection(null);
            ImGui.TextWrapped("C# braces are used if available; otherwise there are none. A JSON override replaces them on every piece.");
            if (ImGui.Button("Create brace override")) {
                profile.Braces = new BraceProfile();
                braceMeshIndex = braceVertexIndex = braceTriangleIndex = 0;
                rebuild = true;
            }
            return;
        }

        ImGui.SeparatorText("Brace parts");
        ImGui.TextWrapped("Shared geometry; checkboxes control LOD visibility.");
        if (InputDimension("Brace interval", brace.Interval, 0.01f, 100f, out var interval)) {
            brace.Interval = interval;
            rebuild = true;
        }

        braceMeshIndex = Math.Clamp(braceMeshIndex, 0, Math.Max(0, brace.Meshes.Count - 1));
        ImGui.BeginChild("Brace meshes", new Vector2(0, ImGui.GetFrameHeightWithSpacing() * 4), ImGuiChildFlags.Borders);
        for (var i = 0; i < brace.Meshes.Count; i++) {
            var mesh = brace.Meshes[i];
            ImGui.PushID(i);
            var name = string.IsNullOrWhiteSpace(mesh.Name) ? $"Mesh {i + 1}" : mesh.Name;
            if (ImGui.Selectable($"{name} ({mesh.Triangles.Count} triangles)##brace", i == braceMeshIndex,
                    ImGuiSelectableFlags.None, new Vector2(MathF.Max(1, ImGui.GetContentRegionAvail().X - 135), 0)) && i != braceMeshIndex) {
                braceMeshIndex = i;
                braceVertexIndex = braceTriangleIndex = 0;
            }
            ImGui.SameLine();
            var levels = mesh.LodLevels;
            if (DrawLodLevels(ref levels)) { mesh.LodLevels = levels; rebuild = true; }
            ImGui.PopID();
        }
        ImGui.EndChild();
        if (ImGui.Button("Add Mesh")) {
            newBraceName = $"Mesh {brace.Meshes.Count + 1}";
            openBraceMeshPopup = true;
        }
        ImGui.BeginDisabled(brace.Meshes.Count == 0);
        if (ImGui.Button("Duplicate mesh")) {
            brace.Meshes.Add(brace.Meshes[braceMeshIndex].Clone());
            braceMeshIndex = brace.Meshes.Count - 1;
            rebuild = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Remove mesh")) {
            brace.Meshes.RemoveAt(braceMeshIndex);
            braceMeshIndex = Math.Max(0, braceMeshIndex - 1);
            braceVertexIndex = braceTriangleIndex = 0;
            rebuild = true;
        }
        ImGui.EndDisabled();
        var selectedMesh = brace.Meshes.Count != 0 ? brace.Meshes[braceMeshIndex] : null;
        if (!ReferenceEquals(braceSelectionMesh, selectedMesh)) ResetBraceSelection(selectedMesh);
        if (selectedMesh is not null) DrawBraceMeshControls(selectedMesh);
    }

    private static BraceMesh CreateBraceBox(Vector3 size)
    {
        var half = size * 0.5f;
        var mesh = new BraceMesh {
            Vertices = [
                new() { X = -half.X, Y = -half.Y, Z = half.Z },
                new() { X = -half.X, Y = -half.Y, Z = -half.Z },
                new() { X = half.X, Y = -half.Y, Z = -half.Z },
                new() { X = half.X, Y = -half.Y, Z = half.Z },
                new() { X = -half.X, Y = half.Y, Z = half.Z },
                new() { X = -half.X, Y = half.Y, Z = -half.Z },
                new() { X = half.X, Y = half.Y, Z = -half.Z },
                new() { X = half.X, Y = half.Y, Z = half.Z },
            ],
        };
        foreach (var (a, b, c, d) in new[] { (0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (3, 7, 6, 2), (0, 4, 7, 3), (1, 2, 6, 5) }) {
            mesh.Triangles.Add(new BraceTriangle { A = a, B = b, C = c });
            mesh.Triangles.Add(new BraceTriangle { A = a, B = c, C = d });
        }
        return mesh;
    }

    private void DrawBraceMeshControls(BraceMesh mesh)
    {
        DrawBraceExtrusionControls();
        ImGui.SeparatorText("Part properties");
        var name = mesh.Name ?? $"Mesh {braceMeshIndex + 1}";
        if (ImGui.InputText("Part name", ref name, 256)) mesh.Name = string.IsNullOrWhiteSpace(name) ? null : name;
        var smooth = mesh.Smooth;
        if (ImGui.Checkbox("Smooth normals", ref smooth)) { mesh.Smooth = smooth; rebuild = true; }
        var chainLiftOnly = mesh.ChainLiftOnly;
        if (ImGui.Checkbox("Chain lift only", ref chainLiftOnly)) { mesh.ChainLiftOnly = chainLiftOnly; rebuild = true; }
        var station = mesh.Station;
        if (DrawStationCondition(ref station)) { mesh.Station = station; rebuild = true; }
        ImGui.SeparatorText("Material");
        var swatch = (int)mesh.Swatch;
        var swatches = new[] { "Main", "Alternate", "Fixed color", "Support" };
        if (ImGui.Combo("Brace color slot", ref swatch, swatches, swatches.Length)) {
            mesh.Swatch = (TrackRailSwatch)swatch;
            mesh.Color = mesh.Swatch == TrackRailSwatch.None ? mesh.Color ?? "#808080" : null;
            rebuild = true;
        }
        if (mesh.Swatch == TrackRailSwatch.None) {
            var rgba = RailShape.ParseColor(mesh.Color);
            var color = new Vector3(rgba.Red, rgba.Green, rgba.Blue) / 255f;
            if (ImGui.ColorEdit3("Brace color", ref color)) {
                var bytes = Vector3.Clamp(color, Vector3.Zero, Vector3.One) * 255f;
                mesh.Color = $"#{(int)MathF.Round(bytes.X):X2}{(int)MathF.Round(bytes.Y):X2}{(int)MathF.Round(bytes.Z):X2}";
                rebuild = true;
            }
        }
        var roughness = mesh.Roughness / 255f;
        if (ImGui.SliderFloat("Brace roughness", ref roughness, 0, 1, "%.2f", ImGuiSliderFlags.AlwaysClamp)) {
            mesh.Roughness = (byte)MathF.Round(roughness * 255); rebuild = true;
        }
        var metalness = mesh.Metalness / 255f;
        if (ImGui.SliderFloat("Brace metalness", ref metalness, 0, 1, "%.2f", ImGuiSliderFlags.AlwaysClamp)) {
            mesh.Metalness = (byte)MathF.Round(metalness * 255); rebuild = true;
        }

        braceVertexIndex = Math.Clamp(braceVertexIndex, 0, Math.Max(0, mesh.Vertices.Count - 1));
        ImGui.BeginDisabled(braceFaceMode);
        ImGui.SeparatorText("Vertices");
        ImGui.TextDisabled($"{braceSelectedVertices.Count} selected / {mesh.Vertices.Count} total (zero-based)");
        ImGui.BeginChild("Brace vertices", new Vector2(0, ImGui.GetFrameHeightWithSpacing() * 4), ImGuiChildFlags.Borders);
        for (var i = 0; i < mesh.Vertices.Count; i++) {
            var v = mesh.Vertices[i];
            var active = i == braceVertexIndex && braceSelectedVertices.Contains(i) ? "*" : "";
            if (ImGui.Selectable($"{i}{active}: ({v.X:0.###}, {v.Y:0.###}, {v.Z:0.###})##vertex{i}", braceSelectedVertices.Contains(i)))
                SelectBraceVertex(i, ImGui.GetIO().KeyShift || ImGui.GetIO().KeyCtrl);
        }
        ImGui.EndChild();
        if (ImGui.Button("Add vertex")) {
            var point = mesh.Vertices.Count == 0 ? new BracePoint() : mesh.Vertices[braceVertexIndex].Clone();
            mesh.Vertices.Add(point);
            SelectBraceVertex(mesh.Vertices.Count - 1);
            rebuild = true;
        }
        ImGui.SameLine();
        var referenced = mesh.Triangles.Any(t => t.A == braceVertexIndex || t.B == braceVertexIndex || t.C == braceVertexIndex);
        ImGui.BeginDisabled(mesh.Vertices.Count == 0 || !braceSelectedVertices.Contains(braceVertexIndex) || referenced);
        if (ImGui.Button("Remove vertex")) {
            mesh.Vertices.RemoveAt(braceVertexIndex);
            foreach (var t in mesh.Triangles) {
                if (t.A > braceVertexIndex) t.A--;
                if (t.B > braceVertexIndex) t.B--;
                if (t.C > braceVertexIndex) t.C--;
            }
            braceVertexIndex = Math.Max(0, braceVertexIndex - 1);
            ResetBraceSelection(mesh);
            rebuild = true;
        }
        ImGui.EndDisabled();
        if (mesh.Vertices.Count != 0 && braceSelectedVertices.Contains(braceVertexIndex)) {
            var point = mesh.Vertices[braceVertexIndex];
            if (InputDimension("Vertex X", point.X, -RailShape.MaximumOffset, RailShape.MaximumOffset, out var x)) { point.X = x; rebuild = true; }
            if (InputDimension("Vertex Y", point.Y, -RailShape.MaximumOffset, RailShape.MaximumOffset, out var y)) { point.Y = y; rebuild = true; }
            if (InputDimension("Vertex Z", point.Z, -RailShape.MaximumOffset, RailShape.MaximumOffset, out var z)) { point.Z = z; rebuild = true; }
        }

        ImGui.EndDisabled();
        braceTriangleIndex = Math.Clamp(braceTriangleIndex, 0, Math.Max(0, mesh.Triangles.Count - 1));
        ImGui.SeparatorText("Triangles");
        ImGui.BeginChild("Brace triangles", new Vector2(0, ImGui.GetFrameHeightWithSpacing() * 3), ImGuiChildFlags.Borders);
        for (var i = 0; i < mesh.Triangles.Count; i++) {
            var triangle = mesh.Triangles[i];
            if (ImGui.Selectable($"{i}: {triangle.A}, {triangle.B}, {triangle.C}##triangle{i}", braceFaceMode ? braceSelectedFaces.Contains(i) : braceTriangleIndex == i)) {
                braceTriangleIndex = i;
                if (braceFaceMode) SelectBraceFace(mesh, i, ImGui.GetIO().KeyShift || ImGui.GetIO().KeyCtrl, ImGui.GetIO().KeyAlt);
            }
        }
        ImGui.EndChild();
        ImGui.InputInt("A", ref braceA, 1, 1);
        ImGui.InputInt("B", ref braceB, 1, 1);
        ImGui.InputInt("C", ref braceC, 1, 1);
        var canAdd = braceA >= 0 && braceB >= 0 && braceC >= 0 && braceA < mesh.Vertices.Count && braceB < mesh.Vertices.Count && braceC < mesh.Vertices.Count;
        if (canAdd) {
            var a = mesh.Vertices[braceA].Position;
            var b = mesh.Vertices[braceB].Position;
            var c = mesh.Vertices[braceC].Position;
            canAdd = Vector3.Cross(c - a, b - a).LengthSquared() > 1e-12f;
        }
        ImGui.BeginDisabled(!canAdd);
        if (ImGui.Button("Add triangle")) {
            mesh.Triangles.Add(new BraceTriangle { A = braceA, B = braceB, C = braceC });
            braceTriangleIndex = mesh.Triangles.Count - 1;
            rebuild = true;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(mesh.Triangles.Count == 0);
        if (ImGui.Button("Reverse triangle")) {
            var t = mesh.Triangles[braceTriangleIndex];
            (t.B, t.C) = (t.C, t.B);
            rebuild = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Remove triangle")) {
            mesh.Triangles.RemoveAt(braceTriangleIndex);
            braceTriangleIndex = Math.Max(0, braceTriangleIndex - 1);
            if (braceFaceMode) { braceSelectedFaces.Clear(); SyncBraceFaceVertices(mesh); }
            rebuild = true;
        }
        ImGui.EndDisabled();
    }

    private void DrawBraceViews(RideRailProfile profile)
    {
        ImGui.Checkbox("Snap##brace", ref snap);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        var stepNames = snapSteps.Select(step => step.ToString("0.00")).ToArray();
        ImGui.Combo("##Brace snap step", ref snapIndex, stepNames, stepNames.Length);
        ImGui.SameLine();
        ImGui.TextUnformatted("Drag axis arrows to constrain; vertices to move freely; box-select; Shift adds.");
        var brace = profile.Braces;
        var mesh = brace is not null && braceMeshIndex < brace.Meshes.Count ? brace.Meshes[braceMeshIndex] : null;
        if (mesh is not null && !VisibleAtLod(mesh.LodLevels, editLod))
            ImGui.TextUnformatted("Selected mesh is hidden in the preview LOD; its editable geometry is shown below.");
        var railProfiles = GetReferenceRails(profile);
        var available = ImGui.GetContentRegionAvail();
        var spacing = ImGui.GetStyle().ItemSpacing;
        var size = new Vector2(MathF.Max(1, (available.X - spacing.X) * 0.5f), MathF.Max(1, (available.Y - spacing.Y) * 0.5f));
        DrawBraceView(mesh, 0, size, railProfiles, brace);
        ImGui.SameLine();
        DrawBraceView(mesh, 1, size, railProfiles, brace);
        DrawBraceView(mesh, 2, size, railProfiles, brace);
        ImGui.SameLine();
        ImGui.BeginChild("3D quadrant", size, ImGuiChildFlags.Borders, ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar);
        ImGui.TextUnformatted("3D preview");
        DrawPreviewPanel();
        ImGui.EndChild();
    }

    private void DrawBraceView(BraceMesh? mesh, int view, Vector2 size, IReadOnlyList<TrackRailProfileShape> railProfiles, BraceProfile? braces)
    {
        var min = ImGui.GetCursorScreenPos();
        var max = min + size;
        ImGui.InvisibleButton($"Brace view {view}", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        var io = ImGui.GetIO();
        if (ImGui.IsItemActive() && ImGui.IsMouseDown(ImGuiMouseButton.Right) && braceDragView != view && braceMarqueeView != view)
            braceViewPan[view] += io.MouseDelta;
        var origin = min + size * 0.5f + braceViewPan[view];
        if (ImGui.IsItemHovered() && io.MouseWheel != 0 && braceDragView < 0 && braceMarqueeView < 0)
            braceViewScale = Math.Clamp(braceViewScale * MathF.Exp(io.MouseWheel * 0.12f), 25, 1000);
        Vector2 Project(Vector3 p) => view switch {
            0 => new Vector2(p.Z, -p.Y),
            1 => new Vector2(p.X, -p.Z),
            _ => new Vector2(p.X, -p.Y),
        };
        Vector2 Screen(Vector3 p) => origin + Project(p) * braceViewScale;
        Vector3 SelectionCenter() {
            var center = Vector3.Zero;
            if (mesh is not null && braceSelectedVertices.Count > 0) {
                foreach (var index in braceSelectedVertices) center += mesh.Vertices[index].Position;
                center /= braceSelectedVertices.Count;
            }
            return center;
        }
        var gizmoCenter = SelectionCenter();
        var gizmoOffset = io.MousePos - Screen(gizmoCenter);
        var hoveredAxis = mesh is not null && braceSelectedVertices.Count > 0 && ImGui.IsItemHovered()
            ? gizmoOffset.X >= 10 && gizmoOffset.X <= 56 && MathF.Abs(gizmoOffset.Y) <= 6 ? 1
                : gizmoOffset.Y <= -10 && gizmoOffset.Y >= -56 && MathF.Abs(gizmoOffset.X) <= 6 ? 2 : 0
            : 0;
        if (mesh is not null && braceFaceMode && hoveredAxis == 0 && ImGui.IsItemActivated() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            PickBraceFace(mesh, view, Screen, io.MousePos, io.KeyShift || io.KeyCtrl, io.KeyAlt);
        if (mesh is not null && (!braceFaceMode || hoveredAxis != 0) && ImGui.IsItemActivated() && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) {
            var nearest = HandlePixels * 2;
            var selected = -1;
            for (var i = 0; hoveredAxis == 0 && i < mesh.Vertices.Count; i++) {
                var distance = Vector2.Distance(io.MousePos, Screen(mesh.Vertices[i].Position));
                if (distance < nearest || (distance == nearest && selected >= 0 &&
                    (i == braceVertexIndex || (braceSelectedVertices.Contains(i) && !braceSelectedVertices.Contains(selected))))) {
                    nearest = distance;
                    selected = i;
                }
            }
            if (hoveredAxis != 0 || selected >= 0) {
                if (hoveredAxis == 0) {
                    if (!braceSelectedVertices.Contains(selected)) SelectBraceVertex(selected, io.KeyShift || io.KeyCtrl);
                    else braceVertexIndex = selected;
                }
                braceDragAxis = hoveredAxis;
                braceDragAnchor = hoveredAxis == 0 ? mesh.Vertices[braceVertexIndex].Position : gizmoCenter;
                braceDragOrigins.Clear();
                foreach (var index in braceSelectedVertices) braceDragOrigins[index] = mesh.Vertices[index].Position;
                braceDragView = view;
            }
            else {
                braceMarqueeView = view;
                braceMarqueeStart = io.MousePos;
                braceMarqueeAdd = io.KeyShift || io.KeyCtrl;
            }
        }
        if (mesh is not null && ImGui.IsItemActive() && ImGui.IsMouseDown(ImGuiMouseButton.Left) && braceDragView == view && io.MouseDelta != Vector2.Zero) {
            var delta = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left, 0) / braceViewScale;
            var anchor = braceDragAnchor;
            float Movement(float original, float amount, Func<Vector3, float> component) {
                if (amount == 0) return 0;
                var target = original + amount;
                if (snap && amount != 0) target = MathF.Round(target / snapSteps[snapIndex]) * snapSteps[snapIndex];
                var lower = braceDragOrigins.Values.Max(p => -RailShape.MaximumOffset - component(p));
                var upper = braceDragOrigins.Values.Min(p => RailShape.MaximumOffset - component(p));
                return Math.Clamp(target - original, lower, upper);
            }
            var horizontal = braceDragAxis == 2 ? 0 : view == 0 ? Movement(anchor.Z, delta.X, p => p.Z) : Movement(anchor.X, delta.X, p => p.X);
            var vertical = braceDragAxis == 1 ? 0 : view == 1 ? Movement(anchor.Z, -delta.Y, p => p.Z) : Movement(anchor.Y, -delta.Y, p => p.Y);
            foreach (var (index, original) in braceDragOrigins) {
                var p = mesh.Vertices[index];
                if (view == 0) { p.Z = original.Z + horizontal; p.Y = original.Y + vertical; }
                else if (view == 1) { p.X = original.X + horizontal; p.Z = original.Z + vertical; }
                else { p.X = original.X + horizontal; p.Y = original.Y + vertical; }
            }
            rebuild = true;
        }
        if (mesh is not null && braceMarqueeView == view && ImGui.IsMouseReleased(ImGuiMouseButton.Left)) {
            var end = Vector2.Clamp(io.MousePos, min, max);
            var boxMin = Vector2.Min(braceMarqueeStart, end);
            var boxMax = Vector2.Max(braceMarqueeStart, end);
            if (!braceMarqueeAdd) braceSelectedVertices.Clear();
            for (var i = 0; i < mesh.Vertices.Count; i++) {
                var p = Screen(mesh.Vertices[i].Position);
                if (p.X >= boxMin.X && p.X <= boxMax.X && p.Y >= boxMin.Y && p.Y <= boxMax.Y)
                    SelectBraceVertex(i, true);
            }
            braceMarqueeView = -1;
        }
        if (braceDragView == view && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            braceDragView = -1;
            braceDragAxis = 0;
            braceDragOrigins.Clear();
        }
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(min, max, true);
        draw.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(0.08f, 0.09f, 0.11f, 1)));
        var axis = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.3f));
        draw.AddLine(new Vector2(min.X, origin.Y), new Vector2(max.X, origin.Y), axis);
        draw.AddLine(new Vector2(origin.X, min.Y), new Vector2(origin.X, max.Y), axis);
        draw.AddText(min + new Vector2(4, 4), 0xFFFFFFFF, view == 0 ? "X view: Z / Y" : view == 1 ? "Y view: X / Z" : "Z view: X / Y");
        DrawReferenceRails(draw, railProfiles, Screen, view);
        if (braces is not null) {
            var color = ImGui.GetColorU32(new Vector4(0.7f, 0.75f, 0.8f, 0.3f));
            var edges = new HashSet<(Vector2, Vector2)>();
            var vertices = new HashSet<Vector2>();
            foreach (var other in braces.Meshes) {
                if (ReferenceEquals(other, mesh)) continue;
                foreach (var t in other.Triangles) {
                    if (t.A < 0 || t.B < 0 || t.C < 0 || t.A >= other.Vertices.Count || t.B >= other.Vertices.Count || t.C >= other.Vertices.Count) continue;
                    var a = Screen(other.Vertices[t.A].Position); var b = Screen(other.Vertices[t.B].Position); var c = Screen(other.Vertices[t.C].Position);
                    DrawReferenceEdge(draw, edges, a, b, color);
                    DrawReferenceEdge(draw, edges, b, c, color);
                    DrawReferenceEdge(draw, edges, c, a, color);
                }
                foreach (var vertex in other.Vertices) vertices.Add(Screen(vertex.Position));
            }
            foreach (var vertex in vertices) draw.AddCircleFilled(vertex, 3, color);
        }
        if (mesh is not null) {
            if (braceFaceMode) {
                foreach (var index in braceSelectedFaces) {
                    var t = mesh.Triangles[index];
                    draw.AddTriangleFilled(Screen(mesh.Vertices[t.A].Position), Screen(mesh.Vertices[t.B].Position),
                        Screen(mesh.Vertices[t.C].Position), ImGui.GetColorU32(new Vector4(1, 0.75f, 0.2f, 0.35f)));
                }
            }
            foreach (var t in mesh.Triangles) {
                if (t.A < 0 || t.B < 0 || t.C < 0 || t.A >= mesh.Vertices.Count || t.B >= mesh.Vertices.Count || t.C >= mesh.Vertices.Count) continue;
                var color = ImGui.GetColorU32(new Vector4(0.7f, 0.75f, 0.8f, 0.8f));
                var a = Screen(mesh.Vertices[t.A].Position); var b = Screen(mesh.Vertices[t.B].Position); var c = Screen(mesh.Vertices[t.C].Position);
                draw.AddLine(a, b, color); draw.AddLine(b, c, color); draw.AddLine(c, a, color);
            }
            if (braceTriangleIndex < mesh.Triangles.Count) {
                var t = mesh.Triangles[braceTriangleIndex];
                if (t.A >= 0 && t.B >= 0 && t.C >= 0 && t.A < mesh.Vertices.Count && t.B < mesh.Vertices.Count && t.C < mesh.Vertices.Count) {
                    var a = mesh.Vertices[t.A].Position;
                    var b = mesh.Vertices[t.B].Position;
                    var c = mesh.Vertices[t.C].Position;
                    var normal = Vector3.Cross(c - a, b - a);
                    if (normal.LengthSquared() > 1e-12f) {
                        var center = (a + b + c) / 3;
                        draw.AddLine(Screen(center), Screen(center + Vector3.Normalize(normal) * 0.2f),
                            ImGui.GetColorU32(new Vector4(1, 0.9f, 0.1f, 1)), 2);
                    }
                }
            }
            for (var pass = 0; pass < 3; pass++) {
                for (var i = 0; i < mesh.Vertices.Count; i++) {
                    var selected = braceSelectedVertices.Contains(i);
                    var vertexPass = !selected ? 0 : i == braceVertexIndex ? 2 : 1;
                    if (vertexPass != pass) continue;
                    var color = ImGui.GetColorU32(selected ? new Vector4(1, 0.9f, 0.1f, 1) : new Vector4(0.9f, 0.9f, 0.9f, 1));
                    draw.AddCircleFilled(Screen(mesh.Vertices[i].Position), vertexPass == 2 ? 5 : 4, color);
                }
            }
        }
        if (mesh is not null && braceSelectedVertices.Count > 0 && braceMarqueeView < 0) {
            var center = Screen(SelectionCenter());
            var horizontalAxis = view == 0 ? "Z" : "X";
            var verticalAxis = view == 1 ? "Z" : "Y";
            for (var axisIndex = 1; axisIndex <= 2; axisIndex++) {
                var direction = axisIndex == 1 ? Vector2.UnitX : -Vector2.UnitY;
                var perpendicular = new Vector2(-direction.Y, direction.X);
                var tip = center + direction * 48;
                var name = axisIndex == 1 ? horizontalAxis : verticalAxis;
                var highlighted = braceDragView == view ? braceDragAxis == axisIndex : hoveredAxis == axisIndex;
                var color = ImGui.GetColorU32(highlighted ? new Vector4(1, 0.9f, 0.1f, 1) : name switch {
                    "X" => new Vector4(1, 0.3f, 0.3f, 1),
                    "Y" => new Vector4(0.3f, 1, 0.4f, 1),
                    _ => new Vector4(0.3f, 0.6f, 1, 1),
                });
                draw.AddLine(center + direction * 10, tip, color, 2);
                draw.AddTriangleFilled(tip + direction * 6, tip - direction * 4 + perpendicular * 5, tip - direction * 4 - perpendicular * 5, color);
                draw.AddText(center + direction * 64 - new Vector2(4, 7), color, name);
            }
        }
        if (braceMarqueeView == view) {
            var end = Vector2.Clamp(io.MousePos, min, max);
            var boxMin = Vector2.Min(braceMarqueeStart, end);
            var boxMax = Vector2.Max(braceMarqueeStart, end);
            draw.AddRectFilled(boxMin, boxMax, ImGui.GetColorU32(new Vector4(0.3f, 0.6f, 1f, 0.2f)));
            draw.AddRect(boxMin, boxMax, ImGui.GetColorU32(new Vector4(0.3f, 0.6f, 1f, 0.9f)));
        }
        draw.PopClipRect();
    }
}
