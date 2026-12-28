import lib.common;
import lib.normals;
import lib.fresnel;
import lib.ggx;
import lib.shadow;
import lib.hg;
import lib.ign;
import lib.sky;
import lib.sky_transmit;
import lib.uniforms;
import lib.weather;

extern static const bool ShadowsEnabled = true;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(0, 1)]] Texture2D<float4> weatherTextures[2];
[[vk::binding(1, 1)]] SamplerState weatherSampler;
[[vk::binding(0, 2)]] Texture2D<float> weatherDepth;
[[vk::binding(1, 2)]] SamplerState weatherDepthSampler;

[[vk::binding(0, 3)]] Texture2D<float4> rainScene;
[[vk::binding(1, 3)]] SamplerState rainSceneSampler;
[[vk::binding(2, 3)]] Texture2DArray<float> rainShadowDepth;
[[vk::binding(3, 3)]] SamplerComparisonState rainShadowSampler;
[[vk::binding(4, 3)]] Texture2D<float4> rainSkyTransmit;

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
	float2 uv = input.texCoord * 4.0 - float2(0.0, weatherUniforms.texturePhase.x);
	float3 rainData = weatherTextures[0].Sample(weatherSampler, uv).rgb;

    if (weatherUniforms.precipitation <= 0.0001 || rainData.b < (100.0/255.0)) discard;

    float sheltered = 1.0 - getWeatherOcclusion(input.worldPosition);

    float alpha = saturate(rainData.b * sheltered * saturate(weatherUniforms.precipitation) * (1.0 - saturate(weatherUniforms.snowFraction)));

    if (alpha < 1.0 / 255.0) discard;

    float cameraDistance = distance(input.worldPosition, cameraUniforms.cameraPosition.xyz);
    float3 viewDirection = normalize(cameraUniforms.cameraPosition.xyz - input.worldPosition);

    uint width, height, levels;
	rainScene.GetDimensions(0, width, height, levels);
	float2 sceneUv = input.position.xy / float2(width, height);
	float lod = (levels - 1) * (1.0 - smoothstep(2.5, weatherUniforms.sheetParameters.w, cameraDistance));

	float3 normal = restoreNormal(rainData.rg * 2.0 - 1.0);

    float3 viewPosition = mul(float4(input.worldPosition, 1.0), cameraUniforms.view).xyz;
    float4 offsetClip = mul(mul(float4(normal * 0.5, 0.0), cameraUniforms.view), cameraUniforms.projection);
	float2 refractedUv = sceneUv + offsetClip.xy * (0.5 / max(-viewPosition.z, 0.8));

	float3 sharp = rainScene.SampleLevel(rainSceneSampler, sceneUv, 0.0).rgb;
	float3 blurred = rainScene.SampleLevel(rainSceneSampler, refractedUv, lod).rgb;

    float3 sunDirection = sceneUniforms.sunDirection.xyz;

    float cosTheta = dot(-viewDirection, sceneUniforms.skyLightDirection.xyz);
    float3 specular = 0.5 * dualHG(cosTheta, 0.85, -0.3, 0.7);

	float shadowVisibility = 1.0;

	if (ShadowsEnabled) {
		int cascade = getShadowCascade(-viewPosition.z);

		if (cascade >= 0) {
			float3 shadowPos = mul_project(input.worldPosition, shadowUniforms.shadowViewProjection[cascade]);
			shadowPos.xy = shadowPos.xy * 0.5 + 0.5;

			float dither = IGN::getAnimated(int2(input.position.xy), sceneUniforms.frameCounter);
			shadowVisibility = getShadowVisibility(rainShadowDepth, rainShadowSampler, shadowPos, cascade, dither);
		}
	}

    shadowVisibility *= getWeatherSkyLightF(weatherUniforms.gloom);

    float3 sunLight = SunLux * getValFromTLUT(rainSkyTransmit, rainSceneSampler, sky_viewPos, sunDirection);
    float3 moonLight = MoonLux * getValFromTLUT(rainSkyTransmit, rainSceneSampler, sky_viewPos, -sunDirection);
    float3 skyLight = shadowVisibility * (sunLight + moonLight);

    float3 color = lerp(sharp, blurred, alpha) * (1.0 - 0.2 * alpha);

    return float4(color + specular * skyLight * alpha, 1.0);
}
