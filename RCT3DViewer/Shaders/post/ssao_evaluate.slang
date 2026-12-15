import lib.common;
import lib.octohedral;
import lib.ssao;
import lib.uniforms;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(0, 1)]] Texture2D<float> viewDepth;
[[vk::binding(1, 1)]] Texture2D<float4> opaqueNormals;
[[vk::binding(3, 1), vk::image_format("r32ui")]] RWTexture2D<uint> working;

uint hilbertIndex(uint2 pixel) {
	uint2 p = pixel & 63u;
	uint index = 0;

	[unroll]
	for (uint bit = 32u; bit > 0; bit >>= 1u) {
		uint x = (p.x & bit) != 0 ? 1u : 0u;
		uint y = (p.y & bit) != 0 ? 1u : 0u;
		index += bit * bit * ((3u * x) ^ y);

		if (y == 0) {
			if (x != 0) p = 63u - p;
			p = p.yx;
		}
	}

	return index;
}

uint packWorking(float visibility, uint2 pixel, float centerDepth, uint2 dimensions) {
	float4 depth = 0.0;

	[unroll]
	for (uint i = 0; i < 4; ++i) {
		int2 tap = int2(pixel) + SsaoCardinal[i];
		if (ssaoInBounds(tap, dimensions)) depth[i] = viewDepth.Load(int3(tap, 0));
	}

	float4 delta = depth - centerDepth;
	// Cancel local depth slope only when both sides support the same slope direction.
	float4 slopeError = abs(delta + delta.yxwz);
	bool4 slopeValid = (depth.yxwz > 0.0) & (delta * delta.yxwz < 0.0);
	float4 separation = select(slopeValid, min(abs(delta), slopeError), abs(delta));
	float4 edges = select(depth > 0.0, saturate(1.25 - separation / (centerDepth * 0.011)), 0.0);
	uint4 quantized = uint4(round(edges * 3.0));
	return SsaoValidBit | uint(round(saturate(visibility) * 65535.0))
		| (quantized.x << 16u) | (quantized.y << 18u) | (quantized.z << 20u) | (quantized.w << 22u);
}

float horizonAt(int2 tap, uint2 dimensions, uint2 mipSize, int mip, float2 pixelScale,
	float3 center, float3 viewDir, float openHorizon) {
	if (!ssaoInBounds(tap, dimensions)) return openHorizon;

	// A coarse texel can contain geometry even if the actual tap lands in sky.
	if (mip > 0 && viewDepth.Load(int3(tap, 0)) <= 0.0) return openHorizon;

	float2 uv = (float2(tap) + 0.5) / float2(dimensions);
	int2 mipPixel = min(tap >> mip, int2(mipSize) - 1);
	float depth = viewDepth.Load(int3(mipPixel, mip));
	if (depth <= 0.0) return openHorizon;

	float2 ndc = uv * 2.0 - 1.0 - 2.0 * sceneUniforms.taa_jitter / float2(dimensions);
	float3 delta = float3(ndc * pixelScale * depth, -depth) - center;
	float distance = length(delta);
	if (distance <= 1e-5) return openHorizon;

	return lerp(openHorizon, dot(delta / distance, viewDir), ssaoFalloff(distance, SsaoRadius));
}

float integratedArc(float horizon, float angle, float cosAngle, float sinAngle) {
	return (cosAngle + 2.0 * horizon * sinAngle - cos(2.0 * horizon - angle)) * 0.25;
}

[shader("compute")]
[numthreads(16, 16)]
void main(uint2 pixel: SV_DispatchThreadID) {
	uint2 dimensions = sceneUniforms.renderDimensions;
	if (any(pixel >= dimensions)) return;

	float depth = viewDepth.Load(int3(pixel, 0));

	if (depth <= 0.0) {
		working[pixel] = 0;
		return;
	}

	// For the viewer's perspective matrix, XY at unit positive depth is NDC times the inverse diagonal.
	float2 pixelScale = float2(cameraUniforms.projectionInverse[0][0], cameraUniforms.projectionInverse[1][1]);
	float2 ndc = (float2(pixel) + 0.5 - sceneUniforms.taa_jitter) * 2.0 / float2(dimensions) - 1.0;
	float3 center = float3(ndc * pixelScale * depth, -depth);
	float3 viewDir = normalize(-center);
	float3 normal = octohedral::decode(opaqueNormals.Load(int3(pixel, 0)).xy);
	normal = normalize(mul(float4(normal, 0.0), cameraUniforms.view).xyz);

	float2 pixelRadius = SsaoRadius * float2(dimensions) / (2.0 * abs(pixelScale) * depth);
	if (max(pixelRadius.x, pixelRadius.y) <= 1.0) {
		working[pixel] = packWorking(1.0, pixel, depth, dimensions);
		return;
	}

	uint2 baseSize;
	uint levels;
	viewDepth.GetDimensions(0, baseSize.x, baseSize.y, levels);
	uint noiseIndex = hilbertIndex(pixel);

	// The isolated SSAO view bypasses TAA, so keep its sample pattern fixed.
	if (sceneUniforms.taaEnabled != 0)
		noiseIndex += 288u * (sceneUniforms.frameCounter % 64u); // XeGTAO's temporal R2 stride.

	float2 noise = frac(0.5 + float(noiseIndex) * float2(0.754877666, 0.569840296));
	float visible = 0.0;
	float open = 0.0;

	[unroll]
	for (uint slice = 0; slice < 3; ++slice) {
		float phi = PI * (float(slice) + noise.x) / 3.0;
		float2 offsetDir = float2(cos(phi), sin(phi));
		float3 tangent = float3(offsetDir * sign(pixelScale), 0.0);
		tangent = normalize(tangent - dot(tangent, viewDir) * viewDir);
		float3 axis = cross(tangent, viewDir);
		float3 projectedNormal = normal - dot(normal, axis) * axis;
		float projectedLength = length(projectedNormal);
		if (projectedLength <= 1e-5) continue;

		float cosAngle = saturate(dot(projectedNormal, viewDir) / projectedLength);
		float angle = dot(projectedNormal, tangent) < 0.0 ? -acos(cosAngle) : acos(cosAngle);
		float sinAngle = sin(angle);
		float lowNegative = sinAngle;
		float lowPositive = -sinAngle;
		float negative = lowNegative;
		float positive = lowPositive;

		[unroll]
		for (uint step = 0; step < 3; ++step) {
			float s = (float(step) + frac(noise.y + float(slice + step * 3u) * 0.618033989)) / 3.0;
			float2 offset = offsetDir * (s * s * pixelRadius + 1.0);
			int2 tapOffset = int2(round(offset));
			if (all(tapOffset == 0)) continue;

			int mip = int(clamp(floor(log2(length(offset)) - 3.3), 0.0, float(levels - 1u)));
			uint2 mipSize = max(uint2(1), baseSize >> uint(mip));

			negative = max(negative, horizonAt(int2(pixel) - tapOffset, dimensions, mipSize, mip, pixelScale, center, viewDir, lowNegative));
			positive = max(positive, horizonAt(int2(pixel) + tapOffset, dimensions, mipSize, mip, pixelScale, center, viewDir, lowPositive));
		}

		float lower = clamp(-acos(clamp(negative, -1.0, 1.0)), angle - PI * 0.5, angle + PI * 0.5);
		float upper = clamp( acos(clamp(positive, -1.0, 1.0)), angle - PI * 0.5, angle + PI * 0.5);

		visible += projectedLength * (integratedArc(lower, angle, cosAngle, sinAngle) + integratedArc(upper, angle, cosAngle, sinAngle));

		open += projectedLength * (integratedArc(angle - PI * 0.5, angle, cosAngle, sinAngle)
			+ integratedArc(angle + PI * 0.5, angle, cosAngle, sinAngle));
	}

	// Normalize by the same finite set of unoccluded slices so a plane stays neutral.
	float visibility = open > 1e-5 && isfinite(visible) ? saturate(visible / open) : 1.0;
	working[pixel] = packWorking(visibility, pixel, depth, dimensions);
}
