import lib.uniforms;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;

struct VertexInput {
	[[vk::location(0)]] float3 position : POSITION;
	[[vk::location(1)]] float3 normal : NORMAL;
	[[vk::location(2)]] float4 color : COLOR0;
	[[vk::location(3)]] float2 specularData : TEXCOORD0;
};

struct VertexOutput {
	float4 position : SV_Position;
	[[vk::location(0)]] float3 normal : NORMAL;
	[[vk::location(1)]] float4 color : COLOR0;
};

[shader("vertex")]
VertexOutput vertexMain(VertexInput input)
{
	VertexOutput output;
	output.position = mul(float4(input.position, 1.0), cameraUniforms.viewProjection);
	output.normal = input.normal;
	output.color = input.color;
	return output;
}

[shader("fragment")]
float4 fragmentMain(VertexOutput input) : SV_Target0
{
	float diffuse = saturate(dot(normalize(input.normal), normalize(float3(-0.4, 0.8, 0.5))));
	return float4(input.color.rgb * (0.3 + 0.7 * diffuse), input.color.a);
}
