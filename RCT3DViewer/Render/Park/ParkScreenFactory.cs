using Microsoft.Extensions.Logging;
using RCT3D.Configuration;
using RCT3D.Render.Paths;
using RCT3D.Render.Paths.Meshing;
using RCT3D.Render.Scenery;
using RCT3D.Render.Terrain;
using RCT3D.Render.UI;
using RCT3D.Simulation;

namespace RCT3D.Render.Park;

internal sealed class ParkScreenFactory(
    VulkanRenderResources resources,
    ViewerUiController ui,
    WallSceneryAssetLibrary wallSceneryAssets,
    ILogger<ParkScreenFactory> logger)
{
    public Task<ParkStartupData> StartAsync(GamePathSettings paths, string libraryPath, GraphicsOptionsSettings graphicsOptions)
    {
        return Task.Run(() => {
            var validationError = GamePathSettingsStore.Validate(paths, requireAll: true);

            if (validationError is not null)
                throw new InvalidOperationException(validationError);

            if (string.IsNullOrWhiteSpace(libraryPath) || !File.Exists(Path.GetFullPath(libraryPath)))
                throw new InvalidOperationException($"OpenRCT2 adapter DLL does not exist: '{libraryPath}'.");

            var openRCT2 = GamePathSettingsStore.ResolveDirectoryPath(paths.OpenRCT2Path!);

            var assetRoot = Path.Combine(AppContext.BaseDirectory, "Assets");
            var missingTexturePath = Path.Combine(assetRoot, "terrain_surface", "missing.png");
            var terrainMaterials = TerrainMaterialLibrary.Load(assetRoot, null, missingTexturePath);
            var pathMaterials = PathMaterialLibrary.Load(assetRoot, missingTexturePath);
            var accessories = PathAccessoryAssetLibrary.Load(assetRoot);
            var trees = new VegetationBuilder(assetRoot);

            logger.LogInformation("Starting the OpenRCT2 park session");
            var simulation = new SimulationBridge(libraryPath, openRCT2);
            return new ParkStartupData(simulation, terrainMaterials, pathMaterials, accessories, trees, wallSceneryAssets, graphicsOptions);
        });
    }

    public ParkScreen Create(ParkStartupData startup)
    {
        ParkRenderSession? session = null;

        try {
            session = new ParkRenderSession(resources, startup);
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
