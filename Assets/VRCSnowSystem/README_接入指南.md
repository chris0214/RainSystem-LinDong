# VRCSnowSystem v1.2.6 — VRChat PCVR 世界快速接入指南

**[v1.2.6 · 降雪跟随实时天空](https://github.com/chris0214/RainSystem-LinDong/releases/tag/1.2.6)**

在凛冬控制器中将 `CloudSky Sync Mode` 设为 `2`，将 `Linked Sky Material` 留空，即可跟随场景当前的 CloudSky 或 CloudSkyLite 天空。

雪量、风和雪雾颜色随天空变化。批量调整积雪材质时会跳过两套天空、雨窗和水面。

由龙娘ChatGPT6.3Astra 协助DEBUG~爱你喵


面向 **Unity 2022.3 Built-in RP + VRChat Worlds SDK3（UdonSharp，PCVR D3D11 / DX12 编辑器兼容）** 的实时降雪、积雪、1 米深雪、交互脚印、结冰窗、屋檐冰凌与实时路灯/VRCLV 光雾系统（无外部依赖）。与姐妹项目 [RainSystem-XinYu](https://github.com/chris0214/RainSystem-XinYu) 命名空间完全隔离（`_UdonVRCSnow_*` vs `_UdonVRCRain_*`），可同工程共存。

---

## 一、快速接入步骤

1. **放入主控**：将 `Assets/VRCSnowSystem/Prefabs/VRCSnowWeatherRig.prefab` 拖入场景根节点，打开 **`Tools -> VRCSnow -> 控制面板`**。
   - 覆盖升级旧版本后若深度相机或贴图引用异常，控制面板顶部与「体检与导出」会自动提示并可点击修复；
   - 在「体检与导出」页检查 `_CameraDepthTexture` 阴影方向光、第三方 `GrabPass` 水体/玻璃图层隔离、未封顶透明屋顶与 Terrain 设置。
2. **给材质 / 场景物体 / 地形加积雪**：
   - **按材质球处理**：在 Project 窗口选中 `.mat` 材质球或文件夹，**右键 → `VRCSnow -> 转为积雪材质 (原地)`** 或 **`克隆为积雪材质`**（也可在控制面板「快速接入」页拖入材质）。保留原贴图、法线与 UV Tiling/Offset、颜色与 PBR 参数并自动补全 4 张雪效贴图；模型内嵌/只读材质会自动克隆至 `Materials/Converted/` 并替换场景引用。误改后可随时点 **「还原原 Shader」**（重启 Unity 后仍有效）。
   - **按场景物体处理**：切到控制面板「快速接入」页（或 Hierarchy 右键 `VRCSnow`），选中地面、建筑或地形：
     - **叠加积雪层（整栋第三方建筑推荐）**：适合 `lilToon` / `Poiyomi` / 自定义 Shader，在表面生成 `VRCSnow/Overlay/SnowAccumOverlay`（`Layer 1`），保留原材质外观，支持柔和起伏堆雪感、实机定向阴影与点光/聚光灯柔和受光，晴天与屋顶下自动隐藏，随时可移除；
     - **转为积雪 PBR**：适合 `Standard` / 普通 PBR 材质，默认勾选 **「跳过纯竖直墙面」**（按子网格跳过外墙、窗框与立柱，同时放行栏杆/扶手/护栏顶部自然积雪；自动跳过玻璃、镜面、水体与镂空栅栏，树叶/藤蔓自动转 `LitSnowFoliage`）。如需撤回，选中物体或建筑父节点点 **「还原原材质」**（或右键 `GameObject -> VRCSnow -> 还原原材质`），重启 Unity、另存场景或进出 Play Mode 后依然有效；
     - **Unity 地形积雪**：自动检测场景地形，绑定 `M_VRCSnow_SnowTerrain.mat` 并关闭 `Draw Instanced`，保留原有草地/泥土/石子图层。
3. **屋顶防漏雪与无雪区域**：
   - **判定规则**：顶视正交深度相机（默认高度 `64m`、远裁面 `200m`、含 `Default` 与 `Layer 2`）从头顶俯拍遮挡高度，头顶有实心不透明屋顶的区域自动不积雪、不落雪。
   - **为什么有屋顶还可能漏雪？** 常见 4 种原因：① 屋顶是透明玻璃/天窗或 Shader 未声明实心 `RenderType`；② 屋顶是朝下法线的单面天花板（被背面剔除）；③ 屋顶放在排除层（如 `Water` / `TransparentFX` / 玩家层）；④ 建筑高于深度相机或超出锁定防雪半径。选中室内地板后，控制面板「快速接入 → 屋顶防雪与禁雪区」会自动给出排查提示与修复按钮。
   - **防雪空气墙 / 玻璃顶封顶 / 单物体开关 / 局部融雪盒**：
     - 整间房屋、走廊、凉亭或单面顶：使用「添加方形防雪墙 / 添加圆柱防雪区」或「贴合选中屋顶封顶」（游戏内完全隐形且无碰撞，不限数量）；
     - 单个物体禁雪或室内强制积雪：使用「单物体积雪开关」（共用材质会自动克隆隔离）；
     - 篝火/壁炉/温泉软边无雪圈：使用「局部融雪盒」（最多 4 个）。
4. **进阶模块**：
   - **窗户结冰（`M_VRCSnow_FrostedWindow.mat`）**：中性清透玻璃主体 + 沿窗框与局部蔓延的不均匀细密冰晶折射，无人工蓝雾；支持大世界（±50km）与曲面玻璃，`控制面板 → 窗户结冰` 内置「清透薄冰 / 自然结冰 / 极寒厚冰」预设与 `按窗框边缘结冰` 开关。
   - **屋檐冰凌（`M_VRCSnow_RefractiveIcicle.mat`）**：透亮折射玻璃冰质感，顶部柔和雪领过渡、暗檐高光平衡、晴天沿各自挂点融缩且零半透明写深穿洞；兼容无 UV1 或带 2D Lightmap UV2 的第三方冰凌网格。在「屋檐冰凌」页可拉线生成单网格冰凌帘、调 4 通道冰凌颜色或克隆独立材质。
   - **实时点光/聚光灯雪雾光晕 & VRC Light Volumes (VRCLV v2/v3)**：世界中的 `Point Light` 与 `Spot Light` 自动在体积雪雾与远景雪幕中产生光晕和丁达尔光锥；装有 VRCLV 时自动读取局部烘焙与动态灯光，未安装时零报错回退 Unity Light Probes。
   - **1 米深雪 & 踩雪脚印 & 屋顶落雪粉**：支持「薄霜 / 斑驳 / 铺满 / 深雪」快捷切换、「趟雪 / 踩雪顶」行走模式与 `Prefabs/VRCSnowRoofSnowShed.prefab` 屋檐落雪粉。

---

## 二、开源协议与第三方素材说明

- 原创代码、Shader、Udon 脚本与 Houdini 烘焙资产采用 **MIT License**。
- `Presets/PolyHavenCC0/Textures/` 内 5 套建筑基础贴图来自 **Poly Haven (CC0 1.0 Universal)**，详见同目录 `ATTRIBUTION_POLYHAVEN_CC0.md`。
