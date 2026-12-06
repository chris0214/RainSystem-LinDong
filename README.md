# RainSystem-LinDong (`VRCSnowSystem`)

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Unity 2022.3.22f1](https://img.shields.io/badge/Unity-2022.3.22f1%20Built--in%20RP-000000.svg)](#环境要求-requirements)
[![VRChat PCVR SDK3](https://img.shields.io/badge/VRChat-Worlds%20SDK3%20%2F%20UdonSharp-1f9cf0.svg)](#环境要求-requirements)

**适配 VRChat PCVR 世界（Unity 2022.3 Built-in RP + VRChat Worlds SDK3 / UdonSharp）的写实实时降雪、积雪、1 米物理深雪、交互脚印、高清结冰窗与屋檐冰凌系统（凛冬）。**  
*A photorealistic, Houdini 22-baked, multiplayer-synced PCVR snow, deep-drift, footprint, volumetric spindrift, frosted-window, and icicle weather system for VRChat Worlds.*

> 姐妹项目：写实降雨系统 [RainSystem-XinYu](https://github.com/chris0214/RainSystem-XinYu)。两套系统的全局着色器变量严格分属 `_UdonVRCSnow_*` 与 `_UdonVRCRain_*`，可在同一 VRChat 世界工程中共存。

---

## 核心特性 (Features)

- **72,000 片单 Draw Call 双壳暴风雪 + 6 层视差雪幕**：单次 Draw Call 渲染 72,000 片 GPU 涡流雪花（56% 高密近景盒 + 44% 广阔中远景盒），支持 `0.2x ~ 6.0x` 无极暴风雪密度缩放，叠加 6 层远近景视差雪幕与天顶层。
- **屋顶防漏雪 + 干湿分离防雪空气墙 (`NoSnowBlocker`) + 3D 排除/融雪盒 (`VRCSnowMaskZone`)**：2048×2048 顶视正交防漏雪深度相机（支持静态按需拍摄与锁定世界中心防远距漏雪）、无限数量隐形防雪空气墙（零阴影、Game/VRChat 隐身、SceneView 实时预览）以及最多 4 个 3D 局部融雪/融冰盒。
- **全局积雪覆盖率/厚度双控 + 0 ~ 1.0 米物理深雪与双行走模式**：一键切换「薄霜轻覆 / 斑驳石板 / 100% 铺满 / 1 米特厚深雪」；支持「趟雪埋腿开深沟（最深 `0.88m` 3D 雪沟）」与「踩在厚雪顶上（自适应斜坡雪顶碰撞体）」，联动 4 层地形与 3D 屋顶雪帽长厚。
- **多人实时踩雪脚印 + DX11 自适应曲面细分 + 脚步踢雪粒子**：1024×1024 双缓冲 `VRCGraphics.Blit` 乒乓高度场，支持全房间多人留痕与风雪缓慢回填。
- **14 个 PCVR / Single-Pass Stereo 安全写实 Shader**：
  - `LitSnowSurface` / `LitSnowTessellated` / `LitSnowTerrain`（4 层地形共享采样器，显式 D3D11 采样器仅 `6 / 16`，兼容 Lightmap + Shadowmask + Realtime GI）：Triplanar 防斜面拉伸、迎风挂雪、缝隙优先填充、雪绒逆向柔亮与 Chermain (2020) 能量守恒微晶星闪；
  - `FrostedWindow`：2048px 超高清无裂纹自然结冰玻璃窗、双层冰膜厚度视差、确定性 13-Tap 冰雾柔焦、轴向防木框串色，严格单 Pass 零闪烁；
  - `RefractiveIcicle` + 屋檐冰凌拉线工具：3 套 Houdini VDB 融合冰凌帘变体，支持直线/弧线/多点闭合屋檐拉线一键合批单 Mesh（1 Draw Call / 屋檐），每根冰凌按真实屋檐挂点独立融缩；
  - `GroundIcePuddle`（多层视差冰裂与篝火融水）、`VolumetricSnowFog`（蓝噪声 3D Raymarch 体积雪雾与贴地吹雪）、`LitSnowFoliage`（积雪负重下垂与风摆）、`VRCSnowRoofSnowShed`（斜坡屋顶随机落雪粉）。
- **零依赖可选 `CloudSky` 联动 & 原生中文控制面板**：7 套天气预设支持 UdonSharp `Manual` 按需同步（0 持续带宽），内置 `Tools → VRCSnow → 控制面板`、SceneView 实时预览与世界一键体检/导出。

---

## 环境要求 (Requirements)

- **Unity**: `2022.3.22f1`（Built-in Render Pipeline，Direct3D 11 PCVR）
- **VRChat SDK**: VRChat Worlds SDK3 + UdonSharp（基于 `3.10.6` 验证）
- **平台**: PCVR / Desktop（Single-Pass Instanced Stereo 安全）

---

## 快速安装 (Quick Start)

### 方式 A：导入 Release `.unitypackage`（推荐）
1. 前往 [Releases 页面](https://github.com/chris0214/RainSystem-LinDong/releases) 下载 `VRCSnowSystem-v1.0.1-PCVR-Core.unitypackage`（纯净核心包，**不含 Demo 场景**）。
2. 在你的 VRChat Unity 工程中通过 `Assets → Import Package → Custom Package...` 导入。
3. 将 `Assets/VRCSnowSystem/Prefabs/VRCSnowWeatherRig.prefab` 拖入场景根节点。
4. 打开菜单 **`Tools → VRCSnow → 控制面板`**（可在「体检与导出」中一键补齐 `_CameraDepthTexture` 阴影方向光、检查 Terrain 贴图与分层设置）。

### 方式 B：直接使用本仓库源码
将本仓库的 `Assets/VRCSnowSystem/` 复制到你的 VRChat Worlds SDK3 工程 `Assets/` 目录即可使用；如需离线重烘 Houdini 22 模型或物理贴图，请参阅 [Tools/Houdini/README.md](Tools/Houdini/README.md)，架构与渲染约定详见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

---

## 目录结构 (Directory Layout)

```text
RainSystem-LinDong/
├── Assets/VRCSnowSystem/
│   ├── Shaders/          # 14 个 PCVR / Stereo 安全写实雪冰 Shader 及公用 cginc
│   ├── Runtime/          # UdonSharp 运行时脚本（天气主控、排除盒、预设交互柱、屋顶落雪粉）
│   ├── Editor/           # 中文控制面板、Scene 实时预览、屋檐冰凌拉线、ShaderGUI、世界体检与导出
│   ├── Materials/        # 预配置雪效、高清结冰窗、冰凌、1 米深雪毯与防雪空气墙材质
│   ├── Prefabs/          # VRCSnowWeatherRig / DeepSnowPack / MaskZone / NoSnowBlocker / RoofSnowShed
│   ├── Models/           # Houdini 22 VDB 融合冰凌帘、雪帽与地面冰洼核心网格
│   ├── Textures/         # 雪花图集、蓝噪声、Chermain 星闪字典、地面结冰与 2048px 高清窗冰贴图
│   └── Presets/          # 5 套 Poly Haven CC0 室外建筑积雪预设材质
├── Tools/Houdini/        # Houdini 22 离线 Python 烘焙脚本与使用说明
├── docs/ARCHITECTURE.md  # v1.0.1 架构、渲染预算与全局 Shader 变量契约
├── LICENSE               # MIT License
├── THIRD_PARTY_NOTICES.md
└── README.md
```

---

## 开源协议与致谢 (License & Attribution)

- 本项目全部原创代码（C# / UdonSharp / HLSL Shader / Houdini Python 烘焙脚本）、自研模型与烘焙贴图采用 **[MIT License](LICENSE)** 开源。
- `Assets/VRCSnowSystem/Presets/PolyHavenCC0/Textures/` 内的 5 套建筑表面贴图来自 **[Poly Haven](https://polyhaven.com/)**，采用 **CC0 1.0 Universal (Public Domain)** 授权，来源清单见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 与 [ATTRIBUTION_POLYHAVEN_CC0.md](Assets/VRCSnowSystem/Presets/PolyHavenCC0/ATTRIBUTION_POLYHAVEN_CC0.md)。
