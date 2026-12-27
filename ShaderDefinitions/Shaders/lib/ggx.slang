public module ggx;

import lib.common;

float DistributionGgx(float nDotH, float roughness) {
    float alpha = roughness * roughness;
    float alphaSquared = max(alpha * alpha, 0.000000000001);
    float hSquared = pow2(saturate(nDotH));

    // Preserve the smooth-surface peak without cancellation near nDotH = 1.
    float denominator = (1.0 - hSquared) + hSquared * alphaSquared;
    return alphaSquared / (PI * denominator * denominator);
}

float GeometrySchlickGgx(float nDotDirection, float roughness) {
    float k = (roughness + 1.0) * (roughness + 1.0) / 8.0;
    return nDotDirection / max(nDotDirection * (1.0 - k) + k, 0.000001);
}
