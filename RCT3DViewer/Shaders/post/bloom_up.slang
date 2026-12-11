import lib.bloom;

[[vk::binding(0, 1)]] Texture2D<float4> bloomInput;
[[vk::binding(1, 1)]] SamplerState linearSampler;
[[vk::binding(2, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> bloomOutput;

[shader("compute")]
[numthreads(16, 16, 1)]
void main(uint2 pos : SV_DispatchThreadID) {
	uint width, height;
	bloomOutput.GetDimensions(width, height);
	if (any(pos >= uint2(width, height))) return;

	float2 uv = (float2(pos) + 0.5) / float2(width, height);
	float3 color = bloomOutput[pos].rgb + bloomTent(bloomInput, linearSampler, uv);
	bloomOutput[pos] = float4(clamp(color, 0.0, 65504.0), 1.0);
}
