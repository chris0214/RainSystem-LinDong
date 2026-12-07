# VRCSnowSystem v1.2.1 问题排查与修复说明（DX12 闪退 / 抓屏报错 / Bakery 光探针闪烁 / 冰凌 UI 报错）

本文档记录 `v1.2.0` 及实际 VRChat 世界工程（含 Bakery、第三方水体/折射玻璃与 `-force-d3d12` 编辑器日志 `Editor (1).log`）中暴露的典型问题、根因，以及 `v1.2.1` 的根治修复与升级步骤。

---

## 一、问题总览

| 问题现象 | 典型触发环境 | 真实根因 | v1.2.1 修复方式 |
| --- | --- | --- | --- |
| `<DX12>` 下触发 `d3d12: failed to Close a command list (80070057)` → `Device removed reason (887a0001)` → `Crash!!! (BufferD3D12::BeginWrite)`，或控制台刷 `RenderTexture.Create failed: colorFormat & depthStencilFormat cannot both be none.` | Unity 2022.3 使用 **`-force-d3d12`（DX12）**，且场景存在位于 `Default (Layer 0)` / `Water (Layer 4)` 的 **`GrabPass` 抓屏材质**（第三方 `Steamwater`/`Mochie`/`lilToon` 折射，或放在默认层的 `FrostedWindow`/`RefractiveIcicle`），或退出 Play Mode 重导 RT / 未绑定 `_UdonLightVolume` 3D 纹理时触发 | 1. 防漏雪相机 `OverheadOcclusionCamera` 渲染目标是纯深度 `RT_VRCSnow_HeightDepth`（`colorFormat = None`），扫到 `GrabPass` 物体会破坏 DX12 命令队列；<br>2. 编辑态未绑定 `_UdonLightVolume` 时 `Texture3D` 描述符为空；<br>3. 退出 Play Mode 后 RT 句柄重建未先失效旧快照 | 1. 新增专用纯深度替换 Shader `Hidden/VRCSnow/OccDepthOnly`，编辑态改用 `RenderWithShader("RenderType")` + `CameraClearFlags.Depth`，彻底跳过所有 `GrabPass`；<br>2. 全链路排除 `Layer 4 (Water)` 与 `Layer 14`；<br>3. 监听 `playModeStateChanged` 退出 Play Mode 自动重建 RT 并挂接 `1×1×1` 黑色 3D 占位贴图；<br>4. 体检面板新增 **「抓屏水体 / 折射窗冰 / DX12 与光探针防护」** 一键隔离 |
| Bakery / 多彩光探针世界里，镜头静止时全屏雪雾出现颜色跳闪或被单个室内房间探针染满室外天空 | 安装了 Bakery / 多彩 Light Probes 且未装 VRC Light Volumes 的世界（尤其 DX12 后端） | `GpuSnowVolume`、`HeroSnowflake`、`ParallaxSnowShells` 读取 `unity_SHAr/g/b` 时缺少 `#pragma multi_compile _ LIGHTPROBE_SH` 守卫，且 `260m` `VolumetricSnowFogVolume` 默认开启了 `LightProbeUsage = BlendProbes` | 1. 三个飘雪 Shader 补齐 `#pragma multi_compile _ LIGHTPROBE_SH` 并用 `VRCSnow_SafeUnityProbeOrAmbient()` 严格守卫；<br>2. `VolumetricSnowFog` 改用纯空间 `VRCSnow_SampleSpatialVolumeRadianceOnly` 并将 `VolumetricSnowFogVolume` 恢复 `LightProbeUsage = Off` |
| 点击「沿屋檐生成随机融合冰凌帘（单 Mesh）」后控制台红字：`EndLayoutGroup: BeginLayoutGroup must be called first.` | 在控制面板「屋檐冰凌拉线」页点击生成冰凌帘 | `GenerateEaveIcicles()` 在 `OnGUI` 中调用 `AssetDatabase.CreateAsset` + `SaveAssets` 后未调用 `GUIUtility.ExitGUI()`，导致当帧 IMGUI 布局栈错乱 | 按钮回调末尾补全 `GUIUtility.ExitGUI()`，彻底消除布局红字 |

---

## 二、已有旧场景升级检查清单（从 v1.1.x / v1.2.0 升级至 v1.2.1）

1. 直接覆盖导入 `VRCSnowSystem-v1.2.1-PCVR-Core.unitypackage`（保留已自定义的材质与场景配置）。
2. 打开 **`Tools -> VRCSnow -> 控制面板 -> 体检与导出`**，点击 **「重新扫描」**：
   - 若 **「抓屏水体 / 折射窗冰 / DX12 与光探针防护」** 提示冲突（旧版防漏雪相机未排除 `Water` 层、场景中存在位于可见层的第三方水体/折射玻璃或 `Default` 层结冰窗/冰凌、或旧场景 `VolumetricSnowFogVolume` 仍开启 `Light Probes`），直接点右侧 **「一键隔离与修复」**（支持 `Ctrl+Z` 撤回）。
3. **关于 Unity DX12 编辑器**：`v1.2.1` 已在 Unity `2022.3.22f1` `-force-d3d11` 与 `-force-d3d12` 双后端全量验证通过；但 VRChat PCVR 客户端实际运行在 **Direct3D 11**，若工程里其他第三方插件在 DX12 下仍偶发驱动超时，建议在 Unity Hub 启动参数中去掉 `-force-d3d12`。
