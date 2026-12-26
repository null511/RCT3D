public module static_lighting;

import lib.common;
import lib.colors;
import lib.fresnel;
import lib.ggx;

static const float StaticLightIntensity = 0.3;
static const float StaticLightSourceRadius = 0.1;

struct StaticLightGridParameters {
	float4 originAndInverseBinSize;
	uint width;
	uint height;
	uint depth;
	float lookupBias;
};

struct StaticLightBin {
	uint offset;
	uint count;
};

struct StaticGpuLight {
	float positionX;
	float positionY;
	float positionZ;
	float range;
	uint color;
};

bool getStaticLightBin(StructuredBuffer<StaticLightGridParameters> grids,
	StructuredBuffer<StaticLightBin> bins, float3 worldPosition, float3 geoNormal, out StaticLightBin bin)
{
	bin = { 0, 0 };
	StaticLightGridParameters grid = grids[0];
	uint3 dimensions = uint3(grid.width, grid.height, grid.depth);
	if (any(dimensions == 0)) return false;

	float3 lookup = worldPosition + geoNormal * grid.lookupBias;
	float3 gridPosition = floor((lookup - grid.originAndInverseBinSize.xyz) * grid.originAndInverseBinSize.w);
	if (any(gridPosition < 0.0) || any(gridPosition >= float3(dimensions))) return false;

	uint3 cell = uint3(gridPosition);
	uint binIndex = (cell.z * dimensions.y + cell.y) * dimensions.x + cell.x;
	bin = bins[binIndex];
	return true;
}

float3 sampleStaticLights(StructuredBuffer<StaticLightGridParameters> grids,
	StructuredBuffer<StaticLightBin> bins, StructuredBuffer<StaticGpuLight> lights,
	StructuredBuffer<uint> lightIndices, float3 worldPosition, float3 geoNormal,
	float3 normal, float3 viewDirection, float3 albedo, float roughness, float metalness, float3 f0)
{
	StaticLightBin bin;
	if (!getStaticLightBin(grids, bins, worldPosition, geoNormal, bin)) return 0.0;

	float NoV = max(dot(normal, viewDirection), 0.0001);

	float3 result = 0.0;

	for (uint i = 0; i < bin.count; i++) {
		StaticGpuLight light = lights[lightIndices[bin.offset + i]];

		float3 toLight = float3(light.positionX, light.positionY, light.positionZ) - worldPosition;
		float distanceSquared = dot(toLight, toLight);
		float rangeSquared = pow2(light.range);
		if (distanceSquared >= rangeSquared || distanceSquared < 0.000001) continue;

		float3 direction = toLight * rsqrt(distanceSquared);
		float NoL = max(dot(normal, direction), 0.0);
		if (NoL <= 0.0) continue;

		float3 halfwayVector = direction + viewDirection;
		float3 halfway = halfwayVector * rsqrt(max(dot(halfwayVector, halfwayVector), 0.000001));
		float NoH = saturate(dot(normal, halfway));
		float HoV = max(dot(halfway, viewDirection), 0.0);

		float3 fresnel = FresnelSchlick(HoV, f0);
		// Approximate the emitter's angular extent in half-vector space while retaining normalized GGX energy.
		float alphaSquared = min(pow2(pow2(roughness)) + 0.25 * pow2(StaticLightSourceRadius) / distanceSquared, 1.0);
		float denominator = alphaSquared + (1.0 - NoH * NoH) * (1.0 - alphaSquared);
		float distribution = alphaSquared / max(PI * denominator * denominator, 1e-20);
		float geometry = GeometrySchlickGgx(NoV, roughness) * GeometrySchlickGgx(NoL, roughness);
		float3 specular = distribution * geometry * fresnel / max(4.0 * NoV * NoL, 0.0001);

		float attenuation = getLightAttenuation(distanceSquared, rangeSquared);
		float3 diffuse = (1.0 - fresnel) * (1.0 - metalness) * albedo / PI;
		float3 srgb = float3((light.color >> 16) & 255, (light.color >> 8) & 255, light.color & 255) / 255.0;

		result += (diffuse + specular) * srgbToLinear(srgb) * attenuation * NoL;
	}

	return result;
}

float3 sampleStaticLightsDiffuse(StructuredBuffer<StaticLightGridParameters> grids,
	StructuredBuffer<StaticLightBin> bins, StructuredBuffer<StaticGpuLight> lights,
	StructuredBuffer<uint> lightIndices, float3 worldPosition)
{
	StaticLightBin bin;
	if (!getStaticLightBin(grids, bins, worldPosition, float3(0.0), bin)) return 0.0;

	float3 result = 0.0;
	for (uint i = 0; i < bin.count; i++) {
		StaticGpuLight light = lights[lightIndices[bin.offset + i]];
		float3 toLight = float3(light.positionX, light.positionY, light.positionZ) - worldPosition;
		float distanceSquared = dot(toLight, toLight);
		float rangeSquared = pow2(light.range);
		if (distanceSquared >= rangeSquared || distanceSquared < 0.000001) continue;

		float3 srgb = float3((light.color >> 16) & 255, (light.color >> 8) & 255, light.color & 255) / 255.0;
		result += srgbToLinear(srgb) * getLightAttenuation(distanceSquared, rangeSquared) / PI;
	}
	return result;
}

float getLightAttenuation(float distanceSquared, float rangeSquared) {
    float cutoff = saturate(1.0 - distanceSquared / rangeSquared);
    return StaticLightIntensity * rangeSquared * cutoff * cutoff / max(distanceSquared, 0.01);
}
