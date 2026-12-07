namespace RCT3D.Configuration;

internal sealed class GamePathConfiguration
{
    private readonly GamePathSettingsStore store;

    public GamePathSettings Saved { get; private set; }
    public string? LoadError { get; }


    public GamePathConfiguration(GamePathSettingsStore store)
    {
        this.store = store;
        Saved = store.Load(out var error);
        LoadError = error;
    }

    public void Save(GamePathSettings settings)
    {
        store.Save(settings);
        Saved = settings;
    }
}
