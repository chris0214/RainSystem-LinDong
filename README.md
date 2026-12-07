# RainSystem-LinDong (`VRCSnowSystem`)

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Unity 2022.3.22f1](https://img.shields.io/badge/Unity-2022.3.22f1%20Built--in%20RP-000000.svg)](#环境要求-requirements)
[![VRChat PCVR SDK3](https://img.shields.io/badge/VRChat-Worlds%20SDK3%20%2F%20UdonSharp-1f9cf0.svg)](#环境要求-requirements)

**适配 VRChat PCVR 世界（Unity 2022.3 Built-in RP + VRChat Worlds SDK3 / UdonSharp）的写实实时降雪、积雪、1 米物理深雪、交互脚印、高清结冰窗与屋檐冰凌系统（凛冬）。**  
*A photorealistic, Houdini 22-baked, multiplayer-synced PCVR snow, deep-drift, footprint, volumetric spindrift, frosted-window, and icicle weather system for VRChat Worlds.*

> 姐妹项目：写实降雨系统 [RainSystem-XinYu](https://github.com/chris0214/RainSystem-XinYu)。两套系统的全局着色器变量严格分属 `_UdonVRCSnow_*` 与 `_UdonVRCRain_*`，可在同一 VRChat 世界工程中共存。

---

## 核心特性 (Features)

- **实时 Point/Spot 3D 体积雪雾光晕 + 零依赖 VRC Light Volumes (VRCLV v2/v3) + 软滑块暗部克制（v1.2.0，同步 `RainSystem-XinYu v1.5.0` 核心亮点）**：
  - **实时路灯与聚光灯丁达尔锥光（`ForwardAdd`）**：`VolumetricSnowFog` 搭载闭式解析 `atan` 点光积分（0 循环零条纹）与聚光灯 10 步体积锥光步进，`ParallaxSnowShells` 支持点光/聚光灯远景雪幕照亮，无需额外脚本即自动响应场景所有 Unity `Point`/`Spot` 灯光；同时贴地吹雪优化为单次高度采样 + 宽斜坡容差，起伏山路与斜坡街道顺滑贴合不浮空、不穿顶；
  - **零依赖自动接入 VRC Light Volumes (v2/v3)**：在 `VRCSnow_Common.cginc` 内置轻量零依赖 VRCLV 采样协议，世界安装 VRCLV 后自动让近景 72k 雪花、6 层雪幕、3D 雪雾与英雄雪花随街灯、暖窗、霓虹牌与动态点光实时染色；未安装 VRCLV 时单标量分支自动回退 Unity Light Probes，零报错零依赖；
  - **Blender/Houdini 风格软滑块 + 夜景暗部飘雪克制（`_ShadowVisibility`）**：日常拖拽顺滑限制在常用舒适区，右侧输入框支持直接手输超大极端值（暖金提示绝不回弹，运行时/网络同步硬上限同步放宽）；控制面板首屏直出「暗部飘雪克制」「路灯光晕」「VRCLV 染色」「贴地吹雪」直调条，夜景纯暗角飘雪不再惨白自发光。
- **美术 3 分钟开箱即用：一键赋予雪地材质/地形 + 屋顶防漏雪全链路自愈 + 精准设置哪里积雪 / 哪里不积雪（v1.1.0 ~ v1.1.1）**：
  - **一键给材质/文件夹赋予雪地**：在 Project 窗口右键 `.mat` 或文件夹，或在 `Tools → VRCSnow → 快速接入与防雪区` 拖入材质，一键保留原贴图/法线/UV 与色彩并自动补全 4 张雪效贴图（提供「通用地面/屋顶」「踩雪主干道」「墙面/立柱」「植物/树叶」四档，内嵌只读材质自动克隆并替换场景引用）；
  - **双模式场景物体与 Unity Terrain 一键接入**：支持 **非破坏式积雪叠加层（`VRCSnow/Overlay/SnowAccumOverlay`，100% 保留 `lilToon` / `Poiyomi` / 自定义 Shader）** 与 **一键转积雪 PBR（零额外 DrawCall）**；自动识别场景未配置 `Terrain`（支持面板、Hierarchy 右键与 Terrain 组件 `⋮` 菜单），**100% 保留已刷地形贴图**，支持「选中材质调参」与「恢复默认」；
  - **屋顶防漏雪引用丢失一键修复与全链路自愈**：覆盖升级/解包后若 `OverheadOcclusionCamera` 或 `RT_VRCSnow_HeightDepth` 引用丢失，控制面板顶部与体检窗口直接提示精准原因并支持 **「一键修复」**，同时具备编辑态与 UdonSharp 运行态自动找回自愈；
  - **四层防雪/积雪区域控制**：无限数量 **方形/圆柱防雪空气墙 (`NoSnowBlocker`)**（选中房间自动按包围盒包裹生成、零阴影、VRChat 内 100% 隐形）、**自动检测透明玻璃屋顶/天窗并一键 1:1 贴合封顶**、**单物体积雪开关**（禁止积雪 / 随屋顶 / 无视屋顶强制积雪），以及最多 4 个 **3D 局部软边融雪盒 (`VRCSnowMaskZone`)**（适合篝火/壁炉/温泉）。
- **72,000 片单 Draw Call 双壳暴风雪 + 6 层视差雪幕**：单次 Draw Call 渲染 72,000 片 GPU 涡流雪花（56% 高密近景盒 + 44% 广阔中远景盒），支持 `0.2x ~ 6.0x` 无极暴风雪密度缩放，叠加 6 层远近景视差雪幕与天顶层。
- **全局积雪覆盖率/厚度双控 + 0 ~ 1.0 米物理深雪与双行走模式**：一键切换「薄霜轻覆 / 斑驳石板 / 100% 铺满 / 1 米特厚深雪」；支持「趟雪埋腿开深沟（最深 `0.88m` 3D 雪沟）」与「踩在厚雪顶上（自适应斜坡雪顶碰撞体）」，联动 4 层地形与 3D 屋顶雪帽长厚。
- **多人实时踩雪脚印 + DX11 自适应曲面细分 + 脚步踢雪粒子**：1024×1024 双缓冲 `VRCGraphics.Blit` 乒乓高度场，支持全房间多人留痕与风雪缓慢回填。
- **15 个 PCVR / Single-Pass Stereo 安全写实 Shader**：
  - `LitSnowSurface` / `SnowAccumOverlay`（非破坏式叠加层）/ `LitSnowTessellated` / `LitSnowTerrain`（4 层地形共享采样器，显式 D3D11 采样器仅 `6 / 16`，兼容 Lightmap + Shadowmask + Realtime GI）：Triplanar 防斜面拉伸、迎风挂雪、缝隙优先填充、雪绒逆向柔亮与 Chermain (2020) 能量守恒微晶星闪；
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
1. 前往 [Releases 页面](https://github.com/chris0214/RainSystem-LinDong/releases) 下载 `VRCSnowSystem-v1.2.0-PCVR-Core.unitypackage`（纯净核心包，**不含 Demo 场景**）。
2. 在你的 VRChat Unity 工程中通过 `Assets → Import Package → Custom Package...` 导入（内置 [README_接入指南.md](Assets/VRCSnowSystem/README_接入指南.md)）。
3. 将 `Assets/VRCSnowSystem/Prefabs/VRCSnowWeatherRig.prefab` 拖入场景根节点。
4. 打开菜单 **`Tools → VRCSnow → 控制面板`**：
   - 在 **「快速接入」** 页一键为材质/建筑/地形赋予雪地（支持非破坏式叠加层保留 `lilToon` / `Poiyomi`），并一键划定防雪空气墙、透明玻璃屋顶 1:1 封顶、单物体禁雪/强制积雪开关与 3D 融雪盒；
   - 在 **「体检与导出」** 页一键补齐 `_CameraDepthTexture` 阴影方向光、自动检出未封顶透明屋顶并检查 Terrain 与分层设置。

### 方式 B：直接使用本仓库源码
将本仓库的 `Assets/VRCSnowSystem/` 复制到你的 VRChat Worlds SDK3 工程 `Assets/` 目录即可使用；如需离线重烘 Houdini 22 模型或物理贴图，请参阅 [Tools/Houdini/README.md](Tools/Houdini/README.md)，架构与渲染约定详见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

---

## 目录结构 (Directory Layout)

```text
RainSystem-LinDong/
├── Assets/VRCSnowSystem/
│   ├── Shaders/          # 15 个 PCVR / Stereo 安全写实雪冰 Shader（含非破坏式积雪叠加层）及公用 cginc
│   ├── Runtime/          # UdonSharp 运行时脚本（天气主控、排除盒、预设交互柱、屋顶落雪粉）
│   ├── Editor/           # 中文控制面板、快速接入与防雪区工具、Scene 实时预览、屋檐冰凌拉线、ShaderGUI、体检与导出
│   ├── Materials/        # 预配置雪效、叠加层、高清结冰窗、冰凌、1 米深雪毯与防雪空气墙材质
│   ├── Prefabs/          # VRCSnowWeatherRig / DeepSnowPack / MaskZone / NoSnowBlocker / RoofSnowShed
│   ├── Models/           # Houdini 22 VDB 融合冰凌帘、雪帽与地面冰洼核心网格
│   ├── Textures/         # 雪花图集、蓝噪声、Chermain 星闪字典、地面结冰与 2048px 高清窗冰贴图
│   ├── Presets/          # 5 套 Poly Haven CC0 室外建筑积雪预设材质
│   └── README_接入指南.md # 美术 3 分钟开箱快速接入指南
├── Tools/Houdini/        # Houdini 22 离线 Python 烘焙脚本与使用说明
├── docs/ARCHITECTURE.md  # v1.2.0 架构、渲染预算、VRCLV 与全局 Shader 变量契约
├── LICENSE               # MIT License
├── THIRD_PARTY_NOTICES.md
└── README.md
```

---

## 开源协议与致谢 (License & Attribution)

- 本项目全部原创代码（C# / UdonSharp / HLSL Shader / Houdini Python 烘焙脚本）、自研模型与烘焙贴图采用 **[MIT License](LICENSE)** 开源。
- `Assets/VRCSnowSystem/Presets/PolyHavenCC0/Textures/` 内的 5 套建筑表面贴图来自 **[Poly Haven](https://polyhaven.com/)**，采用 **CC0 1.0 Universal (Public Domain)** 授权，来源清单见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 与 [ATTRIBUTION_POLYHAVEN_CC0.md](Assets/VRCSnowSystem/Presets/PolyHavenCC0/ATTRIBUTION_POLYHAVEN_CC0.md)。
