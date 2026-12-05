# Third-Party Notices & Asset Attribution

## Poly Haven Architectural Textures (CC0 1.0 Universal — Public Domain)

The 5 ready-to-use snow-enabled architectural material presets under `Assets/VRCSnowSystem/Presets/PolyHavenCC0/` include 1K Diffuse (`_D.jpg`) and OpenGL Normal (`_N.jpg`) maps sourced from **[Poly Haven](https://polyhaven.com/)**. All 5 assets are dedicated to the public domain under **CC0 1.0 Universal** (`https://creativecommons.org/publicdomain/zero/1.0/`).

| Preset Material | Poly Haven Asset | Author | Official URL | License |
| :--- | :--- | :--- | :--- | :---: |
| `M_VRCSnow_Preset_SnowAsphalt.mat` | Asphalt 02 (`asphalt_02`) | Rob Tuytel | https://polyhaven.com/a/asphalt_02 | CC0 1.0 |
| `M_VRCSnow_Preset_SnowWoodDeck.mat` | Wood Planks (`wood_planks`) | Amal Kumar | https://polyhaven.com/a/wood_planks | CC0 1.0 |
| `M_VRCSnow_Preset_SnowRedBrick.mat` | Red Brick (`red_brick`) | Rob Tuytel | https://polyhaven.com/a/red_brick | CC0 1.0 |
| `M_VRCSnow_Preset_SnowCobblestone.mat` | Cobblestone 02 (`cobblestone_02`) | Amal Kumar | https://polyhaven.com/a/cobblestone_02 | CC0 1.0 |
| `M_VRCSnow_Preset_SnowMetalPlate.mat` | Metal Plate (`metal_plate`) | Rob Tuytel | https://polyhaven.com/a/metal_plate | CC0 1.0 |

## Original Project Assets & Clean-Room Research

All shaders (`Assets/VRCSnowSystem/Shaders/`), UdonSharp runtime scripts (`Assets/VRCSnowSystem/Runtime/`), Unity Editor tools (`Assets/VRCSnowSystem/Editor/`), Houdini 22 procedural VDB/SOP models (`Assets/VRCSnowSystem/Models/`, `Prefabs/Mesh_VRCSnow_*.asset`), and Houdini 22 offline-baked snow/glint/ice/blue-noise textures (`Assets/VRCSnowSystem/Textures/`) are original clean-room works licensed under the **MIT License** (`LICENSE`).

Academic & industry rendering methods implemented from scratch in this repository include:
- Paul Fearing (SIGGRAPH 2000) — *Computer Modelling of Fallen Snow*
- Xavier Chermain et al. (CGF / PG 2020) — *Procedural Physically Based BRDF for Real-Time Rendering of Glints*
- Colin Barré-Brisebois (GDC 2014) — *Deformable Snow in Batman: Arkham Origins*
- Short, Baygents & Goldstein (2006) — *Physics of Icicle Morphogenesis*
- Bart Wronski (2014) / Sébastien Hillaire (2015) + Robert Ulichney (1993) — *Volumetric Fog Raymarching & Spectral Blue Noise*
