using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace RCT3D.Configuration;

internal sealed class GraphicsOptionsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new() {
        WriteIndented = true,
    };

    private readonly string _settingsPath;
    private readonly ILogger<GraphicsOptionsStore> logger;


    public GraphicsOptionsStore(ILogger<GraphicsOptionsStore> logger)
    {
        this.logger = logger;
        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrWhiteSpace(localApplicationData))
            throw new InvalidOperationException("The per-user application data directory is unavailable.");

        _settingsPath = Path.Combine(localApplicationData, "RCT3DViewer", "graphics-options.json");
    }

    public GraphicsOptionsSettings Load()
    {
        try {
            var settings = JsonSerializer.Deserialize<GraphicsOptionsSettings>(File.ReadAllText(_settingsPath));

            if (settings is null) {
                logger.LogWarning("Graphics settings in {SettingsPath} are null; using defaults", _settingsPath);
                return GraphicsOptionsSettings.Defaults;
            }

            if (!IsValid(settings)) {
                logger.LogWarning("Graphics settings in {SettingsPath} contain invalid values; using defaults", _settingsPath);
                return GraphicsOptionsSettings.Defaults;
            }

            return settings;
        }
        catch (FileNotFoundException) {
            return GraphicsOptionsSettings.Defaults;
        }
        catch (DirectoryNotFoundException) {
            return GraphicsOptionsSettings.Defaults;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) {
            logger.LogWarning(ex, "Could not read graphics settings from {SettingsPath}; using defaults", _settingsPath);
            return GraphicsOptionsSettings.Defaults;
        }
    }

    public void Save(GraphicsOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!IsValid(settings))
            throw new ArgumentOutOfRangeException(nameof(settings));

        var directory = Path.GetDirectoryName(_settingsPath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $"graphics-options-{Guid.NewGuid():N}.tmp");

        try {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                JsonSerializer.Serialize(stream, settings, SerializerOptions);
                stream.Flush(true);
            }

            File.Move(temporaryPath, _settingsPath, true);
        }
        finally {
            try {
                File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                logger.LogWarning(ex, "Could not remove graphics settings staging file {TemporaryPath}", temporaryPath);
            }
        }
    }

    private static bool IsValid(GraphicsOptionsSettings settings) =>
        float.IsFinite(settings.FieldOfView) && settings.FieldOfView is >= 30.0f and <= 120.0f
        && float.IsFinite(settings.LookAheadDistance) && settings.LookAheadDistance is >= 0.0f and <= 12.0f
        && float.IsFinite(settings.Lod1Distance) && settings.Lod1Distance is >= 0.0f and <= 400.0f
        && float.IsFinite(settings.Lod2Distance) && settings.Lod2Distance is >= 0.0f and <= 400.0f
        && settings.Lod1Distance <= settings.Lod2Distance
        && float.IsFinite(settings.Sharpening) && settings.Sharpening is >= 0.0f and <= 1.0f
        && float.IsFinite(settings.MipBias) && settings.MipBias is >= -2.0f and <= 0.0f
        && float.IsFinite(settings.BloomStrength) && settings.BloomStrength is >= 0.0f and <= 8.0f
        && float.IsFinite(settings.RidesRenderDistance) && settings.RidesRenderDistance is >= 0.0f and <= 400.0f
        && float.IsFinite(settings.RideVehiclesRenderDistance) && settings.RideVehiclesRenderDistance is >= 0.0f and <= 400.0f
        && float.IsFinite(settings.SupportsRenderDistance) && settings.SupportsRenderDistance is >= 0.0f and <= 400.0f
        && float.IsFinite(settings.SceneryRenderDistance) && settings.SceneryRenderDistance is >= 0.0f and <= 400.0f
        && float.IsFinite(settings.PeepsRenderDistance) && settings.PeepsRenderDistance is >= 0.0f and <= 400.0f
        && settings.ShadowResolution is 512 or 1024 or 2048 or 4096
        && float.IsFinite(settings.ShadowRadius) && settings.ShadowRadius is >= 16.0f and <= 512.0f;
}
