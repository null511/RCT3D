import lib.common;
import lib.uniforms;
import lib.colors;
import lib.catmull_rom;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(1, 0)]] ConstantBuffer<TemporalUniforms> temporalUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;

struct ComputeInput {
    uint groupIndex : SV_GroupIndex;
    uint2 groupPos : SV_GroupID;
    uint2 localPos : SV_GroupThreadID;
    uint2 globalPos : SV_DispatchThreadID;
};

[[vk::binding(0, 1)]] Texture2D<float4> primaryInput;
[[vk::binding(1, 1)]] Texture2D<float4> taaHistory;
[[vk::binding(2, 1)]] Texture2D<float> defer_depth;
[[vk::binding(3, 1)]] Texture2D<float4> vehicleMotion;
[[vk::binding(4, 1)]] SamplerState linearSampler;
[[vk::binding(5, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> primaryOutput;
[[vk::binding(6, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> nextHistory;

extern static const int TAA_MaxAccumFrames = 16;

static const uint sharedBufferRes = 18;
static const uint sharedBufferSize = sharedBufferRes * sharedBufferRes;
groupshared float3 sharedBuffer[sharedBufferSize];

[shader("compute")]
[numthreads(16, 16)]
void main(ComputeInput input) {
    uint i_base = input.groupIndex * 2u;
    uint2 uv_base = input.groupPos * 16u - 1u;

    [ForceUnroll]
    for (uint i = 0u; i < 2u; i++) {
        uint i_shared = i_base + i;

        if (i_shared < sharedBufferSize) {
            int2 uv_i = getSharedUV(i_shared);
            int3 pos = int3(uv_base + uv_i, 0);
            pos.xy = clamp(pos.xy, int2(0), int2(sceneUniforms.renderDimensions) - 1);

            float3 color = primaryInput.Load(pos).rgb;
            color /= 1.0 + luminance(color);
            color = RGBToYCoCg(color);
            sharedBuffer[i_shared] = color;
        }
    }

    GroupMemoryBarrierWithGroupSync();

    if (all(input.globalPos < sceneUniforms.renderDimensions)) {
        int3 uvlod = int3(input.globalPos, 0);

        int2 luv = input.localPos + 1;
        float3 in0 = sharedBuffer[getSharedIndex(luv)];

        if (temporalUniforms.taaHistoryValid == 0) {
            // passthrough for no history
            primaryOutput.Store(input.globalPos, float4(primaryInput.Load(uvlod).rgb, 1.0));
            nextHistory.Store(input.globalPos, float4(YCoCgToRGB(in0), 1.0));
            return;
        }

        float depth = defer_depth.Load(uvlod);
        float4 motion = vehicleMotion.Load(uvlod);

        bool isVehiclePixel = motion.z > 0.5;
        bool hasVehicleHistory = motion.w > 0.5;

        float2 uv_prev;
        if (isVehiclePixel && hasVehicleHistory) {
            float2 currentUv = (float2(input.globalPos) + 0.5) / float2(sceneUniforms.renderDimensions);
            uv_prev = currentUv + motion.xy;
        } else {
            bool hasGeometry = depth < 1.0;

            float3 viewPosition = reconstructViewPosition(input.globalPos, depth, sceneUniforms.renderDimensions, cameraUniforms.projectionInverse);
            // Sky is a direction: w = 0 removes translation before the previous projection.
            float4 clipPosLast = mul(float4(viewPosition, hasGeometry ? 1.0 : 0.0), temporalUniforms.currentViewToPreviousClip);

            if (!hasGeometry && (!isfinite(clipPosLast.w) || clipPosLast.w <= 1e-6)) {
                // passthrough for no history
                primaryOutput.Store(input.globalPos, float4(primaryInput.Load(uvlod).rgb, 1.0));
                nextHistory.Store(input.globalPos, float4(YCoCgToRGB(in0), 1.0));
                return;
            }

            uv_prev = (clipPosLast.xy / clipPosLast.w) * 0.5 + 0.5;
        }

        if ((isVehiclePixel && !hasVehicleHistory) || !(all(uv_prev >= 0.0) && all(uv_prev <= 1.0))) {
            // passthrough for no history
            primaryOutput.Store(input.globalPos, float4(primaryInput.Load(uvlod).rgb, 1.0));
            nextHistory.Store(input.globalPos, float4(YCoCgToRGB(in0), 1.0));
            return;
        }

        // float4 lastColor = taaHistory.SampleLevel(linearSampler, uv_prev, 0);
        float4 lastColor = sample_CatmullRom_RGBA(taaHistory, linearSampler, uv_prev, float2(sceneUniforms.renderDimensions));

        lastColor.rgb = RGBToYCoCg(lastColor.rgb);

        float mixRate = clamp(lastColor.a, 0.0, TAA_MaxAccumFrames);
        if (sceneUniforms.frameCounter == 0) mixRate = 0.0;

        float3 color_m1 = in0;
        float3 color_m2 = pow2(in0);
        float maxLuminance = luminance(YCoCgToRGB(in0));

        for (int i = 0; i < 8; i++) {
            float3 in1 = sharedBuffer[getSharedIndex(luv + sample_offsets[i])];

            color_m1 += in1;
            color_m2 += pow2(in1);
            maxLuminance = max(maxLuminance, luminance(YCoCgToRGB(in1)));
        }

        color_m1 /= 9.0;
        color_m2 /= 9.0;

        // higher values result in more tempral smoothing, but also more ghosting artifacts
        const float scale = 1.2;

        float3 sigma = sqrt(max(color_m2 - pow2(color_m1), 0.0));
        float3 color_min = color_m1 - scale * sigma;
        float3 color_max = color_m1 + scale * sigma;

        float3 clamped = clamp(lastColor.rgb, color_min, color_max);
        float3 colorFinal = lerp(clamped, in0, 1.0 / (1.0 + mixRate));

        colorFinal = max(YCoCgToRGB(colorFinal), 0.0);
        nextHistory.Store(input.globalPos, float4(colorFinal, mixRate + 1.0));

        maxLuminance = clamp(maxLuminance, 0.0, 1.0 - 1e-6);
        colorFinal *= min(1.0, maxLuminance / max(luminance(colorFinal), 1e-6));
        colorFinal /= max(1.0 - luminance(colorFinal), 1e-6);

        colorFinal = clamp(colorFinal, 0.0, 65504.0);

        primaryOutput.Store(input.globalPos, float4(colorFinal, 1.0));
    }
}

uint2 getSharedUV(const in uint z) {
    return uint2(
        z % sharedBufferRes,
        uint(z / float(sharedBufferRes))
    );
}

int getSharedIndex(const in int2 uv) {
    return uv.y * sharedBufferRes + uv.x;
}

float3 RGBToYCoCg(float3 rgb) {
    float Y = 0.25 * rgb.r + 0.5 * rgb.g + 0.25 * rgb.b;
    float Co = 0.5 * rgb.r - 0.5 * rgb.b;
    float Cg = -0.25 * rgb.r + 0.5 * rgb.g - 0.25 * rgb.b;
    return float3(Y, Co, Cg);
}

float3 YCoCgToRGB(float3 ycocg) {
    float tmp = ycocg.x - ycocg.z;
    float r = tmp + ycocg.y;
    float g = ycocg.x + ycocg.z;
    float b = tmp - ycocg.y;
    return float3(r, g, b);
}

static const int2 sample_offsets[] = {
    int2(-1, -1),
    int2( 0, -1),
    int2( 1, -1),
    int2(-1,  0),
    int2( 1,  0),
    int2(-1,  1),
    int2( 0,  1),
    int2( 1,  1),
};
