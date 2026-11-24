# OcctSharp 到 OCCT.CSharp.Wrapper 的整体迁移

用户当前目标：将 Cadoryx 现有 OcctSharp 依赖全部改为
`C:\Users\yoiri\source\OCCT.CSharp.Wrapper` 的 SWIG 接口（2026-11-17 起；此前各批写的是 repos 下旧包装器的接口）；
**先完成全部源码迁移，再集中还原、编译和检验**。原 A–F 回归不再是当前执行目标。

## 2026-11-23 改用 p75（8.0.1-preview.5，D179）

依据 wrapper `docs\progress.md` D179 和 feed 的 README：p75（w73）是 9 个 `OCCT.Wrapper.*.8.0.1-preview.5` 包，wrapper 已把它放在
`G:\proCache\OCCT.CSharp.Wrapper\feeds\8.0.1-preview.5-p75`（带 SHA256SUMS）；cp75-01 两种部署 61/61、负面 7/7（仅本机矩阵）。
Cadoryx 编译 0 错误，警告与之前相同（8 个，都在未改动的代码中），源码没有改。

- **依赖**：9 个包复制到 `G:\proCache\Cadoryx\persistent\occt-wrapper-p75\feed`（`feed-sha256.txt`、`SOURCE.txt`，与源 feed 逐个同
  SHA256，源 feed 自带的 SHA256SUMS 也逐个核对通过）。`NuGet.Config`、`OcctWrapperVersion`、`runtime-baseline.json` 改为 p75 /
  8.0.1-preview.5，6 个 `packages.lock.json` 重建；还原前全局缓存里没有 preview.5，还原后实际使用的 6 个包与 feed 逐个同 SHA256。
- p70、p68 的复制和全局缓存里的 preview.2/.3/.4 已于 2026-11-23 按用户要求删除（见[存储说明](ARTIFACT_STORAGE.md)）。
- 改用后第一次全量重建报了 86 个错误、543 个警告，紧接着在刚停止上一轮集成测试进程之后运行；那次的错误内容没有保存，原因未核实
  （推测是 DLL 仍被占用导致复制失败）。之后的增量构建和再一次全量重建都是 0 错误、8 个警告。
- 测试：Release 全量重建 0 错误；Unit 962、UI 109 全过；集成 6862 通过、0 失败、1 跳过（原有跳过），耗时 1.4 h，带“10 分钟无新结果
  就取全部线程堆栈”的看守运行，没有卡住。孔表测试 `LateNativeHoleEvidenceCannotOutliveCancelCloseOrDocumentChange` 原来只等 10 秒
  原生孔解析到达闸门，全量负载下常超时；改为等 2 分钟（只是等信号，真正卡住时仍会失败）后在全量负载下通过。
  p70 上之后又跑了两轮完整集成（第二轮到 6612 个时因换 p75 停止），都没有卡住；p68/p70 上各一次的卡住原因仍未查明。

## 2026-11-22 改用 p70（8.0.1-preview.4，D179）

依据 wrapper `docs\progress.md` D179：p70（w68）是 9 个 `OCCT.Wrapper.*.8.0.1-preview.4` 包，加入 7 条自动生成规则后生成成员
159228 个（比 p68 多 2374 个）；cp70-01 两种部署 56/56、负面 7/7（仅本机矩阵）。新增成员没有改动 Cadoryx 用到的接口：
解决方案编译 0 错误，警告与 p68 时相同（8 个，都在未改动的代码中），源码没有改。

- **依赖**：9 个包复制到 `G:\proCache\Cadoryx\persistent\occt-wrapper-p70\feed`（`feed-sha256.txt`、`SOURCE.txt`，与源 feed 逐个同
  SHA256）。`NuGet.Config`、`OcctWrapperVersion`、`runtime-baseline.json` 改为 p70 / 8.0.1-preview.4；还原前全局缓存里没有 preview.4，
  还原后实际使用的 6 个包与 feed 逐个同 SHA256。wrapper 的 p73 也标为 preview.4 但 ABI 不同（内部中间产物），不能放进 feed 或全局缓存。
- 历史适配器名仍为 `…preview.2 / …`（格式名，见下节）。p68 的复制 `persistent\occt-wrapper-p68` 暂时保留，便于回退。
- 测试：Release 构建 0 错误；Unit 962、UI 109 全过。集成测试第一次在完成 3097 个后 20 分钟无进展，被 `--blame-hang-timeout`
  中止；中止时约 30 个测试未完成，分布在交换、特征、草图、工程图等多处，像是一个线程卡住、其余都在等它（p68 第一次运行时也出现过一次）。
  当时正在运行的交换和实体偏移测试单独运行通过，这两组 233 个一起并发运行 6 轮也都通过，没能复现。第二次完整运行加了“10 分钟无新结果
  就取全部线程堆栈”的看守（用本机缓存里的 ClrMD 写的小工具），没有卡住：6861 通过、1 失败、1 跳过，失败的是
  `DrawingHoleTableTests.LateNativeHoleEvidenceCannotOutliveCancelCloseOrDocumentChange` 的 cancel（全量负载下超时，单独运行 3/3 通过）。
  卡住的原因没有查明；p63 的三次完整运行没有出现过，p68、p70 各两次运行中各出现一次。

## 2026-11-22 改用 p68（8.0.1-preview.3，D178）

依据 wrapper `docs\progress.md` D178：p68（w66）是 9 个 `OCCT.Wrapper.*.8.0.1-preview.3` 包，生成覆盖与 p63 相同（156854 个成员），
因 ABI 指纹变化而升为 preview.3；C# 接口与 p63 相同，Cadoryx 源码无需改动。

- **依赖**：9 个包复制到 `G:\proCache\Cadoryx\persistent\occt-wrapper-p68\feed`（`feed-sha256.txt`、`SOURCE.txt`，与源 feed 逐个同
  SHA256）。`NuGet.Config` 改为该 feed，`OcctWrapperVersion`、`runtime-baseline.json` 改为 8.0.1-preview.3，7 个 `packages.lock.json`
  按新版本重建。版本号是新的，全局 NuGet 缓存里不会有同版本旧包，不再需要单独的缓存；还原后全局缓存里实际使用的 6 个包与 feed 逐个同 SHA256。
  注意 wrapper 的 p69 也标为 preview.3 但 ABI 不同（只是内部中间产物），不能放进这个 feed 或全局缓存。
- **历史适配器名**：`OcctLocalHistory` 等处的 `OCCT.CSharp.Wrapper 8.0.1-preview.2 / …` 是写进文档的格式名，不随包版本改，已有文件照常解析。
- p63 的 feed、专用缓存和 `runs/p63-port-001/build` 已按用户确认删除（见[存储说明](ARTIFACT_STORAGE.md)）；本机没有 PowerShell 7.4，
  没有用 `Manage-ArtifactRuns` 登记这次运行，构建输出在仓库各项目的 bin/obj。
- 测试：Release 构建 0 错误（全量重建时 8 个警告都在 XDE 等未改动的代码中）；Unit 962、UI 106 全过；集成 6861 通过、0 失败、
  1 跳过（原有跳过），耗时 1 h 3 m。此前第一次在 p68 上运行时，集成测试进程两个多小时没有输出：只有一个线程在跑、其余都在等待、
  内存只剩约 15 MB，没有测试报失败，于是停止了进程；原因没有查明（没能取得堆栈）。第二次加了 `--blame-hang-timeout 20m` 重跑，
  没有再出现。干净系统、CI 和真实窗口没有运行。

## 2026-11-20 改用 p63（D174）补齐 W1/W2/W4/W5/W6

依据 wrapper 转交文件 `reports\full-coverage\20261119-local-validation-01\cadoryx-p63-migration.md`。p63 仍是9个
`OCCT.Wrapper.*.8.0.1-preview.2` 包，C# 形态与 p60 相同，只补了下表缺口。GLES g62 已完成，但桌面 Cadoryx 不需要。

- **依赖**：9个包复制到 `G:\proCache\Cadoryx\persistent\occt-wrapper-p63\feed`（`feed-sha256.txt`，与源 feed 逐字节同哈希，
  SHA256 前16位与转交文件全部一致）。`NuGet.Config` 改为该 feed。**版本号与 p60 相同**，还原改用新的空缓存
  `G:\proCache\Cadoryx\persistent\nuget-packages-p63`（p60 缓存未删除、不再使用）；还原后缓存内6个实际使用的包
  （Modeling/Visualization/Rendering/OCAF/DataExchange/Essentials）SHA256 前16位再次核对一致。6个 `packages.lock.json` 已重建。
- 任务 `p63-port-001`（`-DirectPhysical`），输出 `G:\proCache\Cadoryx\runs\p63-port-001\build`，证据 `.local\evidence\p63-port-001`。

| 编号 | p63 接口 | Cadoryx 改动 |
| --- | --- | --- |
| W1/W2 | `Handle_WNT_Window.Create(nint hwnd)`（native IsWindow 校验，外部窗口，释放不销毁）；`Handle_V3d_View.SetWindow(Handle_Aspect_Window)`（默认 GL 上下文） | `NativeViewer` 恢复挂接 HWND，删除 `SupportsNativeWindow`/拒绝路径；新增隐藏窗口测试 `NativeViewerWindowTests` |
| W4 | `Handle_Graphic3d_AspectFillArea3d.Create(other)` 独立副本 | 删除 `CopyFillAspect` 逐项复制，改用复制构造 |
| W5 | `STEPControl_Writer.SetShapeProcessFlags(ulong)`，第 i 位 = `ShapeProcess_Operation` 值 i | `ShapeProcessDisabled` 恢复：传输前置0，结束恢复 SplitCommonVertex+DirectFaces；STEP 与 XDE 两处调用 |
| W6 | `Geom2dAPI_InterCurveCurve.Intersector()` 副本保留 `IsDone`/`NbPoints` | 源码无需改动 |

编译：`Cadoryx.slnx` Debug 0 错误（日志 `build-sln-p63-2.log`）。

测试（证据 `.local\evidence\p63-port-001`）：
- 完整 `Cadoryx.Tests`：**7753 项，7752 通过、0 失败、1 跳过**（`SharedSewingSafeHandleQueryAndReleaseCompleteAll64Rounds`，
  原有跳过），耗时 1 h 24 m（`trx\full-p63-1.trx`）。p60 下约1520项 W6 失败、17项缓存比较和7项 IGES 失败均已消失。
- 该完整运行在新增窗口测试之前编译；随后单独运行 `NativeViewerWindowTests` 2/2 通过（`trx\viewer-window-p63-1.trx`）：
  隐藏弹出窗口（不显示、无桌面输入）挂接视图、着色显示、`SetAppearance`（W4）、重绘后渲染健康；释放视图后 HWND 仍存在；
  已销毁的 HWND 被拒绝。真实 WPF 窗口中的交互显示未运行。
- 干净系统与 CI 未运行。

## 2026-11-19 改用 repos\OCCT.CSharp.Wrapper 的 p60 拆分包（桌面 win-x64）

> 已被上一节 p63 取代；下文 W1/W2/W4/W5/W6 的“缺/排除”描述只适用于 p60。

用户整理了 `C:\Users\yoiri\source\repos\OCCT.CSharp.Wrapper` 的包：桌面版 p60 输出9个
`OCCT.Wrapper.<包名>.8.0.1-preview.2.nupkg`（Modeling、Visualization、Rendering、OCAF、DataExchange、IVtk、Draw、
Essentials、All）；GLES 版仍在编译，本节不含 GLES。

- **依赖**：9个包按 SHA256 复制到 `G:\proCache\Cadoryx\persistent\occt-wrapper-p60\feed`（清单 `feed-manifest.json`）。
  `NuGet.Config` 只保留该 feed（`OCCT.Wrapper.*`）与 nuget.org；`build/SwigBindings.props` 引用 `OCCT.Wrapper.Essentials`
  （Modeling+Visualization+Rendering+OCAF+DataExchange，不含 Draw/IVtk）。版本号与旧单包同为 8.0.1-preview.2，
  因此还原使用隔离缓存 `G:\proCache\Cadoryx\persistent\nuget-packages-p60`；6个 `packages.lock.json` 已按 p60 内容哈希重建。
- **API 形态**：p60 是 `Handle_<Type>` 代理（空句柄是 `IsNull()` 为真的非 null 代理；`Create`/`DownCast`/`As<Base>()`/
  `Share()`/`IsSameHandle`/`IsExactNativeType`），集合为模板实例名（如 `NCollection_List_TopoDS_Shape`，`Size()`/`Value(i)` 从1起），
  结构体字段为 `GetField_X()/SetField_X()`，句柄输出参数传入预先分配的空句柄，`TopoDS::Face` 等为 `TopoDSFunctions.Face`。
  Cadoryx 源码由单包 `OCCT.CSharp.dll` 的代理 API 机械+逐处移植到此形态；`OcctHandles` 只剩 `IsNullHandle`。
- **语义审计**：用 SDK 自带 Roslyn 语义模型扫描所有对 `Handle_*` 的 `is null`/`== null`/`?.`/`??`；来自 OCCT 返回值的判断
  （DownCast、`BRep_Tool.Curve/CurveOnSurface`、`BSpline()/Bezier()` 等）已改为 `IsNull()`，C# `null` 实参改为空句柄；
  剩余项为调用方自有的可空字段。
- **运行库**：删除 Cadoryx 自己的 `OCCT.OcctRuntime`，改用 p60 Foundation 的 `OcctRuntime.Initialize()`（校验
  `occt/manifests` 与每个文件 SHA256 并设置资源变量）；版本/ABI 取 `OCCTFoundation.OcctVersion()` /
  `OcctWrapperAbiFingerprint()`。该初始化要求原生库位于应用根目录，`Cadoryx.Tests`、`Cadoryx.Cli` 增加
  `RuntimeIdentifier=win-x64`（`AppendRuntimeIdentifierToOutputPath=false`），与 wpf 一致。
- 知识跨度回调恢复为 p60 的 `ShapeUpgradeCallbacks` + `ScopedCallbackScope`；`DirectionalBoundaryProjections` 的原生地址身份
  改为调用内 `IsSameHandle` 身份账本；`BRepTools.Write` 改用返回字符串的重载；XCAF/渲染参数/Manipulator 选项改字段访问器。

**p60 仍缺的 Wrapper 入口**（下列路径明确抛 `NotSupportedException`，不静默降级）：

| 编号 | 状态 | 影响 |
| --- | --- | --- |
| W1/W2 `WNT_Window(HWND)`、`V3d_View::SetWindow` | 排除（裸指针参数未批准） | `NativeViewer.Create` 拒绝：WPF 原生 OCCT 3D 视图不可用 |
| W3 渲染参数可写 | 可用：`ChangeRenderingParams()` + `SetField_*` | — |
| W4 `Graphic3d_AspectFillArea3d` 复制构造 | 缺 | `CopyFillAspect` 用 getter/setter 逐项复制代替 |
| W5 `STEPControl_Writer::SetShapeProcessFlags` | 排除（`std::bitset<18>`） | 含 offset 曲线的精确 STEP 写出（含 XDE）拒绝 |
| W6 `Geom2dAPI_InterCurveCurve::Intersector()` | **按值复制**返回 `Geom2dInt_GInter`；OCCT 的 `IntRes2d_Intersection` 复制构造把 `done` 置 false，副本 `IsDone()` 恒假、`Point()` 抛 `StdFail_NotDone`。`Geom2dInt_GInter` 构造与 `Perform` 也被排除（Adaptor 引用参数） | 草图曲线求交、链自交、精确表达式求交、矩积分域穿越全部失败；需 wrapper 以借用引用返回或开放 Handle Adaptor 构造 |

本节编译：`Cadoryx.slnx` Debug 0 错误（输出 `G:\proCache\Cadoryx\runs\p60-port-001\build`，任务 `p60-port-001`）。

本节测试（证据 `.local\evidence\p60-port-001`）：
- 定向冒烟 `NativeConstruction/NativeCurveMigration/NativeTopologyMigration/NativeInterpolateResult/BrepDirectionRoundtrip/LocalHistoryInterop`：
  原生运行库与部署校验可加载；修正 p60 异常合同断言后 37 通过、1 跳过。
- 完整 `Cadoryx.Tests`（`MaxParallelThreads=2`）因与 GLES 编译争用资源而**中途停止**，停止时已记录 1757 项失败：
  约 1520 项为 W6（"Exact expression intersection did not complete"、矩积分"could not locate original domain crossings"、
  `IntRes2d_Intersection.Point` 空消息异常），17 项为依赖前者的精确缓存比较，7 项为 IGES 写出把 C# null 当空 pcurve
  （已修，未重跑）。完整通过/失败总数未取得；W6 修复前不能作为验收。
- 任务 `p60-port-001` 当时仍为 Active（后来登记为 Completed/Failed 并删除 build，见[存储说明](ARTIFACT_STORAGE.md)）；未执行任何清理 Apply。

## 2026-11-18（续）Windows原生构建与剩余失败项

**Windows/MSVC原生构建**（VS 18 Enterprise、MSVC 14.52、OCCT 8.0.1 vc14官方二进制、SWIG 4.5.1）：
输出全部在`G:\proCache\Cadoryx\occt-csharp-wrapper\build-801p2`。首次构建266/270、21项失败，修复后52个工具包全部编译链接通过：
- 官方DLL未导出的符号（无`Standard_EXPORT`或仅在.cxx定义）：`generator/auto_ignores_msvc_win32.json`，只在`_WIN32`下生效
  （ChFi3d_*/ChFiKPart_*、ExprIntrp解析器、OSD_WNT安全函数、Resource_*编码、ShapePersistent_BRep/StdPersistent内部类、
  OpenGl_ShaderGrid等）；内联方法调用未导出私有成员的（`BRepMesh_Delaun::FreeEdges/Frontier/InternalEdges/ProcessConstraints`、
  `BRepMesh_EdgeDiscret/FaceChecker/ModelHealer::operator()`等）一并忽略。
- MSVC编译错误：`BRepGraph::EditorView::*Ops::Mut*`按值返回不可复制的`BRepGraph_MutGuard`（C2280）、
  `Image_AlienPixMap::GetPalette`（有FreeImage时不存在）、`Message_LazyProgressScope`析构（受保护operator delete）忽略；
  `Font_BRepFont.hxx`/`Font_BRepTextBuilder.hxx`是StdPrs_*的弃用typedef，包含后引入未导出的默认构造闭包，排除。
- 官方OCCT以`HAVE_RAPIDJSON`构建，glTF头需要rapidjson：头文件放在`G:\proCache\Cadoryx\third-party\rapidjson-1.1.0`。
- `TKOpenGlTest`/`TKD3DHostTest`依赖Draw（`Draw_Interpretor`），前提改为`TCL`，未开Draw时不再生成。
- `OCCT.CSharp.Wrapper 8.0.1-preview.2`（net10.0，含52个`OCCTWrap_*.dll`）打包到`G:\proCache\Cadoryx\persistent\occt-csharp-wrapper\feed`；
  Windows还原使用`G:\proCache\Cadoryx\persistent\nuget-packages-swig801`与隔离SDK `toolchains\dotnet10-401`，
  `--force-evaluate`后各`packages.lock.json`更新为该包的Windows内容哈希。
- 脚本：`.local\win\go.cmd`→`go.ps1`（`stage.txt`=all/wrapper/pack/build/test，可选`filter.txt`），日志/TRX在
  `G:\proCache\Cadoryx\runs\swig801-win-001`。`Cadoryx.slnx`（含WPF）在Windows 0错误。

**Windows全量测试**（`G:\proCache\Cadoryx\runs\swig801-win-001`）：
- 第一轮（旧源码、靠PATH找原生库）：7510通过 / 93失败 / 1跳过。失败为FromSurface 48、表达式导出24、IGES 3，
  以及18项隔离worker（`IsolatedDrawing/MetricThread/Serialized*`）：worker按设计把PATH重置为系统目录，
  而包里的原生库放在非RID的`runtimes/native`，不会复制到输出，于是`TKernelPINVOKE`初始化失败。
- 包装器csproj改为`runtimes/<rid>/native`，并可用`-p:OCCTWrapRuntimeDir`把OCCT 8.0.1与第三方运行库（84个DLL，不含VTK/Tcl/Qt）
  一并打进包，应用与worker都在本地目录找到原生库（测试不再修改PATH）。
- 第二轮（本节全部修复）：**7582通过 / 24失败 / 1跳过**，耗时1.2小时。24项全是`SketchRegionSingleLoopMixedNativeTests`
  的表达式导出“no proven exact circle/line exchange representation”（Linux同样失败，配方层C#逻辑，非OCCT问题，未改）。
- WPF：`.local\win\wpf.cmd`启动`Cadoryx.wpf.exe`，OCCT 8.0.1视图正常显示网格/ViewCube，交互创建长方体并着色显示。

**剩余失败项修复**（Linux验证）：
- FromSurface有限拉伸：把D8原生`DirectionalBoundaryProjections`移植为C#
  （`Cadoryx.NativeOcct/DirectionalBoundaryProjections*.cs`，命名空间`Cadoryx.NativeOcct.BoundaryProjection`）：
  原始面/边/表示/曲线/pcurve的全部类型与预算守卫、外环+WireExplorer多重集、`ProjLib_ProjectOnPlane`保参投影与逐极点误差、
  上下文闭包账本（路径/别名/表示/位置/datum）及投影前后不变检查、原始局部系数（schema 2）、直线的精确一次B样条投影。
  原生实现另把整张面图复制后与原图对比；移植版发布的每条曲线都是原几何的独立`Copy()`，不使用复制面图，故无对应比较。
  7个`Kernel.Occt`文件重新编译，`OcctFiniteSurfaceExtrusion`恢复FromSurface分支：`FiniteSurfaceFromProductTests` **48/48通过**。
- IGES：改为只转换直线基线的拉伸面——在私有深拷贝上以保参数的修剪B样条替换曲面（逐点验证参数化不变）并把pcurve
  重新挂到新曲面，圆弧基线拉伸面保持原样（IGES原生可写）；原3项拒绝现通过。
- 圆周阵列`include=True`：OCCT 8.0.1在BRep读回时重新归一化3D直线方向，末位不同；`BrepDirectionRoundtrip`把直线方向
  纳入与圆/平面轴相同的单位向量舍入界（原点等仍须逐位相等），并加测试。
- 来源历史测试改用小写资产ID；`TopAbs_ShapeEnum`文本改为原来的`Face/Edge/...`（`NativeTopology.KindName`）。

## 2026-11-18 改用OCCT 8.0.1版包装器（8.0.1-preview.2）并在Linux运行检验

用户把`C:\Users\yoiri\source\OCCT.CSharp.Wrapper`换成封装OCCT **8.0.1**（标签`V8_0_1`）的`8.0.1-preview.1`。
该版本不含上一轮对包装器的通用修改，已在其上重新加入（生成器改动、`occt_value_copies.i`、`OCCT_MemoryStream`、
Map/IndexedMap `Add`、directors、bool&访问器setter、`WNT_Window.FromNativeHandle`等），并用OCCT V8_0_1源码
**真正重跑`gen_swig.py`**：输出与随包的`generated/`逐文件一致，只多出这些预期改动（别名命名修正等），证明生成器修改可复现。
另补TKOpenGl：排除GLES函数表头`OpenGl_GLESExtensions.hxx`、给`OpenGl_BufferCompatT.hxx`预包含`Graphic3d_Buffer.hxx`、
忽略返回模板基类成员typedef的`OpenGl_TriangleSet::Box`，GCC下51个工具包（含TKOpenGl）原生库全部编译通过。
包装器预览号升为2（CMake `OCCTWRAP_PREVIEW`、csproj `OCCTWrapPreview`），Cadoryx `OcctWrapperVersion=8.0.1-preview.2`。
8.0.1下列表迭代器是`<List>_Iterator(list)`独立类，`OcctHandles`已对应。

云端Linux按OCCT V8_0_1（Release -O1，Draw关闭）运行`Cadoryx.Tests`：**6378通过、156失败**；
3个类的6个方法单个超过170秒（多theory用例，仅为容器慢），其余超时类按方法拆跑共413通过、0失败。
上一轮267项“invalid BRep”在8.0.1下全部消失；同一纯C++复现（Bezier扫掠后exact检查）在8.0.1有效，确认是8.1开发版行为。

本轮修复：
- `XdeLabel.Color`读取按原OcctSharp契约为General→Surface→Curve第一个（上一批写成只读General），
  导入STEP时整体颜色丢失；`ExchangeFixtureTests`恢复通过。
- IGES：原来的选择性`NewSurface`覆写仍无director，改为在总被`AbortCommand`的OCAF命令内用
  `BRepTools_Modifier`+`ShapeCustom_ConvertToBSpline`（拉伸模式）转换，并保留原有效性/面数/面积/子形状对应检查；
  13项中10项通过，剩3项含圆弧基线拉伸面，转换后无效而明确拒绝。
- `NativeConstructionSemanticsTests`：对空`TopoDS_Shape`值副本调用`TopoDS_Builder.Add`在发行版OCCT中是未定义行为（宿主崩溃），测试改为对共享新TShape的副本添加。

剩余失败：46 PDF（Linux无字体解析）、24+12+4+7 worker/Cli可执行与FromSurface拒绝（48）等环境/设计项；
需要另查：24项表达式导出“no proven exact circle/line exchange representation”（纯C#配方逻辑，判断与OCCT无关）、
6项`SwigHistoryProvenanceTests`（测试数据用大写资产ID）、4项`NativeOmittedGeometryReadTests`、1项圆周阵列样式历史、3项IGES。
Windows原生构建（MSVC）与WPF viewer尚未运行。

## 2026-11-17 改用新OCCT.CSharp.Wrapper（OCCT 8.1）检查点

用户确认最终包装器为 `C:\Users\yoiri\source\OCCT.CSharp.Wrapper`（另一会话完成），并选择“改用新包装器（大改）”。
它与前面各批次所写的旧接口（`OCCT.Wrapper.*`包、`Handle_X`/`Handle_X.Create`/`AsY()`/`TopoDSFunctions`/
`GetField_`）不同：单一程序集`OCCT.CSharp.dll`（namespace `OCCT`），句柄即代理类、空句柄为`null`，
`DownCast<T>()`，`TKBRep.TopoDS_Edge(...)`，`double&`/输出句柄为`ref`，模板优先用旧别名。

本批全部源码已改到新接口，并在云端Linux容器内完成**仅编译**检查：
用SWIG 4.3.1按Windows定义（`-D_WIN32 -DWNT`）重新生成52个工具包的C#，编出`OCCT.CSharp.dll`（net10.0），
作为本地包`OCCT.CSharp.Wrapper 8.1.0-cadoryx.1`还原；`Cadoryx.slnx`全部工程（含WPF、Tests）0错误。
没有native编译、没有运行任何测试，不能据此称功能已通过。

Cadoryx侧：
- `build/SwigBindings.props`改为唯一`OCCT.CSharp.Wrapper`包；`OcctWrapperVersion=8.1.0-cadoryx.1`；
  `NuGet.Config`新增源`G:\proCache\Cadoryx\persistent\occt-csharp-wrapper\feed`（只映射该包）。
  各`packages.lock.json`仍是旧包，需在Windows上以`--force-evaluate`重建。
- 机械改写：`Handle_X`→`X`、`Handle_X.Create(...)`→`new X(...)`、`Handle_X.DownCast(h)`/`new Handle_X(h)`→
  `OcctHandles.DownCast<X>(h)`/`OcctHandles.Share(h)`（返回各自持有引用的独立代理，保持原来可分别Dispose的语义）、
  `AsY()`删除、`TopoDSFunctions.Edge`→`TKBRep.TopoDS_Edge`、模板组合名→新名称、`GetField_/SetField_`→属性、
  局部变量`x.Dispose()`→`x?.Dispose()`（空句柄现为null）。
- `OcctHandles.cs`：`IsNull()`、`IsExactType<T>`（原`IsExactNativeType`，按`DynamicTypeName`）、`IsSameHandle`、
  列表1基`Value(i)`、map `KeysSnapshot`、`BRepTools_ShapeSet.Write()`文本、`DumpErrorsBounded`、HSequence访问、
  `Standard_GUID.ShallowDump()`；`OcctRuntime.cs`：加载原生库并给出缺失时的明确错误；`NativeRuntime`改用
  OCCT.CSharp程序集版本与`OCCT_Version_String_Extended`。
- `NativeAreaProperties`的knot span切分改为`ShapeUpgrade_SplitCurve2d/3d/SplitSurface`的C#派生类
  （SWIG director），托管异常不跨入OCCT，`Perform`后重新抛出。
- `BRepFeat_Form`组信息改用公开的`FirstShape/LastShape/NewEdges/TgtEdges`。
- 删除`XdePersistence.*`与`XdePersistencePayload*`共6个文件：这些持久化回调驱动在生产代码中从未注册，
  新包装器也没有driver回调契约。
- FromSurface有限拉伸证明链（`OcctFiniteSpanExtrusion`等7个文件）依赖旧SDK原生
  `DirectionalBoundaryProjections`，其实现在本机OcctSharp源码中也找不到，无法转写：
  这7个文件保留但`Compile Remove`，`OcctFiniteSurfaceExtrusion`遇到FromSurface时明确拒绝
  （`CadValidationException`），不在无证明的情况下求值。相关测试预期需在运行验收时确认。

对新包装器的通用修改（已写回`C:\Users\yoiri\source\OCCT.CSharp.Wrapper`，需在Windows重新SWIG+原生编译）：
`postprocess_cs.py` SWIGTYPE文件名大小写冲突；`occt_value_copies.i`（TopoDS_*、TopLoc_Location、gp_*、Bnd_Box、
TDF_Label、颜色、字符串、TopTools列表/序列的`const T&`返回改为拥有型副本并加复制构造）；`OCCT_MemoryStream`；
`Standard_Transient.IsSameObject/NativeAddress`；NCollection Map/IndexedMap的`Add/Added`；按工具包开启directors；
BOPAlgo_ArgumentAnalyzer/StlAPI_Writer的bool&访问器setter；`ChFiDS_SecArray1`；`WNT_Window.FromNativeHandle`；
`Graphic3d_AspectFillArea3d`复制构造；`ShapeProcess_OperationsFlagsFactory`；生成器对省略默认模板参数的
`using`别名命名修正（GeomLProp_SLProps等）。

### 2026-11-17 Linux运行检验（云端容器，非Windows）

为了尽早做真实运行，在云端Linux容器按OCCT master `4dbfdcc44`（与生成接口的8.1开发版头文件一致）
编译OCCT（Draw关闭），再用新包装器CMake为50个工具包生成并编译`OCCTWrap_*`（GCC）；
TKOpenGl包装代码编译失败（`OpenGl_BufferCompatT.hxx`/GLES头），Linux跳过，Windows仍需处理。
Cadoryx按Linux生成的`OCCT.CSharp.dll`编译（仅为测试临时把`NativeViewer`的WNT_Window换成占位，未提交），
运行`Cadoryx.Tests`：291个测试类中283个跑完，**6053通过、340失败**；8个类超时/崩溃未完成。

首次运行暴露并已修复的迁移问题：旧`x.AsBase()`/`Share()`/`new Handle_X(h)`是独立句柄，
机械删除后变成同一代理，`using`后返回或继续使用即为已释放对象（`Geom2d_TrimmedCurve:: C is null`等）。
现统一改为`OcctHandles.Share()`（新代理、自有引用），`DownCast`同样返回独立代理；
`x?.Dispose()`误用于struct的4处已恢复。

剩余失败的归类：
- 267项“Guided authoring produced an invalid BRep”：全部是精确模式`BRepCheck_Analyzer(...,exact:true)`下
  面的`BRepCheck_UnorientableShape`，非精确检查通过。纯C++复现（不经包装器）：OCCT master上
  `BRepOffsetAPI_MakePipe`沿Bezier扫掠圆面，exact=false有效、exact=true无效。判断为OCCT 8.0.1→8.1开发版
  行为差异，不是迁移错误；尚未用8.0.1对照编译确认。相关的竞态/报告测试连带失败。
- 48项FromSurface有限拉伸：按设计拒绝（见上）。
- 13项IGES：直线拉伸面转换需要`ShapeCustom_ConvertToBSpline::NewSurface`覆写（带引用输出参数的director），
  仍未实现，沿用上一批的明确拒绝。
- 31+项PDF：PDFsharp在Linux无字体解析（环境问题）；19项本地worker可执行文件在Linux不存在。
- 24项表达式导出、6项`SwigHistoryProvenanceTests`（旧包装器来源资产ID）、4项`NativeOmittedGeometryReadTests`
  等尚未分析。
- 测试按新包装器调整：`NativeInterpolateResultSemanticsTests`改为断言`ApplicationException("<OCCT类型>: ...")`；
  `SharedSewingSafeHandle...`跳过——新包装器代理不是SafeHandle，调用与Dispose竞态是未定义行为。

Windows原生构建与WPF/viewer运行仍未进行。

## 当前实际状态

本轮基于提交 `afce539`，已登记独立任务 `swig-migration-001`。
源码清点只读取 Git 登记的作者文件，排除旧 artifacts、bin/obj、.local 和不可改写的历史证据。
初始共508份作者文件提到OcctSharp：302份C#、42份工程、40份JSON、24份PowerShell、
95份Python、4份文本模板及1份props；其中40个工程直接引用旧包。
这只是迁移范围清单，不能把名称出现次数作为API完成率。
原文档、包、原模型、测试和失败记录继续保留，不改写历史验收。

已进行的源码批量替换：

- 40个直接包消费工程移除旧PackageReference，改用`Cadoryx.NativeOcct`的模块依赖入口；
  另有只含旧metadata的工程一并更新。当前固定目标版本为`8.0.1-preview.2`，尚未还原包。
- `gp_Trsf/gp_Vec/gp_Dir/gp_Ax1/TopLoc_Location`改为SWIG真实类型；
  应用Placement组合按原生SetRotation、SetTranslationPart和SetMirror调用，保留Form及scale。
- Shape类型入口改为真实`TopoDS_Shape`值，基础实体、拓扑和扫掠/放样建模器按原生名称/构造器切换。
  这仍是源码中的批量切换，原copied DTO、拓扑cast及部分参数还待逐组适配，不能据此称调用已全部可用。
- 普通BRep读取/写出、唯一拓扑计数、几何有效性和边界已改写为
  `BRepTools/TopExp/BRepCheck_Analyzer/BRepBndLib`的应用编排。
  体积的原始分跨距、带孔曲边界稳定矩积分已在后续源码批次转写；普通`BRepGProp`不能替代这条契约。
  不增加一层由旧OcctSharp承接调用的兼容实现，不把旧native指针交给SWIG。
- 新写入资产的writer来源改为新Wrapper；旧资产声明继续按实际格式解析，不伪造旧文件来源。
- 拓扑汇总和详细验证转入`NativeTopology`：保留唯一/出现计数的区别、原显式root计数、
  shell闭合检查、vertex/edge/face容差，以及每个唯一成员的全部非NoError状态。
  应用快照使用真实`TopAbs_ShapeEnum/BRepCheck_Status`，无借用native对象或旧SDK DTO。
- 包围盒按原`AddOptimal(shape,box,false,true)`迁移，拒绝void/open边界；
  拉伸按原`Copy=false/Canonize=false`修正，旋转保留角度范围及surface-backed输入要求。
  剖交、普通偏移和抽壳采用原生SWIG建模器；详细历史仍在后续完整迁移范围。
- 测试/诊断共用夹具移到`Cadoryx.NativeFixtures`，使用真实`gp_Pnt/gp_Circ`及
  `TopoDSFunctions`的Edge/Wire/Vertex转换；生产程序集不引入这些夹具。
  原测试名称、64轮并发次数和断言继续保留；改写测试源码不是运行测试。

自干涉迁移需Wrapper新增可写标量引用返回setter。已向Wrapper会话提出精确缺口，
该会话确认将生成`SetStopOnFirstFaulty(bool)`、`SetSelfInterMode(bool)`等入口。
`NativeTopology`按这个源码契约组合深拷贝、串行分析、10项显式开关和完整fault计数。
这些setter不在当前s113已生成API中；必须等统一新生成/包接收后才能集中编译验收。
不能把本段源码写成当前二进制已可用。未设置的默认mode不能替代原自干涉契约。

### 稳定物理属性的源码迁移

新增`MomentQuadrature`、`ExactVolumeIntegrator`及其Spans实现，使用真实SWIG
`BRepGProp_Face/Domain`、BRep/Geom adaptors、原始pcurve及精确曲线交点。
长度属性转为`BRepGProp.LinearProperties`；体积保持原默认/自适应分流、有效shape类型、
closed-shell与orientation过滤、原顶点出现次数加权参考原点和独立局部surface变换。
应用属性快照使用`ModelMassProperties/ModelInertia/MeasurementUnits`，无旧SDK值对象依赖。

十矩积分保留原8/16点求积、补偿余项传播、每跨距200万采样/20层递归限制、
几何尺度预算、roundoff底限、每个矩的最终全局误差检查以及惯量的重心平移。
保留offset/trim递归、周期结点资源上限、extrusion/revolution隐藏结点、
反向pcurve参数、有限UV域边界和V结点交点划分。积分仍使用原始面边界，不先重建pcurve。
56文件86个显式volume调用已切换，9个混合area/volume入口中的volume分支同步切换，
另有3个原length调用和2个独立GProp对照改写为SWIG。以上是源码改写计数，不是API完成率。
原模型、测试名、质量/重心/惯量阈值、误差和耗时条件没有放宽，尚未执行。

原始pcurve必须使用真正的`BRep_Tool.CurveOnSurface(edge,face,ref first,ref last)`。
Wrapper的D146已给出准确源码合同，采用原C++默认`bool*`参数省略形式；当前s113没有此重载，
新SWIG/程序集/包尚未接收，不能声称可编译。`BRepAdaptor_Curve2d.Curve()`可能展开trimmed
曲线并改变空值/范围行为，已拒绝作为替代。

2026-11-11已按Wrapper当前生成器及支持源码合同接入面积的精确跨距分割。
`NativeAreaProperties`通过`ShapeUpgradeCallbacks.CreateCurve2d/CreateCurve3d/CreateSurface`
提供三个应用Compute实现，每次读取当前几何及split范围，计算原`GeomAbs_CN` intervals，
调用原SetSplitValues，再根据合并后Length设置NbCurves或NbResultingRow/Col和EncodeStatus。
工具安装到原WireDivide、FaceDivide及ShapeDivide，并在`ScopedCallbackScope.Invoke`
中同步执行。scope返回后读取FAIL和结果，回调错误通过Wrapper外层通道传递。
全部面积、长度、体积的属性种类和动态分派已使用应用`MassPropertyKind`。
原默认面积计算与存在结点断点时的1e-9自适应路径、原容差范围和全惯量输出继续使用。
Wrapper回调生成输入及异常来源传输已有源码变更，新生成程序集与包接收待完成。
2026-11-12恢复协调后，Wrapper已记录D147/D148累计输入s129和准确消费合同。
三个回调工厂、28个状态方法及异常来源仍待统一SWIG、编译、运行和包接收。

### 拓扑邻接与几何检查源码迁移

2026-11-11新增`TopologyAdjacency`，由原`TopExp.MapShapes`和
`MapShapesAndUniqueAncestors(...,false)`构造唯一子形状、祖先及零基关系索引。
所有形状值独立拥有包装，临时原生map在返回前释放。关系顺序沿用原生list顺序，
外来祖先索引检查及部分失败时的owner释放由应用承担。

`NativeTopologyEditing`提供原拓扑map的零基索引、唯一partner查找、方向调整和
子形状替换/删除。替换与删除先检查源图成员身份，删除root继续按原合同拒绝。
孔识别、制造尺寸、基准、绘图附着、选择、渲染及既有测试/诊断调用同步使用新入口。

`NativeGeometryInspection`使用真实BRep adaptors提供curve/surface类型、有限参数域、
端点、D1/D2、单位切向和面法向快照，以及选定edge/face的原pcurve求值和edge trim。
曲线与曲面种类改为原`GeomAbs_CurveType/GeomAbs_SurfaceType`。
面法向的reverse处理、退化切向/法向检查、UV范围与trim方向按原实现迁移。
类型及调用迁移第一批改写113个作者文件，后续属性及wire-face调用批次另改写49份文件，
两批文件可重叠。清点数量仅描述源码修改范围。

带孔wire-face构造转入`NativePlanarFaces`，应用先通过`NativeShapeCopy`执行完整几何拷贝，
补齐复制闭包外的原pcurve表示，再用MakeFace及Add安装显式外环/内环。
原256孔上限、输入顺序/方向和最终BRepCheck要求继续执行。

### 独立拓扑快照与普通BRep入口源码迁移

2026-11-12将原RepairSnapshot的应用协议转入`TopologySnapshot`。
快照通过完整几何拷贝拥有独立图，保留原TopExp全图顺序、首个直接父索引、方向、容差、
身份与revision绑定选择，以及逐项诊断、容差分布和原始GProp诊断指标。
指纹继续使用无三角网格/法线的CURRENT BRep序列化字节和SHA256，保留256MiB上限。

线框保留完整连接遍历及损坏链直接子边回退、signed order、chain数量、端点gap、
3D/UV gap、退化边、自交和不可用状态。shell保留方向检查和共享edge连通分量。
小面、strip/spot诊断继续使用原ShapeAnalysis方法。自由边界保留closed/open顺序、
源边索引、长度和端点gap，平面面积在深拷贝wire上构造并验证face。
123份作者文件的快照类型与选择协议已改写，未执行原测试。

直接父子索引和损坏链遍历需要真正的`TopoDS_Iterator`。
s113明确以缺少retained-owner policy排除此类，已向Wrapper会话提出精确接口及所有权要求，
其会话已确认继续源码/输入工作。应用当前按原OCCT构造、More/Next/Value调用，
仍需接收最终绑定合同及生成输出。不能用递归Explorer推断直接父子关系。

普通BRep读写的29份作者调用改用`NativeBrep`，保留输入存在性、输出目录建立、
完整输出路径返回和原生读写失败。该批与快照调用改写的文件可能重叠。
共享引用/完整occurrence表、建模历史及局部编辑协议继续在完整迁移范围内。

### 同图引用与完整occurrence的源码迁移

`BrepReferenceSnapshot`、`BrepOccurrenceSnapshot`及共享`BrepGraphProtocol`已在应用层
转写原ConsumerSerializedReferences算法。保留OCRREF25/OCROCC26的schema1字段顺序、
little-endian整数、BRep与table联合SHA256，以及64MiB、512行、64层和100万拓扑的边界。
输入保留原文本图header/count、token参数和尾随数据检查。

捕获使用原`BRepTools_ShapeSet(true,false)`和CURRENT格式，向同一个encoder登记累计位置。
已核对TopTools_ShapeSet.cxx的原Add实现，先Add(S.Location())再查询无location的TShape。
根已完整Add后，应用按原顺序对其真实成员调用Add，并核对TShape数量及有效返回索引。
现有ChangeLocations返回副本的getter继续用于快照语义。

解码通过同一个ShapeSet执行graph流读取、当前游标的root读取和独立token流的member读取。
引用逐项验证actual root membership、类型/方向和canonical Write。
完整occurrence另执行原直接子序列遍历，验证全部独立路径、循环/深度边界、
path与token的IsEqual身份、same/exact多重性及完整覆盖。
同图查询独立持有native形状值，公开member proxy释放后仍可由query owner解析新值。
导入字节仅建立本次decoded图的证明，原capture来源由内存中的实际捕获过程标记。

27份现有作者消费者已具有应用namespace入口，其中4份本批补齐，原测试名称和断言保持。
`OcctGeometryBridge`的普通/引用/occurrence分支与已有文档资产策略继续使用原schema。
本轮未运行这些测试，完整建模历史和局部编辑仍待迁移。

Wrapper的D149/D150源码消费合同已核对，TopoDS_Iterator保持原构造和More/Next/Value，
ShapeSet的Read保持void、原virtual派发及同一NativeMemoryStream游标。
当前流合同支持已审查的ShapeSet类型与默认GeomTools handler，应用未安装自定义handler。
完整生成输出、双侧编译、行为及包消费仍待全部源码切换后的集中检验。

### 建模历史、圆角/倒角、拔模与孔的源码迁移

2026-11-12将`BooleanHistoryModeling`、`ShapeHistoryModeling`、
`DefeatureHistoryModeling`及完整`LocalFeatureResult`数据协议移入应用层。
`NativeFeatureInputGraph`先构造一个完整compound，再执行一次原生几何拷贝，
保留共享实例身份，并通过ModifiedShape按每个原输入的全拓扑map顺序建立对应。
将输入临时加入compound时恢复原Free标志，输入每项10万拓扑和结果历史100万行上限保持。
诊断快照顺序通过真实copier对应、IsSame和方向逐项证明。

布尔保持原argument/tool分组、NonDestructive、串行和FillHistory参数。
Generated、Modified、Unchanged、Deleted和Unmapped由原builder或最终BRepTools_History读取，
保留原生关系次序、分裂/共享目标及未进入final map的关系。变换使用真实ModifiedShape，
组合体按原生成员身份记录每个输入来源。移除面逐项确认删除，并可组合原生同域合并历史。
Boolean诊断使用D151的`DumpErrorsBounded(65536UL)`和`DumpWarningsBounded(65536UL)`。

标量law定义、复合/裁剪/域映射、全局控制凸包下界、接点和双侧导数可用性已转写。
实际求值使用Law_Constant/Linear/Interpol/BSpline/BSpFunc/S/Composite。
原256 elementary spans、65536数值缓冲及区间上限保持，原始参数及导数缩放继续执行。
Trim后的独立Handle按原顺序加入列表，通过D152的SetChangeLaws赋给实际原生composite。

圆角与倒角保留Discover/Simulate/Build、完整contour顺序/源边/顶点/相对弧长、
常量/变量/采样半径和顶点约束。变量半径沿用原Chebyshev采样适配，
每边17至4097采样、每contour总65536采样、正控制凸包及实测误差门槛保持，
闭合接缝、全局插值和共享顶点一致性按原算法判断。
模拟返回独立圆及其trim角度，故障与partial结果继续独立保存。
倒角保留三种尺寸及throat/penetration模式和实际support成员检查。

逐面拔模先以独立原生probe执行Add和Build，证明实际传播集合，
再由共享builder核对所有program的无重叠及ModifiedFaces覆盖。
孔按原Status、HasErrors、显式Build和非空结果共同判断完成，
保留五种bounds/control模式及BOP派生builder的完整源拓扑历史。

历史writer标记改为Wrapper，原h2b2选择及已支持的布尔/移除面/复合孔/阵列历史标签继续识别。
重放仍检查相同schema、源revision/asset/fingerprint、结果fingerprint、数量、额外输入及全部关系。
未知标签与同kind目标交换继续拒绝。新增7项来源兼容回归用例仅有源码，尚未执行。
作者消费者清点为32份history、6份contour/law、8份hole，文件范围可重叠。
本批实际调用改写与preimage记录已保存，清点数量描述源码范围。

上述代码尚未编译或运行。草图/曲线/自由曲面、XDE与Viewer及工具运行库加载
仍在全部迁移范围。

本批源码检查点的原实现、Wrapper合同、迁移前像及哈希保存在
`G:\proCache\Cadoryx\persistent\swig-migration-001`，run继续保持Active/Pinned。
当前[手动删除清单](MANUAL_DELETE_LEDGER.md)已按最新登记刷新，50个旧build进入复核队列，
1个回放依据不足，139个按保留规则保护。目录存在性、大小和消费者仍待核对。
checkpoint9的Plan在扫描前被手动锁阻止，Verify/Apply未执行，删除0。
原artifacts入口保持未访问，当前迁移输入和唯一证据继续保留。

### 有限特征与作者输入域的源码迁移

`LimitedFeaturePlan`使用原`BRepFeat_MakePrism/MakeDPrism/MakeRevol/MakePipe`。
Create保留原From/Until/spine组合、长度/角度和模式限制，复制整个共享输入图。
每次Build另作私有几何拷贝，验证support属于base或profile、滑动edge/face成员及重复约束。
各类builder使用原构造参数与Perform/Until/FromUntil/end/through/组合限位入口，
保留IsDone、CurrentStatusError及完整Generated/Modified/Deleted历史和失败诊断。

端盖使用Wrapper D153的`BRepFeatFormState.FirstSourceShape/LastSourceShape`与
`MappedShapes`，按原myMap.Seek处理缺键。两类接触边由真实protected列表独立快照读取，
所有组按最终map成员过滤并采用canonical方向。侧面只从profile-edge的Generated最终face
关系按原顺序去重。原限位行保留输入slot、group和未指定kind的-1值。
准确合同见Wrapper的`docs/feature-form-state.md`，应用继续使用现有四种builder构造函数。

`AuthoringInputCopy`转写原ConsumerGuidedAuthoring的完整compound拷贝及六类问题报告。
源/目标各参数map、联合成员计数和copier真实ModifiedShape逐项建立独立域地址。
缺失对应只捕获实际Standard_NoSuchObject来源，不推断目标。原100万行、512输入及
每target域100万拓扑的边界保持，Free标志在原成功/异常路径恢复。
参数共享、缺失对应、越界、类型变化和旧身份复用均由原生身份判断。
完整occurrence、history源地址和最终结果身份三项证明能力沿用原报告声明。

13份既有作者消费者已具有应用namespace入口，本批调用文本改写0，清点和preimage记录
保存到G盘persistent。D153尚无本轮生成程序集和包资格，整体源码切换后再集中生成、
恢复、双配置构建和原测试。当前迁移保持Active/Pinned。

2026-11-12已接收D153的s136源码输入终态，`ff01/checks.json`的SHA为
`A5519258BF70B6782F2A072465977E9B862450A95329A6ED13439C0075F2DAE6`。
已逐项核对之前保存的六份Wrapper合同/支持源哈希，均与当前封存源码一致。
五个辅助动作独立记账，当前生成程序集、编译和行为检验仍待集中执行。

### 基础草图曲线、链与轮廓的源码迁移

`SketchTypes`将原不可变作者点/向量/方向、平面、参数域和曲线表转入应用层。
三维坐标使用应用`ModelPoint`值，变换、正交化、裁剪、分割和反向算法按原源码迁移。
`NativeSketchCurve`使用真实Geom2d线/圆/椭圆/Bezier/BSpline和原trim参数。
线段保留原Precision.Confusion门槛，自由曲线保留原poles、weights、knots、multiplicities、
degree和periodic构造，平面按原gp向量/轴验证和构造。

`SketchModeling`使用原D1、投影和相交器，保留反向参数与导数、周期conic结果回映射、
按距离/参数的稳定排序、孤立交点和重合区间边界。普通Intersect同对象继续使用原
self-intersection构造，InspectIntersections继续作为两个有限操作数分类。
返回应用数值快照，临时Handle和原生结果值在消费后释放。

成边使用原GeomAPI.To3d和MakeEdge，再应用作者方向。成线仍先创建全部edge，
逐边使用Copy(false,false)得到独立拓扑，再更新其顶点容差并按原序Add。
成面保留MakeFace(outer,false)、原孔序及BRepCheck；该入口保持原可用孔数量范围。
包含关系使用原XY平面、世界点分类且仅接受IN。偏移使用原join、altitude及closed-result参数。

原链排序、局部缺陷和交叉检查、孔环方向/嵌套检查、逐结点8/16点Gauss面积与20层递归
算法直接迁移。当前Cadoryx没有调用的原SDK静态XDE交换快捷方法保留在原SDK源码依据中，
实际项目交换调用继续由后续XDE迁移覆盖。

基础作者消费者的准确范围为45份，4份补齐应用namespace入口，另外12份文件的17处
已审查shape有效性调用转为`NativeBrep.IsValid`。原输入、测试名称和断言条件继续保留。
首次批量清点误包含3份同名文档类型文件，已从原preimage逐字节恢复，修正记录单独保存。
数据层继续使用原文档类型及依赖图。

本批源码、原实现依据、preimage和修正记录保存至G盘persistent。
草图表达式、精确延伸/导数、表达式轮廓/区域和自由曲面仍在整体迁移范围，
没有运行restore、SWIG、编译、测试、native或UI。

### 周期精确距离与实体对检查的源码迁移

`DistanceTo`转入应用层`NativeDistance/PeriodicDistanceQuery`，不再依赖旧SDK的
`OcctSharp_PeriodicExactDistance`。完整算法以原`BRepExtrema_DistShapeShape`发现候选，
使用真实`BRep_Tool.Curve/Surface`、`GeomAPI_ProjectPointOnCurve`、D2及face classifier。
只规范化投影区间，不重建edge、改变range/pcurve或重新匹配支持实体。
跨接缝投影保留原参数、人工seam端点、64层trim上限和参数分辨率检查，
接受与去重继续使用原64倍机器epsilon及`IsSame`支持身份。

内部周期极值保留原梯度/Hessian、正定Cholesky检查、16轮Newton和16次backtrack，
检查原有限参数域及face内部；只在实际需要修正时建立原拓扑map，成员证明在采用结果之前。
原候选次序、数量、未修正候选和InnerSolution语义不变，不按距离重新绑定或发明新结果。
应用结果复制点值，详细结果的支持实体拥有独立TopoDS值包装，可在查询释放后保留。

生产实体对检查及probe分类改用`ModelPairClassification`，分离/接触/包含/干涉保持原值。
原tolerance默认值、体积阈值、smaller-volume containment规则和原500/8等断言继续保留。
该路径按原合同使用普通原生Common及GProp对照，不借机改变其算法/默认参数。

旧实现只在`RefineInterior`的窄作用域捕获`Standard_Failure`并保留该原生候选。
SWIG当前把某些原生、std和绑定错误映射为相同.NET异常类型，不能catch全部
`InvalidOperationException`或按错误文本猜测。已与Wrapper冻结来源合同：
真正的原生`Standard_Failure`及派生异常保留原.NET类型，并带
`Exception.Data["OCCT.Native.StandardFailure"] = true`；原生类型名使用`OCCT.Native.Type`。
应用只在上述窄作用域检查该标志，应用数值domain失败另用私有异常；其余错误正常抛出。
D148异常来源的支持源码和累计输入已接收，统一生成及新包仍待完成。

不能为消除旧名称而降低周期面/跨距/有孔曲边界的原有精确性。

**当前是尚未完成、尚未恢复可编译性的迁移工作树。** 包引用切换和类型别名不构成全部迁移；
旧API命名空间、XDE/Viewer、历史和证明协议仍存在。没有运行restore、编译、测试或native/窗口验收。
不重新启动旧109回归，不将旧PASS回执用于新Wrapper。

## 必须完成的全部范围

| 范围 | 必须替换的内容 | 当前状态 |
| --- | --- | --- |
| 依赖与加载 | 所有活动工程、模块包、native归属、ABI/运行库清单、worker启动与许可证 | 包引用入口已切；本地新包接收、加载/manifest/许可证待完成 |
| 基础值和拓扑 | 数学、变换、拓扑枚举/cast、拷贝、BRep读写、检查/属性 | 拓扑检查/邻接、几何和独立拓扑快照、三类物理属性及BRep文件入口已源码接入，游标与新引用赋值源码合同已接收，其余copied值和包资格待完成 |
| 精确建模 | 草图曲线/区域、布尔、拉伸/旋转、孔/螺纹、扫掠/放样、偏移/抽壳/拔模、局部编辑 | 布尔/变换/组合/移除面、标量law、圆角/倒角、逐面拔模和孔已源码接入，其余建模器及完整参数继续迁移 |
| 历史与持久化 | 原生成/修改/删除历史、共享实例、引用/出现表、proof和迁移 | 同图引用/完整occurrence、整图拷贝与上述建模历史源码已接入，原标签兼容检查保持；protected分组已源码接入，其余proof协议、包与运行资格待完成 |
| XDE与交换 | STEP/IGES/STL、OCAF文件、定义/实例、单位、样式/材质、PMI | 2026-11-17源码接入Create/Open/Save与STEP/IGES读写；安全持久化driver、IGES克隆、精确XDE写scope待Wrapper缺口 |
| Viewer | 原生窗口/视口、AIS/XCAF、选择/捕捉、相机、材质、剖切封口、测量、网格 | 2026-11-17源码接入NativeViewer（V3d/AIS）；窗口绑定W1/W2、render profile W3、appearance W4待Wrapper |
| 所有消费者 | WPF/CLI、worker、原测试、诊断/模板、集成项目及执行器 | 一并列入；不能只切主工程后留下旧DLL脚本 |

### 2026-11-16高级作者与曲面源码检查点

高级扫掠已接入Preflight、等距截面Simulate及Build。保留七种frame、实际spine顶点的严格递增attachment、
截面closure、border contact平面检查、同一实际原生law的控制凸包正性及逐join值连续性，
以及原solid policy与partial history。每次执行仍独立复制整个依赖图，输入复制报告的SourceDomainId
连接计划的TargetDomainId，历史源域在原生算法改变工作图之前捕获。

高级放样显式保留BRepFill_CompatibleWires的工作截面，保持原权重、参数化、连续性及mutable input设置。
端点vertex通过原退化edge/wire路径进入算法。历史按原Generated再Modified顺序读取，
通过实际map的IsBound/Find组合compatibility历史，保留空关系、端盖与兼容截面行。
Offset曲线准备保留原有限trim、GeomConvert_ApproxCurve、同一端点身份、位置变换、参数相等及完整wire遍历检查。

曲面EvaluateMany/SampleGrid保持UV域、局部奇异图、位置变换和反向曲率处理。
SampleCurve使用D158的GCPnts_UniformAbscissa owning adaptor源码合同，保留SameParameter/SameRange、
原pcurve、反向次序及D1归一化。原始曲面与pcurve检查在复制/变换前调用C++精确typeid辅助合同，
保留原直接子遍历、cycle guard、未知类型拒绝和逐层/总系数预算。曲面系数保留全部实际Weight值，
只有严格等于1的完整数组才省略定义权重，原生rational分类独立记录。

已核对D157消费文档与实际支持源码。D158工作区的
`G:\proCache\OCCT.CSharp.Wrapper\s142\workspace\artifacts\ts01\checks.json`
实际状态为failed，错误为`Exact-type target identity differs from original owning Handle`。
本批精确类型和采样调用仍是待接收生成输出的源码合同。没有执行SWIG、restore、编译或测试。

2026-11-16后续接收修复后的D158 s143终态。五项来源/资格/消费合同文件SHA均与Wrapper报告相符，
包括消费合同`96A8F7D2FCD128BAAE5CB6D99753A652309D92FA6A723714E2E47101524C6A66`。
s142首次失败继续保留。新SWIG输出、程序集和包仍待全部源码迁移后的集中检验。

本批另外将30份既有调用文件中的旧点值转到ModelPoint，并从58份已迁移消费者删除旧namespace导入。
核对原Transforms.cpp后把应用Transformed的CopyGeom/CopyMesh恢复为原false/false，
显式深拷贝继续由已有NativeShapeCopy及AuthoringInputCopy承担。新增Kind读取通过C#扩展属性调用原ShapeType。
这些都是源码修改范围，完整方向投影/证明、XDE/交换、绘图、Viewer、工具和运行库接收工作仍在继续。

修改前像、Wrapper合同与当前源码保存在G盘persistent的20261116检查点，用户预存文件单独保护。
当前任务保持Active/Pinned，旧artifacts保持禁止访问，生产清理仍受手动锁保护。

### 2026-11-16绘图、普通特征与运行库源码检查点

`TechnicalDrawing`使用真实HLRBRep_Algo/PolyAlgo与HLRToShape，保持原projector轴构造、perspective/focus、
十层次序和多边形空iso层。polyline保持原explorer occurrence、Line两点、其他曲线原均匀参数采样、
闭合判定和32位点数边界。剖面仍由原BRepAlgoAPI_Section产生，剖切材料/孔和hatch继续由原生布尔裁剪。

STL/IGES普通几何入口移到`NativeShapeExchange`，保持原root transfer、MM/BRep-mode、
原mesh参数和并行标志、显式ASCIIMode设置，以及非ASCII STL路径的独立输入/输出暂存。
STEP原生读写还包含原SDK的精确offset和读取兼容编排，这部分继续迁移。

`NativeFeatureModeling`保留batch Boolean、boss/pocket及defeature的原参数、repair/unify选项、
源operand分组历史和每组modified/generated的IsSame去重。history遍历保持root后各TopoAbs种类顺序，
仅vertex/edge/face/solid调用原生历史方法，仅原生StandardFailure来源触发原空关系处理。
这条旧分组摘要协议与已有完整拓扑历史协议各自保留。

`ShapePresentationBounds`转写原face/edge/vertex唯一primitive清点，仅实际有限primitive贡献显示边界，
显式保留无界标志及空图void，继续使用原Add(false)和Precision.IsInfinite。
22份直接ShapeTransform调用文件改为拥有型gp_Trsf编排，创建与释放在应用方法内完成，
平移/旋转及原轴/有限值检查保持。生产绘图拓扑候选将预期几何拒绝与原生异常来源分别处理。

运行库观测使用`NativeRuntime`。ManagedVersion读取实际Foundation程序集版本，PackageVersion读取其
AssemblyInformationalVersion，AbiFingerprint通过原生Foundation导出并与Wrapper已验证部署核对。
OcctVersion按D159的`OCCTFoundation.OcctVersion()`读取实际加载TKernel的
`OCCT_Version_String_Complete()`，没有从包名推测OCCT版本。
D159 s145四项来源/资格/消费合同SHA已相符，消费合同SHA为
`F13F0396020F2D933578EBEDD5B73A0993A0B16CA5B510972E5324D551E969AF`。
旧诊断回执仍需随执行脚本迁移到新包/模块清单与ABI指纹，原生生成、构建和运行仍待集中执行。

checkpoint13为源码提交`7a1c9e6`，158个文件变更包含此前尚未提交的草图/自由曲面批次。
其清理Plan在手动锁处扫描前拒绝，Verify/Apply未运行，删除0。当前检查点继续保留G盘独立证据及用户预存文件。

checkpoint14为源码提交`096ade0`，66个文件变更，清理Plan同样在手动锁处扫描前拒绝。
后续将四个分支候选工程的旧OcctSharp DLL通配引用/排除项切到匹配的NativeOcct与Wrapper模块。
清点工具此前将Python模板中的PackageReference文本也计入directPackageProjects，已修正为仅统计csproj，
并将一般文本命中单列。旧source-progress3回执保留，修正后的清点仍仅用于定位源码依赖。

SWIG生成器输出是只读参考，不在Cadoryx里复制/改写generated。
原生缺口交给Wrapper会话维护生成器；本轮已由其会话确认并在实际生成源码中找到
`OCCT.TopoDSFunctions`，具有8类cast及Mutable重载共16入口，不是缺失API，后续直接使用该原生转换。
其source-only确认不是当前应用的编译/运行证据。
不得为了消除编译错误使用无类型IntPtr、空实现、恒定成功或回落旧OcctSharp。

### 2026-11-17 Viewer、XDE文件/交换、STEP及测试/WPF源码检查点

`Cadoryx.Rendering.Occt/Viewer`新增应用层`NativeViewer`，按旧OcctSharp.Native的Context/Presentations/
Navigation/Selection/Clipping/Manipulators/Dimensions/Lighting/RenderProfiles/Appearance/Textures/ReviewCamera
及渲染健康源码逐项转写到SWIG的V3d/AIS/Graphic3d/PrsDim/OpenGl类型，不再引用OcctSharp。
保留原Display/DisplayInMode、颜色/透明/显示模式/overlay/选择模式、子形状覆盖及原包含检查、
View Cube（26方向、hover、滚转箭头、仅右上190像素检测）、投影/相机目标（分离camera副本）、
滚转、pick ray、world↔screen、截图暂存、clip plane、长度/角度标注、Manipulator（attach选项、
skin切换重挂、Start/Transform/Preview/Stop及位置回滚）、light rig整体替换与失败回滚、render profile校验、
review appearance（全部drawer及XDE子形状drawer、纹理/平面映射/UV检查、Reset恢复原shading aspect）和
ViewerRenderingHealth（StructureManager.IsDeviceLost、共享GL上下文有效性）。输入控制器按原状态机迁移。
`OcctViewport`及各partial、WPF窗口/诊断改用应用类型；剖切封口直接编辑原`Graphic3d_ClipPlane`。

已知差异：旧SDK以原生AIS_ColoredShape子类共享source的计算结果（重写Compute/ComputeSelection），
SWIG没有虚函数覆写，`ViewerSource`实例改为各自独立的AIS_ColoredShape并复制XDE样式，视觉、位置、
选择与覆盖语义保持，GPU/内存共享优化缺失。纹理像素经内存PNG由`Image_AlienPixMap.Load(NativeMemoryStream)`
无损导入，未使用原生指针。

`XdeDocument`补齐Create/Open/Save(BinXCAF/XmlXCAF)、ReadStep(含选项、关系语法规范化、精确offset距离scope、
样式目标预转移与STEPCAF未绑定样式恢复)、ReadIges、ReadExchange、WriteStep(含选项)和WriteIges。
`NativeShapeExchange`补齐ReadStep/WriteStep；`ExactStepOffsetReadScope`转写原非冲突单位路径。
测试中旧SDK语义测试改为同名SWIG原生调用（GC_MakeArcOfCircle、Bezier/Array1、GeomAPI/Geom2dAPI_Interpolate、
IntCurvesFace_ShapeIntersector），原生失败断言改为`OCCT.Native.StandardFailure`来源标记。
`runtime-baseline.json`、`scripts/verify.ps1`和`scripts/build-installer.ps1`改为OCCT.Wrapper包版本与程序集检查。

#### 本批提出的Wrapper缺口（应用源码已按下列合同编写，待Wrapper生成后集中编译）

| 编号 | 需要的C#入口 | 原生依据 | 使用位置 |
| --- | --- | --- | --- |
| W1 | `Handle_WNT_Window.Create(nint hwnd)` | `WNT_Window(Aspect_Handle, Quantity_NameOfColor=MATRAGRAY)`，当前因裸句柄参数未生成 | NativeViewer构造 |
| W2 | `Handle_V3d_View.SetWindow(Handle_Aspect_Window)` | `V3d_View::SetWindow(window, Aspect_RenderingContext=NULL)` 的D146默认指针省略形式 | NativeViewer构造 |
| W3 | `Handle_V3d_View.SetChangeRenderingParams(Graphic3d_RenderingParams)` | `ChangeRenderingParams()`可写引用赋值（D152同类） | ViewerRendering.SetProfile |
| W4 | `Handle_Graphic3d_AspectFillArea3d.Create(Handle_Graphic3d_AspectFillArea3d)` | 原复制构造（D155同类） | review appearance覆盖 |
| W5 | `STEPControl_Writer.SetShapeProcessFlags(ShapeProcess_OperationsFlags)` | `ShapeProcess::OperationsFlags`（std::bitset）空集合 | 精确offset STEP写出 |

另外沿用已登记缺口：XDE-PERSIST-VIRTUAL/XDE-RELOCATION-TYPES（NamedData/NoteComment安全driver未安装，
Open/Save当前使用标准BinXCAF/XmlXCAF driver）、XDE-CLONE-METADATA（IGES读取直接使用调用方拥有的transfer文档，
未再克隆到第二文档）、ShapeCustom NewSurface（IGES写出遇直线拉伸面明确拒绝）、精确XDE STEP写scope
（含offset时明确拒绝）以及多单位冲突的context-local reader副本（明确拒绝）。这些路径抛出
NotSupportedException，不以静默缺面或改变几何代替。

#### 仍待迁移

- `Cadoryx.Kernel.Occt`的有限FromSurface拉伸证明链（`OcctFiniteSpanExtrusion`→`FiniteFromUntilNativeCandidate91`→
  `CertifiedProjectedFace91`/`DirectionalBoundaryCoefficientCertificate91`/`OriginalBoundaryCoefficientReader90`/
  `FiniteFromUntilLimitDomainProof`/`OcctSurfaceProofContracts`）仍调用旧SDK的DirectionalBoundaryProjections及其
  原始解析/BSpline/谐波系数证明；对应原生实现只存在于旧生成器片段，尚未转写。它由`OcctFiniteSurfaceExtrusion`
  的FromSurface分支实际调用，不是未用草稿。
- 各`packages.lock.json`仍记录旧包，首次还原需重新生成锁文件。
- `tools/`、`integrations/occtsharp-boolean-history`及`scripts/verify-public-occt-*`等旧包验收工具按用户决定暂不迁移。

本批没有执行SWIG生成、restore、编译、测试、native或窗口作业。

## 完整迁移后的集中检验

### 2026-11-16 持久化兼容载荷与精确交换源码检查点

`ExactStepOffsets.PlanarCurves`保留原3D→2D精确曲线变换，支持line、circle、ellipse、
Bezier/BSpline、trim及offset，使用原256*machine-epsilon共面/法向证明及间接Ax3的X×Y符号。
完整权重、节点、重数及周期性直接转入原Geom2d构造器，BRep编辑前先完成全部pcurve证明和分配。
原edge-face范围、SameRange/SameParameter与100000预算继续执行。
`TransferSkeleton`保留原线/圆offset解析恒等式、trim参数、seam拒绝、曲线/面location及私有BRep范围。
`CompleteTransferred`从真实FinderProcess的ShapeMapper清点原edge/face绑定后调用既有精确完成链。

应用持久化载荷继续使用原版本、kind、marker和字段宽度。
NamedData按UTF8字节排序键，保持整数、double位值、字符串、byte的int32槽及完整整数/实数数组。
Null数组的(1,-1)与自定义lower的空数组保留各自编码，沿用16MiB、4096条目和1048576数组值预算。
NamedData stock-safe副本及需扩展判定按原binary/XML条件编排。
NoteComment保留原Unicode扩展与legacy字段读取，二进制Note保留4MiB字节、MIME和可打印兼容内容，
XML RGBA使用原RGBA1加四个IEEE double十六进制字段。
整数/实数/字符串/byte数组及reference-list空集合继续保留原GUID、lower及binary默认GUID补位。
这些源回调尚待全部driver注册及完整生命周期接入。

`XdeTreeCopy`按D142/s117拥有型TDF游标清点原label和attribute，保留百万项预算、
owner属性省略、label+GUID+native DynamicType名称签名和四类TreeNode链接次序。
全树relocation保持原AfterRelocate(true)、外部引用拒绝和完整属性/链接比对。
隔离重载后的空label路径与ShapeMap缓存恢复、实际source TShape独立性证明已源码接入。
GUID文本使用原Standard_GUID.ShallowDump，其原实现仅输出ToCString结果。
native类型名称按D163拟接收Name合同读取，精确内存持久化和STEP reader上下文scope仍待串接。

D162 s150 source snapshot、qualification、source review、consumption contract及prepared contract
五项SHA均相符，消费合同SHA为
`27314A0CA8F4A28EA3C5225758FA6670E5BFD9A444F0EA85D68886940734A60C`。
它提供25个driver工厂、42个真实override及帧内relocation/XML节点操作，当前仅源码/输入。
SafeReferences的TDF属性NewEmpty/Restore/Paste和driver.NewEmpty仍需继续接入，
XML storage protected AddNamespace需要写入前配置，原header在AttributeDrivers回调之前产生。
父对象ChangeReader/ChangeWriter、FloatWriter的可回写引用、STEP flags pair、
原bool Print内存输出、文档内存流和IGES LineExtrusion的NewSurface override已交Wrapper继续。
这些缺口与Create/Open/Save、完整交换、Viewer及其他剩余消费者一起继续迁移。
生成、restore、build、tests、native和UI仍按整体源码迁移后的统一安排执行。

### 2026-11-16 XDE/OCAF与STEP源码检查点

应用层新增XdeDocument/XdeLabel/XdeTransaction，label只保存父document和稳定Entry，
每次通过原TDF_Tool.Label解析临时拥有型label。事务沿用NewCommand、CommitCommand和AbortCommand，
提交后将原undo链First的delta命名，未提交Dispose自动abort，关闭document后label操作继续拒绝。
装配遍历保持原local→world位置组合、路径和活动祖先cycle检查。

颜色保留general/surface/curve三个独立通道及visibility，layer保留原名称序列，
物理材质通过真实MaterialRefGUID父节点读取，PBR摘要使用原浮点字段及原Common→PBR转换。
presentation快照保留原XCAFPrs.CollectStyleSettings与独立TopoDS值副本。
validation沿用原闭合体积分、绝对area/volume和volume<=1e-12时的surface centroid。

CopyPresentationMetadata与CopyTransformedDefinition由应用按原XCAFDoc_Editor及旧适配器分支编排。
完整Common/PBR包含原texture Handle，alpha/cutoff/faceculling一并复制，单次变换按来源material label
共享独立目标材质。变换先消去原root location，再使用原BRepBuilderAPI_Transform的真实ModifiedShape，
对每个标记子形状检查kind、实际结果membership和唯一性。源validation及Comment继续按原选择规则处理。
RepairDocumentSession使用独立TopologySnapshot、原BRep fingerprint和原完整TopExp索引，
子形状标签创建要求当前transaction及原simple-definition成员关系。

五个生产kernel样式/桥接文件和六个既有测试/窗口/探针文件的XDE类型已切到应用。
XdeDocument的Create/Open/Save工厂和完整STEP/IGES执行仍待继续迁移，当前私有application/document
字段已建立归属，工厂尚未接通。旧NamedData/集合/Note及精确XML color持久化保护仍需真实driver回调。
D160确认现有普通Handle代理的同名Paste/AttributeDrivers方法缺少托管virtual override，
Wrapper会话继续处理通用回调及relocation类型合同。

STEP的固定18-token关系语法转为原字节处理，保留quoted/comment、未知或不完整语法的原输入路径，
规范化后通过原路径ReadStream读取。D161 s147的source snapshot、qualification、source review及
consumption contract四项SHA已相符，消费合同SHA为
`844EFD3C51846FFFFD73F81075F304CB388BA49EEF41A867636240271FC3B446`。
首次s146输入失败保留，当前只取得源码输入合同。
ExactStepUnits保持原每个representation的单位解码、重复类别拒绝、64*machine-epsilon比较及writer transfer因子一致性。
ExactStepOffsets已加入精确basis/offset转换、真实transfer binder要求、edge/extrusion完成和引用完整性检查。
其余输入scope、context-local副本、pcurve、transfer skeleton及XDE全树复制尚在迁移，STEP公共入口尚未连接。

此检查点保留G盘源码及D160/D161接收回执。全部新增代码仍未编译，完整迁移继续，
生成、restore、build、tests、native及UI仍待整体源码切换后统一执行。

完成上述所有作者调用和执行器后，先核对剩余旧依赖及准确包/程序集边界，
再在新G盘候选运行全部项目双配置编译、保留原名称/次数的完整测试、原模型/PCB/交换/性能及适用窗口。
原精确STEP24延期和真实既有失败继续独立保留；不能把源码清点或工具检查当运行通过。
桌面输入仍需在开始前提示并遵守用户当前无桌面工作要求。

## 来源与保留

初始清点、作者文件ZIP和每批修改清单放在
`G:\proCache\Cadoryx\persistent\swig-migration-001`，所有新编译输出将只放登记的G盘build。
旧仓库artifacts仍禁止访问；手动清理锁不解除。每次检查点调用固定清理工具，
锁内Plan拒绝时记录未扫描/未删除；待删目录仍交付用户手动清理清单。

当前迁移任务仍为Active/Pinned，新增源码快照、preimage、原接口依据及本地feed均需保留。
本轮没有编译输出可列为已淘汰目录，新增可立即删除目录为0。

## 草图表达式源码检查点

2026-11-12 SWIG草图表达式源码接入进行中。表达式、延伸、精确导数、整域证书、链/区域/offset和独立曲线readback已加入应用源码，当前仍需完整源码复核。边长按D154调用期Handle合同接入原GCPnts_AbscissaPoint.Length区间重载，保留非有限和负长度拒绝。Wrapper本轮已终态，累计输入检查通过，真实SWIG/编译/运行及包尚未验证。完整迁移未完成，restore/build/tests/native/UI未运行。checkpoint12清理Plan在手动锁处扫描前拒绝，Verify/Apply未运行，删除0。

当前未提交表达式批次保留原参数、原生树及精确算法。独立数值快照不持有源形状。尚待集中生成后核对签名、所有权和真实运行结果。

## 自由曲线与曲面作者迁移

2026-11-12 自由曲线/曲面作者源码迁移开始。独立定义转入应用，保留原验证、完整权重、节点/重数和周期性；新增原Geom构造与BRep成边/成面、曲线升阶/反向/分段编排。曲面按u*VPoleCount+v读取网格，保留原有界/无界Init参数。曲线编辑原生复制构造在s113无对应Create重载，已向Wrapper会话提出真实生成器合同请求；当前调用形态暂按待接收Create(source)记录，尚未证实可编译。消费者和其余Freeform/Surface API仍需迁移，未运行生成、构建或测试。

2026-11-12 自由曲线/曲面源码继续迁移。新增GeomAPI曲线插值/逼近、定义读取、原参数分割、投影、曲线极值、曲面求交及曲面插值/逼近、BRepFill直纹面入口。端点切向量按原SquareMagnitude<=gp.Resolution拒绝；曲线定义保留原BRep范围、单层trim展开、原生IsRational权重分派；求交沿用旧适配器的参数槽顺序。原生复制构造缺口已追加两类自由曲面，Wrapper会话仍在处理。应用调用端、完整曲面系数/evaluator证明、其余建模和Viewer等未完成。未执行生成/restore/build/tests/native/UI。

2026-11-12 自由曲面编辑与填充源码继续迁移。新增原Bezier/BSpline升阶、U/V反向、裁剪及BRepFill_Filling边界填充，保留原构造参数、IsDone/空面失败、G0/G1/G2与原近似误差槽。曲面编辑复制构造准确合同仍待Wrapper接收。已定位生成器维护的原始系数/原始表示模板，原证明要求复制/变换前的C++精确typeid及evaluator检查；已向Wrapper请求通用精确动态类型谓词，应用保留原遍历/预算。系数读取及表示证明尚未迁移，不以DownCast或OCCT动态名替代。完整迁移和消费者切换继续，生成/restore/build/tests/native/UI未运行。

2026-11-12 平面轮廓、偏移及基础扫掠/放样源码接入。轮廓使用原Ax2坐标运算、闭合插值或MakePolygon；偏移保留Join和IsOpenResult=false；管壳保留Frenet/transition/三容差/degree/segments/ForceApproxC1及原Add参数和MakeSolid条件；放样保留compatibility/smoothing/continuity/mutable=false及仅端部允许顶点。D155四种复制构造签名与应用调用一致，s139输入/依据回执已逐项核对SHA，Wrapper本轮尚在进行，真实SWIG/编译/运行与包未验证。高级guided作者/历史、曲面证明、消费者及其余模块继续迁移。

2026-11-12 自由建模修复/缝合/分割源码接入。Heal保留face/shell/general三种原ShapeFix路径、precision和0.1/10容差边界、真实前后有效性变化；SewHealValidate保留五个sewing参数及原progress。OffsetFaceOrShell复用已迁移原偏移与完整验证入口。SplitTopology保留非破坏模式、每个object独立去重map、vertex/edge/face/solid原历史范围和Modified/Generated/Deleted计数，结果数量继续显式根计数加explorer occurrence。周期自由草图生产调用已改用ModelPoint和应用Freeform入口，原参数及断言保持。其余Freeform/Surface消费者、证明、guided历史、XDE/Viewer与脚本等仍未完成；生成/restore/build/tests/native/UI未运行。

2026-11-12 曲面检查源码接入开始。应用拥有型SurfaceTypes与FaceData保留原支持面和TopLoc位置、有限UVBounds及严格参数条件；Describe/ClassifyMany/ProjectPoints/CreateIsoEdge已接入原BRep/GeomAPI，点投影保留原局部逆变换、face域过滤、世界距离和source/distance/UV稳定排序，等参边保留位置及反向。GeomLProp_SLProps在s113生成参考缺失，已向Wrapper请求真实类型/构造/成员合同，Evaluate/曲率仍待迁移。曲面曲线/边界/修复及调用端、其他全部旧依赖仍继续源码切换。生成/restore/build/tests/native/UI未运行。

2026-11-12 曲面参数化与UV曲线源码继续接入。NormalizeUv/ShiftUv/UnwrapUv/TracePoints保留原取模、ToEven与连续最近候选算法。新增seam分支读取、UV插值/逼近/偏移及拥有值曲线定义；原CopyCurve保留完整周期样条直接Copy、原Geom2dConvert及仅Standard_Failure来源触发的C1/128/14逼近，记录真实MaxError和exact/parameterPreserved/反向/参数范围。拟合保留100000原生输入界限及逐点原投影残差。Lift/derive/交线与边界、完整求值/曲率、原始表示证明和消费者等仍待迁移，生成/restore/build/tests/native/UI未运行。

2026-11-12 曲面提升/边界/线框源码接入。LiftCurve保留原pcurve参数、可选BuildCurve3d/SameParameter、反向和位置。GetBoundaryLoops保留原wire explorer顺序、BRepGProp长度、seam分支/退化标志、空wire省略及歧义环null面积。CreateWire保留显式CopyPCurves、独立3D曲线Copy与原位置、顶点容差、整批Add及原State检查，LiftLoop保持完整拥有型结果清理。原State有效性/唯一边数量/缺曲线/范围一致性/边顶点最大容差已源码迁入供后续Repair复用。其余曲面拓扑、求值/证明、消费者与其他模块继续迁移，生成/restore/build/tests/native/UI未运行。

2026-11-12 曲面裁剪/修复/法向投影/分面源码接入。CreateTrimmedFace保留LiftLoop、显式复制pcurve/曲线、逆位置转换、outer+holes及原面朝向/有效性。Repair与InspectRepresentations保留前后完整State、独立复制、BuildCurves3d/forced SameParameter和原最大容差增长；Inspect返回独立诊断并释放副本。ProjectShape保留独立source/face复制、全部投影控制和原status；SplitFace使用原BRepFeat_SplitShape，逐工具边核对pcurve及最终有效性。首次新建检查接口误取名InspectRepair，已在本批按原契约修正为InspectRepresentations。消费者、其余曲面接口/证明、XDE/Viewer等继续迁移，生成/restore/build/tests/native/UI未运行。

2026-11-12 解析曲面与截交源码接入。五种原Geom面构造保留原轴归一化/正交检查、U/V周期宽度、球极点范围及圆锥/圆环参数域；面面截交保留非破坏、fuzzy、approximation及双pcurve参数，平面截交复用原平面作者。SplitFaceWithDiagnostics保留原FaceCount的explorer出现次数、源/结果精确面积及有效性。NativePlanarSizeInspector生产文件移除旧SDK导入并使用应用等参边入口，原几何证明逻辑保持。其余消费者、求值/表示证明、guided历史、交换/Viewer及执行脚本仍待迁移，生成/restore/build/tests/native/UI未运行。

2026-11-12 曲面pcurve推导和交线源码接入。DeriveCurveDefinition保留原三维曲线逆位置变换、ProjectCurveOnSurface可变Handle输出、位置scale容差及65点真实残差，保留edge朝向和CopyCurve元数据。IntersectCurve使用原有界IntCS点候选和实际face分类/参数过滤，并保留非破坏Common对真实wire/holes裁剪重合区间、端点与中点的原UV投影及稳定参数排序。弧长SampleCurve仍缺GCPnts_UniformAbscissa的adaptor构造，已交Wrapper核对引用生命周期后提供真实合同。其余曲面求值/证明、消费者、guided历史、交换/Viewer与脚本继续迁移，生成/restore/build/tests/native/UI未运行。

2026-11-12 自由曲面/曲线调用端继续切换。NativeHoleInspector和OcctSketchEdgeProjection移除旧SDK导入，使用应用Surface/Freeform入口；SketchPeriodicIntervalTests与SketchFreeformProjectionTests转ModelPoint及对应原生有效性调用，原用例/参数/断言条件保持，测试未运行。D156当前仅精确typeid方案已登记，已明确请求Wrapper继续实现通用生成器谓词；GeomLProp与UniformAbscissa合同仍待接收。tracked作者源码清点刷新于source-progress2.json，仅为残留文本定位，不计迁移完成率；完整消费者/执行器与其余API继续迁移，生成/restore/build/tests/native/UI未运行。

2026-11-12 高级扫掠/放样作者输入层源码迁移开始。GuidedSweepOptions/GuidedLoftOptions保留全部原选项与默认值，坐标改用应用ModelPoint。GuidedSweepPlan.Create保留128截面、secondary/frame/contact/law组合限制、原profile/location槽位顺序、整图共享身份复制及InputCopy域报告，CopyInput仍独立复制。尚未加入本计划的Preflight/Simulate/Build执行与完整AuthoringResult/history-domain读取，不将输入层写成扫掠功能完成。其余整体源码切换继续，生成/restore/build/tests/native/UI未运行。

2026-11-12 高级作者结果/历史域源码迁移。AuthoringResult与独立值域报告转应用类型，保留原Ready/Done/Valid/Solid及可空误差/连续性语义。NativeAuthoringResultBuilder按构造时各复制输入的真实map及原Source身份计算membership、outside/kind/multiple/legacy差异；目标独立映射到最终图，保留1M和UTF8消息边界，History源和目标分开拥有。尚未接入高级扫掠/放样执行、模拟及完整历史生成；输入复制域的连续传递仍须随执行编排核对。生成/restore/build/tests/native/UI未运行，完整迁移继续。
