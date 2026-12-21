import lib.weather;
import lib.common;
import lib.normals;
import lib.fresnel;
import lib.ggx;
import lib.shadow;
import lib.ign;
import lib.sky;
import lib.sky_transmit;

[[vk::binding(0, 3)]] Texture2D<float4> rainScene;
[[vk::binding(1, 3)]] SamplerState rainSceneSampler;
[[vk::binding(2, 3)]] Texture2DArray<float> rainShadowDepth;
[[vk::binding(3, 3)]] SamplerComparisonState rainShadowSampler;
[[vk::binding(4, 3)]] Texture2D<float4> rainSkyTransmit;

[shader("vertex")]
WeatherVertexOutput vertexMain(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID)
{
	return getWeatherVertex(vertexId, instanceId);
}

[shader("fragment")]
float4 fragmentMain(WeatherVertexOutput input)
{
	float2 uv = input.texCoord * 4.0 - float2(0.0, weatherUniforms.texturePhase.x);
	float3 rainData = weatherTextures[0].Sample(weatherSampler, uv).rgb;

	float cameraDistance;
    float3 viewDirection;
    float alpha = getWeatherAlpha(input, rainData.b, 1.0 - saturate(weatherUniforms.snowFraction), cameraDistance, viewDirection);

    if (alpha < 1.0 / 255.0) discard;

    uint width, height, levels;
	rainScene.GetDimensions(0, width, height, levels);
	float2 sceneUv = input.position.xy / float2(width, height);
	float lod = (levels - 1) * (1.0 - smoothstep(2.5, weatherUniforms.sheetParameters.w, cameraDistance));

	float3 tangentNormal = restoreNormal(rainData.rg * 2.0 - 1.0);
	float3 planeNormal = normalize(input.planeNormal);
	float3 tangent = normalize(float3(-planeNormal.z, 0.0, planeNormal.x));
	// Texture V increases down the wind-sheared sheet, including on its back face.
	float3 bitangent = normalize(cross(planeNormal, tangent));
	float3 geoNormal = dot(planeNormal, viewDirection) < 0.0 ? -planeNormal : planeNormal;
	float3 normalOffset = tangent * tangentNormal.x + bitangent * tangentNormal.y;
	float3 normal = normalize(normalOffset + geoNormal * tangentNormal.z);

	float3 viewPosition = mul(float4(input.worldPosition, 1.0), cameraUniforms.view).xyz;
	float4 offsetClip = mul(mul(float4(normalOffset * 0.25, 0.0), cameraUniforms.view), cameraUniforms.projection);
	float2 halfTexel = 0.5 / float2(width, height);
	float2 refractedUv = clamp(sceneUv + offsetClip.xy * (0.5 / max(-viewPosition.z, 0.8)), halfTexel, 1.0 - halfTexel);

	float3 sharp = rainScene.SampleLevel(rainSceneSampler, sceneUv, 0.0).rgb;
	float3 blurred = rainScene.SampleLevel(rainSceneSampler, refractedUv, lod).rgb;

	float3 sunDirection = normalize(sceneUniforms.sunDirection.xyz);
	float NoL = abs(dot(normal, sunDirection));
	float3 specular = 0.0;

	if (NoL > 0.0 && sunDirection.y > 0.0) {
		float3 halfVector = sunDirection + viewDirection;
		float3 halfDirection = halfVector / sqrt(max(dot(halfVector, halfVector), 0.000001));
		float NoV = max(dot(normal, viewDirection), 0.0001);
		float NoH = saturate(dot(normal, halfDirection));
		float HoV = saturate(dot(halfDirection, viewDirection));
		const float roughness = 0.18;
		const float waterF0 = 0.0204;
		float distribution = DistributionGgx(NoH, roughness);
		float geometry = GeometrySchlickGgx(NoV, roughness) * GeometrySchlickGgx(NoL, roughness);
		float directSpecular = distribution * geometry * FresnelSchlick(HoV, waterF0)
			/ max(4.0 * NoV * NoL, 0.0001);
		float shadowVisibility = 1.0;

		if (sceneUniforms.shadowMappingEnabled != 0) {
			int cascade = getShadowCascade(-viewPosition.z);

			if (cascade >= 0) {
				float3 shadowPos = mul_project(input.worldPosition, shadowUniforms.shadowViewProjection[cascade]);
				shadowPos.xy = shadowPos.xy * 0.5 + 0.5;

				float dither = IGN::getAnimated(int2(input.position.xy), sceneUniforms.frameCounter);
				shadowVisibility = getShadowVisibility(rainShadowDepth, rainShadowSampler, shadowPos, cascade, dither);
			}
		}

		float3 sunlight = SunLux * getValFromTLUT(rainSkyTransmit, rainSceneSampler, sky_viewPos, sunDirection);
		specular = directSpecular * NoL * sunlight * shadowVisibility * getWeatherSkyLightF(weatherUniforms.gloom);
	}

    float3 color = lerp(sharp, blurred, alpha) * (1.0 - 0.2 * alpha);

	return float4(color + specular * alpha, 1.0);
}
