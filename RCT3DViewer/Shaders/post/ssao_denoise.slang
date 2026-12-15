import lib.ssao;
import lib.uniforms;

[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(0, 1)]] Texture2D<uint> working;
[[vk::binding(2, 1), vk::image_format("r16f")]] RWTexture2D<float> visibility;

uint fetchWorking(int2 pixel, uint2 dimensions) {
	return ssaoInBounds(pixel, dimensions) ? working.Load(int3(pixel, 0)) : 0u;
}

float edgeWeight(uint first, uint second, uint direction) {
	return ssaoEdge(first, direction) * ssaoEdge(second, direction ^ 1u);
}

[shader("compute")]
[numthreads(16, 16)]
void main(uint2 pixel: SV_DispatchThreadID) {
	uint2 dimensions = sceneUniforms.renderDimensions;
	if (any(pixel >= dimensions)) return;

	uint center = working.Load(int3(pixel, 0));
	if ((center & SsaoValidBit) == 0u) {
		visibility[pixel] = 1.0;
		return;
	}

	uint taps[4];
	float weights[4];
	int2 origin = int2(pixel);
	float totalWeight = 1.2;
	float sum = ssaoVisibility(center) * totalWeight;

	[unroll]
	for (uint dir = 0; dir < 4; ++dir) {
		taps[dir] = fetchWorking(origin + SsaoCardinal[dir], dimensions);
		weights[dir] = edgeWeight(center, taps[dir], dir);
		sum += weights[dir] * ssaoVisibility(taps[dir]);
		totalWeight += weights[dir];
	}

	// Diagonal influence requires a connected path through one of the cardinal neighbors.
	[unroll]
	for (uint x = 0; x < 2; ++x) {
		[unroll]
		for (uint y = 2; y < 4; ++y) {
			uint tap = fetchWorking(origin + SsaoCardinal[x] + SsaoCardinal[y], dimensions);
			float weight = 0.425 * (weights[x] * edgeWeight(taps[x], tap, y) + weights[y] * edgeWeight(taps[y], tap, x));
			sum += weight * ssaoVisibility(tap);
			totalWeight += weight;
		}
	}

	visibility[pixel] = saturate(sum / totalWeight);
}