# VRCSnowSystem v1.2.1 — VRChat PCVR 世界美术 3 分钟快速接入指南

一套面向 **Unity 2022.3 Built-in RP + VRChat Worlds SDK3（UdonSharp，PCVR D3D11 / DX12 编辑器兼容）** 的 100% 自包含写实降雪、积雪、1 米深雪、脚印、高清结冰窗、屋檐冰凌与实时路灯/VRCLV 光雾系统（零外部依赖）。与姐妹项目 [RainSystem-XinYu](https://github.com/chris0214/RainSystem-XinYu)（已同步至 `v1.5.1` DX12 抓屏隔离、Bakery 光探针防闪烁、实时光雾、VRCLV 与软滑块标准）命名空间完全隔离（`_UdonVRCSnow_*` vs `_UdonVRCRain_*`），可同工程共存。

---

## 一、3 分钟拖入任意 VRChat 世界

1. **拖入主控预制体**：将 `Assets/VRCSnowSystem/Prefabs/VRCSnowWeatherRig.prefab` 拖入场景根节点；打开 **`Tools -> VRCSnow -> 控制面板`**，若覆盖升级或解包后出现防漏雪相机/深度图引用丢失，控制面板顶部与「体检与导出」均会自动报错并提供 **「一键修复」**（内置编辑态 `Hidden/VRCSnow/OccDepthOnly` 纯深度防 DX12 闪退替换、Water 层默认排除与 UdonSharp 运行态自愈），还可一键隔离第三方 `GrabPass` 水体/折射玻璃、补齐 `_CameraDepthTexture` 方向光并检查分层。
2. **一键给材质 / 场景物体赋予雪地效果（零门槛）**：
   - **方式 1：直接点材质球（适合快速批量处理）**  
     在 Project 窗口选中任意 `.mat` 材质球或文件夹，**右键 → `VRCSnow -> 一键赋予积雪材质 (原地升级)`**（或选「克隆为积雪材质」不改原文件；也可以在 Inspector 材质球右上角 `⋮` 菜单点击，或打开控制面板「**快速接入**」页直接拖入材质）。
     - 自动保留原贴图、法线、UV 缩放偏移、颜色、金属度与光滑度，并自动补齐 4 张公用雪效贴图；
     - 提供 **通用地面/屋顶、踩雪主干道、墙面/立柱、植物/树叶** 四档预设；
     - 模型内嵌只读材质会自动克隆至 `Materials/Converted/` 并自动替换当前场景物体引用（`Ctrl+Z` 一键撤回）；
     - 若原材质是 **`lilToon` / `Poiyomi` / 卡通 Shader**，点击「**为使用此材质的场景物体叠加积雪层（保留原 Shader）**」即可 100% 保留原画风。
   - **方式 2：选中场景物体或整栋建筑（双模式 + Terrain 一键接入）**  
     打开 **`Tools -> VRCSnow -> 快速接入与防雪区`**（或 Hierarchy 右键 `VRCSnow -> ...`），选中地面、建筑、屋顶或 Unity Terrain：
     - **叠加积雪层（保留原 Shader）**：专为 `lilToon` / `lilPBR` / `Poiyomi` / 自定义 Shader 设计，在物体下生成共享网格子物体（`VRCSnow/Overlay/SnowAccumOverlay`，`Layer 1`），不改动原材质，支持光照/点光源/星闪/踩雪脚印与屋顶自动防雪，随时可一键移除；
     - **转为积雪 PBR（替换 Shader）**：适合 `Standard` / 普通 PBR 材质，自动迁移为 `VRCSnow/Surface/LitSnowSurface`，零额外 DrawCall；
     - **Unity 原生 Terrain 一键开启积雪**：打开「快速接入」页自动识别场景未配置地形（或选中地形 / Hierarchy 右键 `VRCSnow -> 一键开启地形积雪` / Terrain 组件右上角 `⋮` 菜单），一键绑定 `M_VRCSnow_SnowTerrain.mat` 并关闭 `Draw Instanced`，**已刷好的草地/泥土/石子等全部地形贴图 100% 原样保留**，附带「选中材质调参」与「恢复默认」。
3. **精准设置哪里积雪、哪里不积雪（四层工具开箱即用）**：
   - **整间房屋 / 走廊 / 凉亭不积雪 → 防雪空气墙（不限数量）**：普通实心屋顶自带自动防漏雪；半开放门廊或需要划定大面积无雪干区时，选中房间或地面点击 **「添加方形防雪空气墙 / 添加圆柱防雪区」**（自动按选中包围盒尺寸包裹生成），零阴影无碰撞体，进入 VRChat 后 100% 隐形，Scene 视图可开关青蓝半透预览并实时拖拽调整。
   - **透明玻璃屋顶 / 天窗 / 单面弧顶不漏雪 → 一键 1:1 封顶**：透明玻璃默认不写入深度图会导致室内下雪；控制面板「快速接入」与「体检与导出」会自动检出未封顶的透明屋顶，点 **「一键封顶」**（或选中屋顶网格点「贴合选中屋顶网格防漏雪」/ Hierarchy 右键 `VRCSnow -> 透明屋顶防漏雪封顶`）即可 1:1 同形封顶，完全透光、零阴影。
   - **单件室外物体不想积雪，或室内装饰想强制积雪 → 单物体积雪开关**：选中任意物体点击 **「设为禁止积雪」**（自动移除叠加层或克隆隔离材质把覆盖率置 0，不误伤共用材质的其他物体）、**「允许积雪（随屋顶）」** 或 **「强制积雪（无视屋顶）」**。
   - **篝火 / 壁炉 / 温泉露天融出一个软边无雪圈 → 3D 融雪排除盒（最多 4 个）**：选中篝火/壁炉后点 **「新建 3D 融雪排除盒并自动绑定主控」**，调整 `Box Size` 与 `Edge Falloff` 即可控制柔和羽化融雪范围。
4. **其他进阶模块 & v1.2.0 光雾/调参新特性**：
   - **实时点光/聚光灯 3D 雪雾光晕 & 零依赖 VRC Light Volumes (VRCLV v2/v3)**：世界里的普通 Unity `Point Light`（路灯/篝火/灯笼）与 `Spot Light`（车灯/探照灯/窗光）无需额外配置，直接自动在 3D 体积雪雾与 6 层远景雪幕中生成解析球形雪晕与聚光灯丁达尔锥光；若世界安装了 **VRC Light Volumes (v2/v3)**，近景雪花、远景雪幕、3D 雪雾与英雄雪花将自动零依赖读取局部烘焙灯光色温与动态灯光（未安装时 0 报错平滑回退 Unity Light Probes）。
   - **首屏直调暗部飘雪克制 & Blender/Houdini 风格软滑块**：在「天气与画面」页首屏即可直接调节 **暗部飘雪克制（`_ShadowVisibility`）**（压低夜景无灯暗角里的飘雪惨白感，被路灯/VRCLV 照到瞬间亮起）、路灯光晕、VRCLV 局部染色与贴地吹雪；所有创意滑块支持**正常拖滑块微调 + 右侧数字框手输超大值**（超软上限时暖金色高亮提示，绝不弹回）。
   - **全局覆盖/厚度 & 1 米特厚物理深雪**：在「天气与画面」页一键切换「薄霜轻覆 / 斑驳石板 / 100% 铺满 / 1 米特厚深雪」以及「趟雪埋腿开深沟 / 踩在厚雪顶上」双行走模式。
   - **屋檐冰凌拉线**：切到「屋檐冰凌拉线」页，在 Scene 视口点选直线/弧线/多点闭合屋檐，一键合批生成 1 Draw Call 有机冰凌帘（每根冰凌按各自挂点原地融缩）。
   - **高清结冰玻璃窗 & 地面冰洼 & 屋顶落雪粉**：分别对应 `M_VRCSnow_FrostedWindow.mat`、`M_VRCSnow_GroundIce.mat` 与 `Prefabs/VRCSnowRoofSnowShed.prefab`。

---

## 二、开源协议与第三方素材说明

- 原创代码、Shader、Udon 脚本与 Houdini 烘焙资产采用 **MIT License**。
- `Presets/PolyHavenCC0/Textures/` 内 5 套建筑基础贴图来自 **Poly Haven (CC0 1.0 Universal)**，详见同目录 `ATTRIBUTION_POLYHAVEN_CC0.md`。
