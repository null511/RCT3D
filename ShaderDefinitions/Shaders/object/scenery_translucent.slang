import lib.common;
import lib.colors;
import lib.uniforms;
import lib.normals;
import lib.fresnel;
import lib.ggx;
import lib.shadow;
import lib.ign;
import lib.sky;
import lib.sky_transmit;
import lib.sky_view;
import lib.celestial;
import lib.lighting;

extern static const bool PointLightsEnabled;
extern static const bool ShadowsEnabled;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(4, 0)]] ConstantBuffer<WeatherUniforms> weatherUniforms;

[[vk::binding(0, 1)]] Texture2D<float4> modelTextures[4096];
[[vk::binding(0, 2)]] SamplerState modelSampler;
[[vk::binding(0, 3)]] Texture2D<float4> skyTransmit;
[[vk::binding(1, 3)]] Texture2D<float4> skyView;
[[vk::binding(7, 3)]] Texture2DArray<float> shadowDepth;
[[vk::binding(8, 3)]] SamplerState linearSampler;
[[vk::binding(9, 3)]] SamplerComparisonState shadowSampler;
[[vk::binding(0, 4)]] StructuredBuffer<LightGridParameters> lightGrid;
[[vk::binding(1, 4)]] StructuredBuffer<LightBin> staticLightBins;
[[vk::binding(2, 4)]] StructuredBuffer<GpuLight> staticLights;
[[vk::binding(3, 4)]] StructuredBuffer<uint> staticLightIndices;
[[vk::binding(4, 4)]] StructuredBuffer<LightBin> dynamicLightBins;
[[vk::binding(5, 4)]] StructuredBuffer<GpuLight> dynamicLights;
[[vk::binding(6, 4)]] StructuredBuffer<uint> dynamicLightIndices;

struct ModelMaterialPushConstants {
	uint encodedTextureIndex;
};
[[vk::push_constant]] ModelMaterialPushConstants materialPushConstants;

struct VertexInput {
	[[vk::location(0)]] float3 position;
	[[vk::location(1)]] float3 normal;
	[[vk::location(2)]] float2 texCoord;
	[[vk::location(3)]] float4 transformRow0;
	[[vk::location(4)]] float4 transformRow1;
	[[vk::location(5)]] float4 transformRow2;
	[[vk::location(6)]] float4 transformRow3;
	[[vk::location(7)]] float4 colorBody;
	[[vk::location(8)]] float4 colorTrim;
	[[vk::location(14)]] float4 colorTertiary;
};

struct VertexStageOutput {
	float4 position : SV_Position;
	float3 worldPosition : TEXCOORD2;
	float viewPositionZ : TEXCOORD3;
	float3 normal : NORMAL;
	float2 texCoord : TEXCOORD0;
	nointerpolation float3 colorBody : COLOR0;
	nointerpolation float3 colorTrim : COLOR1;
	nointerpolation float3 colorTertiary : COLOR2;
};

struct ForwardOutput {
	[[vk::location(0), vk::index(0)]] float4 color : SV_Target0;
	[[vk::location(0), vk::index(1)]] float4 transmission : SV_Target1;
};

[shader("vertex")]
VertexStageOutput vertexMain(VertexInput input)
{
	float4 worldPosition = input.position.x * input.transformRow0
		+ input.position.y * input.transformRow1
		+ input.position.z * input.transformRow2 + input.transformRow3;

	float3 worldNormal = input.normal.x * input.transformRow0.xyz
		+ input.normal.y * input.transformRow1.xyz + input.normal.z * input.transformRow2.xyz;

	VertexStageOutput output;
	output.position = mul(worldPosition, cameraUniforms.viewProjection);
	output.worldPosition = worldPosition.xyz;
	output.viewPositionZ = mul(worldPosition, cameraUniforms.view).z;
	output.normal = normalize(worldNormal);
	output.texCoord = input.texCoord;
	output.colorBody = srgbToLinear(input.colorBody.rgb);
	output.colorTrim = srgbToLinear(input.colorTrim.rgb);
	output.colorTertiary = srgbToLinear(input.colorTertiary.rgb);
	output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);
	return output;
}

[shader("fragment")]
ForwardOutput fragmentMain(VertexStageOutput input)
{
	bool usesRecolourMask = (materialPushConstants.encodedTextureIndex & 0x80000000u) != 0;
	uint baseTextureIndex = materialPushConstants.encodedTextureIndex & 0x7FFFFFFFu;

	float4 albedo = modelTextures[baseTextureIndex].Sample(modelSampler, input.texCoord);
	if (albedo.a <= 0.0) discard;

	float4 normalMap = modelTextures[baseTextureIndex + 1].Sample(modelSampler, input.texCoord);
	float4 specularMap = modelTextures[baseTextureIndex + 2].Sample(modelSampler, input.texCoord);
	float3 recolourMask = modelTextures[baseTextureIndex + 3].Sample(modelSampler, input.texCoord).rgb;

	float3 color = albedo.rgb * input.colorBody;

	if (usesRecolourMask) {
		float3 weights = saturate(recolourMask);
		float weight = weights.r + weights.g + weights.b;
		float3 recolour = (input.colorBody * weights.r + input.colorTrim * weights.g
			+ input.colorTertiary * weights.b) / max(weight, 0.0001);
		color = lerp(albedo.rgb, albedo.rgb * recolour, min(weight, 1.0));
	}

	if (sceneUniforms.debugView == DebugView.Whiteworld)
		color = 0.85;

	float3 geoNormal = normalize(input.normal);

	float3 tangent, bitangent;
	getTangent(input.texCoord, input.worldPosition, geoNormal, tangent, bitangent);
	float3 tangentNormal = restoreNormal(normalMap.rg * 2.0 - 1.0);
	float3 normal = normalize(tangent * tangentNormal.x + bitangent * tangentNormal.y + geoNormal * tangentNormal.z);

	float3 viewDirection = normalize(cameraUniforms.cameraPosition.xyz - input.worldPosition);
	float3 sunDirection = sceneUniforms.sunDirection.xyz;

	float NoV = max(dot(normal, viewDirection), 0.0001);
	float fresnel = FresnelSchlick(NoV, 0.04) * albedo.a;
	float roughness = max(specularMap.r, 0.02);
	float metalness = specularMap.g;
	float smoothness = 1.0 - roughness;
	float3 f0 = lerp(0.04, color, metalness);

	float3 sun_halfDirection = normalize(sunDirection + viewDirection);
	float sun_NoL = max(dot(normal, sunDirection), 0.0);
	float sun_NoH = max(dot(normal, sun_halfDirection), 0.0);
	float sun_HoV = max(dot(sun_halfDirection, viewDirection), 0.0);
	float3 fresnel_sun = FresnelSchlick(sun_HoV, f0);
	float distribution = DistributionGgx(sun_NoH, roughness);
	float geometry = GeometrySchlickGgx(NoV, roughness) * GeometrySchlickGgx(sun_NoL, roughness);
	float3 directSpecular = distribution * geometry * fresnel_sun / max(4.0 * NoV * sun_NoL, 0.0001);

	float3 reflectDir = normalize(reflect(-viewDirection, normal));
	float3 reflectColor = getValFromSkyLUT(skyView, linearSampler, reflectDir, sunDirection);
	float3 fresnel_sky = FresnelSchlick(NoV, f0);
	float3 skySpecular = reflectColor * fresnel_sky * smoothness;
	skySpecular *= lerp(1.0, color, metalness);
	float shadowVisibility = 1.0;

	if (ShadowsEnabled) {
		int cascade = getShadowCascade(-input.viewPositionZ);

		if (cascade >= 0) {
			float3 shadowPos = mul_project(input.worldPosition + geoNormal * 0.02, shadowUniforms.shadowViewProjection[cascade]);
			shadowPos.xy = shadowPos.xy * 0.5 + 0.5;

			float dither = IGN::getAnimated(int2(input.position.xy), sceneUniforms.frameCounter);
			shadowVisibility = getShadowVisibility(shadowDepth, shadowSampler, shadowPos, cascade, dither);
		}
	}

    shadowVisibility *= getWeatherSkyLightF(weatherUniforms.gloom);

    float3 sunlight = SunLux * getValFromTLUT(skyTransmit, linearSampler, sky_viewPos, sunDirection);
	float3 moonlight = MoonLux * getValFromTLUT(skyTransmit, linearSampler, sky_viewPos, -sunDirection);
	float3 specular = directSpecular * sun_NoL * shadowVisibility * sunlight + skySpecular;

	float3 diffuse = (sunlight * sun_NoL
		+ moonlight * max(dot(normal, -sunDirection), 0.0)) * (shadowVisibility / PI);

	diffuse += getValFromSkyLUT(skyView, linearSampler, normal, sunDirection) * normalMap.b;
	diffuse *= color * (1.0 - metalness);
	diffuse += color * pow2(fract(specularMap.a)) * EmissionLuminance;

	float3 tint = color;//lerp(float3(1.0), color, albedo.a);
	float3 pointLight = 0.0;
	if (PointLightsEnabled) {
		pointLight = sampleLights(lightGrid, staticLightBins, staticLights, staticLightIndices,
			input.worldPosition, geoNormal, normal, viewDirection, color, roughness, metalness, f0);
		pointLight += sampleLights(lightGrid, dynamicLightBins, dynamicLights, dynamicLightIndices,
			input.worldPosition, geoNormal, normal, viewDirection, color, roughness, metalness, f0);
	}

	ForwardOutput output;
	output.color = float4((diffuse * (1.0 - fresnel) + specular + pointLight) * albedo.a, 1.0);
	output.transmission = float4(tint * ((1.0 - albedo.a) * (1.0 - fresnel)), 1.0);
	return output;
}
