using ImGuiNET;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Tracks;
using System.Numerics;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private enum CanvasDrag { None, Move, Resize, Point, Pan }

    private const float HandlePixels = 6;
    private static readonly float[] snapSteps = [0.01f, 0.02f, 0.05f, 0.1f];

    private RideProfileDocument[] rideDocuments = EditableTrackDefinition.All.Select(definition => new RideProfileDocument { Definition = definition }).ToArray();
    private int trackDefinitionIndex;
    private RideProfileDocument rideDocument => rideDocuments[trackDefinitionIndex];
    private int editLod;
    private int selectedShape;
    private int selectedPoint;
    private int rideEditMode;
    private int previewPiece;
    private int previewVariant;
    private string? profileVariant;
    private RideRailProfile? variantSelectionProfile;
    private bool previewChainLift;
    private bool previewStation;
    private bool snap = true;
    private int snapIndex;
    private float canvasScale = 240;
    private Vector2 canvasPan;
    private CanvasDrag canvasDrag;
    private RailShape? dragOrigin;
    private float dragSign = 1;


    private void DrawRideEditor()
    {
        var modes = new[] { "Rails", "Braces" };
        for (var mode = 0; mode < modes.Length; mode++) {
            if (mode != 0) ImGui.SameLine();
            var active = rideEditMode == mode;
            if (active) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive]);
            if (ImGui.Button(modes[mode], new Vector2(90, 0)) && !active) {
                rideEditMode = mode;
                profileVariant = null;
                canvasDrag = CanvasDrag.None;
                ResetHistory();
                rebuild = true;
            }

            if (active) ImGui.PopStyleColor();
        }
        ImGui.SameLine(0, 24);
        DrawLodSelector();
        DrawBraceFaceToolbar();
        ImGui.Separator();
        ImGui.BeginChild("Ride controls", new Vector2(360, 0), ImGuiChildFlags.Borders);
        ImGui.SeparatorText("Track Editor");
        var trackOrder = Enumerable.Range(0, rideDocuments.Length)
            .OrderBy(index => rideDocuments[index].Definition.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var trackNames = trackOrder.Select(index => rideDocuments[index].Definition.Name + (rideDocuments[index].IsDirty ? " *" : "")).ToArray();
        var selectedTrack = Array.IndexOf(trackOrder, trackDefinitionIndex);
        if (ImGui.Combo("Track", ref selectedTrack, trackNames, trackNames.Length)) {
            var target = trackOrder[selectedTrack];
            if (target != trackDefinitionIndex) RequestDiscard(rideDocument.IsDirty, () => {
                rideDocument.DiscardChanges();
                trackDefinitionIndex = target;
                selectedShape = 0;
                selectedPoint = 0;
                profileVariant = null;
                variantSelectionProfile = null;
                canvasDrag = CanvasDrag.None;
                ResetHistory();
                rebuild = true;
                framePreview = true;
                previewReady = false;
            });
        }
        if (rideDocument.Edited is { } profile) {
            if (rideDocument.SourcePath is { } sourcePath) {
                ImGui.TextDisabled("Source definition");
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(sourcePath);
            }
            if (rideEditMode == 0)
                DrawProfileVariantSelector(profile);
            if (profileVariant is null)
                DrawRidePreviewOptions();
            else
                ImGui.TextWrapped("Named variant preview is unavailable: the track builder must select it for an actual piece.");
            if (rideEditMode == 0)
                DrawShapeList(profile);
            else
                DrawBraceControls(profile);
            ImGui.TextUnformatted(rideDocument.IsDirty ? "Unsaved changes" : "No unsaved changes");
        }
        ImGui.EndChild();

        ImGui.SameLine();
        ImGui.BeginGroup();
        if (rideDocument.Edited is { } edited) {
            if (rideEditMode == 0) {
                DrawCanvas(SelectedProfileShapes(edited));
                if (profileVariant is null)
                    DrawPreviewPanel();
                else
                    previewReady = false;
            }
            else {
                DrawBraceViews(edited);
            }
        }
        ImGui.EndGroup();

        if (rebuild && rideDocument.Edited is not null && profileVariant is null)
            RebuildRidePreview();
    }

    private List<RailShape> SelectedProfileShapes(RideRailProfile profile) =>
        profileVariant is null ? profile.Shapes : profile.Variants![profileVariant].Shapes;

    private void DrawProfileVariantSelector(RideRailProfile profile)
    {
        if (!ReferenceEquals(profile, variantSelectionProfile)) {
            variantSelectionProfile = profile;
            profileVariant = null;
            selectedShape = 0;
            selectedPoint = 0;
            canvasDrag = CanvasDrag.None;
        }

        var names = profile.Variants?.Keys.ToArray() ?? [];
        var choices = names.Select(name => "Variant: " + name).Prepend("Default").ToArray();
        var selected = profileVariant is null ? 0 : Array.IndexOf(names, profileVariant) + 1;
        if (ImGui.Combo("Profile", ref selected, choices, choices.Length)) {
            profileVariant = selected == 0 ? null : names[selected - 1];
            selectedShape = 0;
            selectedPoint = 0;
            canvasDrag = CanvasDrag.None;
            rebuild = true;
            previewReady = false;
        }
    }

    private void RebuildRidePreview()
    {
        var definition = rideDocument.Definition;
        var ride = rides.First(item => item.RideType == definition.PreviewRide);
        var profile = rideDocument.Edited!;
        ride = TrackPreview.WithTrack(ride, (track, lod) => definition.Build(track, lod, profile));
        RebuildPreview((out count) => HighlightBracePreviewFaces(BuildRidePreviewMesh(ride, out count)));
    }

    private TrackVariant[] RidePreviewVariants => previewPiece <= TrackPart.All.Length
        ? TrackPart.All[previewPiece - 1].Variants
        : TrackTurnPreview.All[previewPiece - TrackPart.All.Length - 1].Variants;

    private TrackMeshData BuildRidePreviewMesh(TrackRideConfiguration ride, out int triangles)
    {
        if (previewPiece == 0)
            return TrackPreview.BuildFlat(ride, out triangles, editLod, previewChainLift, previewStation);

        var index = previewPiece - 1;
        if (index >= TrackPart.All.Length) {
            var turn = TrackTurnPreview.All[index - TrackPart.All.Length];
            return TrackPreview.BuildTurn(turn, turn.Variants[previewVariant], ride, out triangles, editLod, previewChainLift);
        }

        var part = TrackPart.All[index];
        var shape = documents[index].Edited ?? throw new InvalidDataException("No track shape loaded for preview.");
        return TrackPreview.Build(part, shape, part.Variants[previewVariant], ride, out triangles, editLod, previewChainLift);
    }

    private void DrawShapeList(RideRailProfile profile)
    {
        var shapes = SelectedProfileShapes(profile);
        ImGui.TextWrapped("Parts are shared; checkboxes select LOD visibility. Hidden parts remain editable on the canvas.");

        selectedShape = Math.Clamp(selectedShape, 0, Math.Max(0, shapes.Count - 1));
        ImGui.BeginChild("Shapes", new Vector2(0, 110), ImGuiChildFlags.Borders);
        for (var i = 0; i < shapes.Count; i++) {
            var item = shapes[i];
            var details = item.Type == RailShapeType.Polyline
                ? $", {(item.Closed!.Value ? "closed" : "open")}, {item.Points!.Count} points"
                : "";
            var flags = (item.Mirror ? ", mirrored" : "") + (item.ChainLiftOnly ? ", chain lift" : "");
            var name = string.IsNullOrWhiteSpace(item.Name) ? $"{i + 1}. {item.Type}" : item.Name;
            ImGui.PushID(i);
            if (ImGui.Selectable($"{name}{details}{flags}##shape", selectedShape == i,
                    ImGuiSelectableFlags.None, new Vector2(MathF.Max(1, ImGui.GetContentRegionAvail().X - 135), 0))) {
                if (selectedShape != i) selectedPoint = 0;
                selectedShape = i;
            }
            ImGui.SameLine();
            var levels = item.LodLevels;
            if (DrawLodLevels(ref levels)) { item.LodLevels = levels; rebuild = true; }
            ImGui.PopID();
        }
        ImGui.EndChild();

        if (ImGui.Button("Add circle"))
            AddShape(shapes, new RailShape { Type = RailShapeType.Circle, X = 0, Y = 0, Radius = 0.1f, Segments = 6 });
        ImGui.SameLine();
        if (ImGui.Button("Add box"))
            AddShape(shapes, new RailShape { Type = RailShapeType.Box, X = 0, Y = 0, Width = 0.2f, Height = 0.1f });
        ImGui.SameLine();
        if (ImGui.Button("Add polyline"))
            AddShape(shapes, new RailShape {
                Type = RailShapeType.Polyline, X = 0, Y = 0, Closed = true,
                Points = [new() { X = 0, Y = 0.1f }, new() { X = -0.1f, Y = -0.05f }, new() { X = 0.1f, Y = -0.05f }],
            });
        ImGui.BeginDisabled(shapes.Count == 0);
        if (ImGui.Button("Duplicate")) {
            var copy = shapes[selectedShape].Clone();
            copy.X = Math.Clamp(copy.X + 0.1f, -RailShape.MaximumOffset, RailShape.MaximumOffset);
            AddShape(shapes, copy);
        }
        ImGui.SameLine();
        if (ImGui.Button("Remove")) {
            shapes.RemoveAt(selectedShape);
            selectedShape = Math.Max(0, selectedShape - 1);
            selectedPoint = 0;
            canvasDrag = CanvasDrag.None;
            rebuild = true;
        }
        ImGui.EndDisabled();

        if (selectedShape < shapes.Count)
            DrawShapeFields(shapes[selectedShape]);
        ImGui.Separator();
    }

    private void AddShape(List<RailShape> shapes, RailShape shape)
    {
        shapes.Add(shape);
        selectedShape = shapes.Count - 1;
        selectedPoint = 0;
        rebuild = true;
    }

    private static bool InputDimension(string label, float current, float minimum, float maximum, out float value)
    {
        value = current;
        if (!ImGui.InputFloat(label, ref value, 0.01f, 0.1f, "%.3f") || !float.IsFinite(value))
            return false;

        value = Math.Clamp(value, minimum, maximum);
        return value != current;
    }

    private void DrawLodSelector()
    {
        for (var lod = 0; lod < TrackLod.Count; lod++) {
            if (lod != 0) ImGui.SameLine();
            var active = editLod == lod;
            if (active) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive]);
            if (ImGui.Button($"LOD {lod}", new Vector2(65, 0)) && !active) {
                editLod = lod;
                canvasDrag = CanvasDrag.None;
                braceDragView = braceMarqueeView = -1;
                braceDragAxis = 0;
                braceDragOrigins.Clear();
                rebuild = true;
            }
            if (active) ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Preview detail level; part visibility is controlled by its LOD checkboxes.");
        }
    }

    private static bool VisibleAtLod(List<int>? levels, int lod) => levels is null || levels.Contains(lod);

    private static bool DrawLodLevels(ref List<int>? levels)
    {
        var enabled = new bool[TrackLod.Count];
        for (var lod = 0; lod < enabled.Length; lod++) enabled[lod] = VisibleAtLod(levels, lod);
        var changed = false;
        for (var lod = 0; lod < enabled.Length; lod++) {
            if (lod != 0) ImGui.SameLine();
            if (ImGui.Checkbox($"{lod}##lod{lod}", ref enabled[lod])) changed = true;
        }
        if (changed)
            levels = enabled.All(value => value) ? null : Enumerable.Range(0, enabled.Length).Where(lod => enabled[lod]).ToList();
        return changed;
    }

    private static T? GetLodOverride<T>(List<T?>? values, int lod) where T : struct =>
        values is not null && lod < values.Count ? values[lod] : null;

    private static List<T?>? SetLodOverride<T>(List<T?>? values, int lod, T? value) where T : struct
    {
        var result = values?.ToList() ?? [];
        while (result.Count < TrackLod.Count) result.Add(null);
        result[lod] = value;
        return result.All(item => item is null) ? null : result;
    }

    private void DrawSegmentOverride(RailShape shape)
    {
        var value = GetLodOverride(shape.LodSegments, editLod);
        var enabled = value.HasValue;
        if (ImGui.Checkbox($"Override segments for LOD {editLod}", ref enabled)) {
            shape.LodSegments = SetLodOverride(shape.LodSegments, editLod, enabled ? shape.Segments : null);
            value = GetLodOverride(shape.LodSegments, editLod);
            rebuild = true;
        }
        if (value is not { } segments) {
            ImGui.TextUnformatted($"Inherited segments: {shape.Segments}");
            return;
        }
        if (ImGui.InputInt("LOD segments", ref segments, 1, 1)) {
            shape.LodSegments = SetLodOverride(shape.LodSegments, editLod, (int?)Math.Clamp(segments, RailShape.MinimumSegments, RailShape.MaximumSegments));
            rebuild = true;
        }
    }

    private void DrawCornerRadiusOverride(RailShape shape)
    {
        var value = GetLodOverride(shape.LodCornerRadii, editLod);
        var enabled = value.HasValue;
        if (ImGui.Checkbox($"Override corner radius for LOD {editLod}", ref enabled)) {
            shape.LodCornerRadii = SetLodOverride(shape.LodCornerRadii, editLod, enabled ? shape.CornerRadius ?? 0 : (float?)null);
            value = GetLodOverride(shape.LodCornerRadii, editLod);
            rebuild = true;
        }
        if (value is not { } radius) {
            ImGui.TextUnformatted($"Inherited corner radius: {shape.CornerRadius ?? 0:0.###}");
            return;
        }
        if (InputDimension("LOD corner radius", radius, 0, MaximumBoxCornerRadius(shape), out var updated)) {
            shape.LodCornerRadii = SetLodOverride(shape.LodCornerRadii, editLod, (float?)updated);
            rebuild = true;
        }
    }

    private void DrawShapeFields(RailShape shape)
    {
        var name = shape.Name ?? $"{selectedShape + 1}. {shape.Type}";
        if (ImGui.InputText("Part name", ref name, 256)) shape.Name = string.IsNullOrWhiteSpace(name) ? null : name;
        if (InputDimension("X", shape.X, -RailShape.MaximumOffset, RailShape.MaximumOffset, out var x)) {
            shape.X = x;
            rebuild = true;
        }
        if (InputDimension("Y", shape.Y, -RailShape.MaximumOffset, RailShape.MaximumOffset, out var y)) {
            shape.Y = y;
            rebuild = true;
        }

        if (shape.Type == RailShapeType.Circle) {
            if (InputDimension("Radius", shape.Radius!.Value, RailShape.MinimumRadius, RailShape.MaximumRadius, out var radius)) {
                shape.Radius = radius;
                rebuild = true;
            }
            var segments = shape.Segments!.Value;
            if (ImGui.InputInt("Segments", ref segments, 1, 1)) {
                shape.Segments = Math.Clamp(segments, RailShape.MinimumSegments, RailShape.MaximumSegments);
                rebuild = true;
            }
            DrawSegmentOverride(shape);
        }
        else if (shape.Type == RailShapeType.Box) {
            if (InputDimension("Width", shape.Width!.Value, RailShape.MinimumSize, RailShape.MaximumSize, out var width)) {
                shape.Width = width;
                ClampBoxCornerRadius(shape);
                rebuild = true;
            }
            if (InputDimension("Height", shape.Height!.Value, RailShape.MinimumSize, RailShape.MaximumSize, out var height)) {
                shape.Height = height;
                ClampBoxCornerRadius(shape);
                rebuild = true;
            }
            if (InputDimension("Corner radius", shape.CornerRadius ?? 0, 0, MaximumBoxCornerRadius(shape), out var cornerRadius)) {
                shape.CornerRadius = cornerRadius == 0 ? null : cornerRadius;
                rebuild = true;
            }
            DrawCornerRadiusOverride(shape);
        }
        else {
            DrawPointFields(shape);
        }

        var swatch = (int)shape.Swatch;
        var swatchNames = new[] { "Main", "Alternate", "Fixed color", "Support" };
        if (ImGui.Combo("Color slot", ref swatch, swatchNames, swatchNames.Length)) {
            shape.Swatch = (TrackRailSwatch)swatch;
            shape.Color = shape.Swatch == TrackRailSwatch.None ? shape.Color ?? "#808080" : null;
            rebuild = true;
        }
        if (shape.Swatch == TrackRailSwatch.None) {
            var rgba = RailShape.ParseColor(shape.Color);
            var color = new Vector3(rgba.Red, rgba.Green, rgba.Blue) / 255f;
            if (ImGui.ColorEdit3("Color", ref color)) {
                var bytes = Vector3.Clamp(color, Vector3.Zero, Vector3.One) * 255f;
                shape.Color = $"#{(int)MathF.Round(bytes.X):X2}{(int)MathF.Round(bytes.Y):X2}{(int)MathF.Round(bytes.Z):X2}";
                rebuild = true;
            }
        }

        var roughness = shape.Roughness / 255f;
        if (ImGui.SliderFloat("Roughness", ref roughness, 0, 1, "%.2f", ImGuiSliderFlags.AlwaysClamp)) {
            shape.Roughness = (byte)MathF.Round(roughness * 255);
            rebuild = true;
        }
        var metalness = shape.Metalness / 255f;
        if (ImGui.SliderFloat("Metalness", ref metalness, 0, 1, "%.2f", ImGuiSliderFlags.AlwaysClamp)) {
            shape.Metalness = (byte)MathF.Round(metalness * 255);
            rebuild = true;
        }

        var mirror = shape.Mirror;
        if (ImGui.Checkbox("Mirror", ref mirror)) {
            shape.Mirror = mirror;
            rebuild = true;
        }
        ImGui.SameLine();
        var chainLiftOnly = shape.ChainLiftOnly;
        if (ImGui.Checkbox("Chain lift only", ref chainLiftOnly)) {
            shape.ChainLiftOnly = chainLiftOnly;
            rebuild = true;
        }
        var station = shape.Station;
        if (DrawStationCondition(ref station)) {
            shape.Station = station;
            rebuild = true;
        }
    }

    private static bool DrawStationCondition(ref bool? station)
    {
        var selection = station is null ? 0 : station.Value ? 1 : 2;
        var names = new[] { "Any piece", "Station only", "Non-station only" };
        if (!ImGui.Combo("Station condition", ref selection, names, names.Length)) return false;
        station = selection == 0 ? null : selection == 1;
        return true;
    }

    private static float MaximumBoxCornerRadius(RailShape shape) => MathF.Min(shape.Width!.Value, shape.Height!.Value) * 0.499f;

    private static void ClampBoxCornerRadius(RailShape shape)
    {
        if (shape.CornerRadius is { } radius)
            shape.CornerRadius = MathF.Min(radius, MaximumBoxCornerRadius(shape));
        if (shape.LodCornerRadii is { } radii)
            shape.LodCornerRadii = radii.Select(value => value is { } r ? (float?)MathF.Min(r, MaximumBoxCornerRadius(shape)) : null).ToList();
    }

    private void DrawPointFields(RailShape shape)
    {
        var points = shape.Points!;
        var closed = shape.Closed!.Value;
        selectedPoint = Math.Clamp(selectedPoint, 0, points.Count - 1);

        // Closing needs three points, and the closing edge cannot be zero-length.
        ImGui.BeginDisabled(!closed && (points.Count < RailShape.MinimumPoints(true) || SamePosition(points[0], points[^1])));
        if (ImGui.Checkbox("Closed", ref closed)) {
            shape.Closed = closed;
            rebuild = true;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Reverse facing")) {
            points.Reverse();
            selectedPoint = points.Count - 1 - selectedPoint;
            rebuild = true;
        }

        ImGui.BeginChild("Points", new Vector2(0, 110), ImGuiChildFlags.Borders);
        for (var i = 0; i < points.Count; i++) {
            if (ImGui.Selectable($"{i + 1}. ({points[i].X:0.###}, {points[i].Y:0.###})##point{i}", selectedPoint == i))
                selectedPoint = i;
        }
        ImGui.EndChild();

        ImGui.BeginDisabled(points.Count >= RailShape.MaximumPoints);
        if (ImGui.Button("Insert point after")) {
            InsertPoint(points, closed);
            rebuild = true;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!CanRemovePoint(points, closed, selectedPoint));
        if (ImGui.Button("Remove point")) {
            points.RemoveAt(selectedPoint);
            selectedPoint = Math.Max(0, selectedPoint - 1);
            rebuild = true;
        }
        ImGui.EndDisabled();

        var point = points[selectedPoint];
        if (InputDimension("Point X", point.X, -RailShape.MaximumOffset, RailShape.MaximumOffset, out var x))
            TrySetPoint(shape, selectedPoint, x, point.Y);

        if (InputDimension("Point Y", point.Y, -RailShape.MaximumOffset, RailShape.MaximumOffset, out var y))
            TrySetPoint(shape, selectedPoint, point.X, y);
    }

    private static bool SamePosition(RailPoint a, RailPoint b) => a.X == b.X && a.Y == b.Y;

    private void InsertPoint(List<RailPoint> points, bool closed)
    {
        var current = points[selectedPoint];
        var position = new Vector2(current.X, current.Y);

        if (closed || selectedPoint < points.Count - 1) {
            var next = points[(selectedPoint + 1) % points.Count];
            position = (position + new Vector2(next.X, next.Y)) * 0.5f;
        }
        else {
            var previous = points[selectedPoint - 1];
            var step = Vector2.Normalize(position - new Vector2(previous.X, previous.Y)) * 0.1f;
            var extended = Vector2.Clamp(position + step,
                new Vector2(-RailShape.MaximumOffset), new Vector2(RailShape.MaximumOffset));
            position = extended != position ? extended : position - step * 0.5f;
        }

        points.Insert(++selectedPoint, new RailPoint { X = position.X, Y = position.Y });
    }

    private static bool CanRemovePoint(List<RailPoint> points, bool closed, int index)
    {
        if (points.Count <= RailShape.MinimumPoints(closed)) return false;
        if (!closed && (index == 0 || index == points.Count - 1)) return true;
        return !SamePosition(points[(index + points.Count - 1) % points.Count], points[(index + 1) % points.Count]);
    }

    // Rejects moves which would collapse an adjacent edge.
    private void TrySetPoint(RailShape shape, int index, float x, float y)
    {
        var points = shape.Points!;
        var point = new RailPoint { X = x, Y = y };
        var closed = shape.Closed!.Value;
        if ((closed || index > 0) && SamePosition(point, points[(index + points.Count - 1) % points.Count])) return;
        if ((closed || index < points.Count - 1) && SamePosition(point, points[(index + 1) % points.Count])) return;
        points[index] = point;
        rebuild = true;
    }

    private void DrawRidePreviewOptions()
    {
        var pieceNames = TrackPart.All.Select(part => part.Name)
            .Concat(TrackTurnPreview.All.Select(turn => turn.Name)).Prepend("Flat").ToArray();
        if (ImGui.Combo("Piece", ref previewPiece, pieceNames, pieceNames.Length)) {
            previewVariant = 0;
            rebuild = true;
            framePreview = true;
        }
        if (previewPiece > 0) {
            var variantNames = RidePreviewVariants.Select(item => item.Name).ToArray();
            if (ImGui.Combo("Variant", ref previewVariant, variantNames, variantNames.Length)) {
                rebuild = true;
                framePreview = true;
            }
        }
        if (ImGui.Checkbox("Chain lift", ref previewChainLift)) rebuild = true;
        if (previewPiece == 0 && ImGui.Checkbox("Station piece", ref previewStation)) rebuild = true;
        ImGui.Separator();
    }

    // Canvas +X is screen right when looking along the direction of travel, matching the preview's "Along track" view.
    private void DrawCanvas(List<RailShape> shapes)
    {
        ImGui.Checkbox("Snap", ref snap);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        var stepNames = snapSteps.Select(step => step.ToString("0.00")).ToArray();
        ImGui.Combo("##Snap step", ref snapIndex, stepNames, stepNames.Length);
        ImGui.SameLine();
        if (ImGui.Button("Reset canvas")) {
            canvasScale = 240;
            canvasPan = Vector2.Zero;
        }
        ImGui.SameLine();
        ImGui.TextUnformatted("Cross-section, looking along the track. Drag to move; drag square handles to resize or edit points.");

        var available = ImGui.GetContentRegionAvail();
        var size = Vector2.Max(new Vector2(available.X, available.Y * 0.5f), new Vector2(100, 100));
        var minimum = ImGui.GetCursorScreenPos();
        var maximum = minimum + size;
        ImGui.InvisibleButton("Cross-section", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);

        var io = ImGui.GetIO();
        var origin = minimum + size * 0.5f + canvasPan;
        Vector2 ToScreen(float x, float y) => origin + new Vector2(x, -y) * canvasScale;

        if (ImGui.IsItemHovered() && io.MouseWheel != 0) {
            var scale = Math.Clamp(canvasScale * MathF.Exp(io.MouseWheel * 0.12f), 40, 2000);
            canvasPan += (io.MousePos - origin) * (1 - scale / canvasScale);
            canvasScale = scale;
            origin = minimum + size * 0.5f + canvasPan;
        }

        if (ImGui.IsItemActivated()) {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Right))
                canvasDrag = CanvasDrag.Pan;
            else
                BeginShapeDrag(shapes, io.MousePos, ToScreen);
        }
        if (!ImGui.IsItemActive())
            canvasDrag = CanvasDrag.None;
        else if (canvasDrag == CanvasDrag.Pan)
            canvasPan += io.MouseDelta;
        else if (canvasDrag != CanvasDrag.None && selectedShape < shapes.Count && io.MouseDelta != Vector2.Zero)
            DragShape(shapes[selectedShape], ImGui.GetMouseDragDelta(ImGuiMouseButton.Left, 0));

        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(minimum, maximum, true);
        draw.AddRectFilled(minimum, maximum, ImGui.GetColorU32(new Vector4(0.08f, 0.09f, 0.11f, 1)));

        const float gridStep = 0.1f;
        var gridColor = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.07f));
        var axisColor = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.35f));
        for (var i = (int)MathF.Floor((minimum.X - origin.X) / (gridStep * canvasScale)); ; i++) {
            var x = origin.X + i * gridStep * canvasScale;
            if (x > maximum.X) break;
            draw.AddLine(new Vector2(x, minimum.Y), new Vector2(x, maximum.Y), i == 0 ? axisColor : gridColor);
        }
        for (var i = (int)MathF.Floor((minimum.Y - origin.Y) / (gridStep * canvasScale)); ; i++) {
            var y = origin.Y + i * gridStep * canvasScale;
            if (y > maximum.Y) break;
            draw.AddLine(new Vector2(minimum.X, y), new Vector2(maximum.X, y), i == 0 ? axisColor : gridColor);
        }

        DrawReferenceBraces(draw, rideDocument.Edited!, p => ToScreen(p.X, p.Y));

        for (var i = 0; i < shapes.Count; i++) {
            var shape = shapes[i];
            var color = shape.Swatch switch {
                TrackRailSwatch.Main => new Vector4(0.86f, 0.39f, 0.18f, 1),
                TrackRailSwatch.Alternate => new Vector4(0.86f, 0.9f, 0.94f, 1),
                TrackRailSwatch.Support => new Vector4(0.55f, 0.55f, 0.55f, 1),
                _ => ToColor(RailShape.ParseColor(shape.Color)),
            };
            var isStation = previewPiece == 0 && previewStation;
            color.W = !VisibleAtLod(shape.LodLevels, editLod) || (shape.ChainLiftOnly && !previewChainLift) || (shape.Station is { } station && station != isStation) ? 0.2f : 0.65f;
            var fill = ImGui.GetColorU32(color);
            var outline = ImGui.GetColorU32(i == selectedShape ? new Vector4(1, 0.9f, 0.1f, 1) : new Vector4(1, 1, 1, 0.6f));

            if (shape.Type == RailShapeType.Polyline) {
                DrawPolyline(1);
                if (shape.Mirror) DrawPolyline(-1);
            }
            else {
                DrawShape(shape.X);
                if (shape.Mirror && shape.X != 0) DrawShape(-shape.X);
            }

            // Polylines may be concave or open, so they are stroked rather than filled.
            void DrawPolyline(float sign) {
                var points = GetScreenPoints(shape, sign, ToScreen);
                var flags = shape.Closed!.Value ? ImDrawFlags.Closed : ImDrawFlags.None;
                draw.AddPolyline(ref points[0], points.Length, fill, flags, 5);
                draw.AddPolyline(ref points[0], points.Length, outline, flags, 1.5f);
                if (i != selectedShape) return;

                // Ticks show the side each edge faces.
                for (var edge = 0; edge < (shape.Closed!.Value ? points.Length : points.Length - 1); edge++) {
                    var a = points[edge];
                    var b = points[(edge + 1) % points.Length];
                    var direction = b - a;
                    if (direction.LengthSquared() <= float.Epsilon) continue;
                    // Screen Y points down, and reflection swaps the facing of the drawn order.
                    var normal = Vector2.Normalize(new Vector2(-direction.Y, direction.X)) * sign;
                    var middle = (a + b) * 0.5f;
                    draw.AddLine(middle, middle + normal * 10, outline, 1.5f);
                }
            }

            void DrawShape(float x) {
                var center = ToScreen(x, shape.Y);
                if (shape.Type == RailShapeType.Circle) {
                    var radius = shape.Radius!.Value * canvasScale;

                    // Same vertex placement as the swept mesh.
                    var segments = GetLodOverride(shape.LodSegments, editLod) ?? shape.Segments!.Value;
                    var points = new Vector2[segments];
                    for (var p = 0; p < points.Length; p++) {
                        var angle = MathF.PI * 0.5f + MathF.Tau * p / points.Length;
                        points[p] = center + new Vector2(MathF.Cos(angle), -MathF.Sin(angle)) * radius;
                    }

                    draw.AddConvexPolyFilled(ref points[0], points.Length, fill);
                    draw.AddPolyline(ref points[0], points.Length, outline, ImDrawFlags.Closed, 1.5f);
                }
                else {
                    var half = new Vector2(shape.Width!.Value, shape.Height!.Value) * 0.5f * canvasScale;
                    var radius = (GetLodOverride(shape.LodCornerRadii, editLod) ?? shape.CornerRadius ?? 0) * canvasScale;
                    draw.AddRectFilled(center - half, center + half, fill, radius);
                    draw.AddRect(center - half, center + half, outline, radius);
                }
            }
        }

        if (selectedShape < shapes.Count) {
            var selected = shapes[selectedShape];
            var handleColor = ImGui.GetColorU32(new Vector4(1, 0.9f, 0.1f, 1));

            if (selected.Type == RailShapeType.Polyline) {
                var points = GetScreenPoints(selected, 1, ToScreen);

                for (var p = 0; p < points.Length; p++) {
                    var half = new Vector2(p == selectedPoint ? HandlePixels : HandlePixels * 0.5f);
                    draw.AddRectFilled(points[p] - half, points[p] + half, handleColor);
                }

                draw.AddCircle(ToScreen(selected.X, selected.Y), 4, handleColor);
            }
            else {
                var handle = GetResizeHandle(selected, ToScreen);
                draw.AddRectFilled(handle - new Vector2(HandlePixels), handle + new Vector2(HandlePixels), handleColor);
            }
        }

        draw.PopClipRect();
    }

    private static Vector4 ToColor(TrackRgba8 color) => new Vector4(color.Red, color.Green, color.Blue, color.Alpha) / 255f;

    private static Vector2 GetResizeHandle(RailShape shape, Func<float, float, Vector2> toScreen) =>
        shape.Type == RailShapeType.Circle
            ? toScreen(shape.X + shape.Radius!.Value, shape.Y)
            : toScreen(shape.X + shape.Width!.Value * 0.5f, shape.Y + shape.Height!.Value * 0.5f);

    private static Vector2[] GetScreenPoints(RailShape shape, float sign, Func<float, float, Vector2> toScreen) =>
        shape.Points!.Select(point => toScreen((shape.X + point.X) * sign, shape.Y + point.Y)).ToArray();

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        var segment = b - a;
        var lengthSquared = segment.LengthSquared();
        var t = lengthSquared > 0 ? Math.Clamp(Vector2.Dot(point - a, segment) / lengthSquared, 0, 1) : 0;
        return Vector2.Distance(point, a + segment * t);
    }

    private void BeginShapeDrag(List<RailShape> shapes, Vector2 mouse, Func<float, float, Vector2> toScreen)
    {
        canvasDrag = CanvasDrag.None;
        dragSign = 1;

        if (selectedShape < shapes.Count && shapes[selectedShape] is { Type: RailShapeType.Polyline } polyline) {
            foreach (var sign in polyline.Mirror ? new[] { 1f, -1f } : [1f]) {
                var points = GetScreenPoints(polyline, sign, toScreen);

                for (var p = 0; p < points.Length; p++) {
                    var offset = Vector2.Abs(mouse - points[p]);
                    if (offset.X > HandlePixels || offset.Y > HandlePixels) continue;

                    selectedPoint = p;
                    dragSign = sign;
                    canvasDrag = CanvasDrag.Point;
                    dragOrigin = polyline.Clone();
                    return;
                }
            }
        }
        else if (selectedShape < shapes.Count) {
            var offset = Vector2.Abs(mouse - GetResizeHandle(shapes[selectedShape], toScreen));

            if (offset.X <= HandlePixels && offset.Y <= HandlePixels) {
                canvasDrag = CanvasDrag.Resize;
                dragOrigin = shapes[selectedShape].Clone();
                return;
            }
        }

        // The smallest shape under the cursor wins, so nested shapes remain selectable.
        var bestArea = float.MaxValue;

        for (var i = 0; i < shapes.Count; i++) {
            var shape = shapes[i];

            if (shape.Type == RailShapeType.Polyline) {
                // An edge hit is precise, so it takes priority over enclosing shapes.
                foreach (var sign in shape.Mirror ? new[] { 1f, -1f } : [1f]) {
                    var points = GetScreenPoints(shape, sign, toScreen);
                    var edges = shape.Closed!.Value ? points.Length : points.Length - 1;
                    if (bestArea <= 0 || !Enumerable.Range(0, edges).Any(edge =>
                            DistanceToSegment(mouse, points[edge], points[(edge + 1) % points.Length]) <= HandlePixels))
                        continue;

                    bestArea = 0;
                    if (selectedShape != i) selectedPoint = 0;
                    selectedShape = i;
                    dragSign = sign;
                    dragOrigin = shape.Clone();
                    canvasDrag = CanvasDrag.Move;
                }

                continue;
            }

            var half = shape.Type == RailShapeType.Circle
                ? new Vector2(shape.Radius!.Value)
                : new Vector2(shape.Width!.Value, shape.Height!.Value) * 0.5f;

            var area = half.X * half.Y;
            foreach (var sign in shape.Mirror ? new[] { 1f, -1f } : [1f]) {
                var offset = Vector2.Abs(mouse - toScreen(shape.X * sign, shape.Y));
                if (offset.X > half.X * canvasScale + 4 || offset.Y > half.Y * canvasScale + 4 || area >= bestArea)
                    continue;

                bestArea = area;
                if (selectedShape != i) selectedPoint = 0;

                selectedShape = i;
                dragSign = sign;
                dragOrigin = shape.Clone();
                canvasDrag = CanvasDrag.Move;
            }
        }
    }

    private void DragShape(RailShape shape, Vector2 pixels)
    {
        if (dragOrigin is not { } start) return;
        var delta = new Vector2(pixels.X, -pixels.Y) / canvasScale;

        if (canvasDrag == CanvasDrag.Move) {
            shape.X = Snap(start.X + delta.X * dragSign, -RailShape.MaximumOffset, RailShape.MaximumOffset);
            shape.Y = Snap(start.Y + delta.Y, -RailShape.MaximumOffset, RailShape.MaximumOffset);
        }
        else if (canvasDrag == CanvasDrag.Point) {
            if (shape.Points is not { } points || selectedPoint >= points.Count) return;
            var point = start.Points![selectedPoint];
            TrySetPoint(shape, selectedPoint,
                Snap(point.X + delta.X * dragSign, -RailShape.MaximumOffset, RailShape.MaximumOffset),
                Snap(point.Y + delta.Y, -RailShape.MaximumOffset, RailShape.MaximumOffset));
        }
        else if (shape.Type == RailShapeType.Circle) {
            shape.Radius = Snap(start.Radius!.Value + delta.X, RailShape.MinimumRadius, RailShape.MaximumRadius);
        }
        else if (shape.Type == RailShapeType.Box) {
            shape.Width = Snap(start.Width!.Value + delta.X * 2, RailShape.MinimumSize, RailShape.MaximumSize);
            shape.Height = Snap(start.Height!.Value + delta.Y * 2, RailShape.MinimumSize, RailShape.MaximumSize);
            shape.CornerRadius = start.CornerRadius;
            shape.LodCornerRadii = start.LodCornerRadii?.ToList();
            ClampBoxCornerRadius(shape);
        }

        rebuild = true;
        return;

        float Snap(float value, float minimum, float maximum) {
            if (snap) {
                var step = snapSteps[snapIndex];
                value = MathF.Round(MathF.Round(value / step) * step, 4);
            }

            return Math.Clamp(value, minimum, maximum);
        }
    }

    private void SaveRide()
    {
        TryFileOperation(() => {
            rideDocument.Save();
            status = $"Saved {rideDocument.Definition.FileName}. Rebuild/restart the viewer to use it in a park.";
        });
    }

    private void ReloadRide()
    {
        TryFileOperation(() => {
            rideDocument.Load(Path.GetFullPath(repository));
            ResetHistory();
            variantSelectionProfile = null;
            profileVariant = null;
            selectedShape = 0;
            selectedPoint = 0;
            canvasDrag = CanvasDrag.None;
            previewReady = false;
            status = $"Reloaded {rideDocument.Definition.FileName}.";
            rebuild = true;
        });
    }
}
