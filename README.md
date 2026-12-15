# RainSystem-LinDong (`VRCSnowSystem`)

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Unity 2022.3.22f1](https://img.shields.io/badge/Unity-2022.3.22f1%20Built--in%20RP-000000.svg)](#环境要求-requirements)
[![VRChat PCVR SDK3](https://img.shields.io/badge/VRChat-Worlds%20SDK3%20%2F%20UdonSharp-1f9cf0.svg)](#环境要求-requirements)

**[v1.2.6 · 降雪跟随实时天空](https://github.com/chris0214/RainSystem-LinDong/releases/tag/1.2.6)**

在凛冬控制器中将 `CloudSky Sync Mode` 设为 `2`，将 `Linked Sky Material` 留空，即可跟随场景当前的 CloudSky 或 CloudSkyLite 天空。

雪量、风和雪雾颜色随天空变化。批量调整积雪材质时会跳过两套天空、雨窗和水面。

由龙娘ChatGPT6.3Astra 协助DEBUG~爱你喵

**适配 VRChat PCVR 世界（Unity 2022.3 Built-in RP + VRChat Worlds SDK3 / UdonSharp）的写实实时降雪、积雪、1 米物理深雪、交互脚印、高清结冰窗与屋檐冰凌系统（凛冬）。**  
*A photorealistic, Houdini 22-baked, multiplayer-synced PCVR snow, deep-drift, footprint, volumetric spindrift, frosted-window, and icicle weather system for VRChat Worlds.*


## 快速安装 (Quick Start)

### 方式 A：导入 Release `.unitypackage`（推荐）
1. 前往 [Releases 页面](https://github.com/chris0214/RainSystem-LinDong/releases) 下载 `VRCSnowSystem-v1.2.6-PCVR-Core.unitypackage`（纯净核心包，**不含 Demo 场景**）。
2. 在你的 VRChat Unity 工程中通过 `Assets → Import Package → Custom Package...` 导入（内置 [README_接入指南.md](Assets/VRCSnowSystem/README_接入指南.md)）。
3. 将 `Assets/VRCSnowSystem/Prefabs/VRCSnowWeatherRig.prefab` 拖入场景根节点。
4. 打开菜单 **`Tools → VRCSnow → 控制面板`**：
   - 在 **「快速接入」** 页一键为材质/建筑/地形赋予雪地（支持非破坏式叠加层保留 `lilToon` / `Poiyomi`），并一键划定防雪空气墙、透明玻璃屋顶 1:1 封顶、单物体禁雪/强制积雪开关与 3D 融雪盒；
   - 在 **「体检与导出」** 页一键补齐 `_CameraDepthTexture` 阴影方向光、自动检出未封顶透明屋顶并检查 Terrain 与分层设置。

### 方式 B：直接使用本仓库源码
将本仓库的 `Assets/VRCSnowSystem/` 复制到你的 VRChat Worlds SDK3 工程 `Assets/` 目录即可使用；如需离线重烘 Houdini 22 模型或物理贴图，请参阅 [Tools/Houdini/README.md](Tools/Houdini/README.md)，架构与渲染约定详见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)，DX12 与光探针排查说明见 [docs/TROUBLESHOOTING_v1.2.1.md](docs/TROUBLESHOOTING_v1.2.1.md)。

---



## 开源协议与致谢 (License & Attribution)

- 本项目全部原创代码（C# / UdonSharp / HLSL Shader / Houdini Python 烘焙脚本）、自研模型与烘焙贴图采用 **[MIT License](LICENSE)** 开源。
- `Assets/VRCSnowSystem/Presets/PolyHavenCC0/Textures/` 内的 5 套建筑表面贴图来自 **[Poly Haven](https://polyhaven.com/)**，采用 **CC0 1.0 Universal (Public Domain)** 授权，来源清单见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 与 [ATTRIBUTION_POLYHAVEN_CC0.md](Assets/VRCSnowSystem/Presets/PolyHavenCC0/ATTRIBUTION_POLYHAVEN_CC0.md)。
