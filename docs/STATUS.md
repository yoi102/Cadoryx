# 当前状态

> **2026-11-20 起停止全部未完成功能**（用户：“把没做完的功能全部不做了”）。本文中“继续/待验/后续扩展/另立契约/研究”的项目都已不做，不再是待办；清单与边界见 [A–F 第二版第 3a 节](AF_ACCEPTANCE_V2.md#3a-2026-11-20-停止全部未完成功能)。

## 2027-01 当前现状摘要

- **运行时与架构**：.NET 11 SDK（`11.0.101`+）、`OCCT.Wrapper 8.0.1-preview.29`（MIT，直接从 `nuget.org` 还原，双 TFM `net6.0;netstandard2.0` + `occt/native/` 原生子目录布局），WPF（`Cadoryx.wpf`）与 NativeAOT Avalonia（`Cadoryx.Avalonia`）双前端共 29 个解决方案项目。详见 [Avalonia 界面](AVALONIA_PORT.md)、[整体架构](ARCHITECTURE.md) 与 [交付与打包](DELIVERY.md)。
- **2027-01-02 升级 `OCCT.Wrapper` 至 `nuget.org` 上的 `8.0.1-preview.29`**（运行 `wrapper-preview29-20270102`，p114，D198，MIT，ABI `5761D64A…`，OCCT 8.0.1）：
  - 全部 6 个 `OCCT.Wrapper.*` 包直接从 `https://api.nuget.org/v3/index.json` 还原（`.nupkg.metadata` 逐一确认来源 `nuget.org`，无本地 feed），在 `net11.0` 下命中 `net6.0` 资产组且无新增外部 NuGet 依赖；更新 `Directory.Build.props`、`build/SwigBindings.props`、`Cadoryx.wpf/runtime-baseline.json`、52 份 `packages.lock.json`、两份第三方许可清单及 `OcctLocalHistory.cs` 注释，无需改动产品业务代码。
  - 实跑验证（`wrapper-preview29-20270102`）：强制锁定 `--no-cache` 还原 29/29、Debug/Release `-warnaserror` 0 警告 0 错误（各构建及 NativeAOT 发布目录均核实根目录 0 原生 DLL、`occt/native/` 77 原生 DLL）、WPF 与 Avalonia 许可清单 `-Check` 通过、Avalonia+Mcp NativeAOT 发布 0 警告、44/44 活跃 `tools/` 锁定 Release `-warnaserror` 编译通过、单元 1684/1684、UI 612/612、Avalonia 259 通过 / 13 按环境条件跳过（含发布版 NativeAOT 自检）、窗口 263 通过 / 2 跳过、`OcctCapabilityProbe` 55/55（51 个加载原生模块全部经 `occt/native/` 与清单 SHA-256 校验）、`OwnerRegistryRaceProbe`（常规堆 1×5s）`labels`/`topology`/`lists` 三项通过、集成核心 3 批（`rest` 653/7、`agents` 594、`drawings-history-exchange-assemblies` 1000/3）全部通过。
  - 产物清理：消费者空闲后通过 `Manage-ArtifactRuns.ps1`（Plan → Verify → Apply，`-KeepNewest 4`）清理旧 build 目录 `wrapper-p105-20261225/build`（16,981 文件，18,458,408,827 逻辑字节；重放需重新恢复并编译，证据保留）。
  - 未执行：集成 `features`/`surfaces`/`sketches` 三批、MSI 构建与安装/卸载、干净机器验证、真实桌面手工操作、`cdb` 调试堆竞态探针及 11 个历史候选工具项目编译。
- **2027-01-01 安全补齐、MSI 脚本修复与全量验收**（运行 `full-verify-20270101`）：
  - LM Studio 局域网 DNS 重绑定防护：`LmStudioChatClient.CreateHttpClient` 使用 `SocketsHttpHandler.ConnectCallback` 在建立明文 HTTP 连接前重解析主机并拦截解析到公网 IP 的连接（保留本地化 `CadMessage` 经 `SendGuardedAsync` 解包），接入 `Cadoryx.wpf/App.xaml.cs` 与 `Cadoryx.Avalonia/Services/AppComposition.cs`，补充单元测试 `LmStudioConnectCallbackBlocksDnsRebindingToPublicIpAndAllowsLocalLoopback`。
  - MSI 构建与实装验收脚本修复：修正 `scripts/build-installer.ps1` 中 Avalonia 载荷校验误查 `licenses/THIRD-PARTY-NOTICES.Avalonia.md`（实际发布路径为 `licenses/THIRD-PARTY-NOTICES.md`，同步校验其 Avalonia 声明标题并改用 `--no-restore` 避免改写 21 份锁文件）；修正 `scripts/verify-installer.ps1` 默认冒烟超时偏紧问题（180 秒提高至可配置的 `-SmokeTimeoutSeconds 420`），内置 `CADORYX_USER_DATA` 隔离以免改写本机设置，并显式校验 Avalonia `self-check.json` 的 `Passed=true`。
  - 实跑验证（`full-verify-20270101`，全部首次通过、零失败）：Debug 与 Release `Cadoryx.slnx` `-warnaserror` 均 0 警告 0 错误；单元 1684/1684、UI 612/612、Avalonia 259/259（+13 条经 Skia 包装的显式子测试，含本次 MSI 发布载荷的 NativeAOT 自检 32/32 步通过）、窗口 263 通过 / 2 按需跳过；全部 6 批集成测试（含改完打包脚本后重跑 `RuntimeBaselineTests`）共 7785 通过 / 10 跳过（外部工具或按需）/ 0 失败；WPF（30 包）与 Avalonia（36 包）第三方声明 `-Check` 通过；44/44 活跃 `tools/` Release `--locked-mode` `-warnaserror` 构建通过；`OcctCapabilityProbe` 55/55 通过、`OwnerRegistryRaceProbe`（常规堆 1×5s）`labels`/`topology`/`lists` 3/3 通过；WPF MSI（678 文件）与 Avalonia MSI（177 文件）完成打包、`verify-installer-payload.ps1` 管理解包全量哈希校验，以及经用户确认后的本机 `verify-installer.ps1` 实装 → 桌面 `--smoke` / `--self-check`（31/31 步）→ 干净卸载验收（卸载注册表项与开始菜单快捷方式清零，`%LOCALAPPDATA%\Cadoryx` 保留）。
  - 产物清理：消费者空闲后通过 `Manage-ArtifactRuns.ps1`（Plan → Verify → Apply，`-KeepNewest 4`）清理旧 build 目录 `viewer-reference-20261204/build`（1,569 文件，954,087,889 逻辑字节；重放需重新恢复并编译，证据保留）。
  - 未执行：全新干净机器上的 MSI 安装验收、真实活动桌面手工操作复查、`cdb` 调试堆竞态探针及 11 个历史候选工具项目编译。
- **2027-01-01 补齐 2026-12 遗留项并简化操作流程与界面**（运行 `finish-simplify-20270101`）：
  - 3D 爆炸视图轨迹线（WPF 与 Avalonia 双端）：新增 `OcctViewport.ExplodeTrails.cs`（`SetExplodeTrails`、`ExplodeTrailCount`），在 `ExplodeFactor > 0` 且非编辑预览态时绘制琥珀色虚线爆炸轨迹（不可拾取、上限 2000 条、关闭时随视口释放），同步接入两套 `ViewportPane`。
  - 工程图过期标签本地化与特征阵列 `=参数` 链接：新增 `DrawingCaptions.StaleTag`，按图纸标题栏语言输出 `[STALE]` / `[过期]` / `[期限切れ]` 并覆盖全部 6 个工程图排版布局器；在 `DocumentParameters.cs`、`RepetitionEditorViewModel` 及两套 `RepetitionEditorWindow` 中补全 `FeaturePatternRecipe` 的参数驱动（`Count`、`Spacing`、`Angle`、`SecondCount`、`SecondSpacing`、`FillSpacing`、`FillMargin`、`FillAngle`、`FillSize`），参数改动重算时保留跳过副本身份。
  - 单平面偏移基准与点选网格捕捉：`DatumToolViewModel` 在点选或添加单个基准面/已有基准平面/模型平面时直接提供“平行于平面偏移”（`DatumKindOffsetPlane`，支持偏移距离、翻转方向与参数驱动，零文件格式变更）；`PickedFrames.Clicked` 按文档 `SnapToGrid` / `GridSpacingMm` 对齐孔、标准件（斜平面内局部网格捕捉，保持贴合且不改动孔配合坐标）、钣金成形与“拉伸至点”的点选坐标。
  - 圆角/倒角与面特征编辑器主视图直接点选：`ContourLocalEditorViewModel` 与 `FaceFeatureEditorViewModel` 打开时自动切换至选边/选面级别、关闭时恢复原级别，预览态屏蔽误触发预选，新增“在主视图点选”（`PickInMainView`）连续拾取边/面并自动携带倒角邻接支撑面，同步接入双端 `ViewportPane` 与窗口按钮。
  - 工程图缩放、文档设置与表单编辑器瘦身：新增 `DrawingZoomScale` 对数缩放映射（40%–200% 占充足滑块行程）并把缩放百分比改为可点击一键复位 100% 的扁平按钮；`DocumentSettingsWindow` 从 940×620 四页侧栏合并为 560×640（`MinWidth=480`）单页分组滚动对话框（单位、网格与工作平面、原点、视口背景）；收窄 `HoleEditorWindow`、`RepetitionEditorWindow`、`AssemblyRepetitionEditorWindow`、`ExtrusionEditorWindow` 默认与最小宽度（560–620 px、`MinWidth=480`）并将过长按钮/选项行改为可折行 `WrapPanel` 及自动换行标签（英/中/日三语全覆盖）。
  - 实跑验证（`finish-simplify-20270101`）：Debug 与 Release `Cadoryx.slnx` `-warnaserror` 均 0 警告 0 错误，`Cadoryx.Avalonia` + `Cadoryx.Mcp` NativeAOT 发布 0 警告（还原内部发布临时改动的 4 份锁文件）；单元 1683/1683、UI 612/612、Avalonia 259/259（+13 条显式子测试经 Skia 包装执行，含 NativeAOT 发布版自检、`ButtonClassParityTests`、`EditorReachTests`、`DocumentDialogsTests`、`DrawingWindowTests`）、窗口 263 通过 / 2 按需跳过（含 `EditorReachWindowTests`、`EditorKeysWindowTests`、`ExplodeTrailsRenderInTheViewportAndClearWhenCollapsed`）、受影响集成批 1775 通过 / 1 按需跳过（工程图+装配 522、基准+参数 479、特征 774/1）。
  - 产物清理：消费者空闲后通过 `Manage-ArtifactRuns.ps1`（Plan → Verify → Apply，`-KeepNewest 4`）清理旧 build 目录 `recovery-discard-20261203/build`（279 文件，296,202,885 逻辑字节；重放需重新恢复并编译，证据保留）。
  - 未执行：其余集成批（`sketches`/`surfaces`/`agents`/`history`/`exchange`）、`OcctCapabilityProbe`/`OwnerRegistryRaceProbe`（未改 `OCCT.Wrapper`）、MSI 构建与安装/卸载、干净机器验证及真实活动桌面手工操作。
- **2026-12-31 升级 `OCCT.Wrapper` 至 `nuget.org` 上的 `8.0.1-preview.28`**（运行 `wrapper-preview28-20261231`，p113，MIT，ABI `E40526D59B8B…`，OCCT 8.0.1）：
  - 全部 6 个 `OCCT.Wrapper.*` 包直接从 `https://api.nuget.org/v3/index.json` 还原（`.nupkg.metadata` 逐一确认来源 `nuget.org`，无本地 feed），在 `net11.0` 下命中 `net6.0` 资产组且无新增外部 NuGet 依赖；更新 `Directory.Build.props`、`build/SwigBindings.props`、`Cadoryx.wpf/runtime-baseline.json`、52 份 `packages.lock.json`、两份第三方许可清单及 `OcctLocalHistory.cs` 注释。
  - 适配 `8.0.1-preview.28`（D197）统一原生子目录 `occt/native/` 与双 TFM 清单格式：更新 `tools/ProbePayload.cs`，按当前运行时框架筛选 `managed` 清单条目、校验每个已加载原生模块位于清单声明的 `runtime_path`（`occt/native/<dll>`）并核对 SHA-256，同时 `SameAs` 按相对路径比对；`Cadoryx.Avalonia` 的 `CadoryxDropManagedOcctManifestFiles` 正确剔除两条 `managed` 条目并保留 `occt/native/` 原生条目。各构建及 NativeAOT 发布目录均核实根目录 0 个原生 DLL、`occt/native/` 含 77 个原生 DLL。
  - 实跑验证（`wrapper-preview28-20261231`）：强制锁定 `--no-cache` 还原 29/29、Debug/Release `-warnaserror` 0 警告 0 错误、WPF 与 Avalonia 许可清单 `-Check` 通过、Avalonia+Mcp NativeAOT 发布 0 警告、44/44 活跃 `tools/` 锁定 Release `-warnaserror` 编译通过、单元 1676/1676、UI 612/612、Avalonia 259 通过 / 13 按条件跳过（含发布版 NativeAOT 自检）、窗口 262 通过 / 2 跳过、`OcctCapabilityProbe` 55/55（51 个加载原生模块全部经 `occt/native/` 与清单 SHA-256 校验）、`OwnerRegistryRaceProbe`（常规堆 1×5s）`labels`/`topology`/`lists` 三项通过、集成核心 3 批（`rest` 652/7、`agents` 594、`drawings-history-exchange-assemblies` 999/3）全部通过。
  - 产物清理：消费者空闲后通过 `Manage-ArtifactRuns.ps1`（Plan → Verify → Apply，`-KeepNewest 4`）清理旧 build 目录 `wrapper-p97-followup-20261215/build`（3,771 文件，1,820,765,323 逻辑字节；重放需重新恢复并编译，证据保留）。
  - 未执行：集成 `features`/`surfaces`/`sketches` 三批、MSI 构建与安装/卸载、干净机器验证、真实桌面手工操作、`cdb` 调试堆竞态探针及 11 个历史候选工具项目编译。
- **2026-12-25 / 2026-12-27 升级 `OCCT.Wrapper` 至 `8.0.1-preview.25` 并切换至 `nuget.org`**（提交 `9d3bf2ea`、`d92d8677`；运行 `wrapper-p105-20261225`、`wrapper-nuget-20261227`）：
  - `9d3bf2ea` 先从 `8.0.1-preview.18`（p97）升至 `8.0.1-preview.24`（p105，ABI `58AB8324…`），无需改功能源码；全量验证一次通过（Debug/Release `-warnaserror` 0/0、Avalonia NativeAOT 0 警告、44/44 活跃 `tools/` 锁定编译通过、单元 1676、UI 612、Avalonia 259 含发布版自检、窗口 262 通过 / 2 跳过、集成 6 批 7780 通过 / 10 跳过 / 0 失败、`OcctCapabilityProbe` 55/55、`OwnerRegistryRaceProbe` 三项工作负载通过）。
  - `d92d8677` 进一步升至 `8.0.1-preview.25`（p106，MIT 许可，ABI `7FE8A915…`）并移除 [NuGet.Config](../NuGet.Config) 中的本地 feed，全部包统一从 `https://api.nuget.org/v3/index.json` 还原；同步放宽 `scripts/ci.ps1`、`scripts/build-tools.ps1` 的本地 feed 校验、更新 52 个锁文件与两份第三方许可清单（含 MIT 许可与更新后的 OCCT 第三方原生依赖表），并修正 Unit 与 Avalonia 的 `ThirdPartyNoticesTests`（在首个 `## ` 前停止解析顶层包表格）。
  - 实跑验证（`wrapper-nuget-20261227`，清空本地 `8.0.1-preview.25` 缓存后从 `nuget.org` 强制锁定 `--no-cache` 还原，`.nupkg.metadata` 均确认来源 `nuget.org`）：Debug/Release `-warnaserror` 0/0、两份许可清单 `-Check` 通过、Avalonia+Mcp NativeAOT 发布 0 警告、44/44 活跃 `tools/` 锁定编译通过、单元 1676、UI 612、Avalonia 259（含发布版自检）、`OcctCapabilityProbe` 55/55、`OwnerRegistryRaceProbe`（常规堆 1×5s）三项通过、集成核心 3 批（`rest` 652/7、`agents` 594、`drawings-history-exchange-assemblies` 999/3）通过。中止的本地源 run `wrapper-p106-20261227`（规范 `contentHash` 与 `nuget.org` 逐字节一致，已登记 Failed）上另跑过窗口套件重跑 262 通过 / 2 跳过。
  - 产物清理：消费者空闲后通过 `Manage-ArtifactRuns.ps1`（Plan → Verify → Apply，`-KeepNewest 4`）清理旧 build 目录 `wrapper-p97-20261211/build`（47,192 文件，38,766,646,954 逻辑字节；重放需重新恢复并编译，证据保留）。
  - 未执行：`wrapper-nuget-20261227` 未重跑窗口套件与集成 `features`/`surfaces`/`sketches` 三批；未执行 MSI 构建与安装/卸载、干净机器验证、真实桌面手工操作、`cdb` 调试堆竞态探针及 11 个历史候选工具项目编译。
- **2026-12-11 全面质量审计与修复（已按检查点提交）**：
  - 核心/内核/IO/原生：修复多处原生句柄泄漏、`NativeBrep` 安全合并、ZIP 路径穿越与解压体积守卫、跨线程并发与原子写入。
  - AI/MCP/Codex/CLI 安全：收敛 MCP/HTTP 本地鉴权与请求大小上限、统一安全进程导入 `IsolatedExchangeImporter`、修复 Codex 传输重连竞态与协议边界。
  - ViewModels/WPF/Avalonia 生命周期与 i18n：修复异步提交竞态、面板工具互斥、键盘集中分发、定时器/窗口句柄释放及多语言文案漏翻。
  - 分层与双前端去重：移除 `MessagePipe` 与空项目 `Cadoryx.wpf.Controls`，解除 `Cadoryx.ViewModels` 对 `Dwg`/`Codex`/`LmStudio` 的编译耦合，统一 `NativeViewportWindow`、`RecoveryHost`、`SideLabelFormatter`、`RepeatableCommands`、`DrawingWindowChoices`，以平衡 JSON 分词器替换 Avalonia 清单正则，并对 WPF 开发期冒烟实施 `CadoryxIncludeDevDiagnostics` 门控。
  - 构建治理/测试/脚本/打包：全仓启用 `TreatWarningsAsErrors=true` 与统一版本号及 `.editorconfig`；修复静默绿跳测试、区域设置泄漏、隐藏桌面 JobObject 清理；补全 13 个脚本的 Windows PowerShell 5.1 兼容与联接守卫；新增 `installer/Cadoryx.Avalonia.wxs` 及递归签名校验；修复 `ArtifactRetention` 自测与 44/44 活跃 `tools/` 工程锁定构建。
- **2026-12-11/12 对标竞品 CAD 操作流程与人体工学升级（Checkpoints A–F，`6e2b9902`..`d3c2865b`）**：
  - 壳层/AI/导出（`6e2b9902`）：Avalonia 文本框安全快捷键、3D 视口拖放、AI 会话持久化/回滚/视口截屏、功能区曲面入口、PMI 导出开关、STL 导入设置与工程交付图纸打包。
  - 工程图（`5c39dd0f`）：光标滚轮缩放、中键平移、右键菜单、2D 图纸直接拓扑拾取、符号/表格拖拽、ISO 实心箭头、可选延迟 HLR 投影（`DeferDrawingUpdates`）与展开尺寸过期守卫。
  - 实体/草图（`1913e853`、`7a2ae8d1`）：`✓`/`✕` 芯片（违背 2026-12-05 的决定，已于 2026-12-14 移除）、多边统一圆角/倒角、多点孔特征、双向/反向拉伸手柄、编辑器 `=expr` 参数持久化；草图 3D 投影底图与一键投影、几何约束胶囊、窗选/交叉框选、平行/定向智能尺寸、强力裁剪轨迹、捕捉推断与快捷键。
  - 装配/钣金/CAM/FEA/拓扑与回滚（`99952c93`、`d3c2865b`）：`SelectOther` 遮挡拾取、面/边直接建模菜单、插装预览 ±90° 旋转与原子首件固定、保存分步爆炸视图（爆炸线只有端点计算 `ExplodeTrails`，2026-12-15 核对时两个界面都没有把线画出来）、BOM 含隐藏与 CSV、配置压缩特征与槽位、配合导入机构运动副、非破坏式钣金 3D 展平切换、CAM 3D 拾取/刀路回放与 GRBL/Fanuc/Haas/LinuxCNC 后处理、FEA 安全系数/节点探针/3D 图示、`ITopologyRematcher` 无歧义拓扑重匹配与一键修复、回滚状态下编辑草图与全部编辑器窗口特征、串联中段插入及 6 个编辑器 `MinWidth = 640` 收敛。
- **2026-12-14 功能审计的 8 条严重问题修复**（审计报告 `.local/evidence/full-audit-20261213/findings.md`，运行 `severe-fixes-20261214`）：
  - CAM：Fanuc/Haas 的坐标、圆心、进给及固定循环字一律带小数点（`Z5.0`，否则按系统参数 3401#0 可能读作 0.005 mm），主轴转速写整数；GRBL 多刀程序在换刀处抬刀、停主轴、写换刀注释并 `M0` 暂停。
  - 拓扑自动重匹配：只有恰好一个候选通过类型/方向/半径（2 倍以内）/邻接平面法向/包围盒坐标 0.15 内全部条件，且反向也唯一、所在平面/圆柱/直线/圆上的实体数不比原来多时才重绑；同排相似孔、删除旁边有同类面、非对称分割均如实冻结，不再取“最近”的那个。语义（Origin）绑定的历史圆角/倒角不做几何猜测，如实冻结，不再抛空引用。
  - 镜像阵列：孔阵列与特征阵列的镜像副本同时翻转 `AdditionalPositions` 的 U 坐标与槽孔方向（`HoleRecipe.WithLocalUReversed`）。
  - `LocalPathGuard`：Windows 上只接受盘符根路径，`\??\UNC\…`、`\Device\…`、以分隔符开头的路径及 DOS 设备名（`NUL`、`COM1.step` 等）一律拒绝。
  - HTTP MCP：`initialize` 签发 `Mcp-Session-Id`，同一会话在任意连接上的请求由同一服务器处理，另一连接发来的 `notifications/cancelled` 能取消正在运行的调用；无会话请求共用主机级服务器；未知会话 404，DELETE 结束会话。
  - 编辑器窗口的 `✓`/`✕` 快捷芯片按 2026-12-05 的决定再次移除（WPF 与 Avalonia），窗口与 Avalonia 测试断言其不存在。
  - 实跑验证（`severe-fixes-20261214`）：五个测试项目 Debug 与 `Cadoryx.slnx` Release `-warnaserror` 均 0 警告 0 错误，Cadoryx.Avalonia NativeAOT 发布成功；单元 1561、UI 572、Avalonia 214（含发布版应用测试）全部通过，窗口 205 通过 / 2 项按需跳过，集成测试分六批 7743 通过 / 10 跳过（外部工具或按需）/ 0 失败，均为首次运行通过。新增测试未在旧代码上反向验证会失败。
- **2026-12-14 功能审计其余问题修复**（同一审计报告的中等、多语言与轻微问题，运行 `remaining-fixes-20261214`，五个工作树分支合并）：
  - 工程图：长度尺寸线沿测量方向画（PDF/DXF/DWG 同步，DXF 写旋转型尺寸）；右键删除光标下的对象；交付前先刷新过期投影，仍过期的图纸跳过并提示，其余照常输出；关闭工程图窗口时结束“延迟 3D 更新”并补投影；孔表/折弯表命中范围与绘制一致，滚轮缩放锚点扣除边距；过期原因以与语言无关的代码存盘（旧文件的英文仍可读）。
  - 历史与编辑器：回滚状态下可直接编辑游标以上的特征；回滚条右键“串联插入”、过期特征右键“修复过期引用”；串行中段插入时轮廓/面特征/FiniteSurface 拉伸按设置重匹配或冻结，不再抛异常；统一圆角/倒角、阵列（源孔/源拉伸/二维网格）保留 `=参数` 链接；孔编辑器“添加位置”改为点选、换面时附加孔位随之换算、孔位以 mm 显示；对称拉伸手柄跟随光标。
  - 装配与分析：零部件“抑制”真正排除出模型、质量、干涉、BOM、导出与机构；配置区分“未捕获”与“空列表”，新增配置只记录真正抑制的项（2026-12-14 之前存下的空列表按“未捕获”读）；安全系数云图低值为红；配合导入关节按配合图从固定件广度优先定父子；钣金 3D 展平后可点选折回；新增分步爆炸视图编辑窗口（检查选项卡）；“选择其他”改为切换；求解后可在云图上点选面；BOM CSV 与交付格式一致并防公式注入。
  - AI 与文件：“撤销上一轮 AI”只撤销该轮自己的步骤且须在栈顶，遵守编辑器门控；中途切换文档不再保存半截工具调用；LM Studio 允许局域网/本机 http，公网 http 以本地化消息拒绝；自定义属性测量失败不再毒化后续命令；最近文件、拖放、命令行与 PDM 打开 STL 也询问单位；关闭时先问是否保存，取消后进行中的输入保留；原子写入改名前落盘；非 ASCII 用户名的交换暂存改用仅当前用户可访问的目录。
  - CAM 与草图：G83 路径与控制器一致（回 R 后下到上次深度上方 0.5 mm），程序号按设置可改，Fanuc 换刀前 `G91 G28 Z0.`、Haas `G53 G0 Z0.`，后处理随设置保存；草图偏移尺寸可放置，底图随平面重载且失败有提示，强力修剪 4 px 阈值，投影防重入。
  - 脚本与构建：`process-compat.ps1` 在 PowerShell 5.1 下也执行兜底 `Kill()`，`Set-CadProcessEnvironment -Value $null` 删除变量，NU1901–NU1904 保持为警告，恢复 `Test-ArtifactRetention.ps1` 的手动锁断言（自测 52 项通过）。
  - 多语言：STL 导入、导出、交付、CAM、工程图、装配/配置、钣金、BOM、FEA、AI 面板、圆角/孔/草图编辑器及部分撤销名称的英文文字进入三语资源；`AiCaptureViewport`、`AiUndoLastTurn`、`StaticStudySafetyFactor` 补齐，`InsertComponentPick` 文本更新。
  - 仓库卫生：删除 `.claude/worktrees` 下 15 个已合并的旧工作树、一个空目录及 `Cadoryx.wpf.Controls` 残留（分支保留）。
  - 未做：图纸页面上的 “[STALE]” 标签仍为英文；局域网名称的 DNS 重绑定未防；约 45 个其他命令的撤销名称仍为英文（2026-12-16 已改，见下面“另外三个问题”一条）；钣金/基准/装配工具在回滚状态下仍拒绝；特征阵列模式不支持参数链接。
  - 实跑验证（`remaining-fixes-20261214`）：2026-12-14 五个测试项目 Debug 与 `Cadoryx.slnx` Release `-warnaserror` 均 0 警告 0 错误，Cadoryx.Avalonia NativeAOT 发布成功。当天首轮没有全过：单元 1633、UI 607 通过；Avalonia 216 项中 215 通过，`AStaticStudyIsDefinedWithThePictureSolvedAndSaved` 两次都失败；窗口 208 项中 175 通过 / 31 失败 / 2 跳过；集成测试当天没有跑。2026-12-15 在同一批构建上重跑（产品代码未动，只改了那条静力分析测试并重新编译 Avalonia 测试项目：无界面平台把每个字符都量得很宽，760 px 宽的窗口里状态文字一字一行，把图挤到 0 高，测试改为把窗口设到 1180 px 并断言图的高度；用程序自带字体量，该行在 760/960/1180 px、三种语言下都是 40 px 高）：单元 1633、UI 607、Avalonia 216（含发布版应用测试）全部通过，窗口 206 通过 / 2 项按需跳过，集成测试分六批 7769 通过 / 10 跳过（外部工具或按需）/ 0 失败，均为首次运行通过。12-14 失败的 31 条窗口测试单独重跑 31/31 通过，当时失败的原因没有查明（2026-12-16 找到：测试线程里留着按下的 Alt，见下面“另外三个问题”一条）。
- **2026-12-15/16 操作、功能与界面复查**（运行 `ui-review-20261215`；只是查看用的探针，不是产品代码验收，本轮没有改产品代码）：WPF 在隐藏桌面上逐个打开功能区命令并截图；Avalonia 用 Skia 画出每个窗口与对话框（英/中/日、亮/暗）；2026-12-16 经用户同意，在真实桌面上用发布版 Avalonia 程序（临时用户数据目录）动手做了一遍：长方体、移动、撤销/重做、面上草图、拉伸、圆角、孔、阵列、工程图三视图、保存、换主题。查到的主要问题（前三条，以及第四条里的滚动条和状态栏两项，已于 2026-12-16 修复，见下面两条；其余未修）：
  - Avalonia：新建圆角的编辑器一关（保留或取消都一样）就自动打开“全圆角”编辑器。窗口设置 `DataContext` 时下拉框把 `FilletType` 短暂写成 null，`OnFilletTypeChanged` 把 `Edges`、`Faces` 以外的值一律当成全圆角请求，`OpenContourAsync` 在编辑器关闭后照办。真实桌面复现 3 次，无界面探针也复现并取得调用栈；当时的测试没有一条检查编辑器关闭后是否又开了别的窗口。WPF 已核实没有这个问题。
  - Avalonia：打开了文档时，主窗口内的对话框（未保存提示、应用程序设置）被 3D 视图那一块盖住，用户只看到变暗、点不动的窗口。`SuspendAll` 只隐藏原生 3D 子窗口，Avalonia 承载它的容器窗口（`AvaloniaDumbWindow`）仍然可见，停在最后一帧画面上并盖住对话框；没有 3D 视图的开始页上同一个对话框正常。全新启动后同样复现。
  - 工程图命令的名称在中文界面的命令记录里是英文（即上面“未做”里的约 45 个撤销名称），实测时工程图的每一步都是英文。
  - 其余问题（滚动条遮住下拉箭头和微调按钮、状态栏提示被截断或工具结束后不清除、点选得到的数字不取整、编辑器遮住约四成 3D 视图、圆角的边只能在编辑器自己的小视图里点选、基准面工具点选单个平面时没有按距离偏移的做法、工程图缩放滑块过于灵敏等）见当次会话报告；证据在 `.local/evidence/ui-review-20261215` 与 `.local/evidence/desktop-pass-20261216`。
- **2026-12-16 修复上述复查的前两个 Avalonia 缺陷，以及同一根因的其他后果**（运行 `avalonia-dialog-fillet-20261216`）：
  - 圆角：`OnFilletTypeChanged` 只把 `Faces`、`FullRound` 当成打开面编辑器的请求，别的值（包括列表写来的 null）都不算。新建圆角保留或取消后，圆角命令随窗口结束，不再打开别的编辑器。
  - 对话框：主窗口的对话框打开时，承载 3D 视图的控件和原生子窗口一起隐藏，Avalonia 才会藏起它的容器窗口；关闭后视图回到原处。
  - 根因与排查：Avalonia 的列表每次拿到条目都先清空自己的值，双向绑定把这个 null 写回视图模型。查出的其他后果：选了拉伸的结果类型或重开属性面板后，拔模角和薄壁归零；切换文档后，原文档丢掉新实体的目标零件、图层和拉伸工具的草图轮廓；再次打开沿拷贝面扫掠的特征时丢掉拷贝的面；“支撑面：无”和“移动面：沿法向”两行一开始显示为空。统一用 `ListValueConverter.Chosen` 挡住（85 处 `SelectedValue`、5 处经 `Document` 的 `SelectedItem`）；值本身就是 null 的两行改为按行绑定。规则见 [Avalonia 界面](AVALONIA_PORT.md)，`ListValueBindingTests` 检查所有视图。
  - WPF 核实：圆角、上述列表和两行 null 值都正常；它的主窗口对话框是独立的弹出窗口，在 3D 视图前面。另外看到、没有改：WPF 打开对话框时 3D 视图隐藏约 50 毫秒后又显示出来，所以对话框旁边的视图仍可见、可点。
  - 反向验证：新测试换回旧代码时按预期失败（圆角、列表、对话框各自的测试；发布版自检的 `input-fillet-window-alone` 在旧代码上报 “Full round fillet” 窗口打开，`input-dialog-over-the-view` 在旧代码上报容器窗口仍在对话框上方；自检的这两次反向验证用的是普通构建，不是 NativeAOT）。WPF 的圆角测试在新旧代码上都通过，说明它本来就没有这个问题。
  - 实跑验证：五个测试项目 Debug 与 `Cadoryx.slnx` Release `-warnaserror` 均 0 警告 0 错误，Cadoryx.Avalonia NativeAOT 发布成功。单元 1633、Avalonia 228（含发布版应用测试，两个新自检步骤都通过）全部通过；窗口 214 通过 / 2 项按需跳过；集成测试六批 7770 通过 / 10 跳过（外部工具或按需）/ 0 失败。其中窗口整套、曲面批和草图批是提交 `ce395dcd` 之后用同一批编译结果补跑的，结果在该运行证据目录的 `rest` 下，不在回执里。界面测试首轮 606 通过 / 1 失败：`CamSketchTextXamlTests` 逐字比对后处理下拉框的绑定文字，加了转换器后期望值要跟着改；改后整套重跑 607 通过，Release 按最终源码重新编译过。
  - 没有做：没有在真实桌面上用新的发布版再手动走一遍。
- **2026-12-16 修复上述复查的另外三个问题**（运行 `review-fixes-20261216`）：
  - 步骤名称（两套界面）：命令记录和撤销列表里的工程图步骤现在跟界面语言。`Cadoryx.Commands` 里写死的英文名称（工程图、外部零件、装配实例阵列、剖面与工程尺寸）全部进了三语资源（72 个键）；添加、编辑、重选、移除用各自的名字，原来有几处是同一个。AI 助手和命令行（`DRAWING`、`MODEL`）做的步骤原来叫 “Drawing create”“Model edit”，现在用它们实际执行的那条命令的名字（`Toolboxes/CadAuthoringCommand.cs`）。插入的齿轮和齿条在记录里也跟语言，零件本身的名字不变（文档按它查找和共用零件）。
  - 滚动条（只有 Avalonia 有这个问题）：滚动条站在内容旁边，不再浮在上面、悬停也不变宽；样子同 WPF（10 px 平直滑块、没有箭头）。列表、模型树、多行文本框和表格同样处理，表格的表头和最后一行也让开滚动条。规则见 [Avalonia 界面](AVALONIA_PORT.md)。
  - 状态栏提示不清除（两套界面）：工具、拾取、框选、漫游、标记等要用户做什么的提示，跟着它们结束：换成仍在等的那一个的提示，没有就是“就绪”；结果和出错信息照旧留着。规则在 `CadDocumentToolPrompt.cs` 和 `MainWindowStatusPrompt.cs`：等待时说的话算提示，工具先结束、再说结果。
  - 状态栏提示被截断（两套界面）：原来提示固定占空余宽度的五分之二，其余给按键提示。现在长提示要多少给多少（`StatusBarShare.cs`），按键提示从最不要紧的开始整条让位。九条过长的英文提示改短（中文六条、日文七条），其中历史回退的提示不再提“串联插入”，它的说明在回滚条右键菜单那一项的提示框里。Avalonia 状态栏的字从 14 改为 12，同 WPF。测试从代码里找出状态栏会说的 179 条文字，按真实字体在 1366 px 宽的窗口里逐条量（英/中/日），都能读到末尾；按原来的分法，同样这些文字有英文 68 条、日文 62 条、中文 45 条读不到末尾（Avalonia 量得）。
  - 反向验证：另编一份旧行为的版本（旧的命令文件、滚动条样式和工具文件；新加的三个状态栏文件改回原来的做法），新测试在那里按预期失败：单元 29 条中 22 条、集成 14 条中 11 条、窗口 7 条中 6 条、Avalonia 18 条中 14 条，另有两条补改后也失败。仍通过的：五条宽度计算在两种规则下本来相同；一条读源文件的测试（它的表达式在旧源码里找出 18 个文件 69 处写死的名称）；配合、草图折弯、转钣金的四条只多了旧代码也成立的断言；装配面板里三条与此无关。
  - 测试自己的弱点（产品没有问题）：首轮的发布版自检有 7 步失败（点空处不清除、右键不出菜单、F 变成漫游等），重跑时两条发布版测试都失败，再单独跑又通过。原因：3D 视图从线程的键盘状态读 Shift、Ctrl、Alt，线程开始时带着用户键盘上正按着的键，而隐藏桌面收不到松键。对照：启动时让 Shift 按着，旧的自检正好失败这 7 步，改后的全部通过；让 Alt 按着，2026-12-14 失败的那 31 条窗口测试用旧的输入全部失败，其中 29 条的提示逐字相同，用改后的输入全部通过。现在自检和窗口测试发消息之前先松开所有键（`SelfCheck.ViewportInput.cs`、`HiddenDesktop.ReleaseKeys`）。另外，机器满载时自检的 `title-bar` 偶尔失败：它固定等 200 毫秒就问标题栏，第一帧还没画完，各处都答“标题栏”（实测窗口一出来就问时如此，207 毫秒后才答对）；改为等到文件菜单能命中再问（`TitleBarCheck.cs`）。
  - 实跑验证：五个测试项目 Debug 与 `Cadoryx.slnx` Release `-warnaserror` 均 0 警告 0 错误，Cadoryx.Avalonia NativeAOT 发布成功。单元 1662、UI 607 全部通过；Avalonia 238 全部通过，两份发布版自检报告（32 步和 31 步）没有失败；窗口 216 通过 / 2 项按需跳过；集成测试六批 7779 通过 / 10 跳过（外部工具或按需）/ 0 失败。首轮的 Avalonia 整套两次都没有全过，就是上一条说的自检弱点；改后重新编译和发布，再整套跑过。单元、UI 和集成测试用的是第一次编译的结果，三次编译之间只有自检的两个文件和三个窗口测试文件不同。
  - 顺带看到、当时没有改（四处都已修，见下一条）：Avalonia 的基准编辑器缩到最小尺寸（640×600）时底部说明压在旋转输入框上；局部建模窗口在默认大小（920×740）下，参照列表和它的两个按钮（检查引用、保存/重选引用）在窗口外面，WPF 的布局结构相同；插入零部件放好一个后的“已放置”一句马上被下一次单击的提示盖掉；Avalonia 的工程图窗口里，选中的选项卡的下划线压着字的下沿（以前就有）。
  - 没有做：没有在真实桌面上用新的发布版手动走一遍。
- **2026-12-16 修复复查时顺带看到的四处**（运行 `layout-fixes-20261216`）：
  - 基准编辑器（两套界面）：问题比上一条写的大。窗口停在 3D 视图旁边时最多占主窗口一半宽，这个平时的宽度（800 到 960 px）下，平面表单的右边缘已经被切掉，轴和点的列表没有宽度；缩到最小时底部说明还压住旋转输入框。根因：2026-12-12（`d3c2865b`）把六个编辑窗口的最小宽度降到 640，内容没有跟着改。现在列表和表单放得下才并排，放不下时列表在上、表单在下（`ListFormPanel`，分法在共享的 `ListFormShare.cs`），表单比窗口高时可以滚动。
  - 局部建模窗口（两套界面）：右侧一列可以滚动，默认高度从 740 改为 940，默认大小下参照列表和它的两个按钮都看得到。
  - 插入零部件（两套界面）：“已放置”和“为什么没有放成”都在状态栏里留到下一次单击有了结果为止，原来马上被“单击一个面…”盖掉；Esc 结束后照旧清除。
  - 工程图窗口（只有 Avalonia 有这个问题）：选中的选项卡的下划线移到文字下面。主题给它定位的规则带条件（`:selected`），所以以前写的样式不起作用。
  - 用新检查找出的同类问题，也都修了：扫掠、钣金、加工、机构、焊接构件和静力学窗口在停靠宽度或最小尺寸下切掉输入框、按钮、表格列或行；轮廓圆角/倒角、曲面和面特征窗口变窄时预览视图只剩一条，现在至少 200 px 宽，由表单让出宽度；版本库窗口的“关系”页在窗口最矮时两张表没有地方放行，现在可以滚动；它的文件表和锁定表在持有人名字较长时把“名称”列挤没，现在每列都有最小宽度。
  - 表格表头（两套界面）：窄列的表头被切成“启…”“T…”，WPF 有 7 张表如此，静力学的收敛表在默认宽度下就这样。现在所有表格的表头放不下时在词间折行，Avalonia 不再给每列留 32 px 的排序箭头位置，窄列有最小宽度。
  - 检查：新测试（`Cadoryx.Tests.Window/EditorReachWindowTests.cs`、`Cadoryx.Tests.Avalonia/EditorsB/EditorReachTests.cs`）打开所有编辑窗口以及版本库、零件属性和交付窗口，用英中日三种语言、最多五种大小（设计大小、主窗口 1920 和 1366 宽时的一半、最小尺寸、低屏幕上更矮）、逐个选项卡检查：控件和文字有没有在窗口外、被切掉、互相重叠、没有地方，表头的词有没有被切断，预览视图有没有 200×120。WPF 45 个、Avalonia 43 个窗口都没有问题；第一版检查在旧代码上报 WPF 6 个、Avalonia 8 个窗口不合格。
  - 查的过程中看到、单独提交的两处 Avalonia 显示问题：没有写显示格式的数字框显示一长串小数（12.7 显示成 12.699999999999999289457264240；.NET 11 起 double 强制转成 decimal 是完整的二进制值），现在和 WPF 一样显示最短的写法，读回的值不变；深色主题下，指针移到任何折叠区的标题上，或者折叠区停用时，标题变成一块黑底，现在和 WPF 一样没有底色。
  - 查的过程中看到、单独提交的一处两套界面都有的问题：名字里的第一个下划线在菜单和复选框里不见了（“支架_1”显示成“支架1”），因为这些控件把下划线当成访问键的标记。两套界面各 7 处：最近的文件、“选择其他”的零件和面/边两个菜单、特征右键菜单里的分支，以及曲面缝合、阵列、草图三个窗口里带复选框的列表。现在名字放在单独的文字控件里，外观不变，读屏软件读到的名字也完整。
  - 反向验证：新测试换回旧代码时按预期失败：插入零部件集成 2 条、窗口 1 条、Avalonia 1 条，数字显示 Avalonia 11 条，名字里的下划线窗口 2 条、Avalonia 2 条、布局文件 3 条，版本库的表布局文件 2 条；折叠区标题和选项卡下划线的测试在改好之前也都失败过。
  - 实跑验证：2026-12-16/17 原 run `layout-fixes-20261216`（preview.18）中 UI 612、单元 1676、窗口 262 通过 / 2 跳过、Avalonia 259（含发布版自检）、集成 `drawings-history-exchange-assemblies`（999/3）、`rest`（652/7）、`agents`（594）、`surfaces`（491）通过，`int-features` 两次分别失败 1 项与 2 项、`int-sketches` 中断未完，故该 run 保持 Active 未生成回执。同一套未修改的 77 个源码与测试文件（SHA256 与 `source-sha-final.txt` 全符）随后在 2026-12-25 `wrapper-p105-20261225`（preview.24）全量一次通过（Debug/Release `-warnaserror` 0/0、Avalonia NativeAOT 0 警告、单元 1676、UI 612、Avalonia 259、窗口 262/2、集成六批 7780/10/0 零重试），并在 2026-12-27 `wrapper-nuget-20261227`（`nuget.org` preview.25）复验通过（Debug/Release `-warnaserror` 0/0、Avalonia+Mcp NativeAOT 0 警告、单元 1676、UI 612、Avalonia 259、集成核心 3 批；同包哈希的 `wrapper-p106-20261227` 另通过窗口 262/2）。
  - 没有做：没有在真实桌面上用新的发布版手动走一遍。
- **验证边界**：具体实跑验证范围与回执见 `.local/evidence/full-verify-20270101/receipt.json`、`.local/evidence/finish-simplify-20270101/receipt.json`、`.local/evidence/wrapper-preview28-20261231/receipt.json`、`.local/evidence/wrapper-nuget-20261227/receipt.json` 与 `.local/evidence/wrapper-p105-20261225/receipt.json`（此前为 `.local/evidence/review-fixes-20261216/receipt.json`、`.local/evidence/avalonia-dialog-fillet-20261216/receipt.json`、`.local/evidence/remaining-fixes-20261214/receipt.json`、`.local/evidence/severe-fixes-20261214/receipt.json`、`.local/evidence/audit-fixes-20261211/receipt.json`；未完结的 `layout-fixes-20261216` 保留原始日志/TRX）；未在全新干净机器运行 MSI 安装验收。自动化测试不向用户活动桌面发送键鼠输入；例外为 2026-12-16 经用户同意在发布版 Avalonia 实例上做的手动复查，以及 2027-01-01 经用户确认后在当前桌面执行的 `verify-installer.ps1` 安装后 `--smoke` / `--self-check` 窗口自检。

下文为 2026-11-20 之前的历史记录。

- 2026-11-16 XDE持久化及精确STEP源码继续迁移。平面pcurve按全部控制点和原轴进行精确坐标变换，原参数范围、SameParameter/SameRange和成员关系检查保留；私有STEP传输骨架及实际finder mapper完成链已加入。NamedData原二进制/XML载荷、UTF8键排序、空/Null数组、NoteComment/二进制Note、精确RGBA及五类空集合的应用回调已转写。完整XDE标签/属性/树链接签名、引用闭包、TDF全树relocation、缓存恢复和TShape独立性检查已加入，尚待原生内存流串接。D162 s150五项SHA已相符，driver注册、SafeReferences属性与driver.NewEmpty、XML构造期命名空间、完整STEP状态回写及ShapeCustom override继续与Wrapper协调。Create/Open/Save和完整交换尚未接通，Name新合同仍待源输入接收。全部为未编译源码，生成/restore/build/tests/native/UI未运行。

- 2026-11-16 XDE/OCAF源码迁移继续。应用拥有型document/label/transaction、装配occurrence、三通道颜色/visibility/layers、物理及可视材质、validation与presentation读取和真实变换历史复制已加入NativeOcct，生产样式链及原测试/窗口探针源码已切换。材质复制沿用完整Common/PBR、texture Handle、alpha和face culling及单次复制内的材质共享。Create/Open/Save及完整交换尚待原自定义持久化driver回调合同，当前XDE API仍为未编译的部分源码。STEP固定语法关系规范化、原路径内存流、精确单位解码和部分offset写出完成逻辑已转写，整体STEP读写执行尚未接通。D160确认持久化虚调用/relocation类型仍缺；D161 s147四项SHA已接收，ReadStream源码签名与应用相符，新程序集和包待集中生成。生成/restore/build/tests/native/UI未运行，整体迁移未完成。

- 2026-11-16 第二批继续源码迁移。HLR精确/多边形十层、原生剖面与polyline读取，STL/IGES几何交换及Unicode STL路径暂存，operand-group布尔/线性局部特征/移除面历史与选项，原始primitive显示包围盒，以及22份ShapeTransform调用文件已改用SWIG编排。预期几何拒绝使用应用GeometryInspectionException与原生StandardFailure来源，绘图候选继续保留逐项失败结果。已接收D158修复后的s143合同，五项SHA相符，D159 s145四项SHA相符；NativeRuntime使用实际Foundation程序集版本/包metadata、原生ABI指纹及TKernel原版本导出。全部为源码接入，STEP精确offset、完整方向边界证明、XDE/Viewer及剩余消费者/脚本仍在迁移，生成/restore/build/tests/native/UI未运行。

- 2026-11-16 继续整体SWIG源码迁移。高级扫掠Preflight/Simulate/Build、七种frame、attachment/law与solid policy及原生历史，显式兼容放样和offset曲线准备已接入应用源码。曲面EvaluateMany/SampleGrid/曲率及GCPnts等弧长采样、原始面/pcurve精确类型守卫和完整稠密曲面系数读取已转写。30份调用文件的原点值转ModelPoint，58份已迁移调用文件移除旧namespace。核对原生实现后将Transformed恢复CopyGeom=false/CopyMesh=false。D157源码合同已读取，D158的s142/checks.json实际为failed，精确类型/采样的新生成程序集与包仍待接收。尚有方向边界证明、XDE/交换、绘图、Viewer、其他消费者及执行脚本工作，整体迁移未完成。生成/restore/build/tests/native/UI未运行。

- 2026-11-12 高级作者结果/历史域源码迁移。AuthoringResult与独立值域报告转应用类型，保留原Ready/Done/Valid/Solid及可空误差/连续性语义。NativeAuthoringResultBuilder按构造时各复制输入的真实map及原Source身份计算membership、outside/kind/multiple/legacy差异；目标独立映射到最终图，保留1M和UTF8消息边界，History源和目标分开拥有。尚未接入高级扫掠/放样执行、模拟及完整历史生成；输入复制域的连续传递仍须随执行编排核对。生成/restore/build/tests/native/UI未运行，完整迁移继续。

- 2026-11-12 高级扫掠/放样作者输入层源码迁移开始。GuidedSweepOptions/GuidedLoftOptions保留全部原选项与默认值，坐标改用应用ModelPoint。GuidedSweepPlan.Create保留128截面、secondary/frame/contact/law组合限制、原profile/location槽位顺序、整图共享身份复制及InputCopy域报告，CopyInput仍独立复制。尚未加入本计划的Preflight/Simulate/Build执行与完整AuthoringResult/history-domain读取，不将输入层写成扫掠功能完成。其余整体源码切换继续，生成/restore/build/tests/native/UI未运行。

- 2026-11-12 自由曲面/曲线调用端继续切换。NativeHoleInspector和OcctSketchEdgeProjection移除旧SDK导入，使用应用Surface/Freeform入口；SketchPeriodicIntervalTests与SketchFreeformProjectionTests转ModelPoint及对应原生有效性调用，原用例/参数/断言条件保持，测试未运行。D156当前仅精确typeid方案已登记，已明确请求Wrapper继续实现通用生成器谓词；GeomLProp与UniformAbscissa合同仍待接收。tracked作者源码清点刷新于source-progress2.json，仅为残留文本定位，不计迁移完成率；完整消费者/执行器与其余API继续迁移，生成/restore/build/tests/native/UI未运行。

- 2026-11-12 曲面pcurve推导和交线源码接入。DeriveCurveDefinition保留原三维曲线逆位置变换、ProjectCurveOnSurface可变Handle输出、位置scale容差及65点真实残差，保留edge朝向和CopyCurve元数据。IntersectCurve使用原有界IntCS点候选和实际face分类/参数过滤，并保留非破坏Common对真实wire/holes裁剪重合区间、端点与中点的原UV投影及稳定参数排序。弧长SampleCurve仍缺GCPnts_UniformAbscissa的adaptor构造，已交Wrapper核对引用生命周期后提供真实合同。其余曲面求值/证明、消费者、guided历史、交换/Viewer与脚本继续迁移，生成/restore/build/tests/native/UI未运行。

- 2026-11-12 解析曲面与截交源码接入。五种原Geom面构造保留原轴归一化/正交检查、U/V周期宽度、球极点范围及圆锥/圆环参数域；面面截交保留非破坏、fuzzy、approximation及双pcurve参数，平面截交复用原平面作者。SplitFaceWithDiagnostics保留原FaceCount的explorer出现次数、源/结果精确面积及有效性。NativePlanarSizeInspector生产文件移除旧SDK导入并使用应用等参边入口，原几何证明逻辑保持。其余消费者、求值/表示证明、guided历史、交换/Viewer及执行脚本仍待迁移，生成/restore/build/tests/native/UI未运行。

- 2026-11-12 曲面裁剪/修复/法向投影/分面源码接入。CreateTrimmedFace保留LiftLoop、显式复制pcurve/曲线、逆位置转换、outer+holes及原面朝向/有效性。Repair与InspectRepresentations保留前后完整State、独立复制、BuildCurves3d/forced SameParameter和原最大容差增长；Inspect返回独立诊断并释放副本。ProjectShape保留独立source/face复制、全部投影控制和原status；SplitFace使用原BRepFeat_SplitShape，逐工具边核对pcurve及最终有效性。首次新建检查接口误取名InspectRepair，已在本批按原契约修正为InspectRepresentations。消费者、其余曲面接口/证明、XDE/Viewer等继续迁移，生成/restore/build/tests/native/UI未运行。

- 2026-11-12 曲面提升/边界/线框源码接入。LiftCurve保留原pcurve参数、可选BuildCurve3d/SameParameter、反向和位置。GetBoundaryLoops保留原wire explorer顺序、BRepGProp长度、seam分支/退化标志、空wire省略及歧义环null面积。CreateWire保留显式CopyPCurves、独立3D曲线Copy与原位置、顶点容差、整批Add及原State检查，LiftLoop保持完整拥有型结果清理。原State有效性/唯一边数量/缺曲线/范围一致性/边顶点最大容差已源码迁入供后续Repair复用。其余曲面拓扑、求值/证明、消费者与其他模块继续迁移，生成/restore/build/tests/native/UI未运行。

- 2026-11-12 曲面参数化与UV曲线源码继续接入。NormalizeUv/ShiftUv/UnwrapUv/TracePoints保留原取模、ToEven与连续最近候选算法。新增seam分支读取、UV插值/逼近/偏移及拥有值曲线定义；原CopyCurve保留完整周期样条直接Copy、原Geom2dConvert及仅Standard_Failure来源触发的C1/128/14逼近，记录真实MaxError和exact/parameterPreserved/反向/参数范围。拟合保留100000原生输入界限及逐点原投影残差。Lift/derive/交线与边界、完整求值/曲率、原始表示证明和消费者等仍待迁移，生成/restore/build/tests/native/UI未运行。

- 2026-11-12 曲面检查源码接入开始。应用拥有型SurfaceTypes与FaceData保留原支持面和TopLoc位置、有限UVBounds及严格参数条件；Describe/ClassifyMany/ProjectPoints/CreateIsoEdge已接入原BRep/GeomAPI，点投影保留原局部逆变换、face域过滤、世界距离和source/distance/UV稳定排序，等参边保留位置及反向。GeomLProp_SLProps在s113生成参考缺失，已向Wrapper请求真实类型/构造/成员合同，Evaluate/曲率仍待迁移。曲面曲线/边界/修复及调用端、其他全部旧依赖仍继续源码切换。生成/restore/build/tests/native/UI未运行。

- 2026-11-12 自由建模修复/缝合/分割源码接入。Heal保留face/shell/general三种原ShapeFix路径、precision和0.1/10容差边界、真实前后有效性变化；SewHealValidate保留五个sewing参数及原progress。OffsetFaceOrShell复用已迁移原偏移与完整验证入口。SplitTopology保留非破坏模式、每个object独立去重map、vertex/edge/face/solid原历史范围和Modified/Generated/Deleted计数，结果数量继续显式根计数加explorer occurrence。周期自由草图生产调用已改用ModelPoint和应用Freeform入口，原参数及断言保持。其余Freeform/Surface消费者、证明、guided历史、XDE/Viewer与脚本等仍未完成；生成/restore/build/tests/native/UI未运行。

- 2026-11-12 平面轮廓、偏移及基础扫掠/放样源码接入。轮廓使用原Ax2坐标运算、闭合插值或MakePolygon；偏移保留Join和IsOpenResult=false；管壳保留Frenet/transition/三容差/degree/segments/ForceApproxC1及原Add参数和MakeSolid条件；放样保留compatibility/smoothing/continuity/mutable=false及仅端部允许顶点。D155四种复制构造签名与应用调用一致，s139输入/依据回执已逐项核对SHA，Wrapper本轮尚在进行，真实SWIG/编译/运行与包未验证。高级guided作者/历史、曲面证明、消费者及其余模块继续迁移。

- 2026-11-12 自由曲面编辑与填充源码继续迁移。新增原Bezier/BSpline升阶、U/V反向、裁剪及BRepFill_Filling边界填充，保留原构造参数、IsDone/空面失败、G0/G1/G2与原近似误差槽。曲面编辑复制构造准确合同仍待Wrapper接收。已定位生成器维护的原始系数/原始表示模板，原证明要求复制/变换前的C++精确typeid及evaluator检查；已向Wrapper请求通用精确动态类型谓词，应用保留原遍历/预算。系数读取及表示证明尚未迁移，不以DownCast或OCCT动态名替代。完整迁移和消费者切换继续，生成/restore/build/tests/native/UI未运行。

- 2026-11-12 自由曲线/曲面源码继续迁移。新增GeomAPI曲线插值/逼近、定义读取、原参数分割、投影、曲线极值、曲面求交及曲面插值/逼近、BRepFill直纹面入口。端点切向量按原SquareMagnitude<=gp.Resolution拒绝；曲线定义保留原BRep范围、单层trim展开、原生IsRational权重分派；求交沿用旧适配器的参数槽顺序。原生复制构造缺口已追加两类自由曲面，Wrapper会话仍在处理。应用调用端、完整曲面系数/evaluator证明、其余建模和Viewer等未完成。未执行生成/restore/build/tests/native/UI。

- 2026-11-12 自由曲线/曲面作者源码迁移开始。独立定义转入应用，保留原验证、完整权重、节点/重数和周期性；新增原Geom构造与BRep成边/成面、曲线升阶/反向/分段编排。曲面按u*VPoleCount+v读取网格，保留原有界/无界Init参数。曲线编辑原生复制构造在s113无对应Create重载，已向Wrapper会话提出真实生成器合同请求；当前调用形态暂按待接收Create(source)记录，尚未证实可编译。消费者和其余Freeform/Surface API仍需迁移，未运行生成、构建或测试。

- 2026-11-12 SWIG草图表达式源码接入进行中。表达式、延伸、精确导数、整域证书、链/区域/offset和独立曲线readback已加入应用源码，当前仍需完整源码复核。边长按D154调用期Handle合同接入原GCPnts_AbscissaPoint.Length区间重载，保留非有限和负长度拒绝。Wrapper本轮已终态，累计输入检查通过，真实SWIG/编译/运行及包尚未验证。完整迁移未完成，restore/build/tests/native/UI未运行。checkpoint12清理Plan在手动锁处扫描前拒绝，Verify/Apply未运行，删除0。

- 2026-11-12 SWIG基础草图源码接入。基础点/方向/平面、解析及自由曲线作者数据转为应用类型，实际求值/投影/相交/成边使用原Geom2d、Geom2dAPI及BRepBuilderAPI。周期参数回映射、反向导数、重合区间端点、独立顶点容差、原成面参数、精确面积与孔环检查继续执行。45份实际SDK消费者清点完成，4份补齐应用入口，另12文件17处已核对的native shape有效性调用适配。首次清点误包含3份同名文档类型文件，其导入已按原字节恢复并保留修正记录，数据层依赖图保持原状。D153已终态，s136输入回执及此前消费合同哈希一致，SWIG仍未运行。整体源码迁移继续，表达式、自由曲面、XDE及Viewer等仍待迁移，本轮restore/build/tests/native/UI未运行。

- 2026-11-12 SWIG有限特征源码接入。LimitedFeaturePlan使用原BRepFeat四种builder和各自Perform模式，保留支撑成员、滑动约束、独立输入图、原生状态及完整历史。端盖从D153的源形状及myMap.Seek快照读取，缺键返回空组，接触边与切向接触边按最终图过滤，侧面来自profile-edge真实Generated关系。原限位引用的未指定kind值继续保留。AuthoringInputCopy转写原整图拷贝及源/目标域报告，记录真实ModifiedShape、共享参数数量及六类问题。13份已有作者消费者具备应用namespace入口，本批调用文本改写0。D153当前源码合同已核对，生成输出和包尚待接收，restore/SWIG/build/tests/native/UI均未运行。当前50个旧build已记录到手动复核清单，目录存在性和大小未测，删除0。完整迁移继续。

- 2026-11-12 SWIG建模历史与常用局部特征源码接入。应用整图拷贝保留原输入slot、共享身份和Free标志，真实copier对应证明诊断map次序。布尔、变换、组合和移除面按原Generated/Modified/Deleted读取；圆角/倒角保留完整contour、变量半径原采样误差预算、模拟圆、故障及partial状态；标量law使用原生Law家族，逐面拔模证明实际传播集合，孔保留Status/HasErrors/Build控制。D151受限诊断和D152列表赋值准确源码合同已接收。来源标记更新且保留原已支持标签，新增7项兼容/同kind交换拒绝用例仅有源码。32份history、6份contour/law、8份hole作者范围可重叠。原用例/断言保持，完整迁移未完成，restore/SWIG/build/tests/native/UI未运行。手动锁保持，新增立即可删目录0。

- 2026-11-12 SWIG同图引用与完整occurrence源码接入。原ConsumerSerializedReferences算法转入应用BrepReferenceSnapshot/BrepOccurrenceSnapshot与共享协议，保留原schema1字节、SHA绑定、64MiB/512/64/100万边界、原图与decoded地址分离、同一ShapeSet解码、canonical token、全部原生路径及same/exact身份多重性。27份作者消费者具备应用namespace入口，本批补齐4份。累计位置登记按已核对的原Add实现复用现有TShape槽。Wrapper D149/D150的直接游标与共享流Read源码合同已核对，仍待统一生成、包接收及集中检验。完整迁移未完成，restore/build/tests/native/UI未运行。当前源/依据/证据保留，新增立即可删目录0，手动锁保持。

- 2026-11-12 SWIG独立拓扑快照及普通BRep调用源码接入。TopologySnapshot保留独立几何图、身份/revision选择、无网格BRep指纹、原直接父图顺序、完整wire/shell/小面诊断和自由边界测量。123份作者快照调用与29份BRep文件调用已改写，数量可重叠，原用例断言保持。另修正先前批量替换留下的一处非法using别名。TopoDS_Iterator在s113因缺少owner策略被排除，Wrapper已确认按原直接子序列/cumOri/cumLoc/独立Value继续源码和输入实现。D147/D148回调/异常输入s129已接收源码合同，仍无新生成程序集或包资格。完整迁移未完成，restore/build/tests/native/UI均未运行。当前Active/Pinned迁移输入与证据保留，新增立即可删目录0。

- 2026-11-12 保存SWIG几何检查与面积源码检查点。邻接、原图身份查找、子形状编辑、几何快照、面积跨距回调、三类属性分派及带孔face构造已接入应用源码。Wrapper会话最新轮次因额度结束，其回调/异常来源源码尚无新生成程序集或已接收包资格。已发送用户授权的资源协调消息。整体源码迁移继续，restore/build/tests/native/UI均未运行。checkpoint6清理Plan在手动锁检查处拒绝，扫描前停止，删除0。用户状态栏XAML保持原哈希且不提交。

- 2026-11-11 SWIG邻接、几何检查和面积源码接入。应用以原TopExp构造拥有型邻接和零基索引，子形状编辑与原图查找使用SWIG。curve/surface/pcurve的快照、D1/D2、面法向与edge trim改为原生adaptor，种类使用GeomAbs原枚举。面积三个Compute已接入Wrapper调用期回调合同，CN跨距由应用求值，原SetSplitValues合并后设置数量与status。长度/面积/体积统一使用应用属性种类，带孔face以深拷贝和原MakeFace/Add构造。113份几何检查与49份属性调用批次源码已改写，文件有重叠。Wrapper当前回调及异常传输源码继续完善，统一新生成/包接收及全部集中构建/测试待完成，整体迁移保持进行中。手动清理锁保持。

- 2026-11-03 SWIG周期距离源码检查点：完整原生候选发现、跨seam顶点/边投影及周期edge/face内部极值细化转为应用C#编排，保留原参数/支持身份、Cholesky及16×16迭代上限和先拓扑成员证明再采用修正；详细支持有独立TopoDS值所有权。实体对四类检查/默认容差/体积条件及原probe断言保持，生产分类已接入。Wrapper已确认精确Standard_Failure来源Data标记合同，通用传输实现仍待完成，不能吞掉所有InvalidOperationException或忽略绑定/释放错误。面积回调仍由Wrapper推进；整体源码迁移未完成，未执行restore/build/tests/native/UI，旧artifacts未访问，用户XAML保持且不提交。

- 2026-11-03 SWIG稳定物理属性源码检查点：完整十矩/跨距积分转写至应用C#，保持精确support/pcurve、周期结点/域交点、局部坐标、补偿、原求积和资源/误差预算；56文件86个显式volume调用、9个混合入口的volume分支及3个length调用已切换，独立GProp对照保留。新应用快照不依赖旧SDK DTO。pcurve四参数原生重载采用Wrapper D146源码合同，当前s113尚无此入口；面积ShapeUpgrade回调D145仍未实施，已要求继续生成器源码工作，周期精确距离仍待迁移。未运行restore/SWIG/build/tests/native/UI；不是可编译或运行资格。整体迁移继续，旧artifacts未访问，用户XAML不提交。

- 2026-11-03 SWIG拓扑源码检查点：新增应用层拓扑汇总/详细验证/自干涉编排，容差及逐项原生错误状态完整保留；包围盒和拉伸按旧原生参数修正，剖交/偏移/抽壳切为SWIG建模器。共用诊断夹具迁出旧原生绑定命名空间，调用方同步改写。自干涉10项setter依赖Wrapper新增通用标量引用赋值生成规则，s113尚无这些入口；集中生成/接包/编译仍待全部源码迁移后执行。周期精确距离及稳定矩积分不得降级成普通原生调用。源码仍未迁完、未恢复可编译性；没有restore/build/test/native/UI，用户XAML原样保留，旧artifacts未访问。

- 2026-11-03 当前目标改为完整SWIG迁移：用户要求现有旧原生绑定依赖全部转向OCCT.CSharp.Wrapper，全部源码迁移后再集中检验。已登记swig-migration-001，Git作者范围508文件/302C#/40直接包工程；原作者ZIP及哈希保留在G盘。40工程已移除旧PackageReference并接新模块依赖入口，数学/变换61源码批次及raw TopoDS/建模器134源码批次已改写；普通BRep读写、唯一计数、检查及新writer来源开始改用SWIG原生类，原分跨距稳定矩积分仍待完整迁移。当前仍有旧XDE/Viewer/历史/proof/copied值/工具入口待迁，工作树尚未恢复可编译性，不能写成迁移完成。没有restore/编译/测试/native/UI执行；旧锁及原失败证据保持，新的本地feed尚无已接收包。不再续跑旧A–F109回归。仅源码必要核对，保留用户状态栏XAML；手动清理锁保持。

以下为旧A–F/旧原生绑定工作的历史检查点，不是当前SWIG源码的运行资格。

- 2026-10-29 [当前55项目固定性能入口源码就绪](PERFORMANCE109_ACCEPTANCE.md)：两份Python AST及6个新范围/8个原指标检查共14通过，原MiniPC88,258,425字节/SHA、4964实例/1185几何来源、2×20双视口生命周期、6482ms目标/1800秒、生产Open2次/900秒及788×411完整PNG原SHA全部保持。source任务Complete Passed，不是当前性能通过；未prepare、启动窗口/native或请求模型。基准创建真实WPF窗口，需另行允许桌面并在开始前提示，当前无桌面期间拒绝。全量启动器仍等待实际外部原生消费者；原构建/108专项和原失败均保留，A–F未完成。

- 2026-10-29 [契约提示修复实际构建及原专项通过](FULL_APP109_REGRESSION.md)：af-context-full109-001主程序和原55项目Release/Debug实际均零警告错误，两配置各55metadata检查通过；原六类上下文/契约专项各108/108，含先前失败用例，原测试源码保持。协调器64261自然exit1发生在全量启动前的资源守卫：其他项目原生dotnet49128仍存活；没有全量发现/执行目录或新完整TRX。原拒绝记录保留，resume_context只轮询实际消费者，fresh0后复用构建跑原7573×2和独立接收，不终止外部任务、不重复编译或自动重启失败测试。全量/模型/PCB新版/窗口仍待验，A–F未完成。

- 2026-10-29 [当前PCB后续入口源码就绪](PCB109_ACCEPTANCE.md)：原97三份探针及原(4).step逐字节核对，当前入口只接受完整两配置父回归和新无桌面资源范围，保留143/113/30/142/95图树、144应用定义、逐零件拓扑/逐实例来源名称世界矩阵及所有保存重开值/资产0断言。2Python AST/5纯工具检查通过，source任务Complete Passed；实际prepare/编译/native尚未运行。手动删除清单补入当前修复候选和SDK独立清单；原失败、所有唯一来源/证据保留，不进行生产删除。

- 2026-10-29 [109完整回归首次终态及最小修复](FULL_APP109_REGRESSION.md)：原session62620自然exit1，Release7573=7572通过/1失败/0跳过，43分38秒，Debug未跑；原7568名称/次数和仅原24延期保持，own62已核验。失败为超大完整工程图契约省略后的专用提示缺少原通用工具反馈标记；只修改一条产品提示，不改原测试/预算/省略原子性。失败TRX/日志/源码、独立失败记录及Complete Failed均保留；旧资源已终态/fresh0，后续另用新scope。新af-context-full109-001登记，4Python AST/11原工具检查和1771输入单文件差异通过；新55双配置构建、原上下文/契约专项、完整7573×2与接收待运行。模型/桌面/PCB新版复验未跑，A–F未完成，用户XAML保留。

- 2026-10-29 [109原模型后续入口源码已补齐](PROVIDER109_ACCEPTANCE.md)：新增完整父回归/精确模型与预算门禁、原始HTTP消费者准备、两场景执行及实际结果接收入口。5项契约检查、2Python AST通过；不改变原三份提示/断言和8192/1024/0/16/4分钟/8+8条件，不用946受影响结果授权请求，不加载/卸载或替代模型。真实准备/模型请求尚未运行；完整Release仍由原协调器运行，原007失败保留，A–F未完成。

- 2026-10-29 [当前109完整回归已启动](FULL_APP109_REGRESSION.md)：当前SDK生成器已真实终态并显式归还资源`68ACC203`，根复核fresh0并固定新范围。Release实际7597发现，原7568名称/次数全保留，仅原精确24延期，正在执行7573项；其所属testhost已实际加载本轮62个原生模块、路径/哈希一致。原协调器PID48160/会话62620保持，Debug及最终接收尚未完成。接收入口检查实际完整过滤参数、TRX/定义/入口/storage及原55构建/1771源码/锁/载荷；不能把946受影响验收代为全量通过。无桌面/模型操作，A–F未完成。

- 2026-10-29 [SDK109.2完整应用测试回归准备](FULL_APP109_REGRESSION.md)：复核已接收两配置55程序集、1771源码输入、55锁和14包后，将测试运行目录复制到新DirectPhysical/Pinned的`af-fullapp109-001` G盘build。入口新增6项scope/延期/遗漏/重复/部分TRX工具检查通过；只允许原精确STEP24延期，并要求保留先前7568完整发现名称/次数。实际vstest/native尚未启动，等待SDK当前明确资源返还；不重复编译未变产品源码。源码/运行准备不是完整回归通过，A–F未完成；无桌面/模型/发布/推送，用户XAML保持。

- 2026-10-28 [Construction109受影响验收已独立接收](NATIVE_CONSTRUCTION_RETIREMENT.md)：DDB98AEE核实Release/Debug原946/946各项、各55metadata/own62、55锁和1771根输入；两配置主程序/55项目构建0warnings/errors、原smoke各1 PASS。19退役工厂+生成region引用/直接导入/fixture泄漏均0；用户XAML41F81F57原样保留、不提交。qualificationE706AF99、资源归还5D9E9241、原delivery7785A3AD自然完成/fresh0，Complete/Passed实际运行。清理Plan实际BLOCKED_BEFORE_SCAN_MANUAL_LOCK，Apply/Verify NOT RUN/删除0；必要源码/feed/证据/依赖继续保留。全应用/A–F、桌面/模型、推送/发布NOT RUN。

- 2026-10-24 [Construction109应用采纳验收进行中](NATIVE_CONSTRUCTION_RETIREMENT.md)：精确109.2的14包/13managed/62native独立接收D8A361C8；原显式产品源码保持，准备前核对108编译输入及用户XAML，包版本/feed切至109.2。新DirectPhysical/Pinned范围8E597729、af-native-construction109-001；admission1的prepare/register自然0，55项目restore自然0，两配置主程序/55项目构建和原smoke均PASS；Release946通过，Debug946运行中。原946案例名称/重复数全部保留，目标两配置55构建/smoke各1/own62及19工厂+1生成region的最终55metadata各。7工具测试/8Python AST/2PS语法和3真实合成元数据夹具通过，参数保留校验通过；两次早期源码工具错误已封存，不是应用编译失败。最终metadata/独立接收/归还NOT RUN；保持原会话56958及其他作业，不因等待重启。源码/feed/证据/活动build保留，清理NOT RUN/手动锁/删除0。用户XAML41F81F57保留且不提交；全应用/A–F/桌面/模型/推送/发布NOT RUN。

- 2026-10-24 [Construction108受影响应用验收完成](NATIVE_CONSTRUCTION_MIGRATION.md)：Release/Debug各946/946 PASS，原890+48原产品生命周期+8新增全部保留；两配置主程序及55项目构建0警告/错误，原曲面标志smoke各1通过。最终各55metadata零19旧工厂引用/直接导入/产品fixture泄漏；55锁及1771根源码输入与实际编译快照一致。qualification E9DA64A4、资源归还302A600A、独立接收FABA885B；原delivery自然完成E403874B、freshheavy0归还，Complete/Passed已运行。清理Plan实际BLOCKED_BEFORE_SCAN_MANUAL_LOCK，Verify/Apply NOT RUN/删除0/旧入口未访问。用户XAML41F81F57保留且不提交；SDK109、全应用/A–F、桌面/模型、推送/发布NOT RUN。

- 2026-10-23 [Construction108受影响构建/运行通过，最终接收等待资源](NATIVE_CONSTRUCTION_MIGRATION.md)：精确SDK108.1的14包/13managed/62native独立接收FDA7802B；12产品文件18个Compound调用展开为显式生成原生步骤，14测试/诊断文件23调用保持原参数/断言，fixture仅编入诊断，反射返回类型改为原生快照。14工具测试及Python/PS语法通过。初始外部资源准入拒绝保留，admission1随后fresh0/prepare通过，DirectPhysical/Pinned af-native-construction108-001进入验收。55项目恢复及两配置主程序/55项目构建均0警告/错误，两配置原曲面标志smoke各1项通过。Release和Debug各946/946 PASS、0失败/跳过，各保留原890+48原产品生命周期+8新增；两原测试自然exit0/TRX和case-preservation保留。55锁文件已在两配置通过后同步且逐项哈希一致，1771个现存非文档根源码输入与实际编译快照一致。最终两配置19目标成员metadata、独立接收、资源归还及清理仍等待其他Direct2dCad UI测试释放全局资源；保持其他作业运行，不改测试条件。用户XAML41F81F57保留/不提交。SDK退役、全应用/A–F/桌面/模型/推送/发布 NOT RUN。

- 2026-10-23 [Interpolate106受影响应用验收完成](NATIVE_INTERPOLATE_MIGRATION.md)：精确106.4的14包/13managed/62native独立接收；两配置主程序与55项目构建0警告/错误，各890通过（原886完整保留+4原生结果语义案例），0失败/跳过，各1曲面标志smoke通过。最终两配置各55metadata零15退役工厂引用/直接导入/fixture泄漏；55锁文件与实际构建一致。qualification5443F5D6，独立接收617F3DD5，资源freshheavy0归还；Complete/Passed实际运行。清理Plan在扫描前被手动锁阻止，Verify/Apply NOT RUN/删除0/旧入口未访问。用户XAML未改/不提交。全应用/A–F/桌面/模型/推送/发布NOT RUN；SDK后续Compound等生成依赖另开范围。

- 2026-10-22 [Curve104受影响应用检查点完成](NATIVE_CURVE_MIGRATION.md)：精确104.5的14包/13managed/62native独立接收；原圆弧probe拆为显式步骤，新增3消费者案例。两配置主程序与55项目构建0警告/错误、各1曲面标志回归通过；Release/Debug均883+3=886通过、0失败/跳过、own62。Debug原重启中断记录保持未知，debug-recovery1重核源码/110程序集/已完成结果后以同一完整筛选条件自然通过。最终两配置各55metadata零15工厂引用/直接导入/fixture泄漏；55锁文件同步，qualification0089C92D，资源freshheavy0显式归还，保留Complete/Passed。清理Plan实际被手动锁阻止在扫描前，Verify/Apply NOT RUN/删除0/旧入口未访问。用户XAML不改/不提交；全应用/A–F、probe完整运行、桌面/模型、推送/发布NOT RUN。SDK105退役验证已在独立范围启动。
- Qualification closeout: all55 restored lock files in the checkout match the frozen102-003 build hashes exactly;32 changed SDK lock files are synchronized for the qualified102.3 feed. New103 SDK application adoption remains NOT RUN. The SDK independently sealed local103.2 topology retirement24165197/A0D4A8B5 and returned heavy resources with fresh0; this does not replace the app's own102.3 acceptance or full app/A–F gates.

- 2026-10-20 App102-003 affected acceptance COMPLETE/PASS: both55-project Release/Debug main+affected builds0warnings/errors;883/883 EACH(original708+175additional),zero fail/skip; both cylindrical false/true smoke1/1 and final55metadata EACH zero12retired factory references/direct imports/product fixture leaks. Interrupted original Debug still NOT ACCEPTED; recovery1 reran unchanged full filter with exact source/110binaries and newly observed own62/exit0. Receipt38BA2F1D and explicit fresh0 resource return sealed, pinned run CompletedPassed. Full app/A–F/desktop/models NOT RUN; user XAML unchanged. SDK now qualifies separate103 retirement; app remains exact102.3. Cleanup Plan actually BLOCKED_BEFORE_SCAN/manual lock; Verify/Apply NOT RUN/deletion0/no push/publication.

- 2026-10-20 App102-003 Release883/883 PASS(original708+175additional), both55-project R/D main+affected builds0warnings/errors and both cylindrical smoke1/1 PASS. Original Debug process absent/no exit/no TRX: NOT ACCEPTED. Recovery1 (its script has since been removed from the repository) rehashes exact source,110 primary assemblies,14 packages,13managed/62native and completed logs before rerunning the complete unchanged Debug filter with separate process/module/log/exit evidence. Recovery RUNNING; complete14 temporary reception/case/recovery fixtures PASS after initial6 environment errors for missing fixture-root variable; corrected receipt retained at recovery-tool-fixtures1. Original interrupted records preserved. Final55 metadata/consumer terminal/return/SDK retirement pending. User XAML unchanged; cleanup NOT RUN/manual lock/deletion0/no desktop/push/publication.

- 2026-10-20 Corrected app102-003 Release main+55-project builds PASS/0warnings/errors; dedicated cylindrical false-versus-true semantic smoke1/1 PASS. Full original708 plus6additional classes RUNNING in Release; Debug/full final55 metadata NOT RUN. Prior102-001 remains canceled/partial300 not accepted;102-002 preserved new-test missing-Xunit compile failure and returned with CompletedFailed receiptBA398CBE. Current explicit false flags match legacy FaceBuilder default; no SDK102.3 binary change. SDK recipe retirement still pending complete consumer acceptance; user XAML unchanged/excluded. Cleanup manual lock/old artifacts untouched/deleted0/no desktop/push/publication.

- 2026-10-20 App102 first candidate CANCELLED_NOT_ACCEPTED: source review found legacy FaceBuilder OnlyPlane=false had been migrated to true, narrowing input domain. Verified own host39608/parent25504 stopped; partial TRX300pass/0fail/0skip with vstest exit1 is not completed708+ acceptance. Cancellation and explicit resource return sealed; pinned run CompletedFailed (qualificationB27EA174). Cleanup Plan actually refused before scan/manual lock; Verify/Apply NOT RUN/deletion0. Corrected10 explicit flags in8files to false; added cylindrical-boundary semantic regression, no existing assertions changed. New independently received native-topology102-002 scope/build registered,55R/D+original708+6additional classes and early semantic smoke IN PROGRESS. SDK102.3 immutable qualification unchanged; SDK recipe retirement still pending consumer acceptance. User XAML41F81F57 unchanged/excluded; no desktop/push/publication.

- 2026-10-20 Topology SDK102.3 independently received exact14/13/62 after qualification1DAA1D07/identity1E248AE5/returnC93DB864. App headless scope native-topology102-001 entered and pinned DirectPhysical build registered; precise version/feed adopted. Actual55-project restore and Release main+affected solution builds PASS/0warnings/errors. Original708 plus5 additional actual test classes are RUNNING in Release; Debug builds/tests and final55 metadata remain NOT RUN. Source11-tool fixtures PASS. This is an intermediate source/build checkpoint, not completed runtime/application/A-F acceptance. User XAML41F81F57 unchanged/excluded; manual lock/old artifacts untouched/cleanup NOT RUN/deleted0/no desktop/push/publication.

- 2026-10-20 Native topology qualification tooling now has11 passing positive/negative fixtures,0fail0skip/no native load, retained at topology-builders-source1/tool-validation1. It requires exact14 package IDs/versions,13managed/62native payload hashes and SDK return before dependency adoption. New app test policy retains every original708 case/multiplicity and exercises additional affected classes separately; metadata mode checks all12 retired factories and fixture leakage. SDK102.3 Cold qualification is still running; app102 restore/build/runtime remains NOT RUN. See NATIVE_TOPOLOGY_MIGRATION.md. Manual cleanup lock remains; production deleted0; user XAML unchanged/excluded.

- 2026-10-20 Native topology migration SOURCE ONLY:28 product calls in12files now use explicit generated MakeEdge/MakeWire/MakePolygon/MakeFace operations;68 test/tool fixture receivers in14files changed with original arguments/assertions retained. SDK dependency is still99.5;102 candidate qualification is running, application102 restore/build/runtime NOT RUN. Auditor optional topology mode was exercised against old99.5 Release55 assemblies: it correctly rejected22 old topology references; original six-primitive mode passed and no product fixture leaked. This negative reader check is not new application acceptance. Source-review1 before hashes identify Git HEAD blobs, not raw working-tree preimages. User MainStatusBarView.xaml41F81F57 unchanged/excluded. Cleanup Plan remains blocked by manual lock; Verify/Apply NOT RUN/deletion0/old artifacts untouched; no desktop/push/publication.

- 2026-10-19 Torus/Wedge caller review PASS: current source and existing99.5 primary55 Release/Debug assemblies each have zero retired6 factory references, direct OCCT imports and product fixture leaks; metadata inspection loads no SDK/native DLL. Maintained optional auditor extension and review0FC92F16 preserved. No Torus/Wedge product rewrite needed; new100/101 adoption/build/runtime NOT RUN, broader builder migration pending. User statusbar41F81F57 unchanged/excluded. Cleanup Plan actually refused before scan by manual lock (torus-wedge-caller-review1/cleanup-plan-followup1.log); Verify/Apply NOT RUN/deletion0/old artifacts untouched. See TORUS_WEDGE_NATIVE_CALLER_REVIEW.md.

- 2026-10-19 Retired primitive SDK99.5 affected application requalification COMPLETE/PASS: independently received14 packages/13managed/62native from identityA212379D; exact55-project Release/Debug builds0warnings/errors, original708 tests EACH0fail0skip with exact prior names/multiplicity and actualown62 DLL hashes. Final55 primary-assembly metadata EACH PASS: zero retired4 references/directOCCTimports/product fixture leaks. Qualification0C1B933B/resource-return47E06C28/freshheavy0; pinned DirectPhysical run CompletedPassed via retention receipt82295D5E. Original complete receipt preserved after first registry rejection: external G replay inputs required local hash manifests, no evidence rewrite. Qualifiedsource archive7F9FF374 and all current/failures/feed protected; user statusbar41F81F57 unchanged/excluded. Cleanup Plan refused before scan/manual lock; Verify/Apply/SDKprune NOT RUN/deletion0/old artifacts untouched. Full application/A-F/WPF smoke runtime/desktop/models/publication remain NOT RUN. See native-retirement99-app-checkpoint.json.

- 2026-10-19 Native primitive affected scope COMPLETE/PASS: independent98.7 receipt43CF6F84,18 product-assembly calls/15 files plus60 test and115 diagnostic setup calls migrated to generated makers/Shape/disposal. Original55-project Release/Debug builds0warnings/errors; original672+disjoint actual partial-class36=708 tests EACH configuration0fail0skip, own62 native modules and13managed/62disk hashes verified. Separate3-WPF-file R/D builds0warnings/errors and final55 primary-assembly metadata both PASS (zero retired4 refs/OCCT imports/product fixture leaks). Actual app receipt4A0C0AA9, pinned DirectPhysical run Completed Passed, explicit resource return20FEFAEA/fresh heavy0. Original assertions/arguments and user statusbar41F81F57 preserved. All source/feed/failed evidence/replay protected. Cleanup Plan refused before scan by manual lock; Verify/Apply and SDK prune NOT RUN/deletion0/old artifacts untouched. Full regression, WPF smoke runtime, model/window, full A-F and SDK retirement package qualification NOT RUN. See NATIVE_PRIMITIVE_MIGRATION.md and native-primitives98-app-checkpoint.json.


- 2026-10-19 Exact98.7 initial Release affected regression natural PASS:672/672,0fail0skip, about19min; TRX definitions/results independently matched and own62 native modules observed. Original55-project Release/Debug compilations both passed0warnings/errors; Debug same672 native cases now running. Filename filter had two partial-class labels: PlanarFaceEditingBoundaryTests is already covered by real PlanarFaceEditingTests, but FiniteSurfaceExtrusionBoundaryTests belongs to FiniteSurfaceExtrusionTests and needs supplementary R/D execution. Corrected maintained selector uses real public class names;3 original-source/missing-class fixtures pass. No old assertion or test removed. Current WPF4-call/3-source correction and final55 metadata positive gate pending. Full/A-F/model/window remain NOT RUN; cleanup blocked/manual lock/deletion0.


- 2026-10-19 Compiled-reference audit expanded the primitive scope: original55 Release metadata found two remaining old factory member signatures in Cadoryx.wpf, representing4 built-in smoke setup calls in3 files. Those4 now use explicit generated makers/Shape/disposal too:18 product-assembly calls in15 files total. Pure metadata guard rejects the old WPF references and proves all other54 primary assemblies have no retired4 references, no OCCT imports and no product fixture leaks. Current validation2 kernel/test source remains immutable while its29-class native regression runs; a separate exact3-file WPF source lane will compile both configurations and audit final55 references. WPF smoke runtime/desktop NOT RUN. Previous14-source inventory was incomplete for WPF; its scope is corrected, not treated as global coverage.


- 2026-10-19 Native primitive migration takeover: user explicitly assigned this conversation the corresponding Cadoryx adaptation. Independently received qualified local98.7 (14 packages/13 managed/62 native exact hashes; receipt43CF6F84), changed14 production calls in12 files to explicit generated makers + Shape/disposal and175 test/diagnostic setup calls in48 files (60 tests/115 diagnostics; original arguments/assertions independently reversed). No new SDK/application native imports or production convenience helper. Registered pinned DirectPhysical af-native-primitives98-001; fresh complete heavy0 and new app-only/headless scope. Exact55-project isolated restore PASS; build/runtime validation1 IN PROGRESS. User statusbar41F81F57 preserved. Full regression/model/window/A-F and SDK retirement qualification NOT RUN. Cleanup NOT RUN manual lock/deletion0/old artifacts untouched. See NATIVE_PRIMITIVE_MIGRATION.md.


98.7完整新候选源码及范围已交接：根独立核对29执行器+22产品输入共51份Git/归档/冻结源码，原19及全部6生成器输入保持，唯一诊断改动及两新增helper/控制输入等于已实际通过的probe字节。冻结副本22 Python语法、78工具检查、PS/C#语法、原CMake路径元数据夹具及3821文件内存组装通过。完整Main/Cold/Runtime/包/消费者矩阵保持，另要求每lane15个同C++helper控制；新范围绑定root010真实终态返还、plan9/runner9及新p98m7/p98c7路径，实际Receive/fresh0及产品执行待验。首次根reader误将相对delta路径当绝对文件的失败保留，修正后完成接收。根source/light，应用仍97.4，不自动接新包；A–F未完成。

[测量/剖面辅助清理代码实际编译通过](../capability-evidence/diagnostics/af-final87/overlay-failure-resource-managed-verification.json)：精确97.4新G快照相对root009的1753源码只改变两份辅助图形文件；Cadoryx.Tests及依赖Release/Debug均零警告/错误，现有11个预览资源托管故障注入用例每配置11/11通过。两份新源码已编译，未执行原生辅助图形失败路径或画面验收；完整54/完整回归仍未验。TRX/源码/包与磁盘13托管62原生均经独立核对；root010已自然终态、fresh0并显式返还，根恢复source/light。清理Plan仍被手动锁扫描前拒绝，0删除；A–F未完成。

配对体积诊断实际通过：新host配置/编译/运行均退出0，同一C++helper的15控制、原五组/十case全部完成。六对成功体积完全相同；负高度Cylinder(2,-3)两端均抛出同类Standard_ConstructionError、原消息均0字节。根独立核验8490固定输入与前后各61个实际provider。证据支持修复对照诊断的成功假设，原.6失败保持；SDK正在准备将该最小诊断修复纳入完整新.7候选，未启动重建或取得包。根已独立接收临时资源返还，用97.4新G快照验证两份测量/剖面清理源码；无桌面/模型/native执行。

A批补充[测量/剖面辅助图形失败清理修复源码](../capability-evidence/diagnostics/af-final87/overlay-failure-resource-source-review.json)：先取得坐标变换再创建球体，避免变换创建失败时遗失球体owner；显示/样式/变换/登记失败后分别尝试释放presentation、shape及已登记辅助图形，清理异常附加到原异常，图形故障在清理前保存。三份冻结源码Roslyn语法零错误；尚未编译、运行或验收画面，须纳入下一应用候选。

配对体积probe源码已独立接收：10份Git/归档/冻结输入、6 Python语法、5源码契约及7共享授权用例通过；四处修改可逆恢复原.6字节，原五组/参数/生命周期/警告门禁保持。两端体积分别执行并比较实际异常类型/原消息，成功质量仍用原容差；同一C++helper中的8异常结果和7质量控制尚未编译或执行。新精确范围仅允许新G路径一次局部host配置/编译/运行与完整前后输入核对，结果待取得，不是新SDK资格。

2026-10-19 局部跟踪已完成并独立核验：新host配置/编译退出0，stock仍退出1。正高度Cylinder(2,3)已完成两端体积计算及owner/lease释放；负高度Cylinder(2,-3)在原始C++ `stock.VolumeProperties`抛出空消息`Standard_ConstructionError`，绑定端体积尚未执行，不能据此判断封装缺陷。前后各61个provider实际模块一致，根独立重哈希8487个固定输入全部匹配。首次trace因额外查询不存在的`DynamicType()`编译失败，见保留记录；修正为标准typeid后取得上述定位结果。当前只准备分别捕获并比较两端体积/异常的最小配对probe，不盲目重建完整.7；原参数、成功体积容差、身份及寿命断言保持。原SDK资格仍失败，应用仍97.4，A–F未完成。无桌面操作；清理Plan被手动锁在扫描前拒绝，生产删除0。

当前阻挡已进入98.6真实原生运行：Generator双配置576、生成及62原生/13托管/诊断host构建通过；stock实际退出1，只输出Box组通过，尚未输出Cylinder组通过，`Standard_Failure.what()`为空。根独立核对配置0/编译0/运行1及两次61个provider模块的实际路径/字节，无shipping bridge或Windhawk；原因仍未确定，不能推断绑定错误或诊断假设错误。已独立接收可逆17处日志插入及完整7源入口，5 Python语法/4纯授权夹具通过；一次局部跟踪范围只允许新独立G host复用原210对象/52imports，执行前后重哈希、保持原参数/断言与`/W4 /WX`、运行一次。该范围不重建SDK、不adopt旧失败、不运行应用或桌面；实际跟踪结果待取得，Runtime/Cold/包和A–F仍未完成。

最新SDK范围为98.6诊断异常输出修复。98.5实际Generator/生成/原生62/托管13构建通过，HeadlessPrimitive的配置也退出0；host编译却因诊断代码`GetMessageString()`触发C4996/C2220而退出1，未执行stock/Runtime/Cold/包，见独立失败记录。新20输入只把这一处诊断打印改为`what()`，其他19、6份产品生成器输入及断言保持；25执行器/20源共45个Git对象核对，实际执行内核及路径修复不变。冻结副本18 Python/4 PowerShell/2 C#语法、原66+新1共67合成检查及原CMake路径夹具通过；没有编译新诊断或抑制`/W4 /WX`。98.6完整原矩阵已交接SDK，实际资格待验；应用仍97.4，A–F未完成。

最新SDK范围：98.5路径传输修复已独立接收并交接。产品source3/20输入、精确工具链及全部原矩阵保持；24份执行器来源与Git字节核对，原生对象清单只有嵌套文件路径及manifest参数统一正斜杠的变化。冻结副本17 Python/4 PowerShell/2 C#语法、原64+新2共66合成检查通过；原CMake校验片段以`-P`对旧格式退出1、新格式退出0，没有项目配置、编译或链接；实际476个嵌套引用保持同一物理文件及SHA字段，未重哈希全部对象字节或加载native。98.4失败保留；98.5实际Main/Cold、原生行为、Runtime、14包与应用接入仍待验。SDK持重资源，根source/light，A–F未完成。

2026-10-19 98.4实际编译与首个无窗口门禁：Main NativeRelease和ManagedRelease均实际AUDITED_PASS、自然退出0；根独立核对全部命令/审计来源及磁盘62原生/13托管字节。首个HeadlessPrimitive的CMake configure退出1，原因是诊断对象清单使用反斜杠路径，而原模板要求`G:/proCache/`；210对象/52imports只核对元数据数量，host尚未编译/执行。SDK整体仍未资格，Runtime/Cold/包未运行。正准备保持产品source3不变的诊断序列化修复及98.5全新候选，全部原门禁保持；根source/light，A–F未完成。

当前SDK后续准确范围为[98.4工具身份修订](../capability-evidence/diagnostics/af-final87/primitive98-toolchain-execution-handoff.json)：首次启动因本机Python更新被精确工具哈希守卫拒绝，发生在资源接收/候选目录创建及产品作业之前。独立核对计划仅改Python SHA256，产品source3、98.4身份/路径及全部原矩阵保持；23执行器Git源码及18份原执行输入、12资源/10元数据保持，实际固定3.12.14重放16 Python/4 PowerShell/2 C#语法及64合成检查通过。新精确范围已交接；原生/Runtime/包及应用maker迁移仍待实际通过，不能把前置拒绝写成已运行或通过。

2026-10-19 最新检查点：预览失败时保留旧预览、释放新资源并保留原始/清理错误的修复，已完成精确97.4下`Cadoryx.Tests`与依赖的Release/Debug编译（均零警告/错误），新11个故障注入用例各 **11/11** 通过，见[独立验证](../capability-evidence/diagnostics/af-final87/viewport-preview-failure-managed-verification.json)。完整54/完整回归/上下文运行复验/native/模型/窗口未运行，旧7544不代验新增源码。SDK98.3双配置Generator576及两次生成命令成功，但整Generate因AST报告reader错误失败；新98.4修订范围已在root009真实终态及fresh0返还后交接，产品源不变、原全部门禁保持，尚未接收新包。A–F未完成；桌面、用户状态栏修改和旧artifacts保持。

2026-10-19 当前接续：98.2实际Generator **575/576**，继承漂移拒绝断言失败；编译通过但后续生成/native/Runtime/包未执行。已独立接收最小生成器守卫修复与98.3新范围，原576/48及全部Main/Cold、stock/shipping、14包门禁保持，实际验证待取得。应用仍97.4；新增[预览失败资源修复](../capability-evidence/diagnostics/af-final87/viewport-preview-failure-source-review.json)与11个故障注入用例只有源码/语法资格，未编译或运行，不能继承旧完整回归结果。SDK持续持重资源；根不操作桌面或旧artifacts，A–F未完成。

2026-10-19 基础maker新候选：98.1的Generator测试项目Release编译触发CA1869，失败保留；没有测试TRX或后续生成/native/Runtime/包资格。最小修复只复用测试JsonSerializerOptions，19其余输入、6产品生成器输入和全部断言保持。根独立核对42个Git源码对象，实际重跑15 Python/4 PowerShell/2 C#语法与59合成检查通过；只具源码资格。98.2新路径及原完整开发验证矩阵已交接SDK，须独立接收/fresh0后执行；SDK持续持重资源，应用仍97.4。A–F未完成，无桌面操作、清理删除或推送。以下记录保留各自时点。

2026-10-19 下一批执行交接：当前作业已按真实范围完成登记，模型恢复原loaded0，根fresh消费者0后正式返还008；新scope明确分配本地98.native-primitives.1/ABI1.130/bridge0.146.0并接受已审Main/Cold矩阵。SDK仍须独立接收scope/return/runner与fresh0才能开始，交接记录本身不是已开始或通过；根此后仅source/light。新上下文修复提交072600a仅67专项，完整/模型/窗口待验；旧失败、原24和G延期保持。

2026-10-19 [当前检查点](../capability-evidence/diagnostics/af-final87/native97-full-pcb-model-context-checkpoint.json)：97.4完整回归双配置各7544通过；原四号STEP无窗口144定义/30体/95实例及保存重开、资产0通过；观察器只编译通过。原模型007工作区8/8、工程图完成2轮后失败，实际wire证明contract在缺字段重试前被裁剪。新上下文保留修复两配置各67专项通过，含实际捕获请求的下一次HTTP字段提示；新源码尚未跑完整54项目/原模型/窗口，不能继承97旧完整结论。SDK下一批源码/执行器已接收，等待新精确资源范围。A–F未完成，旧artifacts和用户桌面保持不动；以下为历史时点。

2026-10-18 当前97.4应用检查点：[独立记录](../capability-evidence/diagnostics/af-final87/liveclip-ray97-integration-checkpoint.json)确认14包/13托管/62原生、ABI1.129/bridge0.145.0；根重哈希449个实际生成文件，原441文件及28842稳定ID完整保持，两次449清单/28846 IDs相同。54项目Release/Debug均零警告错误，各发现7568，原7560完整保留；专项各 **234/234**、原226+新增8个原生射线用例实际通过，TRX身份/actual62/disk13/共享17 DLL核对。39个源码、依赖/runtime及31锁文件已同步回仓库：剖切使用实时GetEquation/IsOn和直接setter；测量使用原生intersector，由应用控制范围/命中数、每次独立Load及复制首命中，不在SDK增加组合recipe。首轮001仅应用命名空间拼写导致Release编译2错误，失败保留；002修正后通过上述范围。**完整适用回归每配置7544项正在运行，不能写为通过；只延期原24项。** 原始四号PCB97复验已准备并排在完整终态后，尚未执行。成功live managedViewer、整个流程无中途重画/回滚、窗口和完整A–F仍待验，G暂缓；用户状态栏改动保留、未操作桌面或旧artifacts，SDKsource/light，根持新008。


2026-10-18 新工具与外部往返检查点：`ExchangeOccurrenceProbe`已接入`compare-declared-material`、`declared-material-controls`和`export-step`，继承仓库精确SDK96.3；保留原材料比较和原模板字节。新独立G盘任务双配置均零警告/错误，实际5原材料+15声明单位控制、3个真实XBF对照及四尺度XBF→STEP五world实例条件材料匹配通过，见[工具验证](../capability-evidence/diagnostics/af-final87/f4-declared-document96-verification.json)。随后四个明确新作者样本实际经离屏FreeCAD1.1.3/OCCT7.8.1 LinkGroup往返，36命令退出0；两配置各对作者XBF/写出STEP→返回STEP共16段条件材料比较均5/5匹配，见[外部实测](../capability-evidence/diagnostics/af-final87/f4-four-unit-external96-verification.json)。返回PMI尺寸/公差/基准各1→0，真实丢失保留；不证明任意源物理单位、逐面身份或完整互操作。首轮001脚本计数异常在native前中止，已登记Failed，修正后另建002，不覆盖失败。两个新通过run已按窄范围Complete，清理Plan仍在手动锁处扫描前拒绝，0删除。

SDK后续Ray17维护输入和活动剖切22维护输入已独立接收，均只有源码资格，未生成/编译/运行或新包。全部根重作业终态及fresh消费者0后，007已正式返还，SDK持新Ray+liveClip执行范围；根仅source/light，应用依赖仍96.3。用户状态栏改动保持，桌面未操作，A–F未完成。


2026-10-18 当前96.3终态：[独立完整检查点](../capability-evidence/diagnostics/af-final87/native96-full-pcb-f4-checkpoint.json)已核对54项目双配置零警告/错误，Release/Debug完整适用回归各 **7536/7536**、零失败/跳过，原7538发现完整保留并新增22项；仅原精确24项延期。TRX定义/执行/入口/storage、实际62模块、13托管及应用/测试共享载荷均核对。原始PCB四号文件在96.3下无窗口导入、保存重开通过：143源定义/30零件/95展开实例，应用144定义，逐实例名称/源entry/world矩阵及全部重开场景值保持，资产0。F4三消费者双配置构建及每配置5原材料、15声明单位几何、4匹配分类、3数值控制通过；四个明确新作者尺度各11场景快照、每快照5个世界BRep逐字节保持，撤销/重做/XBF通过。这些不证明真实画面、声明与几何的物理单位对应、旧unknown文件恢复或外部完整互操作。三个run已按各自窄范围Complete Passed；**A–F仍未完成**。旧方程/启停API隐式Redraw缺口仍在，SDK继续source/light，根持007；未操作桌面或旧artifacts。清理Plan在手动锁处扫描前拒绝，未Verify/Apply或删除。用户状态栏改动保持。

以下按时间保留此前快照；“正在运行”“尚未编译”等描述仅对应各自记录时点。

2026-10-18 96.3应用接入：[独立检查点](../capability-evidence/diagnostics/af-final87/native-capping96-integration-checkpoint.json)确认14包/13托管/62原生准确身份，54项目双配置均零警告错误；各发现7560项，原7538保留并新增22个剖切应用用例，两配置专项各226通过（原204完整保留）。六源适配、准确依赖和31锁已同步回仓库；业务组合、diffuse同步、重画及完整aspect恢复放在Cadoryx。每配置7536项的完整适用回归已启动，不能写为通过；实际Viewer/每setter恢复、UI字段与缓存一致性、窗口/性能/交换及完整A–F仍待验。007资源由根持有，SDK只source/light；未操作桌面、未访问或删除旧artifacts，用户状态栏改动保留。

2026-10-18 SDK96.3生成阶段：[根独立接收记录](../capability-evidence/diagnostics/af-final87/sdk-native96-3-generator-reception.json)核对Release/Debug各535通过、原532名称/次数及TRX定义/执行/入口/storage；两轮441文件清单和完整28,842稳定ID数组相同，对95清单5项摘要变化、436项不变。本次只重核元数据和命令日志摘要，没有重哈希编译DLL、生成文件或完整源码载荷，也没有运行原生。native/managed/Runtime及14包资格尚未接收；应用仍95，适配补丁未应用/编译，SDK继续持有重资源，A–F未完成。

2026-10-18 封盖恢复源码检查点：SDK `.96.native-api.1` 在SOLID后读空hatch真实崩溃，明确不接收；`.2` 生成器夹具失败也保留，新冻结 `.3` 仍待资格及不可变包。应用保持95，新6源副本补齐备份owner清理失败、恢复Redraw失败和提交后辅助面/重画失败的恢复标记，测试源码增至14方法/22预期用例，均未编译/发现/执行。可审查补丁通过适用性检查，不能计为运行通过。根继续source/light，不抢SDK重资源或用户键鼠；A–F仍未完成，旧artifacts未访问或删除。

2026-10-18 Preview.96接续：SDK持有新资源，根仅source/light。原生封盖适配副本已准备6份源和17预期用例源码，未应用/编译/发现/执行，当前依赖仍95；SDK新包尚未接收。此前204与原4 headless结论仅覆盖95，不能代验96接口。A–F仍未完成，桌面输入继续等待用户空出键鼠。

2026-10-18 无桌面检查点：原始 `(4).step` 已通过应用导入和原生文件保存重开，独立完整XDE树证明143源定义=113装配+30零件、95展开几何实例；应用144定义（加根包装）/30体/95实例逐零件拓扑计数、逐实例名称/源entry/世界矩阵匹配，全部场景值重开保持，资产引用归零，实际62模块匹配。[无窗口证据](../capability-evidence/diagnostics/af-final87/pcb4-headless95-verification.json)。旧89/143夹具统计错误及失败已保留，不能把197次去重访问当展开叶数。完整回归001实际7514=7482通过/32旧schema断言失败，Debug未跑；[失败记录](../capability-evidence/diagnostics/af-final87/ui-full95-first-failure.json)不改写为通过。003只修正geometry期望2→3，其余原断言/产品源码保持；54项目双配置构建均零警告/错误，两配置专项各 **204/204**、零失败/跳过，原32项及原交互68项均完整通过；[独立检查点](../capability-evidence/diagnostics/af-final87/ui-full95-storage-feedback-checkpoint.json)核对TRX定义/执行/入口、程序集路径及真实62模块。修正后的完整7514双配置尚未运行，不能用专项代验。新13项原生封盖接口的应用适配方案已准备，SDK仍只有源码检查点，当前依赖95不切换；根已结束重作业并显式交还资源供其继续原生接口迁移资格，已返还006租约禁止复用。窗口与完整A–F未完成，G暂缓；用户使用键鼠期间没有桌面输入。旧artifacts手动锁保持，无删除。

2026-10-18 SDK边界补充：用户已要求当时的原生绑定保持 C++ 原生 API 粒度，业务组合放在 Cadoryx；不再要求SDK新增组合便捷封装。已整理当时的调用清单与迁移约束（该文档后已删除），交现有SDK会话确认准确替换签名；当前95依赖不猜改，完整回归继续独立执行。

2026-10-18 最新检查点：已独立接收并接入本地开发包 `8.0.1-preview.95.cadoryx.step-assembly.1`（ABI 1.127、bridge 0.143.0），核对14包/13托管/62原生及31份锁文件。候选008核心 Release/Debug 均零警告、零错误，专项各 **68/68**、零失败/跳过；独立核对原59名称/次数完整保留、新增9项实际执行及TRX定义/执行/入口身份。退出统一列表、独立Box/Cylinder移动、XYZ剖切/抓手、原生填充和三类测量已编译并有专项覆盖。窗口曾显示3份未保存列表，但用户接管后未按验收序列继续，因此本轮窗口未通过；用户要求先做无桌面工作，现不操作键鼠或关闭用户窗口。独立54项目候选 `af-ui-full95-001` 的Release/Debug核心及全54构建均已完成，四次均零警告/错误；发现及完整回归仍在进行。原始(2)/(4)的最终95读取/XBF证据已接收，应用显示仍待验；各26条BSpline及902条单位诊断保留，Board仍非实体。[检查点证据](../capability-evidence/diagnostics/af-final87/ui-feedback95-core-checkpoint.json)。A–F仍未完成，G暂缓；手动清理锁保持，未访问旧artifacts或删除。

以下按时间保留此前记录；涉及“依赖94/95待交付/源码尚未编译”的描述仅对应各自历史时点。

2026-10-18 接续：SDK95 上轮因额度中断，已恢复原协作会话；独立核对已完成的正常生成终态 exit 0，441 输出与 28,842 IDs，不将中断时的进度视为包交付。新托管编译发现 Viewer 扩展输出程序集不符，正在修维护生成器并重新冻结；尚未接收95或切换依赖。应用源码补充测量悬停捕捉预览、按实际面身份复用查询数据，并将剖切抓手/测量球与线的选择模式改为其不含的 CompSolid，避免辅助物抢模型拾取。新增场景变化清除测量和辅助物拓扑回归，均未重新编译或运行。五份 XAML 可解析、三语言各1459项同键且非空；新的15文件剖切填充接入副本已按当前源码重新准备，仍未应用/编译。构建入口已要求SDK最新明确返还记录，不能用旧接管记录绕过当前资源归属。A–F、最新原始 `(4).step` 显示和本轮窗口验收仍未完成；旧 artifacts 手动锁保持，未执行清理。

2026-10-17 最新用户反馈工作流见[查看、剖切与测量](VIEWPORT_REVIEW_WORKFLOW.md)。退出统一列表、Box/Cylinder 单实体拖动、视图入口和右键偏好的早期003核心 R/D 构建及专项各59/59通过；后续004多剖面构建因缺少 AvalonDock.Mvvm using 失败，源码已补。最新 XYZ 半透明平面/中心抓手、三类点/面测量源码和新回归尚未重新编译或窗口验收，不能沿用003结果。新 `(4).step` SHA965ACC5E 与原 `(2).step` 不同，纯元数据同样有55根和54继承关系候选，已保留原字节并交 SDK 分别做真实原文件回归。SDK95生产读取兼容、capping/hatch和顶点只读 API 的生成/编译/本地包任务已接回资源；根暂只做源码/文档/轻元数据，等待明确终态接收。A–F、完整回归、实机及交付未完成；旧 artifacts 手动锁保持，未生产删除。

2026-10-17 X射线004新检查点：独立验收确认与003的1714份源码相比仅`MaterialAppearance.cs`一处不同；54项目Release/Debug均零警告/错误，各发现7511、各531专项全部通过且原526名称/次数保持。实际窗口002已观察60%不透明度、82%选中高亮和切回原色，4张完整JPEG解码并查看；相比旧22%更易辨识，但没有ODA等价或用户最终视觉认可声明。新装配STEP的54空产品仍未修复。窗口验收进程已自然退出，原厂stock诊断的七个独立进程范围已显式返还SDK；根只源码/轻元数据，完整回归及A–F仍未完成。

2026-10-17 用户后续验收纠正：X射线虽可切换，但原不透明度22%太淡，视觉质量未通过；源码已改为60%（选中82%）并加深颜色，新004两配置构建进行中，尚无新画面结论。新增 `ArduinoUnoRev3PCB (2).step` 是不同装配输入：精确94公开reader实际只读得Board177面及54个空compound，default与关闭颜色两轮一致，各自actual62/无Windhawk已核对；原文本有143产品、142装配关系、204实体及3546面，因此不能声称零部件已加载或归因于渲染。见[独立复现](../capability-evidence/diagnostics/af-final87/pcb-components94-reproduction.json)。SDK现有会话已受托源码/轻诊断，原生stock对照等待根资源返还。`92c94d0`只保存下述四产品文件及应用专项检查点，完整A–F未完成；手动清理锁仍生效，检查点Plan在扫描前拒绝，未删除。

2026-10-17 最新检查点：用户自行退出 Windhawk 后，服务已停止；开发 SDK `8.0.1-preview.94.cadoryx.pcb.1` 的相关干净环境消费者已通过并接入当前源码。新应用003的54项目 Release/Debug 构建均零警告/错误，各发现7511项，显示/存储/命令等专项各531/531通过（保留原526并新增5个原生范围用例），实际62原生模块路径/哈希匹配、无Windhawk。原始 `2ArduinoUnoRev3PCB.step` 已通过真实打开对话框显示，四产品/四实例保留，捕获消息无错误；X射线、选择反馈及切回着色后原色恢复均实际观察；保存G盘副本、关闭至零资产、重新打开显示正常。文件筛选菜单实际只有四个唯一选项。见接入与窗口检查点及[显示反馈](VIEWPORT_DISPLAY_FEEDBACK.md)。该证据不等于完整回归、完整SDK资格、ODA视觉等价或A–F全部完成；当前003完整回归尚未运行。新候选窗口保留供用户查看；旧artifacts/自动清理锁保持，未删除。

以下按时间保留此前失败和接续记录，其中“生产仍91/待退出Windhawk”描述各自历史时点，以本段最新状态为准。

2026-10-17 接续：开发包 `8.0.1-preview.94.cadoryx.pcb.1` 已生成，14包/托管13/原生62字节及闭合依赖检查通过；对合格91公开API +398/-0、原生导出 +20/-0。新身份Release构建及相关功能用例已运行，但实际模块发现 Windhawk 注入，两个包消费者均被原严格环境条件拒绝，尚未完成干净环境资格。已询问用户能否临时停止并在验收后恢复该服务，未改动服务；生产仍91、应用未切包/未窗口验收，A–F未完成。详见 [显示反馈进展](VIEWPORT_DISPLAY_FEEDBACK.md#原生修复的实际结果)。

原PCB实际原生修复验证已通过：新旧公开reader各独立进程，真实62原生模块路径/哈希，四产品保留966面，其中961有限面/93049三角形，只有5个精确认定的无界平面不要求网格；helper无错误、缓存可复用、BRep/样式/位置/Free标志及原始物理bounds均保持。新copied有限显示范围已合理。[网格策略9](../capability-evidence/diagnostics/af-final87/sdk-pcb-native-policy9-verification.json)、[公开bounds6及自身模块](../capability-evidence/diagnostics/af-final87/sdk-presentation-bounds-native6-verification.json)均由根独立接收；[实际AST与433正常生成](../capability-evidence/diagnostics/af-final87/sdk-pcb-repeated-generation-verification.json)两轮一致，对原430仅新增3bounds输出和改1mesh helper，原28842 IDs保持。这些结果不是公开AIS Compute或Cadoryx窗口通过。

托管编译暴露原copy生成模板缺少nullable显式上下文，失败日志保留；[维护模板最小修复](../capability-evidence/diagnostics/af-final87/sdk-copy-nullable-template-source-verification.json)精确只前置directive及加源码检查，22项工具/source fixture通过，原516测试/所有native输入不变。SDK按持续scope004新pf3冻结重做相关托管/消费者，再形成不可变local开发候选；完整Debug/Cold/Runtime/19desktop门禁保持。根未启动键鼠或窗口验收，生产仍91，手动清理锁未解除、未删除。

PCB新候选Generator实际通过：Release/Debug完整各516/516、零失败/跳过，构建零警告/错误；原516名称/次数和TRX定义/执行/入口、实际DLL、两冻结的469份Generator及测试源码由根独立核对。首轮514/2失败保留，维护模板契约摘要修复后用新pf2来源重作。SDK已恢复响应并按新scope003独占执行实际AST、两次正常生成及后续原生9/6、原PCB和原完整unit/copy门禁；根仅source/light。新API、原文件显示及完整SDK仍未验收，生产仍91。

[当前视口004检查点](../capability-evidence/diagnostics/af-final87/direct-viewport004-checkpoint-verification.json)：54 项目 Release/Debug 均零警告、零错误；各发现7506项，保留原7496项；各526项专项通过、零失败/跳过。新增有限显示范围元数据、geometry3迁移与相机处理，并在退出X射线模式时通过已合格91的RefreshStyles恢复共享来源样式。原始几何包围盒保持，旧文件迁移不捏造有限范围。当前原生导入尚未接入新的范围检查器，所以PCB显示故障仍未修复；完整回归、真实窗口像素、模型和性能不由这批专项代验。

PCB修复源码接收已独立核对3734份归档文件，其中469份Generator源码。下一步须将精确修复叠加到完整unit/copy基线，经过生成器、原生和消费者验证后再接入应用；生产依赖仍为Preview.91。SDK会话上一轮因额度停止，根会话接手已维护的生成流程，资源独占重新登记。当前清理Plan被手动锁在扫描前拒绝，未删除。A–F仍未完成。

反馈005构建失败已保留：锁定还原0，Release核心构建0警告/1错误，新增测试把`missing.Names`误引用为`missing.AuthorNames`；全部54/Debug/专项未运行，整体Completed Failed。根已只修正这一个测试属性引用，旧冻结源不改；新006候选与授权另立，未把语法零错误当编译通过。

[工程图缺字段新源码](../capability-evidence/diagnostics/af-final87/drawing-author-field-source-verification.json)已增加codec-owned authorJson位置/字段回执与当前配对契约核对后的HTTP重试提示；不自动补kind或任何身份。6源纯语法零错误，新增9方法/23语法行并入原协议partial类；原20类清单及原断言不变。尚未编译/发现/执行专项或模型复验，不改写模型004失败，下一步须单独Build/Focused资源窗口。

[模型004真实终态](../capability-evidence/diagnostics/af-final87/direct-provider004-verification.json)：工程图2/8失败、工作区8/8通过，两场景关闭资产均0；原session79201自然退出，actual62/SDK13/共享生产DLL及95次原typed/wire请求审计通过。整体Completed Failed，121重放引用保留，消费者0后已正式返还。[失败分析](../capability-evidence/diagnostics/af-final87/direct-provider004-failure-analysis.json)证明view3054/dimension2261完整contract已送达，七次同一创建载荷缺根`authorJson.kind`；后续字段和原生尺寸未验证，不扩大预算或记F通过。

完整单位新scope已交给SDK，根只source/light。实际来源3672归档/2179旧来源、Main/Cold各3682实际文件均已根独立核对；不是AST/编译/provider/包通过。六原BRep夹具须独立固定，原none.xbf及producer来源仍缺，不冒充恢复；其他获授权阶段可推进。新身份未分配，生产仍91，无发布/切包。

[当前004两配置完整终态](../capability-evidence/diagnostics/af-final87/direct-current004-full-verification.json)均自然退出0并独立审计：Release/Debug各7449/7449、零失败/跳过；各7473发现只排原精确24，原7439名称/次数保持+10，actual62/SDK13/共享17匹配。耗时41.7521/40.8093分钟。[额外身份与包资产审计](../capability-evidence/diagnostics/af-final87/direct-current004-full-additional-verification.json)核对两配置TestDefinition/Execution/TestEntry/codeBase/storage及8份MessagePack3.1.9磁盘资产；不冒称已采集管理DLL实际加载路径。仅Build/Discover/FullRegression登记Completed Passed，105重放引用保留，实际消费者0后已[正式返还](../capability-evidence/diagnostics/af-final87/direct-current004-checkpoint-verification.json)。模型004现已另行终态：工程图2/8失败、工作区8/8通过；窗口/性能/完整交换及A–F未完成。

[当前004 D6/From来源](../capability-evidence/diagnostics/af-final87/direct-current004-from-d6-source-verification.json)已分别绑定D6 fixture003/window002与From host004/cases002。From两份实际Release `span.cadoryx`由testhost55120产生并保持原36，D6原36独立，原30/300秒条件保持；均未编译host或启动窗口，D6新6夹具未生成。BSpline扩展控制仍NOT RUN，原解析From27未重验。

[当前004后续UI源码](../capability-evidence/diagnostics/af-final87/direct-current004-material-ui-source-verification.json)已准备host004/恢复002/材质host002/renderer003/UI001，恢复原38/29断言、材质完整71断言AST、37阶段及六主题保持；7个轻量检查/Plan/PS语法及缺失/错误scope拒绝通过。所有后续host仍未编译、窗口/材质82未运行；当前004两配置完整回归已终态通过，实际UI输入/整图与工程图失败后的复验仍待验证，不计A–F完成。

SDK q6真实组件已由根核对：Release编译/链接/runtime及26原断言通过，但实际模块多出4份Windhawk引擎/扩展，原module门禁自然退出1，整体资格失败；7 getter/transport仅失败运行的诊断，DebugNative/managed57未跑，未接入生产。SDK尝试两exe精确排除时被系统注册表权限拒绝，回执记录原值保持，根没有修改宿主设置。资源已明确返还当前004，不把部分控制通过计为API交付。

单位API完整交付范围已只读接收两份冻结文档；要求当前6维护输入/21操作/64依赖、标准AST/生成、Main/Cold双配置、native8/managed16、原完整回归、14准确本地包、原命名空间公共consumer/sample及独立F4。新身份未分配，未发生成/运行/发布授权，当前SetLengthUnit仍不可用于生产。旧92及不可用91源码复制指示只作历史；原19桌面门禁与framebuffer/物理显示继续分列。

[完整候选004源码](../capability-evidence/diagnostics/af-final87/direct-current004-source-verification.json)已精确重放通过专项的反馈004来源，1694输入/54项目及全部摘要一致，Plan通过；前驱实际全局ListTests两配置各7473，保留原7463+10，排原精确24后预期各7449。其后已取得新F1487418 scope：本run双配置生产/full54构建均零警告/错误，实际发现各7473并保留原7463+10、原精确24过滤不变；[新构建/发现独立审计](../capability-evidence/diagnostics/af-final87/direct-current004-build-discovery.json)通过。原session65486已自然退出0，两配置各7449完整通过并独立审计，该范围已登记Completed Passed并正式返还；后续模型004已另行终态，见上文；SDK现取得新完整单位scope，根source/light。

更新：2026-10-16。**A–F 尚未完成。** 仅原严格 STEP 的精确 24 项和 G（实机、安装及交付）按用户授权延期；其他失败和未验收项继续处理。

[反馈004双配置实测](../capability-evidence/diagnostics/af-final87/direct-feedback004-type-selection-verification.json)已完成固定401生产solution/full54两配置构建，全部零警告/错误；原20类专项各412/412、零失败/跳过，原402名称/次数保持并新增准确10例。实际native62、SDK13、共享17生产DLL及MessagePack3.1.9两配置app/test磁盘资产已核对，103重放引用另存。只在Build/Focused范围登记Passed，当前修复的完整回归、原八轮模型和窗口/性能仍未验收。SDK已获新正式返还，可先做修复后的whole-owner native26/managed57，根仅source/light准备当前004。

[MessagePack3.1.9修复](MESSAGEPACK_319_UPGRADE.md)：新`af-feedback-003`真实Release核心编译exit0/零代码错误，但因3.1.8新增5个NU1902被原零警告门禁拒绝，未继续专项。首次锁恢复仍有8独立探针旧引用而被审计拒绝，未应用；第二次补齐全部9直接引用后固定401恢复零警告/错误，17语义锁及3准确公开包已独立核对，另17份格式化锁未应用。DependencyRestore范围已通过；后续反馈004双配置构建/专项通过，完整存储回归仍待运行。

[原模型003终态](../capability-evidence/diagnostics/af-final87/direct-provider003-verification.json)已自然结束并独立审计：工程图2/8、工作区5/8均失败，两场景关闭资产均0，原context8192/output1024/16轮/每轮4分钟和提示/断言保持。工程图三次create缺外层type，工作区八次猜显示名称路径后执行未请求BOX；见[实际失败分析](../capability-evidence/diagnostics/af-final87/direct-provider003-failure-analysis.json)。本轮sheet4561及dimension2261字符契约原文均在真实typed/wire请求完整提交，没有view契约调用，不能声称重验旧view截断。新增type拒绝标记/requiredArguments与选择路径只读恢复反馈已进入feedback003核心Release编译，但被依赖安全警告门禁拒绝，专项未跑。SDK原whole-owner四次尝试自然失败且已独立核对，native26/managed57均NOT RUN；其后新反馈004已取得独立scope并完成双配置构建及各412专项；完整/模型仍待复验。原Provider回执的预算标签笔误另有确认，不修改原字节。

[材质直接G源码准备](../capability-evidence/diagnostics/af-final87/direct-material-source-verification.json)已固定`af-material-hosts-001`的10输入及renderer82/只读observer两项目，绑定current003两配置实际应用、每配置30/62预期身份和完整输出摘要。仅三处SDK身份/说明字面值变化，逆投影还原原始SHA；5项防篡改/原矩阵检查通过。尚未编译或运行，原82及346整图和实际面板操作继续。

[材质直接G执行入口](DIRECT_G_MATERIAL_ACCEPTANCE.md)已补齐两配置builder、独立MaterialRenderer运行与审计，保留原82/346、当前完整PNG解码及实际30/62加载身份。7项合成元数据防篡改、PS语法与缺scope拒绝只证明工具边界；实际host与renderer均未编译/运行。运行源002替代仅source的001，原工具字节保留。新`af-feedback-003`另已冻结1688输入/54项目（原模型源码保持），Plan通过；其后核心Release编译被新增依赖警告拒绝，专项未跑，原失败及17锁修复见上文，其后反馈004双配置构建/专项通过，仍不计A–F完成。

[材质82源码恢复](../capability-evidence/diagnostics/af-final87/material82-source-recovery.json)从本会话历史记录重建553行原观察器及独立props，两个原始SHA与历史记录相同，已迁入`tools/CadMaterialRendererProbe`并禁止Git换行转换。原82有序名称及346张480×320完整图的历史摘要另保留；没有恢复旧PNG字节，未编译/运行或复查当前图像，不能继承历史通过。旧材质入口仍依赖旧artifacts，不能运行；后续迁移直接G入口，原生帧缓冲、WPF应用截图和实际桌面门禁分列。

F4显式单位模板已实现四scale的未来夹具入口和事务/五world BRep/XBF原unknown保护，固定401 Roslyn隔离语法零诊断；SDK源码复核仅确认契约，无编译/native或新包资格。`.cs.txt`排除当前91构建，原失败及两次解析器设置问题保留，详见[F4记录](F4_MEASURED_EXCHANGE.md)。

Preview.93单位API缺口已由根独立核对14包、13托管包入口/反射字节及真实公开方法：只有ReadLengthUnit，没有所需SetLengthUnit；没有调用native。SDK会话继续通过生成器准备已有文档/作者事务写入口，仍仅source/light；93不继承92部分Release资格。应用仍91，F4显式单位消费者未运行，详见[F4记录](F4_MEASURED_EXCHANGE.md)。

当前单位setter生成器源码另已接收6维护/测试输入，根核对原21操作/63依赖和完整模板前缀、真实93四reader字节保持；仅增第64个setter依赖。未生成/编译/执行、新包版本未分配，不能说93已经有setter或F4已通过。

本轮实际进展：[F4材料检查](../capability-evidence/diagnostics/f4-material91/verification.json)两配置各5控制通过，三段真实往返各5实例材料匹配，actual62/13准确；原PMI/单位/层级限制保持。解析From生命周期两配置各0/27通过、27失败，均在现有只支持Bézier/BSpline的原始系数检查处拒绝，文档/资产/代次保持。原首轮缺少System.IO导入的编译失败保留，第二轮仅补显式导入、两配置零警告/错误；未改公差或把拒绝计为通过。解析支持继续实现，未纳入STEP24延期。

**用户仍在手动删除全部旧artifacts，已允许继续任务；独立G盘物理模式已恢复构建和无窗口回归。** 旧入口及自动清理继续锁定，不读写或扫描旧artifacts，不创建联接。真实 `G:\proCache\Cadoryx` 已初始化并Verify，14个local91包已按锁文件SHA512及原生基线核对恢复到持久feed，NuGet.Config已切换。见[存储与恢复说明](ARTIFACT_STORAGE.md)。SDK92资格仍失败，没有接收新版本包。

## 当前代码与依赖

[当前003构建与发现](../capability-evidence/diagnostics/af-final87/direct-current003-build-discovery.json)已独立核对：固定401生产solution/full54两配置均零警告/错误，实际发现各7463，保留原7455名称/次数并新增8；仅原精确24延期，各应执行7439。[两配置完整各7439/7439](../capability-evidence/diagnostics/af-final87/direct-current003-full-verification.json)均自然退出0且独立审计通过，实际TRX名称/次数与各7463发现减原精确24相同，零失败/跳过；两配置actual62/SDK13/共享17匹配。Release40.7067分钟、Debug40.7410分钟，95重放输入已保留，仅此范围登记Completed Passed；消费者0后已正式归还SDK；后续Provider003另取得准确scope并完成，实际失败见本文首段。[当前003后续源准备](../capability-evidence/diagnostics/af-final87/direct-current003-followup-source-verification.json)另冻结host003的13输入、恢复001的两原审计器38/29条断言及D6夹具002的4输入/原有序36；Plan与恢复的缺失/错误run-stage回执拒绝通过，未编译host/夹具、未生成模型或启动窗口。旧D6夹具001 source-only因工具与父候选变更被替代，原4输入另保留在repo evidence，非产品失败；[From003实际两夹具与36窗口源准备](../capability-evidence/diagnostics/af-final87/direct-current003-from36-source-verification.json)已从本次Release结果恢复，fixture producer PID48736与native/TRX一致；宿主和原观察器字节保持、独立运行001 Plan通过，未编译或启动窗口，BSpline扩展控制仍NOT RUN。

[直接G窗口入口源码检查](../capability-evidence/diagnostics/af-final87/direct-window-runtime-source-verification.json)已准备D6窗口001，保留原有序36、六状态及30/300秒；From独立36和阶段十状态另校验，两个span文件不能用曲面名充当label。9项轻量变异检查、PS解析、Plan及缺失/错误run-stage回执拒绝通过；未编译宿主/生成夹具/启动窗口。实际输入、整图与性能门禁分列，不能计D或A–F完成；[运行说明](DIRECT_G_WINDOW_ACCEPTANCE.md)。当前003两配置完整回归已终态，原模型、窗口及性能仍未验收。

[当前002原模型实测](../capability-evidence/diagnostics/af-final87/direct-provider002-verification.json)已自然终态并独立核对：工程图1/8失败、工作区8/8通过，原8192/1024/16/4分钟和提示/断言保持，实际62/SDK13/共享生产DLL匹配、两场景关闭资产均0。整体登记Completed Failed，不计F或A–F完成。[工程图契约截断分析](../capability-evidence/diagnostics/af-final87/direct-provider002-contract-truncation-analysis.json)确认成功view契约3054字符被aggressive上下文截为2400字符非法JSON，submission在requiredArguments内部截断，随后12次成功重复contract。schema在成功后已恢复，不能归因于仍锁定contract。最后choice=none的响应为纯文本tool markup，结构化tool_calls为空，未执行创建。

新修复源码保留实际配对成功author contract的完整原文，预算不足时由既有规则整组遗漏并提示；上下文和轮数不增加，不补身份或执行动作。新`af-feedback-002`冻结1670来源/54项目，以固定401完成生产solution/full54两配置构建，均零警告/错误；[契约保留专项两配置402/402](../capability-evidence/diagnostics/af-final87/direct-feedback002-contract-retention-verification.json)通过并独立核对，保留原394+新增8、实际62/SDK13/共享17生产DLL。该范围登记Completed Passed，65锁及4配置/精确14包重放引用已保留，清理后二进制需重新恢复/编译；原模型、完整回归尚未在该修复载荷重跑，不能继承002旧全量或工作区8/8。

当时开发根消费精确本地原生包 8.0.1-preview.91；Cadoryx 不需要 vcpkg，也没有直接引用 SDK 项目。

新源码包含有能力确认的 LM Studio 推理截断恢复。固定401完整回归已完成Release/Debug各7406/7406并独立核对；随后原预算实际模型已重跑，工程图2/8、工作区6/8均失败。候选21结果仍只证明其冻结来源。

针对上述真实失败的参数重试/最后一轮收尾修复，`af-feedback-001`现已完成固定401生产solution及完整54项目Release/Debug构建，均零警告/错误；[20类专项两配置各394/394](../capability-evidence/diagnostics/af-final87/direct-feedback-focused-verification.json)，包含新增25个场景，实际62模块/SDK13/共享17生产DLL已核对。所有12工具与原16次完成预算保持，不自动补身份或执行拒绝请求；最后一轮违规调用不执行。此前7406全量只证明旧冻结源码，本次修复已通过下述002两配置完整回归，随后模型实测为工作区8/8通过、工程图1/8失败，具体分析见上文。具体契约见[F5](F5_ACTION_FIELDS_AND_FEEDBACK_PLAN.md)。

新完整候选`af-current-002`冻结提交30bfb50的1655份来源，生产/测试1128输入与上述专项逐字节相同。[固定401完整54项目双配置构建和各7455发现](../capability-evidence/diagnostics/af-final87/direct-current002-build-discovery.json)已独立核对通过，零警告/错误；原7430清单保持，新增25，原精确24延期。[两配置完整回归](../capability-evidence/diagnostics/af-final87/direct-current002-full-verification.json)均自然退出0，各7431/7431、零失败/跳过，Release40.6765分钟、Debug41.1657分钟。真实TRX名称/次数/计数、日志、actual62/SDK13/共享17生产DLL已独立核对，该范围登记Completed Passed。73份配置/锁（含69锁，不代表69项目已构建）、精确14包及源码清单保留，删除二进制后重放需重新恢复/编译。固定清理Plan在手动锁处扫描前拒绝，未Apply。根确认消费者0后正式归还资源，SDK仅获Generator20、emitted managed codec及原生组件有限验证窗口；其后新的精确`af-provider-002/Provider`回执已用于上述模型实测；原-1状态enum不符被入口拒绝，SDK另落-2后才请求模型，两份原字节/拒绝均保留。

解析From源码补了全域区间细分、取消/预算保护，以及圆/椭圆谐波投影和非退化检查。独立快照 `af-direct-001` 已完成Release测试项目及依赖构建，零警告/错误，36个数学测试实际全部通过；这是稳定SDK10.0.402的补充检查。原固定10.0.401现已按官方SHA512恢复至G盘，后续使用它重跑。生产通用限制面策略接缝已编译，local91仍执行原系数守卫；新解析材料路径、SDK草稿和Circle/Ellipse原生投影仍未接入，旧27项失败保持。

同一快照的现有From/Until与通用曲面回归 **142/142通过**，零失败/跳过；包括48个产品生命周期/原子拒绝场景。实际testhost已独立观察62个原生模块，路径与包哈希匹配；输出13个managed SDK DLL也逐包匹配。与数学36项无重叠，合计178项补充检查；恢复及检查证据不代表固定401两配置全量或解析27通过。

新增[参数映射专项](../capability-evidence/diagnostics/af-final87/analytic-phase-map-verification.json)以固定401完成Release/Debug各29/29：实际canonical ellipse相位回原始u、完整区间减法舍入、图像误差合并公差及篡改拒绝。源码链接到友元数学测试程序集，基底为独立保留的91 Kernel/Db；没有重建完整生产Kernel、新owner reader仍是排除的草稿。SDK显式短时交回/根测试后交回的资源记录均已保存，不把专项通过写成解析27或A–F完成。

## 已有证据与适用范围

当前独立G候选 `af-current-001` 已以官方固定401完成生产solution及完整54项目Release/Debug构建，四次均零警告/错误；两配置实际发现各7430。[两配置实际完整回归](../capability-evidence/diagnostics/af-final87/direct-current54-full-verification.json)均自然退出0，各7406/7406、零失败/跳过；仅原精确STEP24延期未执行。真实TRX名称/次数/计数、日志SHA、完整SDK13/62及actual62模块、共享17生产DLL均已独立核对。1636冻结源码和原三份模型源码保持。[构建与发现记录](../capability-evidence/diagnostics/af-final87/direct-current54-build-discovery.json)保留原50+4范围。当前模型、窗口/性能/完整交换和原解析27仍未完成，不能写成A–F通过。

该run已按实际完整回归范围登记Completed Passed；69份锁/配置重放输入（含65份冻结源锁文件，不代表65项目均已构建）已另行保留，精确源码重放1636/54/4也已验证但未重建。固定清理Plan在手动锁处停止，未扫描或Apply。全量自然终态、独立审计和实际消费者0均确认后，已保存grant-bound显式返还并通知SDK先执行冻结source3端盖诊断两配置；此后根不并发重作业，等待新的Provider/Performance run返还。入口与重放见物理路径说明。旧性能入口曾只读一次目录属性的锁顺序问题已保留并修复，见[定向检查](../capability-evidence/diagnostics/artifact-retention/powershell-prealias-lock-verification.json)，不将其改写为完全未访问旧入口。

最新[有限解析投影专项](../capability-evidence/diagnostics/af-final87/finite-analytic-projection-verification.json)：固定401两配置各9/9，实际候选93边界owner、完整ellipse/直线基底、有限边范围/方向、逐环outer/hole构造通过；215冻结输入和各84实际原生模块已核对。首轮2项IsSame规则失败与后续修正保留；生成几何对应不等于历史引用映射。当前仍是隔离source-linked消费者，没有重建生产Kernel或接收93最终包，原解析From27结果不变。

| 对象 | 实际结果 | 限制 |
|---|---|---|
| [当前001实际模型](../capability-evidence/diagnostics/af-final87/direct-current54-provider-verification.json) | 工程图2/8、工作区6/8，均在16轮上限失败；关闭资产均0 | 原8192/1024/16/4分钟、原提示/断言保持，HTTP/typed失败/实际62均已独立核对。新恢复没有收敛整套流程 |
| [候选21完整回归](../capability-evidence/diagnostics/af-final87/candidate21-full-verification.json) | Release、Debug 各7334/7334，零失败/跳过；原7358发现减精确24，actual62匹配 | 冻结1596来源/54项目；不代验新增恢复源码。原Debug1中断原因未知，现场保留，实际通过的是Debug2 |
| [候选21相关专项](../capability-evidence/diagnostics/af-final87/candidate21-focused-verification.json) | 两配置各325/325 | 与完整回归有重叠，不相加 |
| [曲线FromUntil生命周期](../capability-evidence/diagnostics/af-final87/candidate21-curved-lifecycle-verification.json) | 两配置各18/18；3操作×Bézier/BSpline×盘/环/岛，实际生产DLL及62原生已核对 | 证明这些受限Near场景的命令、重放、撤销重做、保存重开和清理；不能推广到任意解析/Far/加权/周期面。独立探针构建有MSB3277警告，应用54项目构建为零警告 |
| [候选21实际模型](../capability-evidence/diagnostics/af-final87/candidate21-provider-verification.json) | 工程图2/8、工作区5/8，均失败；资产关闭后0 | 原8192上下文、1024输出、16工具轮、每轮4分钟保持；原始HTTP、截断及工具拒绝保留 |
| [新增推理恢复专项](../capability-evidence/diagnostics/f5-reasoning-recovery/verification.json) | 两配置各47项通过，原40项名称/次数保持；只占原一次恢复额度 | 原失败请求仅增加reasoning_effort=none后实际40 token给出合法contract，但没有执行工具；不等于八轮流程通过 |
| [local91外部交换](../artifacts/f4-occurrence-external91-1/external-verification1.json) | Source→FreeCAD→Returned实际三阶段已观察 | 两配置三段各5实例的原生坐标材料多重集已匹配；返回层级变化、PMI维度/公差/基准各1→0，身份、样式、物理单位与完整互操作仍未证明 |

## 当前 SDK 资格与资源

[001真实模型失败分析](../capability-evidence/diagnostics/af-final87/direct-provider-001-failure-analysis.json)：工程图第3轮14次`inspect_sources`均缺stateId、多id，被原解析器拒绝，未成功检索或创建尺寸。工作区第7轮调用29已打开原要求的source文件，最终请求仍保留成功回执，随后读取11个document区域耗尽轮数，不能归因于open回执丢失。调用18/26是第6轮打开已保存文件的no-op，不能误说第7轮重复打开source。下一修复聚焦参数/schema约束及显式工作区工具路由，不延长预算，不替模型自动填身份或执行动作，也不再只加恢复提示。

[单位writer grant](../artifacts/d8-authored-unit-sdk-grant1/grant.json)仅允许在qualified91基线上隔离完成已有文档的`XdeMetadataContext.SetLengthUnit(double)`生成、资格与本地14包；不混其他整体迁移。

候选92预留 ABI1.124/bridge0.139.0。首轮测试参数重复导致构建失败已保留；Release实际runtime仍有两项原CY初画面未在10秒内稳定失败；SDK报告后续协调器也已自然失败结束，资格仍未通过。已收到并核验grant-bound显式返还，全部reserved=false且零相关作业；根恢复qualified91验证，SDK下轮重作业需重新协调。没有接收92包，生产依赖仍91。

SDK持有 `cadoryx-analytic-owner-direct-g-001` 独占lane，候选Preview.93/ABI1.125/bridge0.140.0的vcpkg Main原生两配置已链接。根独立核对旧91托管调用新桥的两配置14项单位观察、各2次dispose，以及84完整载荷、53加载子集和PE41567保留旧41550。修复reader枚举名后，真实source-linked消费者两配置各3/3（含载荷身份）通过，7根源码/数学基底/各13SDK托管及84实际原生模块已核对；完整209输入中208不变，唯一测试后清理配置部署新增6个保护组；原/新字节、唯一JSON差异和原preparation已独立复核，未冒称全部未变。原91源码冻结缺失、新隔离来源、早期外部SDK核心专项及接入边界见[D8](D8_ANALYTIC_FROM_IMPLEMENTATION.md)。

SDK报告Main Release完整Runtime2473中2454通过/19 DXGI Acquire超时失败（成功帧数未记录，首帧归因未证实）/0跳过，桌面状态与重验仍待完成，Cold/headless继续。**没有接收最终93包、切换应用或宣布A–F完成。**

随后两CY定向诊断实际5项中3通过/2失败/0跳过；根复核真实TRX、退出1和两份Acquire记录，均为首次attempt1、success0、completed0，未以缓存通过。本轮两个CY的首次无帧已证实，不能倒推原19失败的阶段。84实际模块哈希匹配；抽样窗口Default/visible/未cloaked及输出attached不能证明显示器亮屏或根因。相同条件下不重复窗口，完整资格继续等待真实桌面条件确认；无桌面工具准备可继续。

SDK后续统一检查点由根复查37个引用SHA、Main/Cold×R/D各2460项真实TRX（原2454通过名称/次数保留+6协议）及各84实际模块；原19桌面用例未运行，仍未通过。用户要求熄屏后使用应用直接截图，现40张320×320渲染目标PNG解码、20组direct/legacy逐字节一致、7种唯一画面已全部直接查看；不要求开屏/前台，不替代桌面合成门禁。真实14候选包与保留完整13/84清单已逐包检查，**仅内容检查，未接收为应用依赖或宣布完整SDK资格**，公共/干净消费者与交付元数据仍分列。候选仍在SDK自有G目录，根保持91。

SDK93元数据检查点3另由根核对9份引用、2885冻结输入、84完整原生清单与14候选包字节、135个SBOM组件及依赖引用闭合、37份内嵌原始许可证文本。SDK离线schema验证结果和schema字节已核对；根自带Python缺少jsonschema，未独立重跑schema，不能把本项写成根schema通过。当前包notice仍覆盖22份、最终刷新/公共消费者/完整SDK及应用资格未完成。首次根审计误按name读取实际path格式的identity行已保留并修正，只是审计器假设错误，没有接收包或改应用依赖。

SDK新组件复核由根核对冻结8工具、完整生成父体/namespace-only重建、真实TRX32（原28+新4）的displayName→方法/12组Theory/definition/entry/execution/codeBase/storage/程序集摘要；固定401两配置构建零警告/错误。原生affine/speed两配置实际编译链接运行通过；根重跑冻结Fraction/Cox/Bernstein审计，各8组getter、合计34个closed leaves，并用真实C0数据重验错误span拒绝。selected-provider97只作输入清单，实际模块来源、CABI→托管owner、whole-owner/lifetime及原命名空间产品构建均NOT RUN，生产仍91。SDK已明确交回当前003完整回归资源，仅做源码/轻元数据。

## 下一步与未验收项

SDK限定窗口最新Generator20两配置专项已由根独立核对通过，固定401、零编译警告/错误，3621归档来源/3644引用及实际TRX与程序集耦合均核对；首轮资源长路径复制失败保留，缩短缓存后的新run才通过。affine/speed/whole-owner源码栈106副本及16证据摘要也已核对。这些仍是Generator/源码证据，生成codec、新C++及真实proof回执数值审计未接收，生产仍91；根已完成Provider002实测，af-feedback-002 Build/Focused已完成并正式交回SDK继续剩余codec/native有限组件；随后当前003全量两配置各7439通过；Provider003另取得scope并实际失败，现已正式返还SDK继续whole-owner真实组件，根仅source/light。

1. 继续通过独立G物理路径推进A–F；精确local91包与官方10.0.401已恢复，资源状态重新保存在 `.local/sdk-coordination`，旧入口保持锁定。手动删除结束后另按[恢复顺序](ARTIFACT_STORAGE.md)核对并建立联接，不静默切公共包。SDK完成新原始解析/边界owner、实际投影及完整资格，并明确返还资源；返还与资格成功分开核对。
2. 当前qualified91两配置各7406旧源码全量已通过，原模型随后2/8和6/8均失败。参数重试/收尾修复已完成新源码54项目双配置构建及各394专项；新完整候选002[两配置完整7431/7431](../capability-evidence/diagnostics/af-final87/direct-current002-full-verification.json)已独立核对且登记Completed Passed，随后原预算模型工作区8/8通过、工程图1/8失败；契约截断修复已通过新54项目双配置构建及各402专项，当前003完整回归两配置各7439通过，原模型003工程图2/8、工作区5/8均失败；type/schema及选择路径反馈已通过feedback004双配置各412专项和当前004各7449完整回归；原模型004已实际复验为工程图2/8失败、工作区8/8通过；嵌套author字段反馈是下一源码修复项。固定MiniPC直接2×20及真实生产打开2次仍独立待跑，保留6482ms/1800s/900s/完整PNG条件。SDK source3诊断已实际完成，Cylinder face8两条BSpline6原边被旧Project整体拒绝；显式原系数owner组合器各12项管理组件测试已核对，但生成包装层/原生getter/新投影尚未可用或接入生产。新SDK资格和应用验收继续分列。
3. D8解析From27两配置全部失败，需要扩展解析面完整分支/材料证明；不能删除系数守卫后直接声称支持。显式单位夹具仍等待合格writer包。F4材料比较及五控制已两配置通过，但不证明装配/面身份、单位、PMI等价，见[F4](F4_MEASURED_EXCHANGE.md)。
4. D6完整36窗口矩阵仍只有历史2/36；原观察器有历史编译。新直接G盘原观察器构建入口已在`af-window-hosts-002`冻结13输入，[原观察器及D6生成入口](../capability-evidence/diagnostics/af-final87/direct-fixture-host-runner-source-verification.json)16项host源/载荷元数据及6项夹具结果元数据检查通过；自身DLL和完整输出清单在编译时固定，尚未编译六个host或启动窗口。旧001仅source准备已被替代，原输入及14项检查可重放，不是产品运行失败。[D6原生成器及36矩阵](../capability-evidence/diagnostics/af-final87/direct-d6-fixture-source-verification.json)另已恢复精确源码和项目字节，8身份检查通过，尚未原生生成新6夹具，不声称旧ZIP恢复。[当前002 From36准备](../capability-evidence/diagnostics/af-final87/direct-current002-from36-source-verification.json)采用本次Release真实2夹具，观察器字节与此前准备相同，未编译或运行；不混入原D6。真实恢复/主壳矩阵、图像复查、IME、材质UI、当前性能及物理输入/显示仍待验收。开始桌面输入前提示用户。
5. [A–F跟踪](AF_IMPLEMENTATION_TRACKER.md)及[产品规划第4、5节](CAD_PRODUCT_GAPS.md#4-推荐怎么做下一步)保留全部原范围。历史已验子批A4/B17/C5/D5/E4/F5g不等于六大批完成。

[恢复入口与生命周期源码检查](../capability-evidence/diagnostics/af-final87/direct-host-lifecycle-source-verification.json)修复Completed证据不能只读复核的问题；prepare/编译/原生生成仍必须Active，且完成回执需受控路径和准确摘要。共享39+恢复投影6共45项纯元数据检查及4份PS解析通过；两原审计器38/29条断言AST保持，新的Recovery运行入口尚未实际Plan或运行。原host002/From002只有未编译source准备，因工具摘要改变被替代，32输入/工具归档及旧20项元数据重放保留；不是产品运行失败。后续使用新host003/From003并绑定当前003真实载荷，旧原生清理Plan仍手动锁扫描前拒绝，未Apply。

## 提交与清理

`82c3ecf`保存当前实际模型结论、契约截断修复及两配置各402专项。新[完整候选003源码准备](../capability-evidence/diagnostics/af-final87/direct-current003-source-verification.json)冻结该提交的1670来源/54项目，全部源码摘要与已测feedback002一致，Plan通过；其后新D5752F回执已用于Build/Discover，双配置各7463发现已独立核对，两配置完整各7439/7439已自然通过并独立审计；后续原模型003已独立运行并失败。SDK现持有whole-owner组件lane，根源码修复待新Build/Focused返还；不继承旧资格。

`8091ea9`保存当前002双配置全量及原D6生成器/六host源码入口检查点。随后[From002窗口构建入口](../capability-evidence/diagnostics/af-final87/direct-from002-host-source-verification.json)已绑定原36有序矩阵、两份当前产品夹具、两配置实际应用与构建配置；4元数据检查/PS解析/Plan及缺失或错误run-stage回执拒绝通过。尚未编译或启动窗口。固定旧原生清理工具Plan再次在手动锁处扫描前拒绝，未Apply；源码/夹具/日志保留，不访问旧artifacts。

旧批量清理已按用户要求停止。手动删除量未知；不再依据目录消失推算工具删除量。历史独立核对的根批次1–2为124目录/7688文件/12.58GiB逻辑长度，SDK先前为4554文件/约1.21GiB；后续额外根批次未独立汇总，SDK扩大清理阶段未执行Apply。307.147GiB只是清理前快照。此前旧obj/.pyc拒绝记录不被新工具绕过，后来受限native范围成功也不覆盖旧拒绝。

新配置、初始化及按登记build整目录清理工具见[README](../tools/ArtifactRetention/README.md)。物理G根已初始化，直读模式53项隔离检查通过；尚未建立旧入口联接，也未执行生产清理。检查点仍调用Plan，但手动锁存在时清理全流程拒绝，保留该结果；解除后重新Plan/核对/Verify/显式Apply，至少保留每类最新四个、活动/固定及最近通过候选。持久包和证据排除，旧二进制清理后重放需恢复/编译。

后续修复了验收Python的G盘联接路径处理，并给候选准备/冻结、恢复发现、local91接收四入口加存储/手动锁守卫。[10项隔离检查](../capability-evidence/diagnostics/artifact-retention/python-junction-verification.json)通过，未执行CAD构建、接收新包或验收当前载荷。

最近已提交检查点包括 `e9c4b0a`（恢复发现/SDK门禁）、`368afc1`（SDK旧清理核对）、`2c38c53`（307GiB清点）、`46c6c7e`（根native批次1–2实际核对）。清理工具/文档形成下一个独立检查点；本轮未推送。

清理前详细状态保存在Git提交 `46c6c7e:docs/STATUS.md`；更早历史见[历史索引](history/README.md)。受跟踪结论保留，原始载荷若被手动删除，需要重新恢复，不能将历史结果冒充当前可重放性。
