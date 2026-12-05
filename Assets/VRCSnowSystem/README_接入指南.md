# VRCSnowSystem v1.0 — VRChat PCVR 世界快速接入指南

一套面向 **Unity 2022.3 Built-in RP + VRChat Worlds SDK3（UdonSharp，PCVR D3D11）** 的 100% 独立写实实时降雪与积雪系统（与 `VRCRainSystem` 为姊妹包，全局参数完全隔离，可安全共存）。

---

## 一、3 分钟拖入任意 VRChat 世界

1. **首次导入一键生成预制体**：在 Unity 菜单点击 **`Tools -> VRCSnow -> 一键生成核心资产与预制体`**，自动构建全部程序化雪景网格、3D 噪声、核心材质、5 套 CC0 积雪预设以及 `VRCSnowWeatherRig.prefab`。
2. **拖入主控 & 一键体检**：打开 **`Tools -> VRCSnow -> 控制面板`**，切到「体检与导出」：
   - 点「拖入主控」将 `VRCSnowWeatherRig.prefab` 放入场景；
   - 若场景缺少实时阴影方向光，点「创建极低开销 DepthLight」激活 VRChat `_CameraDepthTexture` 深度图；
   - 确认全部雪效渲染器在 `Layer 1 (TransparentFX)`。
3. **给建筑、地形、植物上积雪**：
   - **建筑表面**：拖用 `Presets/PolyHavenCC0/` 内 5 套开箱雪景预设，或把自有材质 Shader 切为 **`VRCSnow/Surface/LitSnowSurface`** 并点面板右上角「补全雪效贴图」。
   - **Unity 原生 4 层地形**：把 Terrain 材质设为 `Materials/M_VRCSnow_SnowTerrain.mat`（`VRCSnow/Terrain/LitSnowTerrain`），安全控制在 16 采样器内。
   - **树叶与灌木**：材质切为 **`VRCSnow/Foliage/LitSnowFoliage`**，支持积雪负重压弯下垂与室内盆栽自动防雪。
   - **局部手动融雪/排除区域**：在控制面板「材质与排除盒」标签页点击「新建 3D 排除盒」，拖到篝火、暖廊或半开放走廊位置即可软边融雪（最多 4 个）。

---

## 二、与 `VRCRainSystem` / `CloudSky` 共存与联动

- **与 `VRCRainSystem` 共存**：全部全局 Uniform 使用 `_UdonVRCSnow_*` 命名空间，不与 `_UdonVRCRain_*` 产生任何冲突。
- **与 `CloudSky` / `CloudSkyLite` 联动**：在主控面板选择 `CloudSky Sync Mode`（`0=独立`、`1=雪天驱动天空`、`2=跟随天空`），退出 Play Mode 自动恢复天空盒原材质参数。
