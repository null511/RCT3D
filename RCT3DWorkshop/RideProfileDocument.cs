using RCT3D.Render.Rides;

namespace RCT3D.Workshop;

internal sealed class RideProfileDocument
{
    private string? savedText;
    private string? savedState;

    public required EditableTrackDefinition Definition { get; init; }
    public string? SourcePath { get; private set; }
    public RideRailProfile? Edited { get; set; }
    public bool IsDirty => Edited is not null && Edited.Serialize() != savedState;

    public void DiscardChanges()
    {
        Edited = savedState is null ? null : RideRailProfile.Parse(savedState);
    }

    public void Load(string repository)
    {
        var path = Path.Combine(repository, "RCT3DViewer", "Content", "Rides", Definition.FileName);
        var text = File.ReadAllText(path);
        var profile = RideRailProfile.Parse(text);
        SourcePath = path;
        savedText = text;
        savedState = profile.Serialize();
        Edited = profile;
    }

    public void Save()
    {
        if (Edited is null || SourcePath is null) return;
        if (File.ReadAllText(SourcePath) != savedText)
            throw new IOException("The source file changed outside Workshop. Reload it before saving to avoid overwriting those changes.");
        Edited.Save(SourcePath);
        savedState = Edited.Serialize();
        savedText = File.ReadAllText(SourcePath);
    }
}
