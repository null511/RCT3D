import lib.common;
import lib.fresnel;
import lib.ggx;
import lib.octohedral;
import lib.uniforms;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;

[[vk::binding(0, 1)]] Texture2D<float4> albedoTexture;
[[vk::binding(1, 1)]] Texture2D<float4> normalsTexture;
[[vk::binding(2, 1)]] Texture2D<float4> specularTexture;
[[vk::binding(3, 1)]] Texture2D<float> depthTexture;
[[vk::binding(4, 1)]] Texture2D<float> ssaoTexture;
[[vk::binding(5, 1)]] SamplerState linearSampler;
[[vk::binding(6, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> lightingOutput;

[shader("compute")]
[numthreads(16, 16)]
void main(uint2 globalPos : SV_DispatchThreadID)
{
	if (any(globalPos >= sceneUniforms.renderDimensions)) return;

	bool ssaoDebug = sceneUniforms.debugView == DebugView.Ssao;
	int3 pixel = int3(globalPos, 0);
	float depth = depthTexture.Load(pixel);
	if (depth >= 1.0) {
		float backgroundScale = ssaoDebug ? 1.0 : 10.0;
		lightingOutput[globalPos] = float4(float3(0.12, 0.13, 0.15) * backgroundScale, 1.0);
		return;
	}

	if (ssaoDebug) {
		float visibility = sceneUniforms.ssaoEnabled != 0
			? ssaoTexture.Load(pixel)
			: 1.0;
		lightingOutput[globalPos] = float4(visibility, visibility, visibility, 1.0);
		return;
	}

	float4 albedoSample = albedoTexture.Load(pixel);
	float4 normalSample = normalsTexture.Load(pixel);
	float2 material = specularTexture.Load(pixel).rg;

	float3 albedo = max(albedoSample.rgb, 0.0);
	float3 normal = octohedral::decode(normalSample.xy);
	float roughness = clamp(material.x, 0.045, 1.0);
	float metalness = saturate(material.y);

	float3 viewPosition = reconstructViewPosition(globalPos, depth, sceneUniforms.renderDimensions,
		cameraUniforms.projectionInverse, sceneUniforms.taa_jitter);
	float3 worldPosition = mul(float4(viewPosition, 1.0), cameraUniforms.viewInverse).xyz;
	float3 viewDirection = normalize(cameraUniforms.cameraPosition.xyz - worldPosition);
	float3 lightDirection = normalize(sceneUniforms.sunDirection.xyz);

	float noV = max(dot(normal, viewDirection), 0.0001);
	float noL = max(dot(normal, lightDirection), 0.0);
	float3 f0 = lerp(float3(0.04), albedo, metalness);
	float3 direct = 0.0;

	if (noL > 0.0) {
		float3 halfway = normalize(lightDirection + viewDirection);
		float noH = saturate(dot(normal, halfway));
		float hoV = max(dot(halfway, viewDirection), 0.0);
		float3 fresnel = FresnelSchlick(hoV, f0);
		float distribution = DistributionGgx(noH, roughness);
		float geometry = GeometrySchlickGgx(noV, roughness) * GeometrySchlickGgx(noL, roughness);
		float3 specular = distribution * geometry * fresnel / max(4.0 * noV * noL, 0.0001);
		float3 diffuse = (1.0 - fresnel) * (1.0 - metalness) * albedo / PI;
		direct = (diffuse + specular) * float3(2.2, 2.1, 1.9) * noL;
	}

	float skyFactor = saturate(normal.y * 0.5 + 0.5);
	float3 ambientRadiance = lerp(float3(0.22, 0.24, 0.28), float3(0.38, 0.36, 0.32), skyFactor);
	float3 ambient = ambientRadiance * albedo * (1.0 - metalness)
		+ f0 * lerp(0.12, 0.035, roughness);
	if (sceneUniforms.ssaoEnabled != 0)
		ambient *= saturate(ssaoTexture.Load(pixel));

	lightingOutput[globalPos] = float4((ambient + direct) * 10.0, 1.0);
}
