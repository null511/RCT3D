import lib.bloom;
import lib.uniforms;

[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(0, 1)]] Texture2D<float4> bloomInput;
[[vk::binding(1, 1)]] Texture2D<float4> primaryInput;
[[vk::binding(2, 1)]] SamplerState linearSampler;
[[vk::binding(3, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> primaryOutput;

[shader("compute")]
[numthreads(16, 16, 1)]
void main(uint2 pos : SV_DispatchThreadID) {
	if (any(pos >= sceneUniforms.renderDimensions)) return;
	float2 uv = (float2(pos) + 0.5) / float2(sceneUniforms.renderDimensions);
	float3 color = primaryInput[pos].rgb + bloomTent(bloomInput, linearSampler, uv) * (sceneUniforms.bloomStrength * 0.01);
	primaryOutput[pos] = float4(clamp(color, 0.0, 65504.0), 1.0);
}
