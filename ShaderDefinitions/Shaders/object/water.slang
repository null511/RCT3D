import lib.common;
import lib.uniforms;
import lib.colors;
import lib.fresnel;
import lib.ggx;
import lib.shadow;
import lib.ign;
import lib.sky;
import lib.sky_transmit;
import lib.sky_view;
import lib.lighting;

extern static const bool PointLightsEnabled;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(4, 0)]] ConstantBuffer<WeatherUniforms> weatherUniforms;

[[vk::binding(0, 1)]] Texture2D<float4> sky_transmit;
[[vk::binding(1, 1)]] Texture2D<float4> sky_view;
[[vk::binding(3, 1)]] Texture2D<float4> waterNormal;
[[vk::binding(4, 1)]] SamplerState waterSampler;
[[vk::binding(7, 1)]] Texture2DArray<float> shadowDepth;
[[vk::binding(8, 1)]] SamplerState linearSampler;
[[vk::binding(9, 1)]] SamplerComparisonState shadowSampler;
[[vk::binding(0, 2)]] StructuredBuffer<LightGridParameters> lightGrid;
[[vk::binding(1, 2)]] StructuredBuffer<LightBin> staticLightBins;
[[vk::binding(2, 2)]] StructuredBuffer<GpuLight> staticLights;
[[vk::binding(3, 2)]] StructuredBuffer<uint> staticLightIndices;
[[vk::binding(4, 2)]] StructuredBuffer<LightBin> dynamicLightBins;
[[vk::binding(5, 2)]] StructuredBuffer<GpuLight> dynamicLights;
[[vk::binding(6, 2)]] StructuredBuffer<uint> dynamicLightIndices;

struct VertexInput {
    float3 position : POSITION;
    float3 normal : NORMAL;
    float3 flow : TEXCOORD0;
};

struct VertexStageOutput {
    float4 position : SV_Position;
    float3 worldPosition : TEXCOORD0;
    float3 normal : NORMAL;
    float3 flow : TEXCOORD1;
};

[shader("vertex")]
VertexStageOutput vertexMain(VertexInput input)
{
    float4 viewPosition = mul(float4(input.position, 1.0), cameraUniforms.view);

    VertexStageOutput output;
    output.position = mul(viewPosition, cameraUniforms.projection);
    output.worldPosition = input.position;
    output.normal = input.normal;
    output.flow = input.flow;

    output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);

    return output;
}

struct FragmentOutput {
    [[vk::location(0), vk::index(0)]] float4 color : SV_Target0;
    [[vk::location(0), vk::index(1)]] float4 transmission : SV_Target1;
};

float2 sampleRippleSlope(float2 uv)
{
    // Evolve the pattern without adding travel against the wind or channel flow.
    float phase = sceneUniforms.waterFlowPhase * 6.2831853;
    float coarseBlend = 0.5 - 0.5 * cos(phase);
    float fineBlend = 0.5 - 0.5 * sin(phase);
    float3 coarse0 = waterNormal.Sample(waterSampler, uv / 8.0).xyz * 2.0 - 1.0;
    float3 coarse1 = waterNormal.Sample(waterSampler, uv / 8.0 + float2(0.43, 0.29)).xyz * 2.0 - 1.0;
    float2 fineUv = float2(-uv.y, uv.x) / 2.0;
    float3 fine0 = waterNormal.Sample(waterSampler, fineUv + float2(0.37, 0.61)).xyz * 2.0 - 1.0;
    float3 fine1 = waterNormal.Sample(waterSampler, fineUv + float2(0.79, 0.13)).xyz * 2.0 - 1.0;
    float2 coarse = lerp(coarse0.xy / max(coarse0.z, 0.2), coarse1.xy / max(coarse1.z, 0.2), coarseBlend);
    float2 fine = lerp(fine0.xy / max(fine0.z, 0.2), fine1.xy / max(fine1.z, 0.2), fineBlend);
    return coarse * 0.24 + float2(fine.y, -fine.x) * 0.12;
}

float3 sampleRipple(float3 position, float3 normal)
{
    // World-space projections avoid collapsing the texture on steep channels.
    float3 weights = pow(abs(normal), 4.0);
    weights /= max(weights.x + weights.y + weights.z, 0.0001);
    float2 yz = sampleRippleSlope(position.yz);
    float2 xz = sampleRippleSlope(position.xz);
    float2 xy = sampleRippleSlope(position.xy);
    return float3(0.0, yz.x, yz.y) * weights.x
        + float3(xz.x, 0.0, xz.y) * weights.y
        + float3(xy.x, xy.y, 0.0) * weights.z;
}

[shader("fragment")]
FragmentOutput fragmentMain(VertexStageOutput input, bool isFrontFace: SV_IsFrontFace)
{
    float3 geometricNormal = normalize(input.normal);

    float3 ripple;
    if (dot(input.flow, input.flow) > 0.0001) {
        float phase0 = sceneUniforms.waterFlowPhase;
        float phase1 = frac(phase0 + 0.5);
        float weight = 1.0 - abs(2.0 * phase0 - 1.0);
        ripple = lerp(
            sampleRipple(input.worldPosition - input.flow * (phase1 * 2.0), geometricNormal),
            sampleRipple(input.worldPosition - input.flow * (phase0 * 2.0), geometricNormal), weight);
    }
    else {
        ripple = sampleRipple(input.worldPosition - float3(sceneUniforms.waterOffset.x, 0.0, sceneUniforms.waterOffset.y), geometricNormal);
    }

    float3 normal = normalize(geometricNormal + ripple - geometricNormal * dot(ripple, geometricNormal));

    if (!isFrontFace) {
        normal = -normal;
        geometricNormal = -geometricNormal;
    }

    float3 sunDir = sceneUniforms.sunDirection.xyz;

    // Filter unresolved normal detail and the light's finite half-vector footprint.
    const float f0 = 0.02;
    float3 normalDx = ddx(normal);
    float3 normalDy = ddy(normal);
    float normalVariance = 0.5 * (dot(normalDx, normalDx) + dot(normalDy, normalDy));
    float angularRadius = sunDir.y > 0.0 ? SunAngularRadius : MoonAngularRadius;
    float roughness = sqrt(sqrt(pow2(pow2(0.02)) + min(normalVariance, 0.25) + pow2(angularRadius * 0.5)));

    float3 viewDirection = normalize(cameraUniforms.cameraPosition.xyz - input.worldPosition);
    float3 reflectDir = normalize(reflect(-viewDirection, normal));

    float nDotV = max(dot(normal, viewDirection), 0.0001);

    // Sky Reflections
    float fresnel_sky = FresnelSchlick(nDotV, f0);
    float3 reflectColor = getValFromSkyLUT(sky_view, linearSampler, reflectDir, sunDir);

    float3 lightDirection = sunDir.y > 0.0 ? sunDir : -sunDir;
    float nDotL = max(dot(normal, lightDirection), 0.0);
    float3 halfDirection = normalize(lightDirection + viewDirection);
    float nDotH = max(dot(normal, halfDirection), 0.0);
    float hDotV = max(dot(halfDirection, viewDirection), 0.0);
    float distribution = DistributionGgx(nDotH, roughness);
    float geometry = GeometrySchlickGgx(nDotV, roughness) * GeometrySchlickGgx(nDotL, roughness);
    float directSpecular = distribution * geometry * FresnelSchlick(hDotV, f0)
        / max(4.0 * nDotV * nDotL, 0.0001);

    float shadowVisibility = 1.0;
    if (sceneUniforms.shadowMappingEnabled != 0) {
        float viewDepth = -mul(float4(input.worldPosition, 1.0), cameraUniforms.view).z;
        int cascade = getShadowCascade(viewDepth);

        if (cascade >= 0) {
            float3 shadowPos = mul_project(input.worldPosition + geometricNormal * 0.02, shadowUniforms.shadowViewProjection[cascade]);
            shadowPos.xy = shadowPos.xy * 0.5 + 0.5;

            float dither = IGN::getAnimated(int2(input.position.xy), sceneUniforms.frameCounter);
            float3 shadowScale = GetShadowProjectionScale(shadowUniforms.shadowProjection[cascade]);
            shadowVisibility = getShadowVisibility(shadowDepth, shadowSampler, shadowPos, shadowScale, cascade, dither);
        }
    }

    shadowVisibility *= getWeatherSkyLightF(weatherUniforms.gloom);

    float3 light = (sunDir.y > 0.0 ? SunLux : MoonLux) * getValFromTLUT(sky_transmit, linearSampler, sky_viewPos, lightDirection);
    float3 sunSpecular = directSpecular * nDotL * shadowVisibility * light;

    // final
    float4 color;
    color.rgb = reflectColor;
    color.a = fresnel_sky;

    float3 pointSpecular = 0.0;
    if (PointLightsEnabled) {
        pointSpecular = sampleLights(lightGrid, staticLightBins, staticLights, staticLightIndices,
            input.worldPosition, geometricNormal, normal, viewDirection, 0.0, roughness, 0.0, f0);
        pointSpecular += sampleLights(lightGrid, dynamicLightBins, dynamicLights, dynamicLightIndices,
            input.worldPosition, geometricNormal, normal, viewDirection, 0.0, roughness, 0.0, f0);
    }

    FragmentOutput output;
    output.color = float4(color.rgb * color.a + sunSpecular + pointSpecular, 0.0);
    output.transmission = float4(srgbToLinear(sceneUniforms.waterColour.rgb) * (1.0 - color.a), 1.0);
    return output;
}
