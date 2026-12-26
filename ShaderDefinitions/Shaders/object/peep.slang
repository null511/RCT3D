import lib.uniforms;
import lib.octohedral;
#ifdef PEEP_SHADOW
import lib.shadow;
struct PeepShadowPushConstants {
	uint cascadeIndex;
};
[[vk::push_constant]] PeepShadowPushConstants peepShadowPushConstants;
#endif

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;
[[vk::binding(0, 1)]] Texture2D<float2> bodyAtlas;
[[vk::binding(1, 1)]] Texture2D<float4> palette;
[[vk::binding(2, 1)]] Texture2D<float2> accessoryAtlas;

struct VertexInput {
	[[vk::location(0)]] float3 worldAnchor;
	[[vk::location(1)]] float4 bodyRect;
	[[vk::location(2)]] float4 accessoryRect;
	[[vk::location(3)]] float2 size;
	[[vk::location(4)]] float2 anchor;
	[[vk::location(5)]] float2 pixelSize;
	[[vk::location(6)]] float2 bodyOffset;
	[[vk::location(7)]] float2 accessoryOffset;
	[[vk::location(8)]] uint colours;
	uint vertexId : SV_VertexID;
};

struct VertexOutput {
	float4 position : SV_Position;
	float2 pixel : TEXCOORD0;
	nointerpolation float4 bodyRect : TEXCOORD1;
	nointerpolation float4 accessoryRect : TEXCOORD2;
	nointerpolation float2 bodyOffset : TEXCOORD3;
	nointerpolation float2 accessoryOffset : TEXCOORD4;
	nointerpolation float3 normal : TEXCOORD5;
	nointerpolation uint colours : TEXCOORD6;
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
	const float2 corners[6] = {
		float2(0, 1), float2(1, 1), float2(1, 0),
		float2(0, 1), float2(1, 0), float2(0, 0)
	};

	float2 corner = corners[input.vertexId];
	float2 towardCamera = cameraUniforms.cameraPosition.xz - input.worldAnchor.xz;
	float lengthSquared = dot(towardCamera, towardCamera);
	float2 direction = lengthSquared > 1e-10 ? towardCamera * rsqrt(lengthSquared) : float2(0, -1);
	float3 right = float3(-direction.y, 0, direction.x);
	float2 offset = corner * input.size - input.anchor;
	float3 worldPosition = input.worldAnchor + right * offset.x - float3(0, offset.y, 0);

	VertexOutput output;
#ifdef PEEP_SHADOW
	output.position = mul(float4(worldPosition, 1), shadowUniforms.shadowViewProjection[peepShadowPushConstants.cascadeIndex]);
#else
	output.position = mul(float4(worldPosition, 1), cameraUniforms.viewProjection);
	output.position.xy += (sceneUniforms.taa_jitter / sceneUniforms.renderDimensions) * (2.0 * output.position.w);
#endif
	output.pixel = corner * input.pixelSize;
	output.bodyRect = input.bodyRect;
	output.accessoryRect = input.accessoryRect;
	output.bodyOffset = input.bodyOffset;
	output.accessoryOffset = input.accessoryOffset;
	output.normal = float3(direction.x, 0, direction.y);
	output.colours = input.colours;
	return output;
}

[shader("fragment")]
#ifdef PEEP_SHADOW
void fragmentMain(VertexOutput input)
#else
GBufferOutput fragmentMain(VertexOutput input)
#endif
{
	uint primary = input.colours & 255;
	uint secondary = (input.colours >> 8) & 255;
	uint accessoryColour = (input.colours >> 16) & 255;

    float4 body = sampleBody(input, primary, secondary);
	float4 accessory = sampleAccessory(input.pixel - input.accessoryOffset, input.accessoryRect, accessoryColour);
	float alpha = accessory.a + body.a * (1.0 - accessory.a);

	if (alpha < 0.5) discard;

#ifndef PEEP_SHADOW
    float3 colour = (accessory.rgb * accessory.a + body.rgb * body.a * (1.0 - accessory.a)) / alpha;
    float3 geoNormal = normalize(input.normal);
    const float3 texNormal = float3(0, 1, 0);

	GBufferOutput output;
    output.albedo = float4(colour, 0.0);
    output.normals.xy = octohedral::encode(geoNormal);
    output.normals.zw = octohedral::encode(texNormal);
    output.specular = float4(1.0, 0.0, 0.0, 1.0);
	output.motion = 0.0;
	return output;
#endif
}

float4 sampleBody(VertexOutput input, uint primary, uint secondary)
{
    float2 bodyPosition = input.pixel - input.bodyOffset;
    float2 bodyPixel = floor(bodyPosition);
    float4 body = 0.0;

    if (all(bodyPixel >= 0.0) && all(bodyPixel < input.bodyRect.zw)) {
        float2 indexed = bodyAtlas.Load(int3(int2(input.bodyRect.xy + bodyPixel), 0));
        uint index = uint(round(indexed.x * 255.0));

        if (index != 0 && indexed.y > 0.0) {
            uint width, height;
            palette.GetDimensions(width, height);

            uint row = primary;
            if (secondary != 255) {
                row += height / 2;

                if (index >= 202 && index <= 213) {
                    row = secondary + height / 2;
                    index += 41;
                }
            }

            body = palette.Load(int3(int(index), int(row), 0));
            body.a *= indexed.y;
        }
    }

    return body;
}

float4 sampleAccessory(float2 position, float4 rect, uint colour)
{
    float2 local = floor(position);
    if (any(local < 0.0) || any(local >= rect.zw)) return 0.0;

    float2 indexed = accessoryAtlas.Load(int3(int2(rect.xy + local), 0));
    uint index = uint(round(indexed.x * 255.0));
    if (index == 0 || indexed.y <= 0.0) return 0.0;

    float4 result = palette.Load(int3(int(index), int(colour), 0));
    result.a *= indexed.y;

    return result;
}
