using RCT3D.Render.Rides.Tracks;

namespace RCT3D.Workshop;

internal sealed class TrackPartDocument(TrackPart part)
{
    private string? savedText;
    private TrackPieceShape? saved;

    public TrackPart Part { get; } = part;
    public string? SourcePath { get; private set; }
    public TrackPieceShape? Edited { get; set; }
    public bool IsDirty => Edited is not null && Edited != saved;

    public void DiscardChanges() => Edited = saved;

    public void Load(string repository)
    {
        var path = Path.Combine(repository, "RCT3DViewer", "Content", "TrackPieces", Part.FileName);
        var text = File.ReadAllText(path);
        var shape = TrackPieceShape.Parse(text);
        SourcePath = path;
        savedText = text;
        saved = shape;
        Edited = shape;
    }

    public void Save()
    {
        if (Edited is null || SourcePath is null) return;
        if (File.ReadAllText(SourcePath) != savedText)
            throw new IOException("The source file changed outside Workshop. Reload it before saving to avoid overwriting those changes.");
        Edited.Save(SourcePath);
        saved = Edited;
        savedText = File.ReadAllText(SourcePath);
    }
}
