import lib.common;
import lib.uniforms;
import lib.colors;
import lib.octohedral;
import lib.celestial;
import lib.fresnel;
import lib.ign;
import lib.ggx;
import lib.sky;
import lib.sky_transmit;
import lib.sky_view;
import lib.sky_irradiance;
import lib.shadow;
import lib.weather;
import lib.static_lighting;

extern static const bool PointLightsEnabled = true;
extern static const bool ShadowsEnabled = true;

[[vk::binding(0, 0)]] ConstantBuffer<CameraUniforms> cameraUniforms;
[[vk::binding(2, 0)]] ConstantBuffer<SceneUniforms> sceneUniforms;

[[vk::binding(0, 1)]] Texture2D<float4> defer_albedo;
[[vk::binding(1, 1)]] Texture2D<float4> defer_normals;
[[vk::binding(2, 1)]] Texture2D<float4> defer_specular;
[[vk::binding(3, 1)]] Texture2D<float> defer_depth;
[[vk::binding(4, 1)]] Texture2D<float4> sky_transmit;
[[vk::binding(5, 1)]] Texture2D<float4> sky_view;
[[vk::binding(6, 1)]] Texture2D<float4> texSkyIrradiance;
[[vk::binding(7, 1)]] Texture2DArray<float> shadowDepth;
[[vk::binding(8, 1)]] Texture2D<float> ssaoVisibility;
[[vk::binding(9, 1)]] SamplerState linearSampler;
[[vk::binding(10, 1)]] SamplerComparisonState linearShadowSampler;
[[vk::binding(11, 1), vk::image_format("rgba16f")]] RWTexture2D<float4> sceneOutput;
[[vk::binding(0, 3)]] StructuredBuffer<StaticLightGridParameters> staticLightGrid;
[[vk::binding(1, 3)]] StructuredBuffer<StaticLightBin> staticLightBins;
[[vk::binding(2, 3)]] StructuredBuffer<StaticGpuLight> staticLights;
[[vk::binding(3, 3)]] StructuredBuffer<uint> staticLightIndices;

[shader("compute")]
[numthreads(16, 16)]
void main(uint2 globalPos: SV_DispatchThreadID) {
    if (any(globalPos >= sceneUniforms.renderDimensions)) return;

    int3 pos = int3(globalPos, 0);
    float depth = defer_depth.Load(pos);
    float3 color;

    float3 viewPosition = reconstructViewPosition(globalPos, depth, sceneUniforms.renderDimensions,
        cameraUniforms.projectionInverse, sceneUniforms.taa_jitter);
    float3 worldPosition = mul(float4(viewPosition, 1.0), cameraUniforms.viewInverse).xyz;

    float3 localSunDir = normalize(sceneUniforms.sunDirection.xyz);

    if (depth < 1.0) {
        float4 albedoMap = defer_albedo.Load(pos);
        float4 normalsMap = defer_normals.Load(pos);
        float4 specularMap = defer_specular.Load(pos);

        float3 albedo = sceneUniforms.debugView == DebugView.Whiteworld ? 0.85 : albedoMap.rgb;
        float3 geoNormal = octohedral::decode(normalsMap.xy);
        float3 texNormal = octohedral::decode(normalsMap.zw);

        float ao = albedoMap.a;
        float roughness = max(specularMap.r, 0.02);
        float metalness = specularMap.g;
        float sss = specularMap.b;
        float emission = fract(specularMap.a);
        float3 f0 = lerp(0.04, albedo, metalness);

        // weather
        float weatherDither = IGN::getAnimated(globalPos, sceneUniforms.frameCounter);
        float weatherOcclusion = weatherUniforms.mapReady > 0.5 ? getWeatherOcclusion(worldPosition, geoNormal, weatherDither) : 0.0;
        float upF = max(texNormal.y, 0.0);

        // disable weather for billboards
        // TODO: this is a quick hack! we need a mask that includes vehicles too
        if (geoNormal.y == 0.0 && texNormal.y == 1.0) upF = 0.0;

        // rain
        float wetness = weatherUniforms.wetness * upF * (1.0 - weatherOcclusion);
        albedo = pow(albedo * (1.0 - 0.15 * wetness), 1.0 + wetness);
        roughness = lerp(roughness, 0.05, wetness * 0.8);

        // snow
        float snowF = weatherUniforms.snowFraction * upF * (1.0 - weatherOcclusion);
        albedo = lerp(albedo, float3(1.0), saturate(snowF));

        float shadowVisibility = 1.0;
        int cascade = -1;

        if (ShadowsEnabled) {
            cascade = getShadowCascade(-viewPosition.z);

            if (cascade >= 0) {
                float3 shadowPos = worldPosition + geoNormal * 0.02;
                shadowPos = mul_project(shadowPos, shadowUniforms.shadowViewProjection[cascade]);
                shadowPos.xy = shadowPos.xy * 0.5 + 0.5;

                float dither = IGN::getAnimated(globalPos, sceneUniforms.frameCounter);
                float3 shadowScale = GetShadowProjectionScale(shadowUniforms.shadowProjection[cascade]);
                // shadowVisibility = getShadowVisibility(shadowDepth, linearSampler, linearShadowSampler, shadowPos, cascade, dither);
                shadowVisibility = getShadowVisibility(shadowDepth, linearShadowSampler, shadowPos, shadowScale, cascade, dither);
            }
        }

        shadowVisibility *= getWeatherSkyLightF(weatherUniforms.gloom);

        float3 viewDirection = normalize(cameraUniforms.cameraPosition.xyz - worldPosition);
        float NoV = max(dot(texNormal, viewDirection), 0.0001);

        float sun_NoL = max(dot(texNormal, localSunDir), 0.0);
        float moon_NoL = max(dot(texNormal, -localSunDir), 0.0);

        float3 skyLightDirection = sceneUniforms.sunDirection.y > 0.0 ? localSunDir : -localSunDir;
        float sky_NoL = sceneUniforms.sunDirection.y > 0.0 ? sun_NoL : moon_NoL;

        float3 sun_halfDirection = normalize(skyLightDirection + viewDirection);
        float sun_NoH = max(dot(texNormal, sun_halfDirection), 0.0);
        float sun_HoV = max(dot(sun_halfDirection, viewDirection), 0.0);


        float smoothness = 1.0 - roughness;
        //smoothness = pow2(smoothness);

        float3 fresnel_sun = FresnelSchlick(sun_HoV, f0);
        float distribution = DistributionGgx(sun_NoH, roughness);
        float geometry = GeometrySchlickGgx(NoV, roughness) * GeometrySchlickGgx(sky_NoL, roughness);
        float3 directSpecular = distribution * geometry * fresnel_sun / max(4.0 * NoV * sky_NoL, 0.0001);

        // Sky Reflections
        float3 reflectDir = normalize(reflect(-viewDirection, texNormal));
        float3 reflectColor = getValFromSkyLUT(sky_view, linearSampler, reflectDir, localSunDir);
        float3 fresnel_sky = FresnelSchlick(NoV, f0);
        float3 skySpecular = reflectColor * fresnel_sky * smoothness;
        skySpecular *= lerp(1.0, albedo, metalness);

        float3 sunLight = SunLux * getValFromTLUT(sky_transmit, linearSampler, sky_viewPos, localSunDir);
        float3 moonLight = MoonLux * getValFromTLUT(sky_transmit, linearSampler, sky_viewPos, -localSunDir);

        float3 skySpecularLight = sunLight * sun_NoL + moonLight * moon_NoL;
        float3 specular = directSpecular * skySpecularLight * shadowVisibility + skySpecular;

        // Metal Diffuse Weighting
        // float3 diffuseWeight = (1.0 - fresnel) * (1.0 - metalness);
        float3 diffuseWeight = 1.0 - metalness * smoothness;

        // SSS
        float sun_wrapped_NoL = saturate((sun_NoL + sss) / (1.0 + sss));
        float sun_diffuse_NoL = lerp(sun_NoL, sun_wrapped_NoL, sss);

        float moon_wrapped_NoL = saturate((moon_NoL + sss) / (1.0 + sss));
        float moon_diffuse_NoL = lerp(moon_NoL, moon_wrapped_NoL, sss);

        float3 skyDiffuseLight = sunLight * sun_diffuse_NoL + moonLight * moon_diffuse_NoL;

        // Metal Tinting
        //specular *= lerp(1.0, albedo, metalness);

        float3 ambientLight = sampleSkyIrradiance(texSkyIrradiance, linearSampler, texNormal);



        //color = ambientLight * (1.0 - fresnel_sky) * ao;
        color = ambientLight;

        if (ao > 0.0) {
            color *= (1.0 - fresnel_sky) * ao;
        }

        if (sceneUniforms.ssaoEnabled != 0)
            color *= ssaoVisibility.Load(pos);

        color += (1.0 - fresnel_sun) * skyDiffuseLight/PI * shadowVisibility;
        // color += (1.0 - fresnel_moon) * (diffuseNdotL / PI) * moonLight * shadowVisibility;
        //color += (moon_NoL / PI) * moonLight * shadowVisibility;

        color *= diffuseWeight;

        color += pow2(emission) * EmissionLuminance;

        color *= albedo;

        if (ao > 0.0) {
            color += specular;
        }

        if (PointLightsEnabled)
            color += sampleStaticLights(staticLightGrid, staticLightBins, staticLights, staticLightIndices,
                worldPosition, geoNormal, texNormal, viewDirection, albedo, roughness, metalness, lerp(0.04, albedo, metalness));

                // TODO: why does this exist?
        if (normalsMap.x < 0.0)
            color = albedo;

        if (sceneUniforms.debugView == DebugView.ShadowCascade && cascade >= 0) {
            switch (cascade) {
                case 0: color *= float3(1.0, 0.4, 0.4); break;
                case 1: color *= float3(0.4, 1.0, 0.4); break;
                case 2: color *= float3(0.4, 0.4, 1.0); break;
                case 3: color *= float3(1.0, 1.0, 0.4); break;
            }
        }
    }
    else {
        float3 localViewDir = normalize(worldPosition - cameraUniforms.cameraPosition.xyz);
        //float3 localSunDir = normalize(sceneUniforms.sunDirection.xyz);

        color = 0.0;

        if (rayIntersectSphere(sky_viewPos, localViewDir, GroundRadius_MM) < 0.0) {
            color += SunLuminance * renderSun(localViewDir, localSunDir);
            color += MoonLuminance * renderMoon(localViewDir, -localSunDir);

            // apply transmittance to all celestial objects (sun, moon, stars)
            color *= getValFromTLUT(sky_transmit, linearSampler, sky_viewPos, localViewDir);
        }

        // Add atmosphere
        color += getValFromSkyLUT(sky_view, linearSampler, localViewDir, localSunDir);
    }

    sceneOutput[globalPos] = float4(color, 1.0);
}
