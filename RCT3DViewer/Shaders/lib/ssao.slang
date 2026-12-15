public module ssao;

// XeGTAO scalar visibility, adapted for this renderer. See licenses/XeGTAO.txt.
static const float SsaoRadius = 1.6; // Viewer world units; a terrain tile is one unit.
static const float SsaoFalloff = 0.615;
static const uint SsaoValidBit = 1u << 24;

static const int2 SsaoCardinal[4] = {
	int2(-1, 0),
	int2(1, 0),
	int2(0, -1),
	int2(0, 1),
};

float ssaoFalloff(float distance, float radius) {
	return saturate((radius - distance) / (radius * SsaoFalloff));
}

bool ssaoInBounds(int2 pixel, uint2 dimensions) {
	return all(pixel >= 0) && all(pixel < int2(dimensions));
}

float ssaoEdge(uint packed, uint direction) {
	return float((packed >> (16u + direction * 2u)) & 3u) / 3.0;
}

float ssaoVisibility(uint packed) {
	return float(packed & 0xFFFFu) / 65535.0;
}
