[[vk::binding(0, 1)]] Texture2D<float4> bloomInput;
[[vk::binding(1, 1)]] SamplerState linearSampler;
[[vk::binding(2, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> bloomOutput;

groupshared float3 center[17 * 17];
groupshared float3 neighbor[18 * 18];

[shader("compute")]
[numthreads(16, 16, 1)]
void main(uint groupIndex : SV_GroupIndex, uint2 groupPos : SV_GroupID,
		  uint2 localPos : SV_GroupThreadID, uint2 globalPos : SV_DispatchThreadID) {
	uint width, height;
	bloomInput.GetDimensions(width, height);
	float2 sourceSize = float2(width, height);
	float2 origin = float2(groupPos * 32);

	for (uint i = groupIndex; i < 17 * 17; i += 256) {
		float2 position = origin + 2.0 * float2(i % 17, i / 17);
		center[i] = bloomInput.SampleLevel(linearSampler, position / sourceSize, 0).rgb;
	}
	for (uint i = groupIndex; i < 18 * 18; i += 256) {
		float2 position = origin + 2.0 * (float2(i % 18, i / 18) - 1.0) + 1.0;
		neighbor[i] = bloomInput.SampleLevel(linearSampler, position / sourceSize, 0).rgb;
	}
	GroupMemoryBarrierWithGroupSync();

	uint outputWidth, outputHeight;
	bloomOutput.GetDimensions(outputWidth, outputHeight);
	if (any(globalPos >= uint2(outputWidth, outputHeight))) return;

	uint n = (localPos.y + 1) * 18 + localPos.x + 1;
	uint c = localPos.y * 17 + localPos.x;
	float3 color = neighbor[n] * 0.125;
	color += (neighbor[n - 19] + neighbor[n - 17] + neighbor[n + 17] + neighbor[n + 19]) * 0.03125;
	color += (neighbor[n - 18] + neighbor[n - 1] + neighbor[n + 1] + neighbor[n + 18]) * 0.0625;
	color += (center[c] + center[c + 1] + center[c + 17] + center[c + 18]) * 0.125;
	bloomOutput[globalPos] = float4(clamp(color, 0.0, 65504.0), 1.0);
}
