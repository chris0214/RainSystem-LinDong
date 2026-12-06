# VRCSnowSystem Houdini 22 离线烘焙脚本说明

> **重要提醒**：请始终在命令行用独立的 `hython.exe`（例如 `M:\HoudiniEngine\bin\hython.exe`）运行以下脚本，**切勿在已打开工程的 Houdini GUI Python Shell 中运行**（脚本内置 `hou.isUIAvailable()` 守卫，检测到 GUI 时会自动安全退出以防清空当前场景）。

## 发行资产脚本归属与重烘顺序

如果只需要重烘某一项资产，请按对应脚本与参数运行；如果要从零完整重建全部离线纹理与网格，请严格按 **`1 → 2 → 3 → 4`** 顺序运行（防止旧版脚本覆盖新版资产）：

| 顺序 | 脚本文件 | 负责的发行产出 | 常用命令示例 |
| :---: | :--- | :--- | :--- |
| **1** | `bake_vrc_snow_houdini.py` | `T_VRCSnow_DriftCloud.png`、`T_VRCSnow_VolumetricFog3D.bytes`（64³ 体积雾 3D 原始字节，Unity 导入后自动构建 `T_VRCSnow_VolumeNoise3D.asset`） | `hython bake_vrc_snow_houdini.py` |
| **2** | `bake_vrc_snow_v2_houdini22.py` | 写实雪花图集 `T_VRCSnow_FlakeAtlas.png` & `T_VRCSnow_BokehAtlas.png`、积雪表面遮罩与法线 `T_VRCSnow_SurfaceMasks.png` & `T_VRCSnow_SurfaceNormal.png`、屋顶雪帽与积雪堆网格（`SM_VRCSnow_RoofSnowCap.obj` / `SnowBank_Long` / `SnowMound_Pile` / `EaveSnowEdge`） | `hython bake_vrc_snow_v2_houdini22.py` |
| **3** | `bake_vrc_snow_v14_physics.py` | 64×64 频谱蓝噪声 `T_VRCSnow_BlueNoise64.png`（必须保持 Uncompressed Point 线性导入） | `hython bake_vrc_snow_v14_physics.py` |
| **4** | `bake_vrc_snow_v15_houdini22.py` | 3 套 VDB 融合屋檐冰凌帘（`SM_VRCSnow_IcicleRow.obj` / `IcicleCurtain_Heavy` / `IcicleCluster_Small`）、`SM_VRCSnow_BlockSnowCap.obj`、`SM_VRCSnow_FrozenPuddle.obj`、地面结冰贴图 `T_VRCSnow_GroundIce_Masks/N.png`、2048px 高清无裂纹窗冰 `T_VRCSnow_WindowIce_Masks/N.png`、细糖粉微法线 `T_VRCSnow_PowderMicroN.png`、Chermain (2020) 星闪字典 `T_VRCSnow_GlintDict.png` | `hython bake_vrc_snow_v15_houdini22.py`<br>局部重烘参数：`--window-ice-only` / `--ground-ice-only` / `--meshes-only` / `--ice-and-icicles` |

> **注意**：`bake_vrc_snow_houdini.py` 会同时生成 v1 早期雪花与 `SurfaceMasks`，因此完整重烘时务必先跑步骤 1，再由步骤 2（`v2`）覆盖为当前发行版的高清写实雪花与地表遮罩。
