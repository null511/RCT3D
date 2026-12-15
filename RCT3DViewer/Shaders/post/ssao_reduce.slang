import lib.ssao;

[[vk::binding(0, 1)]] Texture2D<float> inputDepth;
[[vk::binding(2, 1), vk::image_format("r32f")]] RWTexture2D<float> outputDepth;

[shader("compute")]
[numthreads(16, 16)]
void main(uint2 pixel: SV_DispatchThreadID) {
	uint2 outputSize;
	outputDepth.GetDimensions(outputSize.x, outputSize.y);
	if (any(pixel >= outputSize)) return;

	uint2 inputSize;
	inputDepth.GetDimensions(inputSize.x, inputSize.y);
	// Vulkan mip sizes round down. Include the otherwise omitted last row/column for odd extents.
	uint2 begin = pixel * inputSize / outputSize;
	uint2 end = (pixel + 1u) * inputSize / outputSize;
	float maxDepth = 0.0;
	float samples[9];
	uint count = 0;
	for (uint y = begin.y; y < end.y; ++y) {
		for (uint x = begin.x; x < end.x; ++x) {
			float depth = inputDepth.Load(int3(x, y, 0));
			samples[count++] = depth;
			maxDepth = max(maxDepth, depth);
		}
	}

	float sum = 0.0;
	float weights = 0.0;
	for (uint i = 0; i < count; ++i) {
		float depth = samples[i];
		if (depth <= 0.0) continue;
		// Favor the far surface so isolated foreground texels do not propagate through the mip chain.
		float weight = ssaoFalloff(maxDepth - depth, 0.75 * SsaoRadius);
		sum += depth * weight;
		weights += weight;
	}
	outputDepth[pixel] = weights > 0.0 ? sum / weights : 0.0;
}