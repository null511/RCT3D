import lib.common;
import lib.uniforms;
import lib.normals;
import lib.octohedral;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(0, 1)]] Texture2D<float4> modelTextures[4096];
[[vk::binding(0, 2)]] SamplerState modelSampler;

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
};

struct VertexStageOutput {
	float4 position : SV_Position;
	float3 worldPosition : TEXCOORD2;
	float3 normal : NORMAL;
	float2 texCoord : TEXCOORD0;
	nointerpolation uint baseTextureIndex : TEXCOORD1;
};

struct GBufferOutput {
	float4 albedo : SV_Target0;
	float4 normals : SV_Target1;
	float4 specular : SV_Target2;
	float4 motion : SV_Target3;
};

[shader("vertex")]
VertexStageOutput vertexMain(VertexInput input)
{
	float3 localPosition = float3(input.position.x * input.colorBody.x,
		input.colorTrim.y + input.position.y * input.colorBody.y, input.position.z * input.colorBody.x);

	float4 worldPosition = localPosition.x * input.transformRow0
		+ localPosition.y * input.transformRow1
		+ localPosition.z * input.transformRow2
		+ input.transformRow3;

	float3 worldNormal = input.normal.x * input.transformRow0.xyz
		+ input.normal.y * input.transformRow1.xyz
		+ input.normal.z * input.transformRow2.xyz;

	float uInset = input.colorBody.z;
	float vInset = input.colorBody.w;
	float panelStart = input.position.z == 0.0 ? 0.0 : 0.5;

	VertexStageOutput output;
	output.position = mul(worldPosition, cameraUniforms.viewProjection);
	output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);
	output.worldPosition = worldPosition.xyz;
	output.normal = normalize(worldNormal);
	output.texCoord = float2(panelStart + uInset + (input.texCoord.x - panelStart) * (1.0 - 4.0 * uInset),
		vInset + input.texCoord.y * (1.0 - 2.0 * vInset));
	output.baseTextureIndex = (uint)input.colorTrim.x;
	return output;
}

[shader("fragment")]
GBufferOutput fragmentMain(VertexStageOutput input)
{
	float4 albedo = modelTextures[NonUniformResourceIndex(input.baseTextureIndex)].Sample(modelSampler, input.texCoord);
	float4 normalMap = modelTextures[NonUniformResourceIndex(input.baseTextureIndex + 1)].Sample(modelSampler, input.texCoord);
	float4 specularMap = modelTextures[NonUniformResourceIndex(input.baseTextureIndex + 2)].Sample(modelSampler, input.texCoord);

	if (albedo.a < AlphaThreshold) discard;

    float3 geoNormal = normalize(input.normal);
    const float3 texNormal = float3(0, 1, 0);

    //float3 tangentNormal = restoreNormal(normalMap.rg * 2.0 - 1.0);
	//float3 tangent, bitangent;
	//getTangent(input.texCoord, input.worldPosition, geoNormal, tangent, bitangent);
	//float3 texNormal = normalize(tangent * tangentNormal.x + bitangent * tangentNormal.y + geoNormal * tangentNormal.z);

	GBufferOutput output;
	output.albedo = float4(albedo.rgb, 0.0);
	output.normals.xy = octohedral::encode(geoNormal);
	output.normals.zw = octohedral::encode(texNormal);
	output.specular = specularMap;
	output.motion = 0.0;
	return output;
}
