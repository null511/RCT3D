import lib.common;
import lib.uniforms;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(0, 1)]] Texture2D<float> opaqueDepth;
[[vk::binding(1, 1)]] Texture2D<float4> opaqueNormals;
[[vk::binding(3, 1), vk::image_format("r32f")]] RWTexture2D<float> viewDepth;

[shader("compute")]
[numthreads(16, 16)]
void main(uint2 pixel: SV_DispatchThreadID) {
	if (any(pixel >= sceneUniforms.renderDimensions)) return;

	int3 texel = int3(pixel, 0);
	float depth = opaqueDepth.Load(texel);
	// Cleared sky and unlit debug paths are not part of the AO height field.
	float result = 0.0;
	if (depth < 1.0 && opaqueNormals.Load(texel).x >= 0.0) {
		float3 position = reconstructViewPosition(pixel, depth, sceneUniforms.renderDimensions,
			cameraUniforms.projectionInverse, sceneUniforms.taa_jitter);
		if (isfinite(position.z)) result = max(0.0, -position.z);
	}
	viewDepth[pixel] = result;
}