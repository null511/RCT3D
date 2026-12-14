import lib.common;
import lib.uniforms;
import lib.colors;
import lib.normals;
import lib.octohedral;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(1, 0)]] ConstantBuffer<TemporalUniforms> temporalUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;

[[vk::binding(0, 1)]] Texture2D<float4> modelTextures[4096];
[[vk::binding(0, 2)]] SamplerState modelSampler;

struct ModelMaterialPushConstants
{
	uint baseTextureIndex;
};

[[vk::push_constant]]
ModelMaterialPushConstants materialPushConstants;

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
	[[vk::location(9)]] float4 previousTransformRow0;
	[[vk::location(10)]] float4 previousTransformRow1;
	[[vk::location(11)]] float4 previousTransformRow2;
	[[vk::location(12)]] float4 previousTransformRow3;
	[[vk::location(13)]] float motionHistoryValid;
	[[vk::location(14)]] float4 colorTertiary;
};

struct VertexStageOutput {
	float4 position : SV_Position;
	float3 normal : NORMAL;
	float2 texCoord : TEXCOORD0;
	float3 worldPosition : TEXCOORD1;
	nointerpolation float3 colorBody : COLOR0;
	nointerpolation float3 colorTrim : COLOR1;
	nointerpolation float3 colorTertiary : COLOR2;
	float4 previousClipPosition : TEXCOORD2;
	nointerpolation float motionHistoryValid : TEXCOORD3;
};

struct GBufferOutput {
	float4 albedo : SV_Target0;
	float4 normals : SV_Target1;
	float4 specular : SV_Target2;
	float4 motion : SV_Target3;
};

[shader("vertex")]
VertexStageOutput vertexMain(VertexInput input) {
	float4 worldPosition = input.position.x * input.transformRow0
		+ input.position.y * input.transformRow1
		+ input.position.z * input.transformRow2
		+ input.transformRow3;

	float3 worldNormal = input.normal.x * input.transformRow0.xyz
		+ input.normal.y * input.transformRow1.xyz
		+ input.normal.z * input.transformRow2.xyz;

	VertexStageOutput output;
	output.position = mul(worldPosition, cameraUniforms.viewProjection);
	output.previousClipPosition = 0.0;
	output.motionHistoryValid = 0.0;

	if (sceneUniforms.taaEnabled != 0) {
		float4 previousWorldPosition = input.position.x * input.previousTransformRow0
			+ input.position.y * input.previousTransformRow1
			+ input.position.z * input.previousTransformRow2
			+ input.previousTransformRow3;

		output.previousClipPosition = mul(previousWorldPosition, temporalUniforms.previousViewProjection);
		output.motionHistoryValid = input.motionHistoryValid;
	}

	output.worldPosition = worldPosition.xyz;
	output.normal = normalize(worldNormal);
	output.texCoord = input.texCoord;
	output.colorBody = srgbToLinear(input.colorBody.rgb);
	output.colorTrim = srgbToLinear(input.colorTrim.rgb);
	output.colorTertiary = srgbToLinear(input.colorTertiary.rgb);

	output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);

	return output;
}

[shader("fragment")]
GBufferOutput fragmentMain(VertexStageOutput input) {
	bool usesRecolourMask = (materialPushConstants.baseTextureIndex & 0x80000000u) != 0;
	uint baseTextureIndex = materialPushConstants.baseTextureIndex & 0x7FFFFFFFu;
	float4 albedo = modelTextures[baseTextureIndex].Sample(modelSampler, input.texCoord);
	float4 normalMap = modelTextures[baseTextureIndex + 1].Sample(modelSampler, input.texCoord);
	float4 specularMap = modelTextures[baseTextureIndex + 2].Sample(modelSampler, input.texCoord);

	if (usesRecolourMask) {
		if (albedo.a < AlphaThreshold) discard;
		float3 tintWeights = saturate(modelTextures[baseTextureIndex + 3].Sample(modelSampler, input.texCoord).rgb);
		float totalTintWeight = tintWeights.r + tintWeights.g + tintWeights.b;
		float3 tintColor = (input.colorBody * tintWeights.r + input.colorTrim * tintWeights.g
			+ input.colorTertiary * tintWeights.b) / max(totalTintWeight, 0.0001);
		albedo.rgb = lerp(albedo.rgb, albedo.rgb * tintColor, min(totalTintWeight, 1.0));
	} else {
		float3 mask = modelTextures[baseTextureIndex].SampleLevel(modelSampler, input.texCoord, 0).rgb;
		if (all(mask == float3(1, 0, 0)))
			albedo.rgb = input.colorTrim;
		else if (all(mask == float3(0, 1, 0)))
			albedo.rgb = input.colorBody;
	}

	float3 geoNormal = normalize(input.normal);
	float3 tangentNormal = restoreNormal(normalMap.rg * 2.0 - 1.0);

	float3 tangent, bitangent;
	getTangent(input.texCoord, input.worldPosition, geoNormal, tangent, bitangent);
	float3 texNormal = normalize(tangent * tangentNormal.x + bitangent * tangentNormal.y + geoNormal * tangentNormal.z);

	GBufferOutput output;
	output.albedo = float4(albedo.rgb, normalMap.b);
	output.normals.xy = octohedral::encode(geoNormal);
	output.normals.zw = octohedral::encode(texNormal);
	output.specular = specularMap;

	if (sceneUniforms.taaEnabled != 0) {
		bool previousPositionValid = input.previousClipPosition.w > 0.0;

		float2 previousUv = 0.0;
		if (previousPositionValid)
			previousUv = input.previousClipPosition.xy / input.previousClipPosition.w * 0.5 + 0.5;

		// SV_Position includes raster jitter; motion is measured between unjittered positions.
		float2 currentUv = (input.position.xy - sceneUniforms.taa_jitter) / float2(sceneUniforms.renderDimensions);
		output.motion = float4(previousUv - currentUv, 1.0, previousPositionValid ? input.motionHistoryValid : 0.0);
	} else {
		output.motion = 0.0;
	}

	return output;
}
