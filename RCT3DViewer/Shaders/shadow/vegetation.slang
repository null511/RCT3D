import lib.common;
import lib.uniforms;
import lib.shadow;
import lib.weather;

[[vk::binding(0, 1)]] Texture2D<float4> modelTextures[4096];
[[vk::binding(0, 2)]] SamplerState modelSampler;

struct ShadowPushConstants {
	uint unused;
	uint cascadeIndex;
};
[[vk::push_constant]] ShadowPushConstants shadowPushConstants;

struct VertexInput {
	[[vk::location(0)]] float3 position;
	[[vk::location(2)]] float2 texCoord;
	[[vk::location(3)]] float4 transformRow0;
	[[vk::location(4)]] float4 transformRow1;
	[[vk::location(5)]] float4 transformRow2;
	[[vk::location(6)]] float4 transformRow3;
	[[vk::location(7)]] float4 colorBody;
	[[vk::location(8)]] float4 colorTrim;
};

struct VertexOutput {
	float4 position : SV_Position;
	float2 texCoord : TEXCOORD0;
	nointerpolation uint baseTextureIndex : TEXCOORD1;
};

[shader("vertex")]
VertexOutput vertexMain(VertexInput input)
{
	float3 localPosition = float3(input.position.x * input.colorBody.x,
		input.colorTrim.y + input.position.y * input.colorBody.y, input.position.z * input.colorBody.x);

    float4 worldPosition = localPosition.x * input.transformRow0
		+ localPosition.y * input.transformRow1
		+ localPosition.z * input.transformRow2;

    worldPosition.xz += getWindOffset(input.transformRow3.xyz, worldPosition.xyz);

    worldPosition += input.transformRow3;

    float uInset = input.colorBody.z;
	float vInset = input.colorBody.w;
	float panelStart = input.position.z == 0.0 ? 0.0 : 0.5;

	VertexOutput output;
	output.position = mul(worldPosition, getShadowTransform(shadowPushConstants.cascadeIndex, weatherUniforms.mapViewProjection));
	output.texCoord = float2(panelStart + uInset + (input.texCoord.x - panelStart) * (1.0 - 4.0 * uInset),
		vInset + input.texCoord.y * (1.0 - 2.0 * vInset));
	output.baseTextureIndex = (uint)input.colorTrim.x;
	return output;
}

[shader("fragment")]
void fragmentMain(VertexOutput input)
{
	float alpha = modelTextures[NonUniformResourceIndex(input.baseTextureIndex)].Sample(modelSampler, input.texCoord).a;
	if (alpha < AlphaThreshold) discard;
}
