# tools 目录各项目的状态（2026-11-25/26）

受跟踪的 tools 项目共 **54** 个（旧表写 53，漏数 1 个）。它们都不在 `Cadoryx.slnx` 里，不影响应用和测试。
迁移前不带任何输入时只有 3 个能编译（旧表是静态检查，没有逐个编译）。现在 **54 个全部 Release 编译通过，0 错误、0 警告**
（`scripts/build-tools.ps1 -Locked`，锁文件还原）。没有删除任何项目。

```
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-tools.ps1 [-Filter *Thread*] [-Locked] [-Csv 结果.csv] [-LogDirectory 目录]
```

脚本只编译，不运行探针、不开窗口；写成 Windows PowerShell 5.1 兼容，只在 5.1 上运行过。候选项目会先编译 `Cadoryx.Tests.Integration`。

## 做了什么

- 旧原生绑定的 `using` 换成 `Cadoryx.NativeOcct.*` 和 `OCCT.Wrapper` 的类型；应用代码搬过命名空间的，补上新的 `using`。没有改应用代码。
- 原来要求 `-p:FrozenCadoryx` / `-p:CandidatePayload` / `-p:CandidateTests` 的项目，现在不传时引用当前应用项目（`tools/ProbeNative.props`、
  `ProbeApplication.props`、`ProbeDesktop.props`、`CandidateBuild.props`、`CandidateTests.targets`）；传了仍用冻结的程序集
  （本次没有冻结产物，这条路径没有验证）。
- “加载了 62 个原生库、13 个 SDK 程序集”这类旧包布局的检查，换成 `tools/ProbePayload.cs`：按包里 `occt/manifests/*.json` 的 SHA-256
  核对托管程序集和本进程真正加载的原生库，并要求都来自探针自己的目录。数目不再写死。
- 链接的测试源改指 `Cadoryx.Tests.Unit` / `.Integration` / `.Shared` 的现在位置。
- 三个 `NuGet.Config`（DirectionalProjectionConsumer、GeneralSurfaceKernelCandidate、SurfaceCoefficientProbe）指向已删除的 artifacts feed，
  移除后用仓库的；FiniteSurfaceBranchCandidate 共用的 4 个锁文件换成每个项目一个。

## 运行中发现的应用缺陷（没有改，应用代码不在本任务范围）

`Cadoryx.NativeOcct` 里有三处把 `TCollection_ExtendedString` 直接 `ToString()`：`Xde/XdeDocument.cs:252`（名称）、
`Xde/XdeDocument.Assembly.cs:98`（注释）、`Xde/XdeDocument.Metadata.cs:57`（图层）。p75 的这个类没有覆盖 `ToString()`，得到的是类型名。
实测用当前内核导入 `rotated-colors.step`，零件、子装配和实体的名称都是 `OCCT.TCollection_ExtendedString`。
`ToExtString()` 和 `ToUtf8()` 实测返回正确文字（含中文）。下表 `MulticopyHistoryProbe` 的 4 项和 `OcctCapabilityProbe` 的 2 项失败都由此引起：
在临时目录的源码副本里把这三处改成 `ToExtString()` 后，两个探针全部通过。

**2026-11-26 已在应用里修复**（`ImportedNamesTests`，修复前失败、修复后通过），两个探针重跑全部通过。合并后的 54 个工具工程重新构建，全部 0 错误 0 警告。

## 各项目

“运行”指无人值守的控制台或测试运行，输出在临时目录，没有提交。窗口项目按要求只编译。

| 项目 | 编译 | 运行 |
|---|---|---|
| `AgentConnectionProbe` | 通过 | 没有运行：要连 Codex 账户或 LM Studio 服务 |
| `AgentSelectionContextTests` | 通过 | 测试 69/69 通过 |
| `AnalyticalOffsetNativeProbe` | 通过 | 111/111 通过（加了 `--beside-tests`：本机有别人的测试在跑；默认仍拒绝与测试同时运行） |
| `AnalyticalOffsetProbe` | 通过 | 190/190 通过 |
| `BoundedThreadDrawingProbe` | 通过 | 没有运行：输入见注 1 |
| `CadAgentWorkflowProbe` | 通过 | 没有运行：要模型服务 |
| `CadAgentWorkflowProbeRawTransport` | 通过 | 没有运行：要模型服务。默认用 `CadAgentWorkflowProbe/Program.cs` 的 `RAW_RESPONSES` 分支（就是 `generate.py` 的两处替换），仍可传 `RawProgramSource` |
| `CadFiniteSurfaceWindowProbe/WindowHost` | 通过 | 只编译：窗口 |
| `CadMaterialDesktopProbe/MaterialDesktopObserver` | 通过 | 只编译：窗口的启动钩子 |
| `CadRecoveryWindowProbe/MainStatusRecovery` | 通过 | 只编译：窗口的启动钩子 |
| `CadRecoveryWindowProbe/ViewportRecovery` | 通过 | 只编译：窗口 |
| `CurrentCadCandidate/MainStatusRecoveryRevision` | 通过 | 只编译：窗口的启动钩子 |
| `DirectionalProjectionConsumer` | 通过 | 16/16 通过。链接的 SDK 示例源随 artifacts 删除，按 Program.cs 检查的契约用 ProjLib 重写成 `SingleSplineEdgeProjection.cs` |
| `EndpointCurvatureProbe` | 通过 | 22 项通过 |
| `ExchangeFixtures` | 通过 | 生成成功（输出到临时目录，没有覆盖仓库夹具，也没有与它们比对） |
| `ExchangeOccurrenceProbe` | 通过 | make、inspect、compare-material、material-controls、export-step 都成功（其中的名称和图层受上述缺陷影响）；`declared-material-controls` 没有运行（只接受 G 盘新目录）。见注 2 |
| `ExchangeSemanticTests` | 通过 | 测试 11/11 通过 |
| `FiniteContactProbe` | 通过 | 没有运行：输入见注 1 |
| `FiniteSurfaceBranchCandidate/KernelBranchCandidate`（第 1 版） | 通过 | 库 |
| `FiniteSurfaceBranchCandidate/BranchTests` | 通过 | 315 项：168 通过、147 失败，失败都是候选本身的，见下节 |
| `FiniteSurfaceBranchCandidate/revision2/KernelBranchCandidate` | 通过 | 库 |
| `FiniteSurfaceBranchCandidate/revision2/BranchTests` | 通过 | 315 项：171 通过、144 失败，失败都是候选本身的，见下节 |
| `FiniteSurfaceBranchCandidate/revision3/KernelBranchCandidate` | 通过 | 库（没有测试项目） |
| `FiniteSurfaceBranchCandidate/revision4/KernelBranchCandidate` | 通过 | 库 |
| `FiniteSurfaceBranchCandidate/revision4/BranchTests` | 通过 | 315 项：243 通过、72 失败（都是候选不支持的通用曲面和双面终止），见下节 |
| `FiniteSurfaceFarProbe` | 通过 | 72 通过、18 失败，退出码 1。失败的正好是 18 个 `raw-full-near`；候选的 README 早就写明有 18 个原生对照失败 |
| `FiniteSurfaceProbe` | 通过 | 没有运行：输入见注 1 |
| `GeneralSurfaceKernelCandidate/Abstractions` | 通过 | 库：当前源码 |
| `GeneralSurfaceKernelCandidate/Kernel` | 通过 | 库：当前源码 |
| `GeneralSurfaceKernelCandidate/Consumer` | 通过 | 24/24 通过 |
| `GeneralSurfaceKernelCandidate/Tests` | 通过 | 测试 424/424 通过 |
| `InspectionDocumentIdentityCandidate/ManagedFeedbackProbe` | 通过 | 185/185 通过，没有加载原生库 |
| `LmStudioTransportTests` | 通过 | 测试 47/47 通过 |
| `M10AssemblyProbe` | 通过 | `rotated-colors.step` 通过，2 个基准 |
| `MixedContactGeometryProbe` | 通过 | 64 个样本通过 |
| `MixedContactProbe` | 通过 | 没有运行：输入见注 1 |
| `ModeledThreadDrawingProbe` | 通过 | 没有运行：输入见注 1 |
| `MulticopyExchangeProbe` | 通过 | `rotated-colors.step` 和上面生成的 `source.xbf` 成功 |
| `MulticopyHistoryProbe` | 通过 | 16 项全部通过（2026-11-26，名称缺陷修复后）|
| `OcctApiUsageAudit` | 通过 | 20 个程序集，518 个类型、2409 个成员。识别对象从旧原生绑定改为 OCCT.Wrapper |
| `OcctCapabilityProbe` | 通过 | 主运行全部通过（2026-11-26，名称缺陷修复后）；另外 11 个模式此前全部通过。见注 3 |
| `OffsetWorkflowProbe` | 通过 | 没有运行：输入见注 1 |
| `SketchProbe` | 通过 | `m4s1-sketches.cadoryx` 通过 |
| `SlidingContactGeometryProbe` | 通过 | 64 个样本通过 |
| `SlidingContactProbe` | 通过 | 没有运行：输入见注 1 |
| `StorageBench` | 通过 | 三种规模和 `--settings-only` 都成功（机器有其他负载，时间不作为性能结论） |
| `SurfaceCoefficientProbe` | 通过 | 完成（只记录观察，本来就不是验收） |
| `SurfaceTerminationProbe` | 通过 | 4 项通过 |
| `TestHangWatch` | 通过 | 没有运行：要一个正在跑的测试进程 |
| `ThreadDrawingProbe` | 通过 | 没有运行：输入见注 1 |
| `ThreadHelixProbe` | 通过 | 默认 4 项通过；profile 32/32 通过，finite-history 通过；history（无限底孔）2 项失败，与 `docs/C5_MODELED_METRIC_THREADS.md` 保留的失败一致；boundary 12 项里前 4 项（M8，余量 0 和 1e-7）通过，第 5 项（余量一个螺距）39 分钟没有结束，停止，其余没有运行；第一次运行也停在这里（15 分钟） |
| `ThreadHoleProbe` | 通过 | 16 项通过。清点改看 2D 曲线加曲面的构造函数，新包装器有这个接口 |
| `ThreadProjectionProbe` | 通过 | `modeled-m6-left-blind.brep` 的 identity 通过，272 秒；rotate、center 没有运行 |
| `ViewerCapabilityProbe` | 通过 | 清点 30 个类型、23 个托管包装程序集。查看器换成应用的 `NativeViewer` |

注 1：这 8 个读真实窗口作者写出的 `.cadoryx`（`finite-*`、`mixed-*`、`sliding-*`、`surface-*`、`thread-*`、`thread-modeled-*`、`loop-accepted-*`）。
旧文件随 artifacts 删除；生成它们的窗口冒烟还在（`Cadoryx.wpf/Diagnostics` 里相应的 SmokeRunner，文件名一致），但要开桌面窗口，没有运行。
没有用合成文件冒充窗口证据，所以这些探针的运行时行为没有验证。独立工作进程优先用构建目录里的 `Cadoryx.Cli.exe`，没有才用 `Cadoryx.wpf.exe`。

注 2：应用的 PMI 读取只给种类、数值、公差和基准字母，旧 SDK 还给语义名、标签条目和图示，所以这些观察字段减少了。文档长度单位应用不读，
探针用 `UnsafeAccessor` 取 `XdeDocument` 的原生文档。`AuthoredUnitFixture.cs.txt` 仍是不编译的历史源。

注 3：旧 SDK 的参数化文档（`ParametricDocument`）没有对应物，`parametric-transform-selection` 改为用应用的
`ShapeHistoryModeling.Transform` 历史跟踪同一个面。三个 viewer 契约改查 `NativeViewer`。

## 有限曲面候选

四个版本和通用曲面候选原来编译的是冻结快照，快照已不存在。现在以当前内核源码为底：

- `FiniteSurfaceBranchCandidate`：候选自己的拉伸、分支域、覆盖、起始材料文件替换当前文件，其余用当前内核；第 1 版补一个当前双面拉伸需要的
  `FiniteSurfaceMeasure`（候选自己不调用）。候选早于通用曲面和双面终止，所以这两类测试会被候选拒绝，不是迁移问题。
- 运行的是名称含 `FiniteSurface` 的 315 项（解析分支 144 项用候选目录里的副本）。第 1 版失败 147 项：解析分支 75 项，
  与 README 记录的第 1 版失败数相同；另外 72 项是 `FiniteSurfaceFromProductTests` 48 项和 `GeneralFiniteSurfaceProductTests` 24 项。
  第 2 版失败 144 项（解析分支 72 项加同样的 72 项）；第 4 版解析分支和其余 99 项共 243 项全部通过，只剩同样的 72 项。
- `GeneralSurfaceKernelCandidate`：其内容早已进入应用，Abstractions/Kernel 就是当前源码的另一次编译，Consumer/Tests 用它代替应用的内核。
  原来的 `drafts/` 历史草稿不属于任何项目，写的是旧原生绑定，2026-11-26 已删除。

## 没有做的

- `tools` 里的 `.ps1` / `.py` 流程脚本没有改：大多写死已删除的 artifacts 路径、旧包和 net10.0 输出路径，本机也没有 Python。
  其中针对旧原生绑定 SDK 的脚本 2026-11-26 已删除，不能再运行。
  `scripts/benchmark-storage.ps1` 和 `scripts/verify-sketch.ps1` 用的输出路径保持有效（两个脚本本身没有运行）。
- 原来的 `CadMaterialRendererProbe/Original82.cs.txt`、`FinalCadAcceptance/drafts`、`GeneralSurfaceKernelCandidate/drafts`、`NativeCappingAdapter`
  和 `integrations/` 下的旧布尔历史接入材料不编译，写的是旧原生绑定，2026-11-26 已删除。
- 没有开任何窗口，没有启动 `Cadoryx.wpf.exe`。
