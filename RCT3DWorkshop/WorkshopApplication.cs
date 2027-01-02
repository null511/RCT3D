using ImGuiNET;
using Microsoft.Extensions.Logging;
using RCT3D.Interop.Models;
using RCT3D.Render;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Tracks;
using Serilog;
using Silk.NET.Maths;
using Silk.NET.Vulkan;
using Silk.NET.Windowing;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication : IDisposable
{
    private readonly IWindow window;
    private readonly VulkanRenderResources resources;
    private readonly ViewerInputController input;
    private readonly PreviewRenderer preview;
    private readonly ILoggerFactory logging;

    private readonly TrackRideConfiguration[] rides = TrackRideConfigurations.All
        .Where(ride => ride.DirectMeshBuilder is null)
        .OrderBy(ride => ride.RideType.ToString(), StringComparer.Ordinal)
        .ToArray();

    private int rideIndex;
    private string repository = FindRepository();
    private string configurationRepository = "";
    private string detectedRepository = "";
    private TrackPartDocument[] documents = TrackPart.All.Select(part => new TrackPartDocument(part)).ToArray();
    private string? error;
    private string status = "Open the repository source content to begin.";
    private int editor;
    private int partIndex;
    private int variant;
    private int triangles;
    private bool rebuild;
    private bool framePreview = true;
    private bool previewReady;
    private bool wireframe;
    private bool previewTaa = true;
    private bool previewSsao = true;
    private bool previewShowSsao;
    private bool disposed;
    private bool openDiscardPopup;
    private bool openRepositoryPopup;
    private Vector2 previewPosition;
    private Vector2 previewSize;
    private Action? discardAction;
    private bool closeApproved;
    private bool bracePreviewClick;
    private bool bracePreviewDragged;

    private TrackPartDocument Document => documents[partIndex];
    private bool IsDirty => rideDocuments.Any(document => document.IsDirty) || documents.Any(document => document.IsDirty);


    public WorkshopApplication()
    {
        rideIndex = Math.Max(0, Array.FindIndex(rides, ride => ride.RideType == RctRideType.CorkscrewRollerCoaster));
        var options = WindowOptions.DefaultVulkan;
        options.Size = new Vector2D<int>(1280, 800);
        options.Title = "RCT3D Workshop";
        window = Window.Create(options);
        resources = new VulkanRenderResources(window) { EnableScenePipelines = false };
        var frames1 = new FrameCoordinator(window, resources);
        logging = LoggerFactory.Create(builder => builder.AddSerilog());
        input = new ViewerInputController(window, resources, logging.CreateLogger<ViewerInputController>());
        preview = new PreviewRenderer(resources);
        window.Load += Initialize;
        window.Update += _ => {
            input.Update();
            if (closeApproved) window.Close();
        };
        window.Render += delta => frames1.RenderFrame(delta, PrepareFrame, RecordPreview, () => { }, _ => preview.InvalidateHistory(), Draw);
        window.FramebufferResize += _ => frames1.MarkFramebufferResized();
        window.Closing += () => {
            if (!closeApproved && IsDirty) {
                window.IsClosing = false;
                RequestDiscard(true, () => closeApproved = true);
                return;
            }
            preview.Dispose();
            input.Dispose();
            resources.Dispose();
        };
    }

    public void Run() => window.Run();

    private void Initialize()
    {
        resources.Initialize();
        input.Initialize();
        ApplyWorkshopStyle();
        preview.Initialize();
        OpenSource();
    }

    private static string FindRepository()
    {
        var configured = typeof(WorkshopApplication).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "RepositoryRoot")?.Value;

        foreach (var candidate in new[] { configured, Environment.CurrentDirectory, AppContext.BaseDirectory }) {
            if (string.IsNullOrEmpty(candidate)) continue;

            for (var directory = new DirectoryInfo(candidate); directory is not null; directory = directory.Parent) {
                if (File.Exists(Path.Combine(directory.FullName, "RCT3DViewer", "RCT3D-Viewer.csproj")))
                    return directory.FullName;
            }
        }

        return string.Empty;
    }

    private void OpenSource()
    {
        TryFileOperation(() => {
            var root = Path.GetFullPath(repository);
            if (!File.Exists(Path.Combine(root, "RCT3DViewer", "RCT3D-Viewer.csproj")))
                throw new InvalidDataException("Select the repository root containing RCT3DViewer/RCT3D-Viewer.csproj, not an output directory.");
            var loaded = TrackPart.All.Select(part => new TrackPartDocument(part)).ToArray();
            foreach (var document in loaded)
                document.Load(root);
            var loadedRides = EditableTrackDefinition.All.Select(definition => new RideProfileDocument { Definition = definition }).ToArray();
            foreach (var document in loadedRides)
                document.Load(root);
            documents = loaded;
            rideDocuments = loadedRides;
            repository = root;
            ResetHistory();
            status = "Loaded repository source definitions.";
            rebuild = true;
        });
    }

    private void Reload()
    {
        TryFileOperation(() => {
            Document.Load(Path.GetFullPath(repository));
            ResetHistory();
            status = $"Reloaded {Document.Part.FileName}.";
            rebuild = true;
        });
    }

    private void Save()
    {
        TryFileOperation(() => {
            Document.Save();
            status = $"Saved {Document.Part.FileName}. Rebuild/restart the viewer to use it in a park.";
        });
    }

    private void TryFileOperation(Action operation)
    {
        try {
            operation();
            error = null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) {
            Log.Error(ex, "Workshop definition operation failed");
            error = ex.Message;
        }
    }

    private void RequestDiscard(bool dirty, Action action)
    {
        if (discardAction is not null) return;

        if (!dirty) {
            action();
            return;
        }

        discardAction = action;
        openDiscardPopup = true;
    }

    private void PrepareFrame(double activeFrameTime)
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings;
        if (editor != 0) flags |= ImGuiWindowFlags.MenuBar | ImGuiWindowFlags.NoBackground;
        ImGui.Begin("Workshop", flags);
        BeginHistoryFrame();
        HandleHistoryShortcuts();
        HandleBraceSelectionShortcut();
        DrawWorkshopMenu();
        var statusHeight = ImGui.GetFrameHeightWithSpacing();
        ImGui.BeginChild("Workspace", new Vector2(0, -statusHeight), ImGuiChildFlags.None, ImGuiWindowFlags.NoBackground);
        if (editor == 0) {
            var available = ImGui.GetContentRegionAvail();
            var panelWidth = MathF.Min(440, available.X);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, (available.X - panelWidth) * 0.5f));
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + MathF.Max(0, (available.Y - 540) * 0.35f));
            ImGui.BeginChild("Workshop launch panel", new Vector2(panelWidth, 0), ImGuiChildFlags.Borders);
            ImGui.TextColored(new Vector4(0.4f, 0.75f, 0.95f, 1), "RCT3D WORKSHOP");
            ImGui.TextWrapped("Shape tracks, build parts, and inspect production geometry.");
            ImGui.Spacing();
            ImGui.SeparatorText("Workspaces");
            var buttonSize = new Vector2(ImGui.GetContentRegionAvail().X, 44);
            if (ImGui.Button("Track Editor", buttonSize)) OpenEditor(1);
            ImGui.TextDisabled("Rail profiles and brace meshes");
            ImGui.Spacing();
            if (ImGui.Button("Track Shaper", buttonSize)) OpenEditor(2);
            ImGui.TextDisabled("Loop and corkscrew handle lengths");
            ImGui.Spacing();
            if (ImGui.Button("Vehicle Editor", buttonSize)) editor = 3;
            ImGui.TextDisabled("Seats and lights - coming later");
            ImGui.Spacing();
            ImGui.SeparatorText("Setup");
            if (ImGui.Button("Configuration", buttonSize)) {
                configurationRepository = repository;
                detectedRepository = FindRepository();
                openRepositoryPopup = true;
            }
            ImGui.TextDisabled("Repository location and source loading");
            if (IsDirty) ImGui.TextUnformatted("There are unsaved edits.");
            ImGui.EndChild();
        }
        else if (editor == 1) {
            DrawRideEditor();
        }
        else if (editor == 3) {
            ImGui.TextUnformatted("Vehicle Editor - not implemented");
        }
        else {
            DrawTrackEditor();
        }
        ImGui.EndChild();
        DrawWorkshopStatus();
        if (openRepositoryPopup) {
            ImGui.OpenPopup("Configuration");
            openRepositoryPopup = false;
        }
        if (ImGui.BeginPopupModal("Configuration", ImGuiWindowFlags.AlwaysAutoResize)) {
            ImGui.TextUnformatted("Repository source");
            ImGui.TextWrapped(string.IsNullOrEmpty(repository) ? "Current repository: not configured" : $"Current repository: {repository}");
            ImGui.TextWrapped(string.IsNullOrEmpty(detectedRepository) ? "Automatic detection: no repository found" : $"Automatically detected: {detectedRepository}");
            ImGui.TextUnformatted("Locate repository: enter the root containing the RCT3DViewer project.");
            ImGui.SetNextItemWidth(480);
            ImGui.InputText("Repository path", ref configurationRepository, 4096);
            ImGui.BeginDisabled(string.IsNullOrEmpty(detectedRepository));
            if (ImGui.Button("Use detected repository")) configurationRepository = detectedRepository;
            ImGui.EndDisabled();
            ImGui.TextUnformatted("Apply loads all source definitions. Configuration is session-only.");
            if (error is not null) ImGui.TextWrapped("Error: " + error);
            ImGui.BeginDisabled(string.IsNullOrWhiteSpace(configurationRepository));
            if (ImGui.Button("Apply")) {
                var selectedRepository = configurationRepository;
                ImGui.CloseCurrentPopup();
                RequestDiscard(IsDirty, () => {
                    var previousRepository = repository;
                    repository = selectedRepository;
                    OpenSource();
                    if (error is not null) {
                        repository = previousRepository;
                        openRepositoryPopup = true;
                    }
                });
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (openDiscardPopup) {
            ImGui.OpenPopup("Discard unsaved edits?");
            openDiscardPopup = false;
        }
        if (ImGui.BeginPopupModal("Discard unsaved edits?", ImGuiWindowFlags.AlwaysAutoResize)) {
            ImGui.TextUnformatted("Unsaved changes will be lost. Cancel to keep editing or save first.");
            if (ImGui.Button("Discard and continue")) {
                discardAction?.Invoke();
                discardAction = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) {
                discardAction = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        DrawAddBraceMeshPopup();
        EndHistoryFrame();
        ImGui.End();
    }

    private void DrawWorkshopMenu()
    {
        if (editor == 0 || !ImGui.BeginMenuBar()) return;

        if (ImGui.BeginMenu("File")) {
            if (editor is 1 or 2) {
                var canSave = editor == 1 ? rideDocument.Edited is not null : Document.Edited is not null;
                if (ImGui.MenuItem("Save source", "", false, canSave)) {
                    if (editor == 1) SaveRide();
                    else Save();
                }
                if (ImGui.MenuItem("Reload selected source", "", false, canSave)) {
                    if (editor == 1) RequestDiscard(rideDocument.IsDirty, ReloadRide);
                    else RequestDiscard(Document.IsDirty, Reload);
                }
                ImGui.Separator();
            }
            if (ImGui.MenuItem("Return to menu", "", false, editor != 0)) {
                var dirty = editor == 1 ? rideDocument.IsDirty : editor == 2 && documents.Any(document => document.IsDirty);
                RequestDiscard(dirty, () => {
                    if (editor == 1) rideDocument.DiscardChanges();
                    else if (editor == 2)
                        foreach (var document in documents) document.DiscardChanges();
                    editor = 0;
                    ResetHistory();
                    previewReady = false;
                });
            }
            ImGui.EndMenu();
        }
        if (editor is 1 or 2 && ImGui.BeginMenu("Edit")) {
            if (ImGui.MenuItem("Undo", "Ctrl+Z", false, undoHistory.Count > 0 || historyPending is not null)) ApplyHistory(false);
            if (ImGui.MenuItem("Redo", "Ctrl+Y / Ctrl+Shift+Z", false, redoHistory.Count > 0 && historyPending is null)) ApplyHistory(true);
            if (editor == 1 && rideEditMode == 1 && braceFaceMode) {
                ImGui.Separator();
                if (ImGui.MenuItem("Delete Selected Faces", "Delete", false, CanSelectBraceVertices && braceSelectedFaces.Count > 0)) DeleteBraceFaces();
            }
            ImGui.EndMenu();
        }
        if (editor == 1 && rideEditMode == 1 && ImGui.BeginMenu("Select")) {
            if (ImGui.MenuItem("Select All", "Ctrl+A", false, CanSelectBraceVertices)) SetBraceVertexSelection(true);
            if (ImGui.MenuItem("Select None", "", false, CanSelectBraceVertices)) SetBraceVertexSelection(false);
            ImGui.EndMenu();
        }
        if (editor == 1 && rideEditMode == 1 && ImGui.BeginMenu("Transform")) {
            if (ImGui.MenuItem("Mirror X", "", false, CanSelectBraceVertices)) MirrorBraceMesh(0);
            if (ImGui.MenuItem("Mirror Y", "", false, CanSelectBraceVertices)) MirrorBraceMesh(1);
            if (ImGui.MenuItem("Mirror Z", "", false, CanSelectBraceVertices)) MirrorBraceMesh(2);
            if (braceFaceMode) {
                ImGui.Separator();
                if (ImGui.MenuItem("Extrude Face", "", false, CanSelectBraceVertices && braceSelectedFaces.Count > 0)) ExtrudeBraceFaces();
            }
            ImGui.EndMenu();
        }
        if (editor is 1 or 2 && ImGui.BeginMenu("View")) {
            var hasPreview = editor == 2 || (editor == 1 && rideDocument.Edited is not null && profileVariant is null);
            ImGui.BeginDisabled(!hasPreview);
            if (ImGui.MenuItem("Frame preview")) preview.Frame();
            if (ImGui.MenuItem("Side view")) preview.SideView();
            if (ImGui.MenuItem("Along track")) preview.TravelView();
            ImGui.Separator();
            if (ImGui.MenuItem("Wireframe", "", wireframe)) wireframe = !wireframe;
            if (wireframe && !resources.DeviceContext!.SupportsWireframe)
                ImGui.TextDisabled("Wireframe unavailable on this device");
            ImGui.Separator();
            if (ImGui.MenuItem("Temporal anti-aliasing", "", previewTaa)) previewTaa = !previewTaa;
            ImGui.BeginDisabled(!preview.SsaoSupported);
            if (ImGui.MenuItem("Ambient occlusion", "", previewSsao)) previewSsao = !previewSsao;
            ImGui.BeginDisabled(!previewSsao);
            if (ImGui.MenuItem("Show ambient occlusion", "", previewShowSsao)) previewShowSsao = !previewShowSsao;
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            if (!preview.SsaoSupported) ImGui.TextDisabled("Ambient occlusion unavailable on this device");
            ImGui.EndDisabled();
            ImGui.EndMenu();
        }
        ImGui.EndMenuBar();
    }

    private void DrawWorkshopStatus()
    {
        ImGui.Separator();
        var detail = error is null ? status : "Error: " + error;
        var stats = editor is 1 or 2 && previewReady ? $"Triangles: {triangles}" : "Triangles: --";
        if (IsDirty) stats += "   |   Unsaved changes";
        var statsWidth = ImGui.CalcTextSize(stats).X;
        var available = ImGui.GetContentRegionAvail().X;
        ImGui.BeginChild("Status message", new Vector2(MathF.Max(1, available - statsWidth - ImGui.GetStyle().ItemSpacing.X), 0), ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar);
        if (error is not null) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.4f, 0.35f, 1f));
        ImGui.TextUnformatted(detail);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(detail);
        if (error is not null) ImGui.PopStyleColor();
        ImGui.EndChild();
        ImGui.SameLine();
        ImGui.TextUnformatted(stats);
    }

    private void DrawTrackEditor()
    {
        ImGui.BeginChild("Controls", new Vector2(360, 0), ImGuiChildFlags.Borders);
        var partNames = documents.Select(document => document.IsDirty ? document.Part.Name + " *" : document.Part.Name).ToArray();
        var partChanged = ImGui.Combo("Part", ref partIndex, partNames, partNames.Length);
        if (partChanged) variant = 0;
        var variantNames = Document.Part.Variants.Select(item => item.Name).ToArray();
        if (ImGui.Combo("Variant", ref variant, variantNames, variantNames.Length) || partChanged) {
            rebuild = true;
            framePreview = true;
            previewReady = false;
        }
        if (Document.SourcePath is { } sourcePath) ImGui.TextWrapped(sourcePath);
        ImGui.Separator();
        ImGui.TextWrapped("Endpoints and angles are fixed. Handle values are fractions of the endpoint chord length.");
        var edited = Document.Edited;
        ImGui.BeginDisabled(edited is null);
        var lower = edited?.LowerHandleRatio ?? TrackPieceShape.MinimumHandleRatio;
        var upper = edited?.UpperHandleRatio ?? TrackPieceShape.MinimumHandleRatio;
        var isUp = Document.Part.Variants[variant].IsUp;
        var changed = ImGui.SliderFloat(Document.Part.LowerLabel ?? (isUp ? "Entry (lower)" : "Exit (lower)"), ref lower,
            TrackPieceShape.MinimumHandleRatio, TrackPieceShape.MaximumHandleRatio, "%.4f", ImGuiSliderFlags.AlwaysClamp);
        changed |= ImGui.SliderFloat(Document.Part.UpperLabel ?? (isUp ? "Exit (upper)" : "Entry (upper)"), ref upper,
            TrackPieceShape.MinimumHandleRatio, TrackPieceShape.MaximumHandleRatio, "%.4f", ImGuiSliderFlags.AlwaysClamp);
        if (changed && edited is not null) {
            Document.Edited = edited with { LowerHandleRatio = lower, UpperHandleRatio = upper };
            rebuild = true;
        }
        ImGui.EndDisabled();
        ImGui.TextUnformatted(Document.IsDirty ? "Unsaved changes" : "No unsaved changes");
        ImGui.Separator();
        var rideNames = rides.Select(ride => Regex.Replace(ride.RideType.ToString(), "(?<=[a-z0-9])(?=[A-Z])", " ")).ToArray();
        if (ImGui.Combo("Ride", ref rideIndex, rideNames, rideNames.Length)) {
            rebuild = true;
            previewReady = false;
        }
        ImGui.TextWrapped("The ride only changes the preview profile (LOD 0). Handle values are shared by all rides.");
        ImGui.TextWrapped("Drag left to orbit; drag right to pan; wheel to zoom.");
        ImGui.EndChild();
        ImGui.SameLine();
        DrawPreviewPanel();
        if (rebuild && Document.Edited is { } shape) {
            RebuildPreview((out int count) => TrackPreview.Build(Document.Part, shape, Document.Part.Variants[variant],
                GetPreviewRide(rides[rideIndex]), out count));
        }
    }

    private void OpenEditor(int target)
    {
        editor = target;
        rebuild = true;
        framePreview = true;
        previewReady = false;
        error = null;
    }

    // Uses in-memory profiles, never the build output copies.
    private TrackRideConfiguration GetPreviewRide(TrackRideConfiguration ride)
    {
        var candidates = rideDocuments.Where(item => item.Definition.Rides.Contains(ride.RideType)).ToArray();
        if (candidates.Length == 0) return ride;

        return TrackPreview.WithTrack(ride, (track, lod) => {
            var document = candidates.Single(item => item.Definition.AppliesTo?.Invoke(track) ?? true);
            var profile = document.Edited ?? throw new InvalidDataException($"No editable profile loaded for {document.Definition.Name}.");
            return document.Definition.Build(track, lod, profile);
        });
    }

    private delegate TrackMeshData PreviewBuilder(out int triangleCount);

    private void RebuildPreview(PreviewBuilder build)
    {
        rebuild = false;
        previewReady = false;

        try {
            var mesh = build(out triangles);
            preview.Upload(mesh, framePreview);

            framePreview = false;
            previewReady = true;

            if (triangles == 0) status = "No geometry for the current preview conditions.";
            else if (status == "No geometry for the current preview conditions.") status = "Preview rebuilt.";

            if (error?.StartsWith("Preview: ", StringComparison.Ordinal) == true) error = null;
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException or ArithmeticException) {
            triangles = 0;
            Log.Error(ex, "Failed to rebuild Workshop preview");
            error = "Preview: " + ex.Message;
        }
    }

    private void DrawPreviewPanel()
    {
        ImGui.BeginChild("Preview", Vector2.Zero, ImGuiChildFlags.None, ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar);
        previewPosition = ImGui.GetCursorScreenPos();
        previewSize = Vector2.Max(ImGui.GetContentRegionAvail(), Vector2.One);
        ImGui.InvisibleButton("Orbit canvas", previewSize, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        if (ImGui.IsItemHovered() || ImGui.IsItemActive()) {
            var io = ImGui.GetIO();
            var facePicking = CanSelectBraceVertices && braceFaceMode && previewReady;
            if (ImGui.IsItemActivated() && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) {
                bracePreviewClick = facePicking;
                bracePreviewDragged = false;
            }
            var drag = ImGui.IsItemActive() ? io.MouseDelta : Vector2.Zero;
            if (bracePreviewClick && ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
                if (!bracePreviewDragged && ImGui.IsMouseDragging(ImGuiMouseButton.Left)) {
                    bracePreviewDragged = true;
                    drag = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left);
                }
                if (!bracePreviewDragged) drag = Vector2.Zero;
            }
            preview.Navigate(drag, ImGui.IsMouseDown(ImGuiMouseButton.Right), ImGui.IsItemHovered() ? io.MouseWheel : 0);
            if (bracePreviewClick && ImGui.IsMouseReleased(ImGuiMouseButton.Left)) {
                if (!bracePreviewDragged && ImGui.IsItemHovered() && facePicking)
                    PickBracePreviewFace(io.MousePos, io.KeyCtrl || io.KeyShift, io.KeyAlt);
                bracePreviewClick = false;
            }
        }
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) bracePreviewClick = false;
        ImGui.EndChild();
    }

    private void RecordPreview(CommandBuffer commandBuffer, uint imageIndex, uint frame)
    {
        if (editor is 1 or 2 && previewReady) {
            var position = Vector2.Max(previewPosition, Vector2.Zero);
            var size = Vector2.Min(previewSize, new Vector2(resources.SwapchainExtent.Width, resources.SwapchainExtent.Height) - position);
            var ssao = previewSsao && preview.SsaoSupported;
            preview.Record(commandBuffer, frame, size, wireframe, editor == 1, ssao, previewTaa, ssao && previewShowSsao);
        }
        else preview.InvalidateHistory();
    }

    private void Draw(CommandBuffer commandBuffer, uint frame)
    {
        if (editor is 1 or 2 && previewReady)
            preview.Draw(commandBuffer, frame, previewPosition, previewSize);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;

        preview.Dispose();
        input.Dispose();
        resources.Dispose();
        window.Dispose();
        logging.Dispose();
    }
}
