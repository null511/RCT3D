public module weather;

import lib.uniforms;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(4, 0)]] ConstantBuffer<WeatherUniforms> weatherUniforms;
[[vk::binding(0, 1)]] Texture2D<float4> weatherTextures[2];
[[vk::binding(1, 1)]] SamplerState weatherSampler;
[[vk::binding(0, 2)]] Texture2D<float> weatherDepth;
[[vk::binding(1, 2)]] SamplerState weatherDepthSampler;

struct WeatherVertexOutput {
	float4 position : SV_Position;
	float3 worldPosition : TEXCOORD0;
	float2 texCoord : TEXCOORD1;
	float3 planeNormal : TEXCOORD2;
};

float hashWeather(float2 value)
{
	return frac(sin(dot(value, float2(127.1, 311.7))) * 43758.5453);
}

WeatherVertexOutput getWeatherVertex(uint vertexId, uint instanceId)
{
	float height = weatherUniforms.sheetParameters.x;

	float2 slope = weatherUniforms.windSlope;
	float2 cameraMap = cameraUniforms.cameraPosition.xz + (cameraUniforms.cameraPosition.y - height) * slope;

	uint gridSize = uint(weatherUniforms.sheetParameters.y);
	int2 offset = int2(instanceId % gridSize, instanceId / gridSize) - int(gridSize / 2);

	const float spacing = 4.0;

	float2 cell = floor(cameraMap / spacing) + float2(offset);
	float2 jitter = float2(hashWeather(cell + float2(13.7, 29.1)),
		hashWeather(cell + float2(61.3, 47.9))) - 0.5;
	float2 lattice = (cell + 0.5) * spacing + jitter * spacing * 0.6;
	float angle = hashWeather(cell + float2(97.1, 11.3)) * 6.28318530718;
	float2 along = float2(cos(angle), sin(angle));
	float2 horizontalNormal = float2(along.y, -along.x);
	float3 normal = normalize(float3(horizontalNormal.x, dot(horizontalNormal, slope), horizontalNormal.y));

	const float halfLength = 5.0;
	float alongOffset = (vertexId == 1 || vertexId == 2 || vertexId == 4) ? halfLength : -halfLength;
	float y = (vertexId == 2 || vertexId == 4 || vertexId == 5)
		? cameraUniforms.cameraPosition.y - 64.0
		: cameraUniforms.cameraPosition.y + 64.0;
	if (vertexId == 3) alongOffset = -halfLength;
	if (vertexId == 4) alongOffset = halfLength;
	if (vertexId == 5) alongOffset = -halfLength;

	float2 sheetMap = lattice + along * alongOffset;
	float2 worldXZ = sheetMap + (height - y) * slope;
	float3 worldPosition = float3(worldXZ.x, y, worldXZ.y);
	float u = dot(sheetMap, along) * 0.055 + hashWeather(cell);
	float v = (height - y) * 0.085 + hashWeather(cell + float2(43.1, 83.7));

	WeatherVertexOutput output;
	float4 viewPosition = mul(float4(worldPosition, 1.0), cameraUniforms.view);
	output.position = mul(viewPosition, cameraUniforms.projection);
	output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);
	output.worldPosition = worldPosition;
	output.texCoord = float2(u, v);
	output.planeNormal = normal;
	return output;
}

float getWeatherAlpha(WeatherVertexOutput input, float particleMask, float typeVisibility, out float cameraDistance, out float3 viewDirection)
{
	if (weatherUniforms.mapReady < 0.5 || weatherUniforms.precipitation <= 0.0001 || particleMask < 100.0 / 255.0) discard;

	float4 projected = mul(float4(input.worldPosition, 1.0), weatherUniforms.mapViewProjection);
	float3 mapPosition = projected.xyz / projected.w;
	float2 mapUv = mapPosition.xy * 0.5 + 0.5;

	float sheltered = 0.0;
	if (all(mapUv >= 0.0) && all(mapUv <= 1.0) && mapPosition.z >= 0.0 && mapPosition.z <= 1.0) {
		float blockerDepth = weatherDepth.SampleLevel(weatherDepthSampler, mapUv, 0.0);
		float contactBias = 0.00012;
		sheltered = 1.0 - smoothstep(blockerDepth + contactBias, blockerDepth + contactBias + 0.00018, mapPosition.z);
	} else {
		sheltered = 1.0;
	}

	//float mapExtent = weatherUniforms.mapParameters.x;
	//float2 distanceFromCenter = (mapUv - 0.5) * mapExtent;
	//float radialFade = 1.0 - smoothstep(weatherUniforms.sheetParameters.w - 5.0,
	//	weatherUniforms.sheetParameters.w, length(distanceFromCenter));
	//float edgeDistance = min(min(mapUv.x, 1.0 - mapUv.x), min(mapUv.y, 1.0 - mapUv.y)) * mapExtent;
	//float edgeFade = smoothstep(0.0, 3.0, edgeDistance);
	//float verticalDistance = abs(input.worldPosition.y - cameraUniforms.cameraPosition.y);
	//float verticalFade = 1.0 - smoothstep(52.0, 64.0, verticalDistance);
	//cameraDistance = distance(input.worldPosition, cameraUniforms.cameraPosition.xyz);
	//float eyeFade = smoothstep(0.8, 2.5, cameraDistance);
	//viewDirection = normalize(cameraUniforms.cameraPosition.xyz - input.worldPosition);
	//float angleFade = smoothstep(0.025, 0.22, abs(dot(normalize(input.planeNormal), viewDirection)));

	return saturate(particleMask * sheltered //* radialFade * edgeFade * verticalFade * eyeFade * angleFade
		* saturate(weatherUniforms.precipitation * 4.0) * typeVisibility);
}
