[[vk::binding(0, 1)]] Texture2D<float4> sceneInput;
[[vk::binding(1, 1)]] SamplerState linearSampler;
[[vk::binding(2, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> sceneOutput;

[shader("compute")]
[numthreads(16, 16, 1)]
void main(uint2 position : SV_DispatchThreadID)
{
	uint width, height;
	sceneOutput.GetDimensions(width, height);
	if (any(position >= uint2(width, height))) return;

	uint sourceWidth, sourceHeight;
	sceneInput.GetDimensions(sourceWidth, sourceHeight);
	if (width == sourceWidth && height == sourceHeight) {
		sceneOutput[position] = sceneInput.Load(int3(position, 0));
		return;
	}

	float2 sourceTexel = 1.0 / float2(sourceWidth, sourceHeight);
	float2 uv = (float2(position) + 0.5) / float2(width, height);
	const float weights[5] = { 1.0, 4.0, 6.0, 4.0, 1.0 };
	float3 color = 0.0;
	[unroll] for (int y = -2; y <= 2; y++) {
		[unroll] for (int x = -2; x <= 2; x++) {
			color += sceneInput.SampleLevel(linearSampler, uv + float2(x, y) * sourceTexel, 0.0).rgb
				* (weights[x + 2] * weights[y + 2] / 256.0);
		}
	}
	sceneOutput[position] = float4(color, 1.0);
}
