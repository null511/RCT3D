using System.Numerics;
using ImGuiNET;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Definitions;
using RCT3D.Render.Rides.Tracks;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private enum CanvasDrag { None, Move, Resize, Pan }

    private const float HandlePixels = 6;
    private static readonly float[] snapSteps = [0.01f, 0.02f, 0.05f, 0.1f];

    private RideProfileDocument rideDocument = new();
    private int editLod;
    private int selectedShape;
    private int previewPiece;
    private int previewVariant;
    private bool previewChainLift;
    private bool snap = true;
    private int snapIndex;
    private float canvasScale = 240;
    private Vector2 canvasPan;
    private CanvasDrag canvasDrag;
    private RailShape? dragOrigin;
    private float dragSign = 1;

    private void DrawRideEditor()
    {
        ImGui.BeginChild("Ride controls", new Vector2(360, 0), ImGuiChildFlags.Borders);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##Repository", ref repository, 4096);
        if (ImGui.Button("Open/reload source")) RequestDiscard(IsDirty, OpenSource);
        ImGui.Separator();
        ImGui.TextUnformatted("Ride: Corkscrew Roller Coaster");
        if (rideDocument.Edited is { } profile) {
            if (rideDocument.SourcePath is { } sourcePath) ImGui.TextWrapped(sourcePath);
            DrawShapeList(profile);
            DrawRidePreviewOptions();
            if (ImGui.Button("Save source")) SaveRide();
            ImGui.SameLine();
            if (ImGui.Button("Reload")) RequestDiscard(rideDocument.IsDirty, ReloadRide);
            ImGui.TextUnformatted(rideDocument.IsDirty ? "Unsaved changes" : "No unsaved changes");
        }
        ImGui.TextUnformatted($"Triangles: {triangles}");
        ImGui.TextWrapped(status);
        if (error is not null) {
            ImGui.Separator();
            ImGui.TextWrapped("Error: " + error);
        }
        ImGui.EndChild();

        ImGui.SameLine();
        ImGui.BeginGroup();
        if (rideDocument.Edited is { } edited) {
            DrawCanvas(edited.Lods[editLod].Shapes);
            DrawPreviewPanel();
        }
        ImGui.EndGroup();

        if (rebuild && rideDocument.Edited is not null)
            RebuildRidePreview();
    }

    private void RebuildRidePreview()
    {
        var ride = GetPreviewRide(rides.First(item => item.RideType == Interop.Models.RctRideType.CorkscrewRollerCoaster));
        if (previewPiece == 0) {
            RebuildPreview((out int count) => TrackPreview.BuildFlat(ride, out count, editLod, previewChainLift));
            return;
        }

        var index = previewPiece - 1;
        var part = TrackPart.All[index];
        if (documents[index].Edited is { } shape) {
            RebuildPreview((out int count) => TrackPreview.Build(part, shape, part.Variants[previewVariant],
                ride, out count, editLod, previewChainLift));
        }
    }

    private void DrawShapeList(RideRailProfile profile)
    {
        var lodNames = Enumerable.Range(0, TrackLod.Count).Select(lod => $"LOD {lod}").ToArray();
        if (ImGui.Combo("LOD", ref editLod, lodNames, lodNames.Length)) {
            selectedShape = 0;
            canvasDrag = CanvasDrag.None;
            rebuild = true;
        }
        var shapes = profile.Lods[editLod].Shapes;
        ImGui.BeginDisabled(editLod == 0);
        if (ImGui.Button("Copy from LOD 0")) {
            profile.Lods[editLod].Shapes = profile.Lods[0].Shapes.Select(shape => shape.Clone()).ToList();
            shapes = profile.Lods[editLod].Shapes;
            selectedShape = 0;
            rebuild = true;
        }
        ImGui.EndDisabled();

        selectedShape = Math.Clamp(selectedShape, 0, Math.Max(0, shapes.Count - 1));
        ImGui.BeginChild("Shapes", new Vector2(0, 110), ImGuiChildFlags.Borders);
        for (var i = 0; i < shapes.Count; i++) {
            var item = shapes[i];
            var flags = (item.Mirror ? ", mirrored" : "") + (item.ChainLiftOnly ? ", chain lift" : "");
            if (ImGui.Selectable($"{i + 1}. {item.Type}{flags}##shape{i}", selectedShape == i))
                selectedShape = i;
        }
        ImGui.EndChild();

        if (ImGui.Button("Add circle"))
            AddShape(shapes, new RailShape { Type = RailShapeType.Circle, X = 0, Y = 0, Radius = 0.1f, Segments = 6 });
        ImGui.SameLine();
        if (ImGui.Button("Add box"))
            AddShape(shapes, new RailShape { Type = RailShapeType.Box, X = 0, Y = 0, Width = 0.2f, Height = 0.1f });
        ImGui.BeginDisabled(shapes.Count == 0);
        ImGui.SameLine();
        if (ImGui.Button("Duplicate")) {
            var copy = shapes[selectedShape].Clone();
            copy.X = Math.Clamp(copy.X + 0.1f, -RailShape.MaximumOffset, RailShape.MaximumOffset);
            AddShape(shapes, copy);
        }
        ImGui.SameLine();
        if (ImGui.Button("Remove")) {
            shapes.RemoveAt(selectedShape);
            selectedShape = Math.Max(0, selectedShape - 1);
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

    private void DrawShapeFields(RailShape shape)
    {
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
        }
        else {
            if (InputDimension("Width", shape.Width!.Value, RailShape.MinimumSize, RailShape.MaximumSize, out var width)) {
                shape.Width = width;
                rebuild = true;
            }
            if (InputDimension("Height", shape.Height!.Value, RailShape.MinimumSize, RailShape.MaximumSize, out var height)) {
                shape.Height = height;
                rebuild = true;
            }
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
    }

    private void DrawRidePreviewOptions()
    {
        var pieceNames = TrackPart.All.Select(part => part.Name).Prepend("Flat").ToArray();
        if (ImGui.Combo("Piece", ref previewPiece, pieceNames, pieceNames.Length)) {
            previewVariant = 0;
            rebuild = true;
            framePreview = true;
        }
        if (previewPiece > 0) {
            var variantNames = TrackPart.All[previewPiece - 1].Variants.Select(item => item.Name).ToArray();
            if (ImGui.Combo("Variant", ref previewVariant, variantNames, variantNames.Length)) {
                rebuild = true;
                framePreview = true;
            }
        }
        if (ImGui.Checkbox("Chain lift", ref previewChainLift)) rebuild = true;
        ImGui.SameLine();
        ImGui.Checkbox("Wireframe", ref wireframe);
        if (wireframe && !resources.DeviceContext!.SupportsWireframe)
            ImGui.TextWrapped("Wireframe unavailable on this device; showing shaded mesh.");
        if (ImGui.Button("Frame")) preview.Frame();
        ImGui.SameLine();
        if (ImGui.Button("Side view")) preview.SideView();
        ImGui.SameLine();
        if (ImGui.Button("Along track")) preview.TravelView();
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
        ImGui.TextUnformatted("Cross-section, looking along the track. Drag to move; drag the square to resize.");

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

        for (var i = 0; i < shapes.Count; i++) {
            var shape = shapes[i];
            var color = shape.Swatch switch {
                TrackRailSwatch.Main => new Vector4(0.86f, 0.39f, 0.18f, 1),
                TrackRailSwatch.Alternate => new Vector4(0.86f, 0.9f, 0.94f, 1),
                TrackRailSwatch.Support => new Vector4(0.55f, 0.55f, 0.55f, 1),
                _ => ToColor(RailShape.ParseColor(shape.Color)),
            };
            color.W = shape.ChainLiftOnly && !previewChainLift ? 0.2f : 0.65f;
            var fill = ImGui.GetColorU32(color);
            var outline = ImGui.GetColorU32(i == selectedShape ? new Vector4(1, 0.9f, 0.1f, 1) : new Vector4(1, 1, 1, 0.6f));

            DrawShape(shape.X);
            if (shape.Mirror && shape.X != 0) DrawShape(-shape.X);

            void DrawShape(float x) {
                var center = ToScreen(x, shape.Y);
                if (shape.Type == RailShapeType.Circle) {
                    var radius = shape.Radius!.Value * canvasScale;
                    // Same vertex placement as the swept mesh.
                    var points = new Vector2[shape.Segments!.Value];
                    for (var p = 0; p < points.Length; p++) {
                        var angle = MathF.PI * 0.5f + MathF.Tau * p / points.Length;
                        points[p] = center + new Vector2(MathF.Cos(angle), -MathF.Sin(angle)) * radius;
                    }
                    draw.AddConvexPolyFilled(ref points[0], points.Length, fill);
                    draw.AddPolyline(ref points[0], points.Length, outline, ImDrawFlags.Closed, 1.5f);
                }
                else {
                    var half = new Vector2(shape.Width!.Value, shape.Height!.Value) * 0.5f * canvasScale;
                    draw.AddRectFilled(center - half, center + half, fill);
                    draw.AddRect(center - half, center + half, outline);
                }
            }
        }

        if (selectedShape < shapes.Count) {
            var handle = GetResizeHandle(shapes[selectedShape], ToScreen);
            draw.AddRectFilled(handle - new Vector2(HandlePixels), handle + new Vector2(HandlePixels),
                ImGui.GetColorU32(new Vector4(1, 0.9f, 0.1f, 1)));
        }
        draw.PopClipRect();
    }

    private static Vector4 ToColor(TrackRgba8 color) => new Vector4(color.Red, color.Green, color.Blue, color.Alpha) / 255f;

    private static Vector2 GetResizeHandle(RailShape shape, Func<float, float, Vector2> toScreen) =>
        shape.Type == RailShapeType.Circle
            ? toScreen(shape.X + shape.Radius!.Value, shape.Y)
            : toScreen(shape.X + shape.Width!.Value * 0.5f, shape.Y + shape.Height!.Value * 0.5f);

    private void BeginShapeDrag(List<RailShape> shapes, Vector2 mouse, Func<float, float, Vector2> toScreen)
    {
        canvasDrag = CanvasDrag.None;
        dragSign = 1;
        if (selectedShape < shapes.Count) {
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
            var half = shape.Type == RailShapeType.Circle
                ? new Vector2(shape.Radius!.Value)
                : new Vector2(shape.Width!.Value, shape.Height!.Value) * 0.5f;
            var area = half.X * half.Y;
            foreach (var sign in shape.Mirror ? new[] { 1f, -1f } : [1f]) {
                var offset = Vector2.Abs(mouse - toScreen(shape.X * sign, shape.Y));
                if (offset.X > half.X * canvasScale + 4 || offset.Y > half.Y * canvasScale + 4 || area >= bestArea)
                    continue;
                bestArea = area;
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

        float Snap(float value, float minimum, float maximum)
        {
            if (snap) {
                var step = snapSteps[snapIndex];
                value = MathF.Round(MathF.Round(value / step) * step, 4);
            }
            return Math.Clamp(value, minimum, maximum);
        }

        if (canvasDrag == CanvasDrag.Move) {
            shape.X = Snap(start.X + delta.X * dragSign, -RailShape.MaximumOffset, RailShape.MaximumOffset);
            shape.Y = Snap(start.Y + delta.Y, -RailShape.MaximumOffset, RailShape.MaximumOffset);
        }
        else if (shape.Type == RailShapeType.Circle) {
            shape.Radius = Snap(start.Radius!.Value + delta.X, RailShape.MinimumRadius, RailShape.MaximumRadius);
        }
        else {
            shape.Width = Snap(start.Width!.Value + delta.X * 2, RailShape.MinimumSize, RailShape.MaximumSize);
            shape.Height = Snap(start.Height!.Value + delta.Y * 2, RailShape.MinimumSize, RailShape.MaximumSize);
        }
        rebuild = true;
    }

    private void SaveRide()
    {
        TryFileOperation(() => {
            rideDocument.Save();
            status = $"Saved {RideRailProfile.CorkscrewRollerCoasterFileName}. Rebuild/restart the viewer to use it in a park.";
        });
    }

    private void ReloadRide()
    {
        TryFileOperation(() => {
            rideDocument.Load(Path.GetFullPath(repository));
            status = $"Reloaded {RideRailProfile.CorkscrewRollerCoasterFileName}.";
            rebuild = true;
        });
    }
}
