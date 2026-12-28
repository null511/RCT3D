public module uniforms;

struct CameraUniforms {
	float4 cameraPosition;
	float4x4 view;
	float4x4 projection;
	float4x4 viewProjection;
	float4x4 projectionInverse;
	float4x4 viewInverse;
};

struct TemporalUniforms {
	float4x4 currentViewToPreviousClip;
	float4x4 previousViewProjection;
	uint taaHistoryValid;
};

struct SceneUniforms {
	uint2 renderDimensions;
	float2 taa_jitter;
	float4 sunDirection;
	float4 skyLightDirection;
	float4 waterColour;
	uint frameCounter;
	float taa_sharpen;
    float mipBias;
	DebugView debugView;
	uint shadowMappingEnabled;
	uint taaEnabled;
	float bloomStrength;
	uint ssaoEnabled;
	float2 waterOffset;
	float waterFlowPhase;
	float waterPadding;
};

struct ShadowUniforms {
	// Keep this bound in sync with ShadowRenderTargets.CascadeCount.
	float4x4 shadowViewProjection[4];
	float4x4 shadowProjection[4];
	float4 cascadeSplits;
	float resolution;
};

struct WeatherUniforms {
	float precipitation;
	float gloom;
	float snowFraction;
	float mapReady;
	float4x4 mapViewProjection;
	float2 windSlope;
	float2 texturePhase;
	float4 mapParameters;
	float4 sheetParameters;
	float wetness;
	float windAnimation;
	float windStrength;
	float surfaceSnow;
};

enum DebugView : uint {
    None = 0,
    Albedo = 1,
    GeoNormal = 2,
    TexNormal = 3,
	SpecularRoughness = 4,
	SpecularMetalness = 5,
	SpecularSss = 6,
	SpecularEmission = 7,
	Whiteworld = 8,
	Ssao = 9,
	ShadowCascade = 10,
};
