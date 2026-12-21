# Asset Source

Texture normal [`_n`] and specular [`_s`] data is currently pre-packed using [PixelGraph](https://github.com/Null-MC/PixelGraph).

# Packing Structure

### Normal

- R: Normal X
- G: Normal Y
- B: Ambient Occlusion
- A: Height

### Specular

- R: Roughness
- G: Metalness
- B: SubSurface Scattering
- A: Emission*

\* Emission is [0-254]. Values `0` and `255` are "no emission".

## Weather textures

`weather/generate_textures.py` deterministically generates the original seamless weather textures shipped under `RCT3DViewer/Assets/Weather`, with 1,150 rain streaks and 850 snowflakes per 512x512 texture. Run it with Python 3 to regenerate both PNGs; it uses only the standard library. Rain is packed RGB: R/G encode tangent-space normal X/Y from [-1, 1] to [0, 1], and B stores opacity; there is no color data or alpha channel. Normals come from periodic, smoothed droplet height gradients, with +Y along increasing texture V (down the sheet). Snow remains a white RGBA alpha mask. Both textures are sampled as linear data; the viewer builds mipmaps at upload and repeats them while animating their vertical texture phase.
