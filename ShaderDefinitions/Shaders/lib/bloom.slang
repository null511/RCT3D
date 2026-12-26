public module bloom;

float3 bloomTent(Texture2D<float4> source, SamplerState linearSampler, float2 uv) {
	float3 color = source.SampleLevel(linearSampler, uv, 0, int2(0, 0)).rgb * 0.25;

	color += (source.SampleLevel(linearSampler, uv, 0, int2(-1, 0)).rgb
			+ source.SampleLevel(linearSampler, uv, 0, int2(1, 0)).rgb
			+ source.SampleLevel(linearSampler, uv, 0, int2(0, -1)).rgb
			+ source.SampleLevel(linearSampler, uv, 0, int2(0, 1)).rgb) * 0.125;

	color += (source.SampleLevel(linearSampler, uv, 0, int2(-1, -1)).rgb
			+ source.SampleLevel(linearSampler, uv, 0, int2(1, -1)).rgb
			+ source.SampleLevel(linearSampler, uv, 0, int2(-1, 1)).rgb
			+ source.SampleLevel(linearSampler, uv, 0, int2(1, 1)).rgb) * 0.0625;

	return color;
}
