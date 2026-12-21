public module hg;

import lib.common;


float HG(float cosTheta, float g) {
    float g2 = g * g;
    float denom = 1.0 + g2 - 2.0 * g * cosTheta;
    return (1.0 - g2) / (4.0 * PI * pow(max(denom, 0.0001), 1.5));
}

float dualHG(float cosTheta, float g1, float g2, float w) {
    return lerp(HG(cosTheta, g2), HG(cosTheta, g1), w);
}
