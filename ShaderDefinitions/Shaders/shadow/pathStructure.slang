import lib.common;
import lib.uniforms;
import lib.shadow;

[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(4, 0)]] ConstantBuffer<WeatherUniforms> weatherUniforms;
[[vk::binding(0, 1)]] Texture2DArray<float4> pathTextures;
[[vk::binding(1, 1)]] SamplerState pathSampler;

struct ShadowPushConstants {
	uint unused;
	uint cascadeIndex;
};
[[vk::push_constant]] ShadowPushConstants shadowPushConstants;

struct VertexInput {
	[[vk::location(0)]] float3 position;
	[[vk::location(2)]] float2 texCoord;
	[[vk::location(3)]] float materialId;
};

struct VertexOutput {
	float4 position : SV_Position;
	float2 texCoord : TEXCOORD0;
	nointerpolation uint materialId : TEXCOORD1;
};

[shader("vertex")]
VertexOutput vertexMain(VertexInput input)
{
	VertexOutput output;
	output.position = mul(float4(input.position, 1.0), getShadowTransform(shadowPushConstants.cascadeIndex, weatherUniforms.mapViewProjection));
	output.texCoord = input.texCoord;
	output.materialId = (uint)input.materialId;
	return output;
}

[shader("fragment")]
void fragmentMain(VertexOutput input)
{
	float2 dx = ddx(input.texCoord) * exp2(sceneUniforms.mipBias);
	float2 dy = ddy(input.texCoord) * exp2(sceneUniforms.mipBias);

	float3 uv = float3(input.texCoord, input.materialId);

	float alpha = input.texCoord.y >= 80.0 / 128.0
		? pathTextures.SampleLevel(pathSampler, uv, 0.0).a
		: pathTextures.SampleGrad(pathSampler, uv, dx, dy).a;

	if (alpha < AlphaThreshold) discard;
}
