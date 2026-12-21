using RCT3D.Render.Buffers;
using Silk.NET.Vulkan;

namespace RCT3D.Render.Shaders;

internal sealed class DeferredPassResources : IDisposable
{
    public static int TaaResolveSetIndex(int primaryRead, int historyWrite, bool historyValid) =>
        (primaryRead * 2 + historyWrite) * 2 + (historyValid ? 0 : 1);

    public ComputePassResources Composite { get; }
    public ComputePassResources Volumetric { get; }
    public RainSceneResources RainScene { get; }
    public SsaoPassResources? Ssao { get; }
    public ComputePassResources SkyTransmit { get; }
    public ComputePassResources SkyMultiscatter { get; }
    public ComputePassResources SkyView { get; }
    public ComputePassResources SkyIrradiance { get; }
    public ComputePassResources TaaResolve { get; }
    public ComputePassResources TaaSharpen { get; }
    public ComputePassResources? BloomDown { get; }
    public ComputePassResources? BloomUp { get; }
    public ComputePassResources? BloomComposite { get; }
    public ComputePassResources Tonemap { get; }
    public ComputePassResources Debug { get; }
    public FullscreenPassResources Final { get; }


    public DeferredPassResources(VulkanDeviceContext context, RenderPass swapchainRenderPass, DeferredRenderTargets targets, SkyRenderTargets skyTargets, UniformBufferResources uniformBuffers)
    {
        ComputePassResources? composite = null;
        ComputePassResources? volumetric = null;
        RainSceneResources? rainScene = null;
        SsaoPassResources? ssao = null;
        ComputePassResources? skyTransmit = null;
        ComputePassResources? skyMultiscatter = null;
        ComputePassResources? skyView = null;
        ComputePassResources? skyIrradiance = null;
        ComputePassResources? taaResolve = null;
        ComputePassResources? taaSharpen = null;
        ComputePassResources? bloomDown = null;
        ComputePassResources? bloomUp = null;
        ComputePassResources? bloomComposite = null;
        ComputePassResources? tonemap = null;
        ComputePassResources? debug = null;
        FullscreenPassResources? final = null;

        try {
            skyTransmit = new ComputePassResources(context, "pre/sky_transmit", uniformBuffers.DescriptorSetLayout,
                new[] { Array.Empty<ImageView>() },
                new[] { skyTargets.SkyTransmitView });

            skyMultiscatter = new ComputePassResources(context, "pre/sky_multiscatter", uniformBuffers.DescriptorSetLayout,
                new[] { new[] { skyTargets.SkyTransmitView } },
                new[] { skyTargets.SkyMultiscatterView });

            skyView = new ComputePassResources(context, "pre/sky_view", uniformBuffers.DescriptorSetLayout,
                new[] { new[] { skyTargets.SkyTransmitView, skyTargets.SkyMultiscatterView } },
                new[] { skyTargets.SkyViewView });

            skyIrradiance = new ComputePassResources(context, "pre/sky_irradiance", uniformBuffers.DescriptorSetLayout,
                new[] { new[] { skyTargets.SkyViewView, skyTargets.SkyTransmitView, skyTargets.SkyIrradianceView } },
                new[] { skyTargets.SkyIrradianceView },
                new[] { new[] { ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.General } });

            // Disabled frames bind an already readable image; neither shader samples this slot when SSAO is off.
            var ssaoView = targets.AlbedoView;
            if (targets.Ssao is { } ssaoTargets) {
                ssao = new SsaoPassResources(context, targets, uniformBuffers.DescriptorSetLayout);
                ssaoView = ssaoTargets.VisibilityView;
            }

            ImageView[] compositeInputs = [
                targets.AlbedoView, targets.NormalsView, targets.SpecularView, targets.DepthView,
                skyTargets.SkyTransmitView, skyTargets.SkyViewView, skyTargets.SkyIrradianceView,
                targets.ShadowTargets!.CascadeDepthView,
            ];
            ImageLayout[] compositeLayouts = [
                ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
                ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
                ImageLayout.General, ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
            ];
            var primaryZero = targets.Primary(0).View;
            composite = new ComputePassResources(context, "post/composite", uniformBuffers.DescriptorSetLayout,
                [[.. compositeInputs, targets.AlbedoView], [.. compositeInputs, ssaoView]],
                [primaryZero, primaryZero], [compositeLayouts, compositeLayouts], useComparisonSampler: true);

            ImageView[] volumetricInputs = [
                targets.AlbedoView, targets.NormalsView, targets.AlbedoView, targets.ForwardDepthView,
                skyTargets.SkyTransmitView, skyTargets.SkyMultiscatterView, targets.AlbedoView,
                targets.ShadowTargets!.CascadeDepthView, targets.AlbedoView,
            ];
            ImageLayout[] volumetricLayouts = [
                ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
                ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
                ImageLayout.ShaderReadOnlyOptimal, ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
            ];
            volumetric = new ComputePassResources(context, "post/volumetric", uniformBuffers.DescriptorSetLayout,
                [volumetricInputs], [primaryZero], [volumetricLayouts], useComparisonSampler: true);

            var primaryInputs = new[] { new[] { targets.Primary(0).View }, new[] { targets.Primary(1).View } };
            var primaryOutputs = new[] { targets.Primary(1).View, targets.Primary(0).View };
            var resolveInputs = new ImageView[8][];
            var resolveOutputs = new ImageView[8][];
            var resolveInputLayouts = new ImageLayout[8][];
            var resolveLayouts = new[] {
                ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
                ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal
            };

            for (var primaryRead = 0; primaryRead < 2; primaryRead++) {
                for (var historyWrite = 0; historyWrite < 2; historyWrite++) {
                    for (var historyMode = 0; historyMode < 2; historyMode++) {
                        var historyValid = historyMode == 0;
                        var set = TaaResolveSetIndex(primaryRead, historyWrite, historyValid);
                        var primary = targets.Primary(primaryRead).View;
                        // On reset, bind a readable image without accessing undefined history.
                        var historyRead = historyValid ? targets.TaaHistory(historyWrite ^ 1).View : primary;
                        resolveInputs[set] = new[] { primary, historyRead, targets.DepthView, targets.VehicleMotionView };
                        resolveOutputs[set] = new[] { primaryOutputs[primaryRead], targets.TaaHistory(historyWrite).View };
                        resolveInputLayouts[set] = resolveLayouts;
                    }
                }
            }

            taaResolve = new ComputePassResources(context, "post/taa_resolve", uniformBuffers.DescriptorSetLayout, resolveInputs, resolveOutputs, resolveInputLayouts);
            taaSharpen = new ComputePassResources(context, "post/taa_sharpen", uniformBuffers.DescriptorSetLayout, primaryInputs, primaryOutputs);
            var bloom = targets.Bloom!;
            if (bloom.LevelCount > 0) {
                var downInputs = new ImageView[bloom.LevelCount + 1][];
                var downOutputs = new ImageView[bloom.LevelCount + 1];
                for (var primary = 0; primary < 2; primary++) {
                    downInputs[primary] = new[] { targets.Primary(primary).View };
                    downOutputs[primary] = bloom.View(0);
                }
                for (var level = 1; level < bloom.LevelCount; level++) {
                    downInputs[level + 1] = new[] { bloom.View(level - 1) };
                    downOutputs[level + 1] = bloom.View(level);
                }
                bloomDown = new ComputePassResources(context, "post/bloom_down", uniformBuffers.DescriptorSetLayout, downInputs, downOutputs);
                if (bloom.LevelCount > 1) {
                    var upInputs = new ImageView[bloom.LevelCount - 1][];
                    var upOutputs = new ImageView[bloom.LevelCount - 1];
                    for (var level = 1; level < bloom.LevelCount; level++) {
                        upInputs[level - 1] = new[] { bloom.View(level) };
                        upOutputs[level - 1] = bloom.View(level - 1);
                    }
                    bloomUp = new ComputePassResources(context, "post/bloom_up", uniformBuffers.DescriptorSetLayout, upInputs, upOutputs);
                }
                bloomComposite = new ComputePassResources(context, "post/bloom_composite", uniformBuffers.DescriptorSetLayout,
                    new[] { new[] { bloom.View(0), targets.Primary(0).View }, new[] { bloom.View(0), targets.Primary(1).View } }, primaryOutputs);
            }
            tonemap = new ComputePassResources(context, "post/tonemap", uniformBuffers.DescriptorSetLayout, primaryInputs, primaryOutputs);
            
            ImageView[] DebugInputs(int primary, ImageView ao) =>
                [targets.AlbedoView, targets.NormalsView, targets.SpecularView, targets.Primary(primary).View, ao];
            debug = new ComputePassResources(context, "post/debug", uniformBuffers.DescriptorSetLayout,
                [DebugInputs(0, targets.AlbedoView), DebugInputs(1, targets.AlbedoView), DebugInputs(0, ssaoView), DebugInputs(1, ssaoView)],
                [primaryOutputs[0], primaryOutputs[1], primaryOutputs[0], primaryOutputs[1]]);

            final = new FullscreenPassResources(context, swapchainRenderPass, "post/final", uniformBuffers.DescriptorSetLayout, primaryInputs);
            rainScene = new RainSceneResources(context, targets.Extent, targets.Primary(0).View, uniformBuffers.DescriptorSetLayout, targets.ShadowTargets!.CascadeDepthView, skyTargets.SkyTransmitView, skyTargets.SkyIrradianceView);

            Composite = composite;
            Volumetric = volumetric;
            RainScene = rainScene;
            Ssao = ssao;
            SkyTransmit = skyTransmit;
            SkyMultiscatter = skyMultiscatter;
            SkyView = skyView;
            SkyIrradiance = skyIrradiance;
            TaaResolve = taaResolve;
            TaaSharpen = taaSharpen;
            BloomDown = bloomDown;
            BloomUp = bloomUp;
            BloomComposite = bloomComposite;
            Tonemap = tonemap;
            Debug = debug;
            Final = final;
        }
        catch {
            composite?.Dispose();
            volumetric?.Dispose();
            rainScene?.Dispose();
            ssao?.Dispose();
            skyTransmit?.Dispose();
            skyMultiscatter?.Dispose();
            skyView?.Dispose();
            skyIrradiance?.Dispose();
            taaResolve?.Dispose();
            taaSharpen?.Dispose();
            bloomDown?.Dispose();
            bloomUp?.Dispose();
            bloomComposite?.Dispose();
            tonemap?.Dispose();
            debug?.Dispose();
            final?.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Final.Dispose();
        Debug.Dispose();
        Tonemap.Dispose();
        BloomComposite?.Dispose();
        BloomUp?.Dispose();
        BloomDown?.Dispose();
        TaaSharpen.Dispose();
        TaaResolve.Dispose();
        Composite.Dispose();
        Volumetric.Dispose();
        RainScene.Dispose();
        Ssao?.Dispose();
        SkyIrradiance.Dispose();
        SkyView.Dispose();
        SkyMultiscatter.Dispose();
        SkyTransmit.Dispose();
    }
}
