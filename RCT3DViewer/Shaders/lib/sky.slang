public module sky;

import lib.common;
import lib.uniforms;

static const float3 groundAlbedo = float3(0.376, 0.4, 0.29);
static const bool planetSurfaceEnabled = true;

static const float SunLux = 40.0;
static const float SunLuminance = 800.0;
static const float MoonLux = 0.8;
static const float MoonLuminance = 20.0;
//static const float3 MoonColor = 0.2;// * transformer.fromGamma(1.0);

// TODO: use camera height?
static const float3 sky_viewPos = float3(0.0, GroundRadius_MM + 0.0002, 0.0);

static const float GroundRadius_MM = 6.371;
static const float AtmosphereRadius_MM = 6.471;
static const float SunAngularRadius = 0.0093;
static const float MoonAngularRadius = 0.0092;

static const float3 rayleighScatteringBase = float3(5.802, 13.558, 33.1);
static const float rayleighAbsorptionBase = 0.0;

static const float mieScatteringBase = 3.996;
static const float mieAbsorptionBase = 4.4;

static const float3 ozoneAbsorptionBase = float3(0.650, 1.881, 0.085);


float safeacos(const in float x) {
    return acos(clamp(x, -1.0, 1.0));
}

// From https://gamedev.stackexchange.com/questions/96459/fast-ray-sphere-collision-code.
float rayIntersectSphere(const in float3 center, const in float3 direction, const in float radius) {
    float b = dot(center, direction);
    float c = dot(center, center) - pow2(radius);
    if (c > 0.0f && b > 0.0) return -1.0;

    float discr = b*b - c;
    if (discr < 0.0) return -1.0;

    // Special case: inside sphere, use far discriminant
    if (discr > b*b) return (-b + sqrt(discr));
    return -b - sqrt(discr);
}

struct MieSample {
    float scattering;
    float absorption;

    static MieSample build(float altitude_KM) {
        float mieDensity = exp(-altitude_KM / 1.2);
        return MieSample(mieScatteringBase, mieAbsorptionBase) * mieDensity;
    }
};

static MieSample operator *(const MieSample a, const float b) {
    return MieSample(a.scattering * b, a.absorption * b);
}

struct RayleighSample {
    float3 scattering;
    float3 absorption;

    static RayleighSample build(float altitude_KM) {
        float rayleighDensity = exp(-altitude_KM / 8.0);
        return RayleighSample(rayleighScatteringBase * rayleighDensity, rayleighAbsorptionBase * rayleighDensity);
    }
};

float getSkyAltitudeKM(float3 pos) {
    return (length(pos) - GroundRadius_MM) * 1000.0;
}

void getScatteringValues(float3 pos, out RayleighSample rayleigh, out MieSample mie, out float3 ozoneAbsorption) {
    float altitude_KM = getSkyAltitudeKM(pos);

    rayleigh = RayleighSample.build(altitude_KM);
    mie = MieSample.build(altitude_KM);

    ozoneAbsorption = ozoneAbsorptionBase * max(0.0, 1.0 - abs(altitude_KM - 25.0) / 15.0);
}

void getScatteringValues(float3 pos, out float3 rayleighScattering, out float mieScattering, out float3 extinction) {
    MieSample mie;
    RayleighSample rayleigh;
    float3 ozoneAbsorption;
    getScatteringValues(pos, rayleigh, mie, ozoneAbsorption);

    mieScattering = mie.scattering;
    rayleighScattering = rayleigh.scattering;
    extinction = rayleigh.scattering + rayleigh.absorption + mie.scattering + mie.absorption + ozoneAbsorption;
}

float getMiePhase(float cosTheta) {
    const float g = 0.8;
    const float scale = 3.0 / (8.0 * PI);

    float num = (1.0 - g * g) * (1.0 + cosTheta * cosTheta);
    float denom = (2.0 + g * g) * pow((1.0 + g * g - 2.0 * g * cosTheta), 1.5);

    return scale * num / denom;
}

float getRayleighPhase(float cosTheta) {
    const float k = 3.0 / (16.0 * PI);
    return k * (1.0 + cosTheta * cosTheta);
}

float getWeatherSkyLightF(float gloom) {
    return 1.0 - 0.85 * gloom;
}
