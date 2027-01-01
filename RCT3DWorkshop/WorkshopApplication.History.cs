using ImGuiNET;
using RCT3D.Render.Rides;
using RCT3D.Render.Rides.Tracks;
using System.Text.Json;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private const int HistoryLimit = 100;
    private readonly List<string> undoHistory = [];
    private readonly List<string> redoHistory = [];
    private (int Editor, int Document, int Piece, int Mode) historyContext;
    private string? historyFrameStart;
    private string? historyPending;

    private (int Editor, int Document, int Piece, int Mode) CurrentHistoryContext() => editor switch {
        1 => (editor, trackDefinitionIndex, previewPiece, rideEditMode),
        2 => (editor, partIndex, 0, 0),
        _ => (editor, 0, 0, 0),
    };

    private string? CaptureHistoryState() => editor switch {
        1 when rideDocument.Edited is { } profile => JsonSerializer.Serialize(profile),
        2 when Document.Edited is { } shape => JsonSerializer.Serialize(shape),
        _ => null,
    };

    private void ResetHistory()
    {
        undoHistory.Clear();
        redoHistory.Clear();
        historyPending = null;
        historyFrameStart = null;
        historyContext = CurrentHistoryContext();
        ResetBraceSelection(null);
    }

    private void BeginHistoryFrame()
    {
        if (historyContext != CurrentHistoryContext()) ResetHistory();
        historyFrameStart = CaptureHistoryState();
    }

    private void EndHistoryFrame()
    {
        if (historyContext != CurrentHistoryContext()) {
            ResetHistory();
            return;
        }

        var current = CaptureHistoryState();
        if (historyFrameStart is not null && current is not null && current != historyFrameStart)
            historyPending ??= historyFrameStart;
        if (!ImGui.IsAnyItemActive()) CommitHistory(current);
    }

    private void CommitHistory(string? current)
    {
        if (historyPending is not null && current is not null && historyPending != current) {
            undoHistory.Add(historyPending);
            if (undoHistory.Count > HistoryLimit) undoHistory.RemoveAt(0);
            redoHistory.Clear();
        }
        historyPending = null;
    }

    private void ApplyHistory(bool redo)
    {
        var current = CaptureHistoryState();
        CommitHistory(current);
        var source = redo ? redoHistory : undoHistory;
        var destination = redo ? undoHistory : redoHistory;
        if (current is null || source.Count == 0) return;
        var state = source[^1];
        source.RemoveAt(source.Count - 1);
        destination.Add(current);
        if (editor == 1) {
            var profile = JsonSerializer.Deserialize<RideRailProfile>(state)
                ?? throw new InvalidDataException("Invalid Workshop history profile.");
            rideDocument.Edited = profile;
            variantSelectionProfile = profile;
            canvasDrag = CanvasDrag.None;
            ResetBraceSelection(null);
        }
        else if (editor == 2) {
            Document.Edited = JsonSerializer.Deserialize<TrackPieceShape>(state)
                ?? throw new InvalidDataException("Invalid Workshop history track shape.");
        }
        historyFrameStart = CaptureHistoryState();
        rebuild = true;
        previewReady = false;
        status = redo ? "Redone." : "Undone.";
    }

    private void HandleHistoryShortcuts()
    {
        var io = ImGui.GetIO();
        if (!io.KeyCtrl || io.WantTextInput || ImGui.IsAnyItemActive() || discardAction is not null ||
            openDiscardPopup || openRepositoryPopup || openBraceMeshPopup ||
            ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)) return;
        if (ImGui.IsKeyPressed(ImGuiKey.Z, false)) ApplyHistory(io.KeyShift);
        else if (ImGui.IsKeyPressed(ImGuiKey.Y, false)) ApplyHistory(true);
    }
}
