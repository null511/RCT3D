using Microsoft.Extensions.Logging;
using RCT3D.Configuration;
using RCT3D.Loading;
using RCT3D.Render.Paths;
using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Rides.Stalls;
using RCT3D.Render.Scenery;
using RCT3D.Render.Terrain;
using RCT3D.Render.UI;
using RCT3D.Simulation;

namespace RCT3D.Render.Park;

internal sealed class ParkScreenFactory(
    VulkanRenderResources resources,
    ViewerUiController ui,
    WallSceneryAssetLibrary wallSceneryAssets,
    SmallSceneryAssetLibrary smallSceneryAssets,
    ILogger<ParkScreenFactory> logger,
    StallAssetLibrary stallAssets)
{
    public Task<ParkStartupData> StartAsync(GamePathSettings paths, string libraryPath, GraphicsOptionsSettings graphicsOptions,
        ParkLoadProgress progress)
    {
        return Task.Run(() => {
            var task = progress.BeginTask(ParkLoadPhase.Startup, 0, 6, "Validating game paths...");
            var validationError = GamePathSettingsStore.Validate(paths, requireAll: true);

            if (validationError is not null)
                throw new InvalidOperationException(validationError);

            if (string.IsNullOrWhiteSpace(libraryPath) || !File.Exists(Path.GetFullPath(libraryPath)))
                throw new InvalidOperationException($"OpenRCT2 adapter DLL does not exist: '{libraryPath}'.");

            var openRCT2 = GamePathSettingsStore.ResolveDirectoryPath(paths.OpenRCT2Path!);

            var assetRoot = Path.Combine(AppContext.BaseDirectory, "Assets");
            var missingTexturePath = Path.Combine(assetRoot, "terrain_surface", "missing.png");
            task.Complete();
            task = progress.BeginTask(ParkLoadPhase.Startup, 1, 6, "Loading terrain materials...");
            var terrainMaterials = TerrainMaterialLibrary.Load(assetRoot, null, missingTexturePath);
            task.Complete();
            task = progress.BeginTask(ParkLoadPhase.Startup, 2, 6, "Loading path materials...");
            var pathMaterials = PathMaterialLibrary.Load(assetRoot, missingTexturePath);
            task.Complete();
            task = progress.BeginTask(ParkLoadPhase.Startup, 3, 6, "Loading path accessory assets...");
            var accessories = PathAccessoryAssetLibrary.Load(assetRoot);
            task.Complete();
            task = progress.BeginTask(ParkLoadPhase.Startup, 4, 6, "Preparing vegetation assets...");
            var trees = new VegetationBuilder(assetRoot);
            task.Complete();

            task = progress.BeginTask(ParkLoadPhase.Startup, 5, 6, "Initializing OpenRCT2...");
            logger.LogInformation("Starting the OpenRCT2 park session");
            var simulation = new SimulationBridge(libraryPath, openRCT2);
            task.Complete();
            return new ParkStartupData(simulation, terrainMaterials, pathMaterials, accessories, trees, wallSceneryAssets, smallSceneryAssets, graphicsOptions, stallAssets);
        });
    }

    public ParkScreen Create(ParkStartupData startup, ParkRenderSession session)
    {
        try {
            return new ParkScreen(resources, ui, startup, session);
        }
        catch (Exception failure) {
            Exception? shutdownFailure = null;

            try {
                session?.Dispose();
            }
            catch (Exception ex) {
                shutdownFailure = ex;
            }

            try {
                startup.Dispose();
            }
            catch (Exception ex) {
                shutdownFailure = shutdownFailure is null ? ex : new AggregateException(shutdownFailure, ex);
            }

            if (shutdownFailure is not null)
                throw new AggregateException("Park creation and shutdown failed.", failure, shutdownFailure);

            throw;
        }
    }
}
