import lib.common;
import lib.uniforms;
import lib.colors;
import lib.fresnel;
import lib.celestial;
import lib.sky;
import lib.sky_transmit;
import lib.sky_view;
import lib.static_lighting;

extern static const bool PointLightsEnabled = true;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;

[[vk::binding(0, 1)]] Texture2D<float4> sky_transmit;
[[vk::binding(1, 1)]] Texture2D<float4> sky_view;
[[vk::binding(8, 1)]] SamplerState linearSampler;
[[vk::binding(0, 2)]] StructuredBuffer<StaticLightGridParameters> staticLightGrid;
[[vk::binding(1, 2)]] StructuredBuffer<StaticLightBin> staticLightBins;
[[vk::binding(2, 2)]] StructuredBuffer<StaticGpuLight> staticLights;
[[vk::binding(3, 2)]] StructuredBuffer<uint> staticLightIndices;

struct VertexInput {
    float3 position : POSITION;
    float3 normal : NORMAL;
};

struct VertexStageOutput {
    float4 position : SV_Position;
    float3 worldPosition : TEXCOORD0;
    float3 normal : NORMAL;
};

[shader("vertex")]
VertexStageOutput vertexMain(VertexInput input)
{
    float4 viewPosition = mul(float4(input.position, 1.0), cameraUniforms.view);

    VertexStageOutput output;
    output.position = mul(viewPosition, cameraUniforms.projection);
    output.worldPosition = input.position;
    output.normal = input.normal;

    output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);

    return output;
}

struct FragmentOutput {
    [[vk::location(0), vk::index(0)]] float4 color : SV_Target0;
    [[vk::location(0), vk::index(1)]] float4 transmission : SV_Target1;
};

[shader("fragment")]
FragmentOutput fragmentMain(VertexStageOutput input, bool isFrontFace: SV_IsFrontFace)
{
    float3 normal = normalize(input.normal);
    if (!isFrontFace) normal = -normal;

    float3 sunDir = normalize(sceneUniforms.sunDirection.xyz);

    // specular
    const float f0 = 0.02;
    const float roughness = 0.02;

    float3 viewDirection = normalize(cameraUniforms.cameraPosition.xyz - input.worldPosition);
    float3 reflectDir = normalize(reflect(-viewDirection, normal));

    float nDotV = max(dot(normal, viewDirection), 0.0001);

    // Sky Reflections
    float fresnel_sky = FresnelSchlick(nDotV, f0);
    float3 reflectColor = getValFromSkyLUT(sky_view, linearSampler, reflectDir, sunDir);

    if (rayIntersectSphere(sky_viewPos, reflectDir, GroundRadius_MM) < 0.0) {
        // apply transmittance to all celestial objects (sun, moon, stars)
        float3 spaceTransmit = getValFromTLUT(sky_transmit, linearSampler, reflectDir, sunDir);

        reflectColor += SunLuminance * renderSun(reflectDir, sunDir) * spaceTransmit;
    }

    // final
    float4 color;
    color.rgb = reflectColor;
    color.a = fresnel_sky;
    float3 pointSpecular = 0.0;
if (PointLightsEnabled)
    pointSpecular = sampleStaticLights(staticLightGrid, staticLightBins, staticLights, staticLightIndices,
        input.worldPosition, normal, normal, viewDirection, 0.0, roughness, 0.0, f0);

    FragmentOutput output;
    output.color = float4(color.rgb * color.a + pointSpecular, 0.0);
    output.transmission = float4(srgbToLinear(sceneUniforms.waterColour.rgb) * (1.0 - color.a), 1.0);
    return output;
}
