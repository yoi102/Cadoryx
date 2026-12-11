# tools 目录各项目的状态（2026-11-25/26，2026-12-11 更新）

受跟踪的 tools 项目共 **55** 个（2026-11-26 时 54 个，之后加了 `OwnerRegistryRaceProbe`；更早的旧表写 53，漏数 1 个）。它们都不在 `Cadoryx.slnx` 里，不影响应用和测试。
迁移前不带任何输入时只有 3 个能编译（旧表是静态检查，没有逐个编译）。2026-11-26 时 **54 个全部 Release 编译通过，0 错误、0 警告**
（`scripts/build-tools.ps1 -Locked`，锁文件还原）。没有删除任何项目。2026-12-11 的状态见下一节。

```
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-tools.ps1 [-Filter *Thread*] [-Locked] [-ArtifactsPath <G盘目录>] [-Csv 结果.csv] [-LogDirectory 目录]
```

脚本只编译，不运行探针、不开窗口；写成 Windows PowerShell 5.1 兼容，只在 5.1 上运行过。候选项目会先编译 `Cadoryx.Tests.Integration`。

## 2026-12-11 修复锁文件和两个螺纹探针

11-27 的几次提交改了 tools 引用的项目和源文件，tools 没有跟着更新；升级到 preview.18 时（`docs/AF_RESUME_PLAN.md` 9.65）整体编译，55 个里有 22 个不通过。其中 11 个已修好：

| 项目 | 原因 | 改动 |
|---|---|---|
| `AgentConnectionProbe`、`AgentSelectionContextTests`、`CadAgentWorkflowProbe`、`CadAgentWorkflowProbeRawTransport`、`CadFiniteSurfaceWindowProbe/WindowHost`、`CurrentCadCandidate/MainStatusRecoveryRevision`、`FiniteSurfaceFarProbe`、`InspectionDocumentIdentityCandidate/ManagedFeedbackProbe`、`LmStudioTransportTests` | 11-27 起 `Cadoryx.Agent`、`Cadoryx.AI.LmStudio`（06e480f2）和 `Cadoryx.CommandLine`（8e66a546）引用 `Cadoryx.Db`，锁文件没有跟着更新，锁定还原报 NU1004 | 重新生成 9 个锁文件。只多了对 `Cadoryx.Db` 的项目引用，没有一个包的版本或内容哈希变化；还原之后没有编译错误 |
| `ThreadHelixProbe`、`ThreadHoleProbe` | 11-27 起（c47f3a6a）链接的 `NativeMetricThreadTool.cs`、`NativeHoleInspector.cs` 用 `Cadoryx.Db` 的 `CadMessage` 写拒绝原因 | 把 `Cadoryx.Db/CadMessage.cs` 和 `Identity.cs`（`CadValidationException` 在里面）也链接进来。不用项目引用：两个探针运行时检查旁边没有应用 DLL（`ProbePayload.RequireNoApplication`），引用项目会把 `Cadoryx.Db.dll` 复制到旁边，一运行就会被拒绝 |

- 从全新目录锁定还原、Release 编译，除下面 11 个以外的 44 个项目全部通过，0 错误 0 警告。
- 运行过的：`ThreadHoleProbe` 16 项、`ThreadHelixProbe` 默认 4 项和 profile 32 项、`ManagedFeedbackProbe` 185 项、`AgentSelectionContextTests` 69 项、`LmStudioTransportTests` 47 项，全部通过，数目和下表相同。其余 6 个只编译，没有运行（需要模型服务或窗口；`FiniteSurfaceFarProbe` 也没有重跑）。
- 没有动的 11 个：`FiniteSurfaceBranchCandidate` 的 7 个和 `GeneralSurfaceKernelCandidate` 的 4 个。它们默认从 `Cadoryx.Tests.Integration/bin/<配置>/net11.0` 取应用程序集，编译输出用 `--artifacts-path` 放到别处时那里没有文件，`CandidateBuild.props` 按设计报错停止；这时要用 `-p:CandidatePayload=` 指定目录。这次没有编译它们。
- 2026-12-11 架构解耦后二次刷新：`scripts/build-tools.ps1` 增加 `-ArtifactsPath` 支持；`CadAgentWorkflowProbe` 与 `CadAgentWorkflowProbeRawTransport` 显式补充对 `Cadoryx.AI.LmStudio`、`Cadoryx.Agent.Codex` 的直接项目引用并刷新 5 个锁文件（移除已删除的 `Cadoryx.wpf.Controls` 与 `MessagePipe` 传递项）；全仓开启 `TreatWarningsAsErrors=true` 后，除上述 11 个历史候选项目外的 44/44 个工具工程锁定还原并 Release 编译通过（0 错误、0 警告）。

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

“运行”指无人值守的控制台或测试运行，输出在临时目录，没有提交。2026-11-26 起窗口项目和读窗口文件的探针也在隐藏桌面上运行过，见“2026-11-26 隐藏桌面上的运行”。

| 项目 | 编译 | 运行 |
|---|---|---|
| `AgentConnectionProbe` | 通过 | 2026-11-26 LM Studio（本机 15630 端口，`prism-ml/bonsai-27b`，上下文 8192）：列模型、单次回答、`--agent-runner` 带 `.txt` 附件三项都成功，退出码 0。Codex 没有运行（不用 Codex 账户） |
| `AgentSelectionContextTests` | 通过 | 测试 69/69 通过 |
| `AnalyticalOffsetNativeProbe` | 通过 | 111/111 通过（加了 `--beside-tests`：本机有别人的测试在跑；默认仍拒绝与测试同时运行） |
| `AnalyticalOffsetProbe` | 通过 | 190/190 通过 |
| `BoundedThreadDrawingProbe` | 通过 | 2026-11-26 用 `--c5-thread-smoke` 写出的 3 个 `thread-modeled-*` 运行：三种语言全部通过，退出码 0，865 秒 |
| `CadAgentWorkflowProbe` | 通过 | 2026-11-26 LM Studio `prism-ml/bonsai-27b` 跑了三个场景，都是模型没做对，工具和应用的回执正确：默认场景前两轮完成，第三轮改拉伸距离时模型 15 次送出不合法的 authorJson（属性名没加引号），应用每次拒绝，结果“Provider edit volume differs”；workspace 场景模型在新文档里建了两个盒子（要求一个 24 mm³），FAIL；drawing 场景模型建了 8 个直径尺寸（要求一个，8 次都成功），FAIL。原来这一处用 `Single()` 只报“Sequence contains more than one element”，已改成写明数目。同日换 `qwen/qwen3.8-27b`（8192 上下文，新参数 `--turn-minutes 60`）：默认场景前 3 轮通过，第 4 轮时 LM Studio 重启卸载了模型，未完成 |
| `CadAgentWorkflowProbeRawTransport` | 通过 | 默认用 `CadAgentWorkflowProbe/Program.cs` 的 `RAW_RESPONSES` 分支（就是 `generate.py` 的两处替换），仍可传 `RawProgramSource`。2026-11-26 同一模型：默认场景同上（第三轮 FAIL）；workspace 场景第一轮 LM Studio 回答达到输出上限被截断，应用不接受截断回答里的工具调用，FAIL；drawing 场景同上（8 个尺寸）。原始请求/回答都记录下来了 |
| `CadFiniteSurfaceWindowProbe/WindowHost` | 通过 | 2026-11-26 在隐藏桌面运行一项（en-US、plane-positive、confirm、edit）：打开夹具和生产的拉伸对话框，写出 fixture-opened、window-identity、state，之后没有人操作（本工具只观察，需要外部操作对话框），300 秒后按设计 FAIL（“observation exceeded300s”）。夹具生成器 `FixtureWriter.cs` 已随 artifacts 删除，6 个夹具按 `FiniteSurfaceNewBodyTests` 的做法在临时目录重写（体积 96、77.533、97.809 mm³，与宿主的期望值一致）。其余 35 项没有运行 |
| `CadMaterialDesktopProbe/MaterialDesktopObserver` | 通过 | 2026-11-26 作为启动钩子附在隐藏桌面上的应用：设置改写到输出目录、恢复目录在输出目录，写出 observer-ready 和第 1 次观察；没有人操作，60 秒后发 WM_CLOSE，应用对未保存的初始文档弹出保存提示，没人回答，120 秒时结束进程。观察器本身工作正常，材质操作没有运行 |
| `CadRecoveryWindowProbe/MainStatusRecovery` | 通过 | 2026-11-26 启动钩子附在隐藏桌面上的应用（软件 OpenGL，内存资产）：原版第 1 项通过后卡住（新文档没有文件，算未保存，第一次 CloseAllAsync 等保存提示）；`NewCommand.Execute` 也没有等待。照 Revision 的做法修好（先保存并关闭启动文档、等待 New、用应用的语言服务）后，36/36 通过，资产 0，宿主 0，81 秒 |
| `CadRecoveryWindowProbe/ViewportRecovery` | 通过 | 2026-11-26 隐藏桌面、软件 OpenGL：24/24 通过，41 秒 |
| `CurrentCadCandidate/MainStatusRecoveryRevision` | 通过 | 2026-11-26 启动钩子附在隐藏桌面上的应用：36/36 通过，资产 0，宿主 0，90 秒 |
| `DirectionalProjectionConsumer` | 通过 | 16/16 通过。链接的 SDK 示例源随 artifacts 删除，按 Program.cs 检查的契约用 ProjLib 重写成 `SingleSplineEdgeProjection.cs` |
| `EndpointCurvatureProbe` | 通过 | 22 项通过 |
| `ExchangeFixtures` | 通过 | 生成成功（输出到临时目录，没有覆盖仓库夹具，也没有与它们比对） |
| `ExchangeOccurrenceProbe` | 通过 | make、inspect、compare-material、material-controls、export-step 都成功（其中的名称和图层受上述缺陷影响）；`declared-material-controls` 2026-11-26 在 `G:\proCache\Cadoryx\persistent\tools-run-20261126\declared-material-controls` 运行：15 个合成控制（6 个容差内、4 个不同、5 个不可比）和分类检查全部符合，退出码 0。见注 2 |
| `ExchangeSemanticTests` | 通过 | 测试 11/11 通过 |
| `FiniteContactProbe` | 通过 | 2026-11-26 用 `--b14-finite-contact-smoke` 写出的 12 个文件运行：通过，退出码 0，21 秒（见注 1） |
| `FiniteSurfaceBranchCandidate/KernelBranchCandidate`（第 1 版） | 通过 | 库 |
| `FiniteSurfaceBranchCandidate/BranchTests` | 通过 | 315 项：168 通过、147 失败，失败都是候选本身的，见下节 |
| `FiniteSurfaceBranchCandidate/revision2/KernelBranchCandidate` | 通过 | 库 |
| `FiniteSurfaceBranchCandidate/revision2/BranchTests` | 通过 | 315 项：171 通过、144 失败，失败都是候选本身的，见下节 |
| `FiniteSurfaceBranchCandidate/revision3/KernelBranchCandidate` | 通过 | 库（没有测试项目） |
| `FiniteSurfaceBranchCandidate/revision4/KernelBranchCandidate` | 通过 | 库 |
| `FiniteSurfaceBranchCandidate/revision4/BranchTests` | 通过 | 315 项：243 通过、72 失败（都是候选不支持的通用曲面和双面终止），见下节 |
| `FiniteSurfaceFarProbe` | 通过 | 72 通过、18 失败，退出码 1。失败的正好是 18 个 `raw-full-near`；候选的 README 早就写明有 18 个原生对照失败 |
| `FiniteSurfaceProbe` | 通过 | 2026-11-26 用 `--d5-surface-extrusion-smoke` 写出的 12 个文件运行：通过，36 秒。这个冒烟原来两次都在圆柱一步失败，是应用缺陷，见下节 |
| `GeneralSurfaceKernelCandidate/Abstractions` | 通过 | 库：当前源码 |
| `GeneralSurfaceKernelCandidate/Kernel` | 通过 | 库：当前源码 |
| `GeneralSurfaceKernelCandidate/Consumer` | 通过 | 24/24 通过 |
| `GeneralSurfaceKernelCandidate/Tests` | 通过 | 测试 424/424 通过 |
| `InspectionDocumentIdentityCandidate/ManagedFeedbackProbe` | 通过 | 185/185 通过，没有加载原生库 |
| `LmStudioTransportTests` | 通过 | 测试 47/47 通过 |
| `M10AssemblyProbe` | 通过 | `rotated-colors.step` 通过，2 个基准 |
| `MixedContactGeometryProbe` | 通过 | 64 个样本通过 |
| `MixedContactProbe` | 通过 | 2026-11-26 用 `--b15-mixed-continuity-smoke` 写出的 12 个文件运行：通过，16 秒 |
| `ModeledThreadDrawingProbe` | 通过 | 2026-11-26 用 `--c5-thread-smoke` 写出的 `thread-modeled-*` 运行：三种语言通过，980 秒（Top 视图投影最慢） |
| `MulticopyExchangeProbe` | 通过 | `rotated-colors.step` 和上面生成的 `source.xbf` 成功 |
| `MulticopyHistoryProbe` | 通过 | 16 项全部通过（2026-11-26，名称缺陷修复后）|
| `OcctApiUsageAudit` | 通过 | 20 个程序集，518 个类型、2409 个成员。识别对象从旧原生绑定改为 OCCT.Wrapper |
| `OcctCapabilityProbe` | 通过 | 主运行全部通过（2026-11-26，名称缺陷修复后）；另外 11 个模式此前全部通过。见注 3 |
| `OffsetWorkflowProbe` | 通过 | 2026-11-26 用 `--b17-miter/round/bevel-smoke` 写出的 9 个文件运行：18/18 通过，237 秒。本机有别的工作树的测试在跑，探针按设计拒绝；照 `AnalyticalOffsetNativeProbe` 加了 `--beside-tests`（结果里记录），默认仍拒绝 |
| `SketchProbe` | 通过 | `m4s1-sketches.cadoryx` 通过 |
| `SlidingContactGeometryProbe` | 通过 | 64 个样本通过 |
| `SlidingContactProbe` | 通过 | 2026-11-26 用 `--b16-sliding-a/b/both-smoke` 写出的 36 个文件运行：通过，97 秒 |
| `StorageBench` | 通过 | 三种规模和 `--settings-only` 都成功（机器有其他负载，时间不作为性能结论） |
| `SurfaceCoefficientProbe` | 通过 | 完成（只记录观察，本来就不是验收） |
| `SurfaceTerminationProbe` | 通过 | 4 项通过 |
| `TestHangWatch` | 通过 | 2026-11-26 对自己启动的 Release 单元测试（797 项过滤）运行：原来引用的 ClrMD 3.1 读不了 .NET 11 进程（“CLR debugging layer reported a version of 10”），升级到 Microsoft.Diagnostics.Runtime 4.2.751201 后两次取栈都成功（12 和 35 个线程，含正在跑的测试方法），测试照常 797/797 通过。`watch.sh` 的整套流程没有运行 |
| `ThreadDrawingProbe` | 通过 | 2026-11-26 用 `--c5-thread-smoke` 写出的 `thread-*` 运行：通过，12 秒 |
| `ThreadHelixProbe` | 通过 | 默认 4 项通过；profile 32/32 通过，finite-history 通过；history（无限底孔）2 项失败，与 `docs/C5_MODELED_METRIC_THREADS.md` 保留的失败一致；boundary 12 项里前 4 项（M8，余量 0 和 1e-7）通过，第 5 项（余量一个螺距）39 分钟没有结束，停止，其余没有运行；第一次运行也停在这里（15 分钟） |
| `ThreadHoleProbe` | 通过 | 16 项通过。清点改看 2D 曲线加曲面的构造函数，新包装器有这个接口 |
| `ThreadProjectionProbe` | 通过 | `modeled-m6-left-blind.brep` 的 identity 通过，272 秒；2026-11-26 rotate 通过（212.6 秒），center 通过（235.1 秒） |
| `ViewerCapabilityProbe` | 通过 | 清点 30 个类型、23 个托管包装程序集。查看器换成应用的 `NativeViewer` |

注 1：这 8 个读真实窗口作者写出的 `.cadoryx`（`finite-*`、`mixed-*`、`sliding-*`、`surface-*`、`thread-*`、`thread-modeled-*`、`loop-accepted-*`）。
旧文件随 artifacts 删除。2026-11-26 用应用自己的窗口冒烟（`Cadoryx.wpf/Diagnostics` 的 SmokeRunner，命令行开关 `--b14-finite-contact-smoke`、
`--b15-mixed-continuity-smoke`、`--d5-surface-extrusion-smoke`、`--c5-thread-smoke`、`--b16-sliding-a/b/both-smoke`、`--b17-miter/round/bevel-smoke`）
在隐藏桌面上重新写出，10 个冒烟全部 PASS（d5 在修复后）。按钮用 `CADORYX_SMOKE_BUTTON_INPUT=automation-invoke`（WPF 自动化 Invoke），
所以结果写着“desktop pointer hit testing NOT VERIFIED”：隐藏桌面不是输入桌面，冒烟默认的真实鼠标注入（SendInput）在那里被系统拒绝（错误 5）。
探针的 frozen-candidate 参数给 `Cadoryx.Cli/bin/Release/net11.0`（其中的应用程序集与探针旁边的逐字节相同），所以工作进程是 `Cadoryx.Cli.exe`。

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

## 2026-11-26 隐藏桌面上的运行

- `Cadoryx.wpf.exe` 和窗口工具都在一个新建、从不显示的桌面上启动（`CreateDesktop` 加 `STARTUPINFO.lpDesktop`，与 `Cadoryx.Tests.Window` 的隐藏桌面同一做法，
  进程放进作业对象，结束时一并结束子进程）。每次运行 `CADORYX_USER_DATA`、`TEMP`/`TMP` 指向临时目录里的新文件夹，用户的设置、恢复和资产缓存没有被读写。
  软件 OpenGL：把 Mesa（`macad.thirdparty.mesa` 包）的 `opengl32.dll`、`libgallium_wgl.dll` 放在程序旁边，`GALLIUM_DRIVER=llvmpipe`；运行完已删除。
  没有向真实桌面发送任何鼠标键盘输入。启动钩子用 `DOTNET_STARTUP_HOOKS`，按各自 README 的参数。
- 启动器和脚本在临时目录，没有进仓库；输出也都在临时目录，只有 `declared-material-controls` 按要求写在 G 盘那个新目录里。
- 模型服务：LM Studio 在本机 15630 端口（默认 1234 没有服务），加载 `prism-ml/bonsai-27b`、上下文 8192，跑完已卸载。模型答错是模型的结果，不是工具失败。

### 运行中发现并修复的应用缺陷

编辑窗口的“实时预览”（`Cadoryx.wpf/Controls/DialogKeys.cs`）本应只由用户自己的改动触发，但只要键盘焦点在窗口里，任何列表的选择变化都会触发，
包括视图模型自己改的选择（比如“载入曲面”后重建候选列表）。结果是用户没要求的预览会在 0.5 秒后自己开始；
`--d5-surface-extrusion-smoke` 两次都在圆柱一步失败：自动开始的预览让“预览”按钮暂时不可用，冒烟的那次点击落空。
改成只有用户所在的那个列表（有键盘焦点或下拉已打开）的选择才触发。新测试 `DialogKeysWindowTests`（隐藏桌面上的真实窗口）修复前失败、修复后通过；
`DialogKeysTests` 16 项仍通过；修复后 d5 冒烟 PASS，`FiniteSurfaceProbe` 通过。

### 发现但没有修复的应用缺陷

应用在 3D 视图还开着的时候被 `Application.Shutdown` 结束时（冒烟失败后的退出、`WindowHost` 超时后的退出都遇到过），
`ViewportPane.OnHostDestroying` 在调度器关闭过程中第一次取 `ReviewContextMenu` 资源，XAML 创建菜单时绑定抛 `NullReferenceException`，进程以未处理异常结束。
正常退出先关闭所有文档，不会走到这里；Windows 注销时是否会遇到没有验证。没有改：可靠地复现需要在测试里关闭一个带完整应用资源的调度器，本次没有做。

### 工具上的修改

- `TestHangWatch`：Microsoft.Diagnostics.Runtime 3.1.512801 改为 4.2.751201（旧版读不了 .NET 11 进程）。
- `OffsetWorkflowProbe`：加 `--beside-tests`。
- `CadRecoveryWindowProbe/MainStatusRecovery`：启动文档、等待 New、语言三处照 Revision 改。
- `CadAgentWorkflowProbe/DrawingProviderProbe.cs`：尺寸数目不对时写明数目。

## 没有做的

- `tools` 里的 `.ps1` / `.py` 流程脚本没有改：大多写死已删除的 artifacts 路径、旧包和 net10.0 输出路径，本机也没有 Python。
  其中针对旧原生绑定 SDK 的脚本 2026-11-26 已删除，不能再运行。
  `scripts/benchmark-storage.ps1` 和 `scripts/verify-sketch.ps1` 用的输出路径保持有效（两个脚本本身没有运行）。
- 原来的 `CadMaterialRendererProbe/Original82.cs.txt`、`FinalCadAcceptance/drafts`、`GeneralSurfaceKernelCandidate/drafts`、`NativeCappingAdapter`
  和 `integrations/` 下的旧布尔历史接入材料不编译，写的是旧原生绑定，2026-11-26 已删除。
- 2026-11-25 没有开窗口；2026-11-26 的窗口运行都在隐藏桌面上（见上节）。真实桌面、真实鼠标键盘下的验收仍没有做；`WindowHost` 的其余 35 项和材质桌面操作要有人操作对话框，没有运行。
