using System.Text.Json;

namespace RCT3D.Configuration;

internal sealed record AudioOptionsSettings
{
    public bool Muted { get; init; }
    public float EffectsVolume { get; init; } = 1.0f;
    public float MusicVolume { get; init; } = 1.0f;
}

internal sealed class AudioOptionsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new() {
        WriteIndented = true,
    };

    private readonly string settingsPath;


    public AudioOptionsStore()
    {
        var directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("The per-user application data directory is unavailable.");
        settingsPath = Path.Combine(directory, "RCT3DViewer", "audio-options.json");
    }

    public AudioOptionsSettings Load()
    {
        if (!File.Exists(settingsPath))
            return new AudioOptionsSettings();

        var settings = JsonSerializer.Deserialize<AudioOptionsSettings>(File.ReadAllText(settingsPath))
            ?? throw new InvalidDataException("Audio settings are empty.");

        Validate(settings);
        return settings;
    }

    public void Save(AudioOptionsSettings settings)
    {
        Validate(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
        var temporaryPath = Path.Combine(Path.GetDirectoryName(settingsPath)!, $"audio-options-{Guid.NewGuid():N}.tmp");
        
        try {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                JsonSerializer.Serialize(stream, settings, SerializerOptions);
                stream.Flush(true);
            }

            File.Move(temporaryPath, settingsPath, true);
        }
        finally {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static void Validate(AudioOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!float.IsFinite(settings.EffectsVolume) || settings.EffectsVolume is < 0.0f or > 1.0f
            || !float.IsFinite(settings.MusicVolume) || settings.MusicVolume is < 0.0f or > 1.0f)
            throw new InvalidDataException("Audio volume settings must be between 0 and 1.");
    }
}
