using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImGuiNET;
using Microsoft.Extensions.Logging;
using RCT3D.Interop.Models;
using RCT3D.Render;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Definitions;
using RCT3D.Render.Rides.Tracks;
using Serilog;
using Silk.NET.Maths;
using Silk.NET.Vulkan;
using Silk.NET.Windowing;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication : IDisposable
{
    private readonly IWindow window;
    private readonly VulkanRenderResources resources;
    private readonly FrameCoordinator frames;
    private readonly ViewerInputController input;
    private readonly PreviewRenderer preview;
    private readonly ILoggerFactory logging;
    private readonly TrackRideConfiguration[] rides = TrackRideConfigurations.All
        .Where(ride => ride.DirectMeshBuilder is null)
        .OrderBy(ride => ride.RideType.ToString(), StringComparer.Ordinal)
        .ToArray();
    private int rideIndex;
    private string repository = FindRepository();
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
    private bool disposed;
    private bool openDiscardPopup;
    private Vector2 previewPosition;
    private Vector2 previewSize;
    private Action? discardAction;

    private TrackPartDocument Document => documents[partIndex];
    private bool IsDirty => rideDocument.IsDirty || documents.Any(document => document.IsDirty);

    public WorkshopApplication()
    {
        rideIndex = Math.Max(0, Array.FindIndex(rides, ride => ride.RideType == RctRideType.CorkscrewRollerCoaster));
        var options = WindowOptions.DefaultVulkan;
        options.Size = new Vector2D<int>(1280, 800);
        options.Title = "RCT3D Workshop";
        window = Window.Create(options);
        resources = new VulkanRenderResources(window) { EnableScenePipelines = false };
        frames = new FrameCoordinator(window, resources);
        logging = LoggerFactory.Create(builder => builder.AddSerilog());
        input = new ViewerInputController(window, resources, logging.CreateLogger<ViewerInputController>());
        preview = new PreviewRenderer(resources);
        window.Load += Initialize;
        window.Update += _ => input.Update();
        window.Render += delta => frames.RenderFrame(delta, PrepareFrame, (_, _, _) => { }, () => { }, _ => { }, Draw);
        window.FramebufferResize += _ => frames.MarkFramebufferResized();
        window.Closing += () => {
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
            var loadedRide = new RideProfileDocument();
            loadedRide.Load(root);
            documents = loaded;
            rideDocument = loadedRide;
            repository = root;
            status = "Loaded repository source definitions.";
            rebuild = true;
        });
    }

    private void Reload()
    {
        TryFileOperation(() => {
            Document.Load(Path.GetFullPath(repository));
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
        ImGui.Begin("Workshop", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground);
        if (ImGui.Button("Main menu")) editor = 0;
        ImGui.SameLine();
        ImGui.TextUnformatted("RCT3D Workshop");
        ImGui.Separator();
        if (editor == 0) {
            ImGui.TextUnformatted("Development tools");
            if (ImGui.Button("Ride Editor", new Vector2(260, 45))) OpenEditor(1);
            ImGui.TextUnformatted("Ride rail profiles (braces and stations not implemented)");
            if (ImGui.Button("Track Editor", new Vector2(260, 45))) OpenEditor(2);
            ImGui.TextUnformatted("Track piece shapes and handle lengths");
            if (ImGui.Button("Vehicle Editor", new Vector2(260, 45))) editor = 3;
            ImGui.TextUnformatted("Vehicle seats and lights (not implemented)");
            if (IsDirty) ImGui.TextUnformatted("There are unsaved edits.");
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
        if (openDiscardPopup) {
            ImGui.OpenPopup("Discard unsaved edits?");
            openDiscardPopup = false;
        }
        if (ImGui.BeginPopupModal("Discard unsaved edits?", ImGuiWindowFlags.AlwaysAutoResize)) {
            ImGui.TextUnformatted("Reloading will discard your unsaved changes.");
            if (ImGui.Button("Discard and reload")) {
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
        ImGui.End();
    }

    private void DrawTrackEditor()
    {
        ImGui.BeginChild("Controls", new Vector2(360, 0), ImGuiChildFlags.Borders);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##Repository", ref repository, 4096);
        if (ImGui.Button("Open/reload source")) RequestDiscard(IsDirty, OpenSource);
        ImGui.Separator();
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
        if (ImGui.Button("Save source")) Save();
        ImGui.SameLine();
        if (ImGui.Button("Reload")) RequestDiscard(Document.IsDirty, Reload);
        ImGui.EndDisabled();
        ImGui.TextUnformatted(Document.IsDirty ? "Unsaved changes" : "No unsaved changes");
        ImGui.Separator();
        var rideNames = rides.Select(ride => Regex.Replace(ride.RideType.ToString(), "(?<=[a-z0-9])(?=[A-Z])", " ")).ToArray();
        if (ImGui.Combo("Ride", ref rideIndex, rideNames, rideNames.Length)) {
            rebuild = true;
            previewReady = false;
        }
        ImGui.TextWrapped("The ride only changes the preview profile (LOD 0). Handle values are shared by all rides.");
        ImGui.Checkbox("Wireframe", ref wireframe);
        if (wireframe && !resources.DeviceContext!.SupportsWireframe)
            ImGui.TextWrapped("Wireframe unavailable on this device; showing shaded mesh.");
        if (ImGui.Button("Frame")) preview.Frame();
        ImGui.SameLine();
        if (ImGui.Button("Side view")) preview.SideView();
        ImGui.TextWrapped("Drag left to orbit; drag right to pan; wheel to zoom.");
        ImGui.TextUnformatted($"Triangles: {triangles}");
        ImGui.TextWrapped(status);
        if (error is not null) {
            ImGui.Separator();
            ImGui.TextWrapped("Error: " + error);
        }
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

    // Uses the Ride Editor's in-memory profile, never the build output copy.
    private TrackRideConfiguration GetPreviewRide(TrackRideConfiguration ride) =>
        ride.RideType == RctRideType.CorkscrewRollerCoaster && rideDocument.Edited is { } profile
            ? new CorkscrewRollerCoaster { RailProfile = profile }.Build()
            : ride;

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
            var drag = ImGui.IsItemActive() ? io.MouseDelta : Vector2.Zero;
            preview.Navigate(drag, ImGui.IsMouseDown(ImGuiMouseButton.Right), ImGui.IsItemHovered() ? io.MouseWheel : 0);
        }
        ImGui.EndChild();
    }

    private void Draw(CommandBuffer commandBuffer, uint frame)
    {
        if (editor is 1 or 2 && previewReady)
            preview.Draw(commandBuffer, frame, previewPosition, previewSize, wireframe, showGrid: editor == 1);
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
