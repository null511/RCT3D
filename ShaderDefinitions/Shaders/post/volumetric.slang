import lib.common;
import lib.uniforms;
import lib.celestial;
import lib.sky;
import lib.sky_transmit;
import lib.sky_multiscatter;
import lib.shadow;
import lib.ign;

extern static const bool ShadowsEnabled = true;

static const float VL_SampleCount = 16;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(4, 0)]] ConstantBuffer<WeatherUniforms> weatherUniforms;

[[vk::binding(3, 1)]] Texture2D<float> defer_depth;
[[vk::binding(4, 1)]] Texture2D<float4> sky_transmit;
[[vk::binding(5, 1)]] Texture2D<float4> sky_multiscatter;
[[vk::binding(7, 1)]] Texture2DArray<float> shadowDepth;
[[vk::binding(9, 1)]] SamplerState linearSampler;
[[vk::binding(10, 1)]] SamplerComparisonState linearShadowSampler;
[[vk::binding(11, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> sceneOutput;

[shader("compute")]
[numthreads(16, 16)]
void main(uint2 globalPos: SV_DispatchThreadID) {
    if (any(globalPos >= sceneUniforms.renderDimensions)) return;

    int3 pos = int3(globalPos, 0);
    float depth = defer_depth.Load(pos);

    float3 viewPosition = reconstructViewPosition(globalPos, depth, sceneUniforms.renderDimensions,
        cameraUniforms.projectionInverse, sceneUniforms.taa_jitter);
    float3 worldPosition = mul(float4(viewPosition, 1.0), cameraUniforms.viewInverse).xyz;

    float3 cameraToFragment = worldPosition - cameraUniforms.cameraPosition.xyz;
    float traceDistance = length(cameraToFragment);
    float3 localViewDir = cameraToFragment / traceDistance;

    float3 localSunDir = normalize(sceneUniforms.sunDirection.xyz);

    float SkyLightWeatherF = getWeatherSkyLightF(weatherUniforms.gloom);
    float3 sunLight = getValFromTLUT(sky_transmit, linearSampler, sky_viewPos, localSunDir) * SunLux;
    float3 moonLight = getValFromTLUT(sky_transmit, linearSampler, sky_viewPos, -localSunDir) * MoonLux;
    float3 skyLight = SkyLightWeatherF * (sunLight + moonLight);

    float3 psiMS = getValFromMultiScattLUT(sky_multiscatter, linearSampler, sky_viewPos, localSunDir);

    float3 skyLightDirection = sceneUniforms.sunDirection.y > 0.0 ? localSunDir : -localSunDir;
    float cosTheta = dot(localViewDir, skyLightDirection);
    float miePhaseValue = getMiePhase(cosTheta);
    //float rayleighPhaseValue = getRayleighPhase(-cosTheta);

    float altitude_KM = getSkyAltitudeKM(sky_viewPos);
    MieSample mie = MieSample.build(altitude_KM);
    mie = mie * (0.000001 * (weatherUniforms.precipitation * 666.0 + 1.0));

    float extinction = mie.scattering + mie.absorption;

    float stepDist = traceDistance / VL_SampleCount;
    float sampleTransmittance = exp(-stepDist * extinction);

    float dither = IGN::getAnimated(globalPos, sceneUniforms.frameCounter);

    float3 scattering = 0.0;
    float transmittance = 1.0;

    for (int i = 0; i < VL_SampleCount; i++) {
        float stepF = (i + dither) / VL_SampleCount;

        float3 traceWorldPos = stepF * cameraToFragment + cameraUniforms.cameraPosition.xyz;

        float shadowF = 1.0;
        if (ShadowsEnabled) {
            float traceViewDepth = stepF * -viewPosition.z;
            int cascade = getShadowCascade(traceViewDepth);

            if (cascade >= 0) {
                float3 shadowPos = mul_project(traceWorldPos, shadowUniforms.shadowViewProjection[cascade]);
                shadowPos.xy = shadowPos.xy * 0.5 + 0.5;

                shadowF = getShadowVisibility(shadowDepth, linearShadowSampler, shadowPos, cascade);
            }
        }

        float3 skyLightTransmittance = skyLight * shadowF;
        //float3 rayleighInScattering = rayleighScattering * (rayleighPhaseValue * skyLightTransmittance + psiMS);
        float3 mieInScattering = mie.scattering * (miePhaseValue * skyLightTransmittance + psiMS);
        float3 inScattering = mieInScattering;// (rayleighInScattering + mieInScattering);

        float3 scatteringIntegral = (inScattering - inScattering * sampleTransmittance) / extinction;

        scattering += scatteringIntegral * transmittance;
        transmittance *= sampleTransmittance;
    }

    float3 color = sceneOutput.Load(globalPos).rgb;

    color = color * transmittance + scattering;
    //color = clamp(color, 0.0, half.maxValue);

    sceneOutput[globalPos] = float4(color, 1.0);
}
