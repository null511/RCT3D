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
