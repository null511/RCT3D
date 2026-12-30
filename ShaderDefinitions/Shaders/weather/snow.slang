import lib.common;
import lib.shadow;
import lib.hg;
import lib.sky;
import lib.sky_transmit;
import lib.sky_irradiance;
import lib.uniforms;
import lib.weather;
import lib.lighting;

extern static const bool PointLightsEnabled;
extern static const bool ShadowsEnabled;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
//[[vk::binding(4, 0)]] ConstantBuffer<WeatherUniforms> weatherUniforms;
[[vk::binding(0, 1)]] Texture2D<float4> weatherTextures[2];
[[vk::binding(1, 1)]] SamplerState weatherSampler;
[[vk::binding(0, 2)]] Texture2D<float> weatherDepth;
[[vk::binding(1, 2)]] SamplerState weatherDepthSampler;

[[vk::binding(1, 3)]] SamplerState skySampler;
[[vk::binding(2, 3)]] Texture2DArray<float> snowShadowDepth;
[[vk::binding(3, 3)]] SamplerComparisonState snowShadowSampler;
[[vk::binding(4, 3)]] Texture2D<float4> snowSkyTransmit;
[[vk::binding(5, 3)]] Texture2D<float4> snowSkyIrradiance;
[[vk::binding(0, 4)]] StructuredBuffer<LightGridParameters> lightGrid;
[[vk::binding(1, 4)]] StructuredBuffer<LightBin> staticLightBins;
[[vk::binding(2, 4)]] StructuredBuffer<GpuLight> staticLights;
[[vk::binding(3, 4)]] StructuredBuffer<uint> staticLightIndices;
[[vk::binding(4, 4)]] StructuredBuffer<LightBin> dynamicLightBins;
[[vk::binding(5, 4)]] StructuredBuffer<GpuLight> dynamicLights;
[[vk::binding(6, 4)]] StructuredBuffer<uint> dynamicLightIndices;

[shader("vertex")]
WeatherVertexOutput vertexMain(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID)
{
    WeatherVertexOutput output;
    output.worldPosition = getWeatherVertex(vertexId, instanceId, cameraUniforms.cameraPosition.xyz, output.texCoord, output.planeNormal);
    output.position = mul(float4(output.worldPosition, 1.0), cameraUniforms.viewProjection);

    output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);

    return output;
}

[shader("fragment")]
float4 fragmentMain(WeatherVertexOutput input)
{
	float2 uv = input.texCoord * 8.0 - float2(0.0, weatherUniforms.texturePhase.y);
	float particleMask = weatherTextures[1].Sample(weatherSampler, uv).a;

	//float cameraDistance;
	//float3 viewDirection;
	//float alpha = getWeatherAlpha(input, cameraUniforms.cameraPosition.xyz, particleMask, saturate(weatherUniforms.snowFraction), cameraDistance, viewDirection);

    if (weatherUniforms.precipitation <= 0.0001 || particleMask < 100.0 / 255.0) discard;

    float sheltered = 1.0 - getWeatherOcclusion(input.worldPosition);

    float alpha = saturate(particleMask * sheltered);

    //float cameraDistance = distance(input.worldPosition, cameraUniforms.cameraPosition.xyz);
    float3 viewDirection = normalize(cameraUniforms.cameraPosition.xyz - input.worldPosition);

    float visiblity = alpha * saturate(weatherUniforms.precipitation) * saturate(weatherUniforms.snowFraction);
    if (visiblity < 1.0 / 255.0) discard;



    float3 sunDirection = sceneUniforms.sunDirection.xyz;

    float shadowVisibility = 1.0;

    if (ShadowsEnabled) {
        float viewDepth = -mul(float4(input.worldPosition, 1.0), cameraUniforms.view).z;
        int cascade = getShadowCascade(viewDepth);

        if (cascade >= 0) {
            float3 shadowPos = mul_project(input.worldPosition, shadowUniforms.shadowViewProjection[cascade]);
            shadowPos.xy = shadowPos.xy * 0.5 + 0.5;

            shadowVisibility = getShadowVisibility(snowShadowDepth, snowShadowSampler, shadowPos, cascade);
        }
    }

    float cosTheta = dot(-viewDirection, sceneUniforms.skyLightDirection.xyz);
    float sss = dualHG(cosTheta, 0.85, -0.3, 0.7);

    float3 sunLight = SunLux * getValFromTLUT(snowSkyTransmit, skySampler, sky_viewPos, sunDirection);
    float3 moonLight = MoonLux * getValFromTLUT(snowSkyTransmit, skySampler, sky_viewPos, -sunDirection);
    float3 skyLightDirect = shadowVisibility * sss * (sunLight + moonLight);

    float3 skyLightIndirect = sampleSkyIrradiance(snowSkyIrradiance, skySampler, float3(0.0, 1.0, 0.0));

    float3 diffuse = skyLightDirect * getWeatherSkyLightF(weatherUniforms.gloom) + skyLightIndirect;

    if (PointLightsEnabled) {
        diffuse += sampleLightsDiffuse(lightGrid, staticLightBins, staticLights, staticLightIndices, input.worldPosition);
        diffuse += sampleLightsDiffuse(lightGrid, dynamicLightBins, dynamicLights, dynamicLightIndices, input.worldPosition);
    }

    float3 albedo = float3(0.82, 0.88, 0.96);

    return float4(albedo * diffuse * alpha, 1.0);
}
