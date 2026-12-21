import lib.common;
import lib.uniforms;
import lib.normals;
import lib.octohedral;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(0, 1)]] Texture2DArray<float4> pathTextures;
[[vk::binding(1, 1)]] SamplerState pathSampler;
[[vk::binding(2, 1)]] Texture2DArray<float4> pathNormalTextures;
[[vk::binding(3, 1)]] Texture2DArray<float4> pathSpecularTextures;

struct VertexInput {
	[[vk::location(0)]] float3 position;
	[[vk::location(1)]] float3 normal;
	[[vk::location(2)]] float2 texCoord;
	[[vk::location(3)]] float materialId;
};

struct VertexOutput {
	float4 position : SV_Position;
	float3 worldPosition : TEXCOORD0;
	float3 normal : TEXCOORD1;
	float2 texCoord : TEXCOORD2;
	nointerpolation uint materialId : TEXCOORD3;
};

struct GBufferOutput {
	float4 albedo : SV_Target0;
	float4 normals : SV_Target1;
	float4 specular : SV_Target2;
	float4 motion : SV_Target3;
};

[shader("vertex")]
VertexOutput vertexMain(VertexInput input)
{
	VertexOutput output;
	output.position = mul(float4(input.position, 1.0), cameraUniforms.viewProjection);
	output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);
	output.worldPosition = input.position;
	output.normal = input.normal;
	output.texCoord = input.texCoord;
	output.materialId = (uint)input.materialId;
	return output;
}

[shader("fragment")]
GBufferOutput fragmentMain(VertexOutput input)
{
	float2 dx = ddx(input.texCoord) * exp2(sceneUniforms.mipBias);
	float2 dy = ddy(input.texCoord) * exp2(sceneUniforms.mipBias);
	float3 uv = float3(input.texCoord, input.materialId);

	bool solidAtlasArea = input.texCoord.y >= 80.0 / 128.0;
	float4 albedo = solidAtlasArea ? pathTextures.SampleLevel(pathSampler, uv, 0.0) : pathTextures.SampleGrad(pathSampler, uv, dx, dy);
	float4 normalMap = solidAtlasArea ? pathNormalTextures.SampleLevel(pathSampler, uv, 0.0) : pathNormalTextures.SampleGrad(pathSampler, uv, dx, dy);
	float4 specular = solidAtlasArea ? pathSpecularTextures.SampleLevel(pathSampler, uv, 0.0) : pathSpecularTextures.SampleGrad(pathSampler, uv, dx, dy);
	float3 geoNormal = normalize(input.normal);
	float3 texNormal = geoNormal;
	float3 positionDx = ddx(input.worldPosition);
	float3 positionDy = ddy(input.worldPosition);
	float determinant = dx.x * dy.y - dx.y * dy.x;
	float handedness = determinant < 0.0 ? -1.0 : 1.0;
	float3 tangentVector = (positionDx * dy.y - positionDy * dx.y) * handedness;
	float3 bitangentVector = (positionDy * dx.x - positionDx * dy.x) * handedness;
	float3 projectedTangent = tangentVector - geoNormal * dot(geoNormal, tangentVector);
	if (dot(projectedTangent, projectedTangent) > 1e-20 && dot(bitangentVector, bitangentVector) > 1e-20) {
		float3 tangent = normalize(projectedTangent);
		float3 normalCrossTangent = cross(geoNormal, tangent);
		float bitangentSign = dot(normalCrossTangent, bitangentVector) < 0.0 ? -1.0 : 1.0;
		float3 bitangent = normalCrossTangent * bitangentSign;
		float3 tangentNormal = restoreNormal(normalMap.rg * 2.0 - 1.0);
		texNormal = normalize(tangent * tangentNormal.x + bitangent * tangentNormal.y + geoNormal * tangentNormal.z);
	}
	if (albedo.a < AlphaThreshold) discard;

	GBufferOutput output;
	output.albedo = float4(albedo.rgb, normalMap.b);
	output.normals.xy = octohedral::encode(geoNormal);
	output.normals.zw = octohedral::encode(texNormal);
	output.specular = specular;
	output.motion = 0.0;
	return output;
}
