# OcctSharp 原生 API 迁移的 Cadoryx 调用清单

2026-10-19 affected primitive adaptation completed: [checkpoint](../capability-evidence/diagnostics/af-final87/native-primitives98-app-checkpoint.json) receipt4A0C0AA9. Exact98.7 independently received14/13/62;18 product-assembly calls in15 files use generated makers/Shape/disposal,60 test+115 diagnostic setup calls migrated.55 R/D builds and separate3-file WPF R/D builds0warnings/errors;708 tests each configuration0fail0skip/own62 actual modules; final55 metadata has zero retired4 refs/OCCT imports/product fixture leaks. Explicit resource return20FEFAEA/fresh0. Full app/A-F/WPF smoke runtime/model/window and SDK retirement qualification remain NOT RUN. Historical pending entries below retain only their original time-specific status.


Current 2026-10-19: user assigned the corresponding adaptation to the SDK conversation. Qualified98.7 packages independently received (14/13/62); fourteen production calls now use explicit generated makers and Shape/disposal. Existing60 test and115 diagnostic setup calls adapted with an internal executable-only fixture. Exact55-project restore PASS; new Release/Debug compile/runtime checks running, not yet accepted. Historical entries below retain their original time-specific pending state. See [native primitive migration](NATIVE_PRIMITIVE_MIGRATION.md).


[98.7源码已独立接收并交接完整验证](../capability-evidence/diagnostics/af-final87/primitive98-volume-full-execution-handoff.json)：51份Git/归档/冻结输入匹配，22 Python语法及78工具检查通过；全部6产品生成器输入/原19其他输入不变，正式诊断源码和两新增helper/控制输入等于已通过probe。完整Main/Cold矩阵保持，并各跑15同helper控制。新scope分配98.7本地候选，但实际生成/编译/native/Runtime/14包/新消费者结果仍待取得；应用继续97.4，14处迁移未开始。

[配对probe已实际通过并独立核验](../capability-evidence/diagnostics/af-final87/primitive98-paired-volume-runtime-review.json)：15个C++控制、原5组/10case全部通过，负高度Cylinder两端均Standard_ConstructionError且原消息0字节；六对成功体积相同。原诊断未捕获stock体积异常的假设得到纠正依据，未发现该case的封装差异。原.6失败不能改成通过，须将修复正式纳入新.7并完整重验；此刻仅准备源码，尚无新包或应用14调用迁移资格。

[配对体积probe源码/入口](../capability-evidence/diagnostics/af-final87/primitive98-paired-volume-source-review.json)已完成根独立检查：10份准确Git/归档/冻结输入、6 Python语法及5源码契约+7授权用例通过；原参数/生命周期/五组PASS、CMake/observer/Bindings保持。15个同C++helper控制尚未编译执行；[新一次局部范围](../capability-evidence/diagnostics/af-final87/primitive98-paired-volume-execution-handoff.json)已交接，仅做新host和前后完整输入/模块检查，保留原SDK失败，不重建.7或adopt为合格。

2026-10-19 [trace2实际定位](../capability-evidence/diagnostics/af-final87/primitive98-trace2-runtime-localization.json)：负高度Cylinder(2,-3)构造、Shape、IsDone、身份和重复Shape均走过，在原始C++ `BRepGProp::VolumeProperties`先抛出空消息Standard_ConstructionError；绑定体积尚未执行。正高度两端体积及owner/lease释放已走过。根独立核验8487个固定输入、前后各61个实际provider与退出状态，原98.6失败保持，不接收或adopt为合格SDK。首次trace使用实际header不存在的DynamicType导致编译失败也保留。下一步是独立一次配对体积诊断，先准备/审查源码和入口，再明确执行范围；不跳负高度、不删除体积断言、不重建完整.7。尚无98包，14处应用maker调用继续保留97.4。

98.6的诊断host已真实编译并运行，但[stock退出1](../capability-evidence/diagnostics/af-final87/primitive98-original-stock-runtime-failure.json)：仅Box组通过，在Cylinder组通过前收到空消息Standard_Failure，绑定缺陷与诊断控制假设尚未区分。后续改为[一次局部跟踪](../capability-evidence/diagnostics/af-final87/primitive98-trace-execution-handoff.json)，不直接重跑完整.7。原源码只加可逆case/stage日志和失败catch后的异常类型查询，原断言/调用不变；只复用原生产对象与依赖在新G路径构建一个host，原.6失败不adopt为通过。此为定位范围，仍无新SDK包或应用maker资格。

当前[98.6有效交接](../capability-evidence/diagnostics/af-final87/primitive98-printer-execution-handoff.json)只修正诊断程序异常打印：20输入中仅`PrimitiveMakerChecks/Checks.cpp`的一处`GetMessageString()`换成`what()`，19其他输入及全部6产品生成器输入/断言不变。实际执行、观察、native路径、打包和消费者内核保持；根独立重放语法/67合成与原CMake元数据夹具通过。98.5的配置已通过，但诊断host build在原`/W4 /WX`下失败；未运行新原生行为、Runtime、Cold或包。不能以库构建通过或该局部迁移宣称全仓generated/native一对一迁移完成；14处应用基础maker调用仍等待合格SDK包。

当前[98.5有效交接](../capability-evidence/diagnostics/af-final87/primitive98-path-execution-handoff.json)仅修复诊断对象清单的路径传输：全部嵌套file-ref使用正斜杠，SHA及物理目标保持，CMake原门禁不放宽。产品source3/20输入、精确工具与原576/48/449/28849/MainCold/14包/真实producer矩阵不变。根独立重放语法/66合成及原CMake只读片段旧1新0通过，实际476引用核对；没有新native行为、Runtime、包或应用接入资格，14处基础maker调用保持97.4原样，等待SDK实际通过。

98.4 Main NativeRelease/ManagedRelease已实际通过，根独立核对62原生/13托管磁盘字节；但[首个HeadlessPrimitive配置失败](../capability-evidence/diagnostics/af-final87/primitive98-headless-path-failure.json)，诊断清单反斜杠路径不符合原CMake G盘正斜杠输入门禁。Host未编译或执行，Runtime/Cold/14包仍未验。SDK正在维护最小诊断路径序列化及嵌套清单回归，准备98.5新候选；不能把编译通过当成基础maker原生行为、包或应用接入资格，产品source3和原门禁保持。

当前[98.4有效交接](../capability-evidence/diagnostics/af-final87/primitive98-toolchain-execution-handoff.json)采用新plan6/runner6，仅修正本机更新后的Python身份及记录/验证该身份的源码检查。source3、98.4身份/路径、全部原生成/原生/Runtime/MainCold/14包门禁保持；23源码Git对象/18原输入和资源已核对，精确3.12.14下64合成检查通过。此前Receive在执行目录创建和产品作业前被工具哈希保护拒绝；没有SDK98新包或应用基础maker资格。

2026-10-19 [98.4执行范围](../capability-evidence/diagnostics/af-final87/primitive98-fourth-execution-handoff.json)已交接：98.3 Main实际Generator双配置各576通过，发现及两次生成命令退出0，但整Generate报告审计因错误的AST字段路径失败，未进入native/Runtime/包。产品source3不变；新执行器只修正PascalCase DiscoveryReport读取，并增加schema及真实97后续报告字段回归，根冻结重放15 Python/4 PowerShell/2 C#语法与61合成检查通过。root009已完成应用预览修复的双配置编译/各11托管用例，真实终态和fresh0返还后SDK继续独占重资源。当前应用仍97.4，14处基础maker调用尚未替换，不将生成命令成功当作SDK整体资格。

2026-10-19 [98.3修订范围](../capability-evidence/diagnostics/af-final87/primitive98-third-execution-handoff-corrected.json)：98.2实际Generator575/576，原继承漂移拒绝断言失败；编译通过，后续未运行。新维护源码在原complete-profile守卫同时检查DeclarationOrigins与Declarations，保留旧断言并在原Fact增加canonical构造器static/const负例；原576总数和全部门禁不变。根独立核对42源码Git对象及冻结副本语法/59合成检查通过，实际新生成/native/Runtime/包仍待取得。SDK继续独占重资源；应用仍97.4，14处基础maker调用没有提前替换。

2026-10-19 [基础maker重试范围](../capability-evidence/diagnostics/af-final87/primitive98-retry-execution-handoff.json)已交接：98.1在测试项目Release编译时因CA1869失败，没有Generator测试/正常生成/native/Runtime/包资格。新20输入只有测试JsonSerializerOptions复用变化，19其余及6产品生成器输入/断言保持；22执行器源码已与Git对象匹配，冻结副本15 Python/4 PowerShell/2 C#语法与59合成检查实际通过。新98.2使用独立Main/Cold/evidence/feed，576/48、449/28849、stock/shipping、14包及真实producer门禁不变；SDK独立接收/fresh0后执行。另一次源码提案换行哈希失败保留。当前应用仍97.4，14处基础maker调用尚未替换，新包和应用验收均待实际取得。

2026-10-19 [下一批执行交接](../capability-evidence/diagnostics/af-final87/primitive98-execution-handoff.json)：当前作业已按真实范围完成登记，模型恢复原loaded0，根fresh消费者0后正式返还008；新scope明确分配本地98.native-primitives.1/ABI1.130/bridge0.146.0并接受已审Main/Cold矩阵。SDK仍须独立接收scope/return/runner与fresh0才能开始，交接记录本身不是已开始或通过；根此后仅source/light。新上下文修复提交072600a仅67专项，完整/模型/窗口待验；旧失败、原24和G延期保持。

当前基础maker的[应用调用清单](../capability-evidence/diagnostics/af-final87/primitive-maker97-consumer-inventory.json)按97.4冻结源码逐字节核对：12份生产源码共14处，Box4、Cylinder5、Sphere4、Cone1。范围包括实体创建、构造预览、孔/螺纹工具、有限域包围体及测量/剖切/实体抓手。这里只完成静态调用清点，未替换源码，也不是全程序语义覆盖。

下一批[执行提案的独立审查](../capability-evidence/diagnostics/af-final87/primitive-maker98-execution-plan-review.json)已重核3810个97基线文件、20份overlay和9新增来源，以及12份身份编辑的内存预览；实际558项生成器双配置和40/27运行时基线名称/次数与TRX身份保持。提案要求Main/Cold分别做生成器双配置、正常生成、Release原生/托管、stock对照、shipping错误边界和运行时，再由Main生成14包并经公开Facade/Direct消费者验证。576/48、449文件/28849 IDs等均只是未来条件，98身份未分配，新执行尚未授权。当前只允许维护新执行器源码及合成fixture，root008仍持重资源；完整SDK、Debug-native、真实Viewer与应用迁移验收继续分列。

后续必须先取得真实合格包及准确签名，再逐处迁移。旧factory的有限值/正值等业务限制留在应用，原生构造保留原始参数语义；不能把初始IsDone=false当作失败而跳过Shape自身的lazy Build/Check。maker释放后输出必须仍持有独立TopoDS值，位置、资产、事务、预览取消及保存重开的契约保持。没有新包资格前不猜生成类型名或增加应用P/Invoke。

2026-10-19：97.4应用完整回归双配置7544与PCB无窗口复验已完成；模型007工程图失败的上下文缺口另有修复及67专项，未继承旧完整资格。基础maker执行器21份源码/12资源/10来源元数据及18动作入口已独立接收，从冻结副本重跑14 Python/4 PowerShell/2消费者语法和58合成检查通过，实际生成/编译/原生/Runtime/包仍NOT RUN。见[执行器源码接收](../capability-evidence/diagnostics/af-final87/primitive-maker98-runners-source-review.json)；下一步须新精确scope、明确008返还及双方fresh0后才能实际执行。

2026-10-18 当前97.4应用检查点：[独立记录](../capability-evidence/diagnostics/af-final87/liveclip-ray97-integration-checkpoint.json)确认14包/13托管/62原生、ABI1.129/bridge0.145.0；根重哈希449个实际生成文件，原441文件及28842稳定ID完整保持，两次449清单/28846 IDs相同。54项目Release/Debug均零警告错误，各发现7568，原7560完整保留；专项各 **234/234**、原226+新增8个原生射线用例实际通过，TRX身份/actual62/disk13/共享17 DLL核对。39个源码、依赖/runtime及31锁文件已同步回仓库：剖切使用实时GetEquation/IsOn和直接setter；测量使用原生intersector，由应用控制范围/命中数、每次独立Load及复制首命中，不在SDK增加组合recipe。首轮001仅应用命名空间拼写导致Release编译2错误，失败保留；002修正后通过上述范围。**完整适用回归每配置7544项正在运行，不能写为通过；只延期原24项。** 原始四号PCB97复验已准备并排在完整终态后，尚未执行。成功live managedViewer、整个流程无中途重画/回滚、窗口和完整A–F仍待验，G暂缓；用户状态栏改动保留、未操作桌面或旧artifacts，SDKsource/light，根持新008。


SDK后续[Ray17维护输入](../capability-evidence/diagnostics/af-final87/sdk-ray-maintained-source-reception.json)和[活动剖切22维护输入](../capability-evidence/diagnostics/af-final87/sdk-clip-state-source-reception.json)已独立接收，均只有源码资格，未生成/编译/运行或新包。全部根重作业终态及fresh消费者0后，007已正式返还，SDK持新Ray+liveClip执行范围；根仅source/light，应用依赖仍96.3。用户状态栏改动保持，桌面未操作，A–F未完成。

计划直接成员为`SetEquation(Values.Plane)`、`SetEquation(Values.Vector4d)`、`GetEquation()->Vector4d`、`SetOn(bool)`和`IsOn()->bool`；22源清单核对了活动parent/thread/ID查找与旧入口仅XML说明变化。旧Equation/IsEnabled仍为last-success缓存，未来raw调用不更新它们，不能混用观察状态。新Foundation四double传输与ABI下限1.129目前均只是源码合同，不能当作96.3已公开成员或新ABI交付。Ray15操作与七个索引getter同样只源码接收，不改应用调用。


2026-10-18 当前96.3终态：[独立完整检查点](../capability-evidence/diagnostics/af-final87/native96-full-pcb-f4-checkpoint.json)已核对54项目双配置零警告/错误，Release/Debug完整适用回归各 **7536/7536**、零失败/跳过，原7538发现完整保留并新增22项；仅原精确24项延期。TRX定义/执行/入口/storage、实际62模块、13托管及应用/测试共享载荷均核对。原始PCB四号文件在96.3下无窗口导入、保存重开通过：143源定义/30零件/95展开实例，应用144定义，逐实例名称/源entry/world矩阵及全部重开场景值保持，资产0。F4三消费者双配置构建及每配置5原材料、15声明单位几何、4匹配分类、3数值控制通过；四个明确新作者尺度各11场景快照、每快照5个世界BRep逐字节保持，撤销/重做/XBF通过。这些不证明真实画面、声明与几何的物理单位对应、旧unknown文件恢复或外部完整互操作。三个run已按各自窄范围Complete Passed；**A–F仍未完成**。旧方程/启停API隐式Redraw缺口仍在，SDK继续source/light，根持007；未操作桌面或旧artifacts。清理Plan在手动锁处扫描前拒绝，未Verify/Apply或删除。用户状态栏改动保持。

以下按时间保留此前快照；“正在运行”“尚未编译”等描述仅对应各自记录时点。

2026-10-18：根据用户在 OcctSharp 会话的新要求，后续 SDK 保持 C++ 原生 API 粒度及语义；业务规则、组合建模与显示策略放在 Cadoryx。必要的跨语言类型转换、异常、所有权及生命周期安全仍须保留。维护生成器，不手改生成产物，不在应用增加 OCCT P/Invoke。

当前已独立接收并接入 `8.0.1-preview.96.native-api.3`，95旧包保持不可变。首组封盖已使用13个独立原生操作，组合顺序、diffuse同步、重画与完整aspect恢复放在Cadoryx；没有增加应用OCCT P/Invoke。54项目双配置编译零警告错误，专项各226通过；[接入检查点](../capability-evidence/diagnostics/af-final87/native-capping96-integration-checkpoint.json)仍将完整适用回归列为进行中，真实Viewer/原生回滚和画面未验。其他族的准确替换签名、所有权及参数语义继续由SDK对照C++声明逐族确认，不能据此声明全库迁移完成。

[整体流水线的旧重画边界](../capability-evidence/diagnostics/af-final87/native-capping96-legacy-redraw-review.json)已确认：原Update/SetEnabled仍隐式Redraw并缓存最后成功状态；首13封盖动作无重画不代表它们也已迁移。下一优先项为活跃parent-bound clip的原始SetEquation/GetEquation/SetOn/IsOn及所需四double值投影，SDK仅做维护源码/准确合同，不生成或切包。

首组[剖面填充适配和剩余测试范围](OCCT_NATIVE_CAPPING_ADAPTATION.md)包括Clone/SetCappingAspect及独立颜色、材质、花纹和开关；22个应用用例的fake事务通过不能代替真实原生状态、所有权和UI原子性验证。

以下历史清单从提交 `8a8d63b` 的内核与渲染器源码提取，匹配精确95包XML的类型名与调用位置，共 363 处、47 个类型族。它是语法清单，并非穷尽的语义引用分析，也不能据此断言每项都是组合接口。已排除Cadoryx.Db的同名DocumentSnapshot别名。实例方法目前仅补入已核对的clip封盖位置；其他实例调用及测试/诊断工具须按SDK准确清单继续反查。

| 类型族 | 调用处数 | 成员 | 首个源码位置 |
| --- | ---: | --- | --- |
| `BooleanHistoryModeling` | 3 | `Build` | [Cadoryx.Kernel.Occt/OcctBooleanHistory.cs:23](../Cadoryx.Kernel.Occt/OcctBooleanHistory.cs#L23) |
| `BrepOccurrenceSnapshot` | 3 | `Capture`, `Open` | [Cadoryx.Kernel.Occt/OcctGeometryBridge.cs:66](../Cadoryx.Kernel.Occt/OcctGeometryBridge.cs#L66) |
| `BrepReferenceSnapshot` | 13 | `Capture`, `Open` | [Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs:16](../Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs#L16) |
| `ContourFilletRecipe` | 5 | `Create` | [Cadoryx.Kernel.Occt/OcctContourLocalGeometry.cs:21](../Cadoryx.Kernel.Occt/OcctContourLocalGeometry.cs#L21) |
| `DefeatureHistoryModeling` | 1 | `Build` | [Cadoryx.Kernel.Occt/OcctFaceEditing.cs:84](../Cadoryx.Kernel.Occt/OcctFaceEditing.cs#L84) |
| `FeatureModeling` | 4 | `Boolean` | [Cadoryx.Kernel.Occt/NativeMetricThreadTool.cs:52](../Cadoryx.Kernel.Occt/NativeMetricThreadTool.cs#L52) |
| `FilletContourProgram` | 10 | `Constant`, `FromLaw`, `Sampled` | [Cadoryx.Kernel.Occt/OcctContourLocalGeometry.cs:46](../Cadoryx.Kernel.Occt/OcctContourLocalGeometry.cs#L46) |
| `FreeformAuthoring` | 14 | `CreateCurve`, `GetCurveDefinition`, `GetSurfaceCoefficientSnapshot`, `InspectOriginalFacePCurveRepresentations`, `InspectOriginalSurfaceRepresentation`, `SegmentCurve` | [Cadoryx.Kernel.Occt/NativeSurfaceEvaluatorProof91.cs:16](../Cadoryx.Kernel.Occt/NativeSurfaceEvaluatorProof91.cs#L16) |
| `FreeformCurveDefinition` | 1 | `BSpline` | [Cadoryx.Kernel.Occt/OcctFreeformSketchGeometry.cs:19](../Cadoryx.Kernel.Occt/OcctFreeformSketchGeometry.cs#L19) |
| `GeomBSplineCurveCollections` | 1 | `Poles` | [Cadoryx.Kernel.Occt/DirectionalBoundaryCoefficientCertificate91.cs:71](../Cadoryx.Kernel.Occt/DirectionalBoundaryCoefficientCertificate91.cs#L71) |
| `GeomBezierCurveCollections` | 1 | `Poles` | [Cadoryx.Kernel.Occt/DirectionalBoundaryCoefficientCertificate91.cs:99](../Cadoryx.Kernel.Occt/DirectionalBoundaryCoefficientCertificate91.cs#L99) |
| `GpAx1` | 2 | `Create` | [Cadoryx.Kernel.Occt/OcctRevolveGeometry.cs:45](../Cadoryx.Kernel.Occt/OcctRevolveGeometry.cs#L45) |
| `GpAx2Value` | 1 | `Create` | [Cadoryx.Rendering.Occt/OcctViewportOccurrenceHandles.cs:68](../Cadoryx.Rendering.Occt/OcctViewportOccurrenceHandles.cs#L68) |
| `GpDir` | 3 | `Create` | [Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs:15](../Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs#L15) |
| `GpPlane` | 1 | `Create` | [Cadoryx.Kernel.Occt/OcctSectionDrawing.cs:32](../Cadoryx.Kernel.Occt/OcctSectionDrawing.cs#L32) |
| `GpTrsf` | 3 | `Create`, `CreatePlaneMirror` | [Cadoryx.Kernel.Occt/OcctExtrusionPatternGeometry.cs:35](../Cadoryx.Kernel.Occt/OcctExtrusionPatternGeometry.cs#L35) |
| `GpVec` | 13 | `Create` | [Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs:28](../Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs#L28) |
| `GuidedSweepPlan` | 3 | `Create`, `PrepareOffsetCurves` | [Cadoryx.Kernel.Occt/NativeMetricThreadTool.cs:40](../Cadoryx.Kernel.Occt/NativeMetricThreadTool.cs#L40) |
| `LimitedFeaturePlan` | 3 | `Create` | [Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs:41](../Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs#L41) |
| `ModelingBuilders` | 1 | `Edge` | [Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs:40](../Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs#L40) |
| `OcctViewer` | 1 | `Create` | [Cadoryx.Rendering.Occt/OcctViewport.cs:456](../Cadoryx.Rendering.Occt/OcctViewport.cs#L456) |
| `PlanarWireFaces` | 3 | `Create` | [Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs:62](../Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs#L62) |
| `RayIntersections` | 1 | `Line` | [Cadoryx.Rendering.Occt/OcctViewport.PointMeasurement.cs:74](../Cadoryx.Rendering.Occt/OcctViewport.PointMeasurement.cs#L74) |
| `RepairDiagnostics` | 1 | `WithOrientation` | [Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs:45](../Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs#L45) |
| `RepairSnapshot` | 105 | `Create`, `FindTopologyIndex`, `FindTopologyPartnerIndex` | [Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs:49](../Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs#L49) |
| `ScalarLawDefinition` | 5 | `BSpline`, `Linear`, `Smooth` | [Cadoryx.Kernel.Occt/OcctContourLocalGeometry.cs:81](../Cadoryx.Kernel.Occt/OcctContourLocalGeometry.cs#L81) |
| `Shape` | 4 | `GetBoundingBox`, `IsSame` | [Cadoryx.Rendering.Occt/OcctViewport.PointMeasurement.cs:24](../Cadoryx.Rendering.Occt/OcctViewport.PointMeasurement.cs#L24) |
| `ShapeExchange` | 8 | `ReadBrep`, `ReadStl`, `WriteBrep`, `WriteStl` | [Cadoryx.Kernel.Occt/OcctGeometryBridge.cs:33](../Cadoryx.Kernel.Occt/OcctGeometryBridge.cs#L33) |
| `ShapeFactory` | 58 | `CreateBox`, `CreateCircleEdge`, `CreateCompound`, `CreateCone`, `CreateCylinder`, `CreateEdge`, `CreatePlanarFace`, `CreatePolygonWire`, `CreateSphere`, `CreateWire` | [Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs:48](../Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs#L48) |
| `ShapeHistoryModeling` | 2 | `Compound`, `Transform` | [Cadoryx.Kernel.Occt/OcctRepetitionHistory.cs:34](../Cadoryx.Kernel.Occt/OcctRepetitionHistory.cs#L34) |
| `ShapePresentationBounds` | 1 | `Inspect` | [Cadoryx.Kernel.Occt/OcctGeometryBridge.PresentationBounds.cs:10](../Cadoryx.Kernel.Occt/OcctGeometryBridge.PresentationBounds.cs#L10) |
| `ShapeTransform` | 1 | `CreateTranslation` | [Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs:145](../Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs#L145) |
| `SketchCurve2d` | 31 | `BSpline`, `Bezier`, `CircularArc`, `EllipticArc`, `Segment` | [Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs:86](../Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs#L86) |
| `SketchCurveChain2d` | 8 | `Create` | [Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs:86](../Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs#L86) |
| `SketchCurveExpression2d` | 5 | `FromCurve` | [Cadoryx.Kernel.Occt/OcctGuidedExpressionCurves.cs:12](../Cadoryx.Kernel.Occt/OcctGuidedExpressionCurves.cs#L12) |
| `SketchCurveRegularity2d` | 3 | `Inspect` | [Cadoryx.Kernel.Occt/OcctExpressionRegionOffsetNative.cs:31](../Cadoryx.Kernel.Occt/OcctExpressionRegionOffsetNative.cs#L31) |
| `SketchExpressionChain2d` | 6 | `CreateOrdered` | [Cadoryx.Kernel.Occt/OcctExpressionProfiles.cs:26](../Cadoryx.Kernel.Occt/OcctExpressionProfiles.cs#L26) |
| `SketchExpressionOffset2d` | 1 | `CreateClosed` | [Cadoryx.Kernel.Occt/OcctExpressionRegionOffsetNative.cs:42](../Cadoryx.Kernel.Occt/OcctExpressionRegionOffsetNative.cs#L42) |
| `SketchExpressionProfile2d` | 3 | `Create` | [Cadoryx.Kernel.Occt/OcctExpressionProfiles.cs:32](../Cadoryx.Kernel.Occt/OcctExpressionProfiles.cs#L32) |
| `SketchExpressionRegion2d` | 2 | `Classify` | [Cadoryx.Kernel.Occt/OcctExpressionRegionOffsetNative.cs:54](../Cadoryx.Kernel.Occt/OcctExpressionRegionOffsetNative.cs#L54) |
| `SketchNativeExpressionSnapshot2d` | 1 | `Read` | [Cadoryx.Kernel.Occt/OcctExpressionRegionOffsetNative.cs:93](../Cadoryx.Kernel.Occt/OcctExpressionRegionOffsetNative.cs#L93) |
| `SketchProfile2d` | 7 | `Create` | [Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs:87](../Cadoryx.Kernel.Occt/FiniteFromUntilNativeCandidate91.cs#L87) |
| `SurfaceModeling` | 8 | `CreateAnalyticFace`, `CreateIsoEdge`, `CreateWire`, `GetBoundaryLoops`, `LiftCurve`, `ProjectPoint` | [Cadoryx.Kernel.Occt/NativeHoleInspector.cs:146](../Cadoryx.Kernel.Occt/NativeHoleInspector.cs#L146) |
| `TopLocLocation` | 1 | `FromTransform` | [Cadoryx.Kernel.Occt/OcctGeometryKernel.cs:369](../Cadoryx.Kernel.Occt/OcctGeometryKernel.cs#L369) |
| `ViewerClipPlane` | 3 | `SetCapping` | [Cadoryx.Rendering.Occt/OcctViewport.cs:80](../Cadoryx.Rendering.Occt/OcctViewport.cs#L80) |
| `Wire` | 1 | `Dispose` | [Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs:80](../Cadoryx.Kernel.Occt/CertifiedProjectedFace91.cs#L80) |
| `XdeDocument` | 7 | `Create`, `Open`, `ReadExchange` | [Cadoryx.Kernel.Occt/OcctGeometryBridge.cs:152](../Cadoryx.Kernel.Occt/OcctGeometryBridge.cs#L152) |

## 先适配的边界

96.3后续Ray只读审查的[独立16输入接收](../capability-evidence/diagnostics/af-final87/current96-followup-source-readiness.json)确认：ShapeIntersector的13个isEmitted声明目前只由recipe消费，没有公开的独立可变owner。单face `IntCurvesFaceIntersector`有22公开签名，但构造仍EL003，不能调用不存在的Create/Load/Face；唯一producer是共享同一Value的Clone，不能当独立算法副本。原生形体求交逐命中是Pnt/U/V/W/State/Transition/Face七个查询；Perform内的原生排序及Load追加语义须保留，不能暗中清空或以FaceOrdinal替代真实face身份。SDK下一步只准备可复用维护生成器源码与准确合同，尚无新生成/编译/包或应用替换资格；root007持有完整回归等重资源。

- 旧95的`ViewerClipPlane.SetCapping`组合开关、颜色及花纹；当前已在Cadoryx按明确顺序调用独立原生setter，保留应用提交缓存、完整aspect恢复及clip复用。不要仅改名后继续隐藏多步操作。
- 点测量的Ray查询、真实顶点、面信息和变换需要明确返回值所有权、截面裁剪域、命中排序及坐标空间。安全复制返回值不等于业务组合。
- XDE读取、复制样式及装配上下文直接影响原始(4)PCB的143源定义、30独立零件、95几何实例和保存重开；原始文件诊断及缺损必须保留，迁移不能丢掉组件或替换源文件。
- 草图、扫掠/放样、起止曲面、修复/历史、工程图等组合族由SDK先提供准确的原生替换及可用性，再逐族迁移；原A–F验收条件保持。

机器可读完整调用位置与源码摘要保存在 `.local/evidence/af-ui-full95-001/sdk-api-source-inventory2.json`。当前96.3完整适用回归持有root重型资源，SDK继续source/light；后续API生成、编译、原生和包工作须等新的明确返还。源码清单与迁移计划都不等于新接口或A–F验收完成。

## 编译产物的真实外部成员引用

另以PE元数据只读扫描本轮冻结Release产物，不加载SDK程序集，也未启动编译器、原生作业或窗口。内核584条、渲染器223条OcctSharp MemberReference记录，覆盖179个外部类型。此计数是各表记录数，不是运行调用次数，也不是去重API总数；泛型TypeSpecification父项尚未解码。类型、成员、签名blob、来源DLL摘要保存在 `.local/evidence/af-ui-full95-001/sdk-compiled-memberrefs.json`，可供SDK直接反查实例setter、构造器、快照和所有权接口。

| 外部类型 | 当前成员名（不展开重载） |
| --- | --- |
| `OcctSharp.AdaptiveShapeInspection` | `get_Properties` |
| `OcctSharp.AuthoringDiagnostics` | `get_AlgorithmDone`, `get_AlgorithmStatus`, `get_ApproximationError`, `get_ContinuityLimit`, `get_Message`, `get_Ready`, `get_ShapeIsValid` |
| `OcctSharp.AuthoringResult` | `RequireShape`, `get_Diagnostics` |
| `OcctSharp.BooleanHistoryModeling` | `Build` |
| `OcctSharp.BoundingBox3d` | `get_Maximum`, `get_Minimum` |
| `OcctSharp.BrepOccurrenceRestoreResult` | `Resolve` |
| `OcctSharp.BrepOccurrenceSnapshot` | `Capture`, `CopyBrepBytes`, `CopyOccurrenceTable`, `Open`, `Restore`, `get_Report` |
| `OcctSharp.BrepReferenceReport` | `get_Rows` |
| `OcctSharp.BrepReferenceRestoreResult` | `get_Members`, `get_Report`, `get_Root` |
| `OcctSharp.BrepReferenceRow` | `get_DecodedTopologyIndex` |
| `OcctSharp.BrepReferenceSnapshot` | `Capture`, `CopyBrepBytes`, `CopyReferenceTable`, `Open`, `Restore`, `get_Report` |
| `OcctSharp.ChamferContourProgram` | `.ctor` |
| `OcctSharp.ContourChamferRecipe` | `Build`, `Create`, `Discover` |
| `OcctSharp.ContourFilletRecipe` | `Build`, `Create`, `Discover` |
| `OcctSharp.CopiedCollections.GeomBSplineCurveCollections` | `Poles` |
| `OcctSharp.CopiedCollections.GeomBezierCurveCollections` | `Poles` |
| `OcctSharp.CurveDerivativeEvaluation` | `get_FirstDerivative`, `get_Point`, `get_SecondDerivative` |
| `OcctSharp.CurveEvaluation` | `get_Point` |
| `OcctSharp.DefeatureHistoryModeling` | `Build` |
| `OcctSharp.DirectionalBoundaryWorkspaces.DirectionalBoundaryContextSnapshot` | `get_NativeValues` |
| `OcctSharp.DirectionalBoundaryWorkspaces.DirectionalBoundaryOccurrence` | `get_IsDegenerate`, `get_IsOuter`, `get_IsSeam`, `get_LoopIndex`, `get_OriginalCurveType`, `get_OriginalFaceOrientation`, `get_OriginalFirst`, `get_OriginalLast`, `get_OriginalLocation`, `get_OriginalOrdinal`, `get_OriginalOrientation`, `get_OriginalWireOrientation`, `get_ProjectedCurveType` |
| `OcctSharp.DirectionalBoundaryWorkspaces.DirectionalBoundaryProjection` | `CopyCurve`, `GetContextSnapshot`, `GetOriginalLocalCoefficients`, `get_Occurrences` |
| `OcctSharp.DirectionalBoundaryWorkspaces.DirectionalBoundaryProjections` | `Project`, `ProjectInContext` |
| `OcctSharp.DirectionalBoundaryWorkspaces.OriginalLocalCurveCoefficients` | `get_ActualDenseWeights`, `get_Degree`, `get_IsPeriodic`, `get_Knots`, `get_LineDirection`, `get_LineOrigin`, `get_LocalBasisType`, `get_Multiplicities`, `get_NativeClassifiedRational`, `get_Occurrence`, `get_OriginalCombinedTransform`, `get_Poles`, `get_TrimChain` |
| `OcctSharp.DirectionalBoundaryWorkspaces.OriginalLocalCurveTrimInterval` | `get_FirstParameter`, `get_LastParameter` |
| `OcctSharp.DirectionalBoundaryWorkspaces.OriginalLocalTransformState` | `get_NativeForm`, `get_ScaleFactor`, `get_Translation`, `get_UnscaledHRowMajor` |
| `OcctSharp.DrawingLayer` | `get_Category`, `get_Shape`, `get_Visibility` |
| `OcctSharp.DrawingOptions` | `.ctor`, `set_Algorithm`, `set_IsoparameterCount`, `set_SamplesPerCurve` |
| `OcctSharp.DrawingPolyline` | `get_Closed`, `get_Points` |
| `OcctSharp.DrawingProjection` | `.ctor`, `get_Front`, `get_Isometric`, `get_Right`, `get_Top` |
| `OcctSharp.DrawingView` | `get_Layers` |
| `OcctSharp.EdgeCurveSnapshot` | `get_CurveType`, `get_EndPoint`, `get_FirstParameter`, `get_LastParameter`, `get_StartPoint` |
| `OcctSharp.FaceDraftProgram` | `.ctor` |
| `OcctSharp.FaceDraftRecipe` | `Build`, `Create`, `Preflight` |
| `OcctSharp.FaceSurfaceSnapshot` | `get_FirstUParameter`, `get_FirstVParameter`, `get_LastUParameter`, `get_LastVParameter`, `get_SurfaceType` |
| `OcctSharp.FeatureModeling` | `Boolean` |
| `OcctSharp.FeatureModelingOptions` | `.ctor`, `get_UnifyResult`, `set_FuzzyTolerance`, `set_NonDestructive`, `set_RepairInputs`, `set_RunParallel`, `set_UnifyResult` |
| `OcctSharp.FeatureOperationResult` | `RequireShape` |
| `OcctSharp.FilletContourProgram` | `Constant`, `FromLaw`, `Sampled` |
| `OcctSharp.FilletRadiusSample` | `.ctor` |
| `OcctSharp.FreeformAuthoring` | `CreateCurve`, `GetCurveDefinition`, `GetSurfaceCoefficientSnapshot`, `InspectOriginalFacePCurveRepresentations`, `InspectOriginalSurfaceRepresentation`, `SegmentCurve` |
| `OcctSharp.FreeformCurveDefinition` | `BSpline`, `get_Degree`, `get_Kind`, `get_Knots`, `get_Multiplicities`, `get_ParameterRange`, `get_Periodic`, `get_Poles`, `get_Weights` |
| `OcctSharp.FreeformSurfaceCoefficientSnapshot` | `get_Definition`, `get_NativeClassifiedRational`, `get_NativeWeights` |
| `OcctSharp.FreeformSurfaceDefinition` | `get_Kind`, `get_Poles`, `get_UDegree`, `get_UKnots`, `get_UMultiplicities`, `get_UPeriodic`, `get_UPoleCount`, `get_VDegree`, `get_VKnots`, `get_VMultiplicities`, `get_VPeriodic`, `get_VPoleCount`, `get_Weights` |
| `OcctSharp.GeomAdaptorCurve` | `.ctor`, `BSpline`, `Bezier`, `OcctGetType` |
| `OcctSharp.GeomBSplineCurve` | `Degree`, `IsPeriodic`, `IsRational`, `Knot`, `Multiplicity`, `NbKnots`, `NbPoles`, `Weight` |
| `OcctSharp.GeomBezierCurve` | `Degree`, `IsRational`, `NbPoles`, `Weight` |
| `OcctSharp.GpAx1` | `Create` |
| `OcctSharp.GpAx2Value` | `Create` |
| `OcctSharp.GpDir` | `Create`, `get_Components` |
| `OcctSharp.GpPlane` | `Create` |
| `OcctSharp.GpPoint` | `.ctor`, `get_X`, `get_Y`, `get_Z` |
| `OcctSharp.GpTrsf` | `Create`, `CreatePlaneMirror`, `Dispose`, `Inverted`, `Multiplied`, `Value`, `get_Identity` |
| `OcctSharp.GpVec` | `Create` |
| `OcctSharp.GpXyz` | `.ctor`, `get_X`, `get_Y`, `get_Z` |
| `OcctSharp.GuidedLoft` | `Build` |
| `OcctSharp.GuidedLoftOptions` | `.ctor`, `get_MaximumDegree`, `get_Tolerance`, `set_CorrectCompatibility`, `set_Ruled`, `set_Solid`, `set_Tolerance` |
| `OcctSharp.GuidedSweepOptions` | `.ctor`, `get_MaximumDegree`, `get_MaximumSegments`, `get_Tolerance3d`, `get_ToleranceAngular`, `get_ToleranceBoundary`, `set_Frame`, `set_MaximumDegree`, `set_MaximumSegments`, `set_SolidPolicy`, `set_Tolerance3d`, `set_ToleranceAngular`, `set_ToleranceBoundary`, `set_Transition` |
| `OcctSharp.GuidedSweepPlan` | `Build`, `Create`, `PrepareOffsetCurves`, `get_Options` |
| `OcctSharp.GuidedSweepSection` | `.ctor` |
| `OcctSharp.InspectionUnits` | `.ctor` |
| `OcctSharp.IntersectionResults.CopiedRayHit` | `get_Point` |
| `OcctSharp.IntersectionResults.RayIntersectionResult` | `get_Hits`, `get_IsDone` |
| `OcctSharp.IntersectionResults.RayIntersections` | `Line` |
| `OcctSharp.LawDomain` | `.ctor` |
| `OcctSharp.LimitedFeatureOptions` | `.ctor`, `set_AddMaterial`, `set_Direction`, `set_Limit` |
| `OcctSharp.LimitedFeaturePlan` | `Build`, `Create` |
| `OcctSharp.LocalFeatureContour` | `get_FirstVertex`, `get_Index`, `get_IsClosed`, `get_IsClosedAndTangent`, `get_LastVertex`, `get_Length`, `get_ProgramIndex`, `get_Seed` |
| `OcctSharp.LocalFeatureContourEdge` | `get_ContourIndex`, `get_Edge`, `get_FirstParameter`, `get_FirstVertex`, `get_LastParameter`, `get_LastVertex`, `get_Ordinal` |
| `OcctSharp.LocalFeatureDiagnostics` | `get_AlgorithmDone`, `get_GroupSupport`, `get_HasComposedHistory`, `get_Message`, `get_Operation`, `get_Ready`, `get_ShapeIsValid` |
| `OcctSharp.LocalFeatureHistoryItem` | `get_Kind`, `get_ResultTopologyIndex`, `get_Shape`, `get_Source` |
| `OcctSharp.LocalFeatureReference` | `get_ArgumentIndex`, `get_Kind`, `get_PlanId`, `get_TopologyIndex` |
| `OcctSharp.LocalFeatureResult` | `Dispose`, `RequireShape`, `get_ContourEdges`, `get_Contours`, `get_Diagnostics`, `get_History`, `get_PlanId`, `get_Source`, `get_SourceFingerprint` |
| `OcctSharp.LocalFeatures` | `Hole` |
| `OcctSharp.LocalHoleOptions` | `.ctor` |
| `OcctSharp.ModelingWorkspaces.ModelingBuilderResult` | `get_Error`, `get_IsDone`, `get_Shape` |
| `OcctSharp.ModelingWorkspaces.ModelingBuilders` | `Edge` |
| `OcctSharp.OcctRuntime` | `get_Info` |
| `OcctSharp.OcctRuntimeInfo` | `get_AbiVersion`, `get_BridgeVersion`, `get_ManagedVersion`, `get_OcctVersion` |
| `OcctSharp.OcctViewer` | `ClearSelection`, `Create`, `CreateClipPlane`, `CreateSource`, `Display`, `DisplayAngleDimension`, `DisplayInMode`, `DisplayLengthDimension`, `Dispose`, `FitAll`, `GetCubeTargetCamera`, `GetDetectedItem`, `GetPickRay`, `GetProjectionTargetCamera`, `GetRenderingHealth`, `GetRolledCamera`, `GetSelectedItems`, `HitViewCube`, `HitViewCubeControl`, `MoveTo`, `Redraw`, `Resize`, `SaveScreenshot`, `SelectRectangle`, `SetBackgroundGradient`, `SetPixelTolerance`, `SetProjection`, `SetViewCubeAppearance`, `SetViewCubeHovered`, `SetViewCubeVisible`, `ShowTrihedron`, `WorldToScreen`, `get_Input`, `get_Rendering` |
| `OcctSharp.OriginalSurfaceRepresentationSnapshot` | `get_HasAlternateEvaluator`, `get_OriginalKind` |
| `OcctSharp.ParameterRange` | `.ctor`, `get_First`, `get_Last` |
| `OcctSharp.PlanarWireFaces` | `Create` |
| `OcctSharp.PresentationBoundsSnapshot` | `get_FinitePart`, `get_HasUnboundedExtents` |
| `OcctSharp.RepairDocumentSession` | `.ctor`, `GetOrCreateSubshapeLabel`, `get_Source` |
| `OcctSharp.RepairSelection` | `get_Index` |
| `OcctSharp.RepairSnapshot` | `CopyShape`, `CopySubshape`, `Create`, `Dispose`, `FindTopologyIndex`, `FindTopologyPartnerIndex`, `Select`, `get_Fingerprint`, `get_Identity`, `get_Topology` |
| `OcctSharp.RepairTopologyItem` | `get_Kind`, `get_Orientation`, `get_ParentIndex`, `get_Selection` |
| `OcctSharp.RepairWorkspaces.RepairDiagnostics` | `WithOrientation` |
| `OcctSharp.ScalarLawDefinition` | `BSpline`, `Linear`, `Smooth` |
| `OcctSharp.Shape` | `Clone`, `Common`, `Cut`, `Dispose`, `DistanceTo`, `EvaluateEdge`, `EvaluateEdgeDerivatives`, `EvaluateFace`, `EvaluateFaceDerivatives`, `Extrude`, `Fuse`, `GetBoundingBox`, `GetEdgeCurveSnapshot`, `GetFaceSurfaceSnapshot`, `GetFaces`, `GetSelfInterferenceReport`, `GetSubShapes`, `GetTopologyAdjacency`, `GetTopologySummary`, `GetValidationReport`, `GetVertexPoint`, `InspectAdaptiveProperties`, `InspectPair`, `InspectProperties`, `IsSame`, `Located`, `MakeThickSolid`, `Offset`, `Reversed`, `Revolve`, `Section`, `Transformed`, `get_IsValid`, `get_Kind` |
| `OcctSharp.ShapeDistanceResult` | `get_Distance`, `get_PointOnFirst`, `get_PointOnSecond`, `get_SolutionCount` |
| `OcctSharp.ShapeExchange` | `ReadBrep`, `ReadStl`, `WriteBrep`, `WriteStl` |
| `OcctSharp.ShapeFactory` | `CreateBox`, `CreateCircleEdge`, `CreateCompound`, `CreateCone`, `CreateCylinder`, `CreateEdge`, `CreatePlanarFace`, `CreatePolygonWire`, `CreateSphere`, `CreateWire` |
| `OcctSharp.ShapeHistoryModeling` | `Compound`, `Transform` |
| `OcctSharp.ShapeInspectionProperties` | `get_CenterOfMass`, `get_Mass` |
| `OcctSharp.ShapePairInspection` | `get_Classification`, `get_Distance`, `get_OverlapVolume` |
| `OcctSharp.ShapePresentationBounds` | `Inspect` |
| `OcctSharp.ShapeSelfInterferenceReport` | `get_IsClear` |
| `OcctSharp.ShapeTopologySummary` | `get_EdgeTolerance`, `get_FaceTolerance`, `get_IsValid`, `get_OccurrenceCounts`, `get_UniqueCounts`, `get_VertexTolerance` |
| `OcctSharp.ShapeTransform` | `CreateTranslation` |
| `OcctSharp.ShapeValidationReport` | `get_IsValid` |
| `OcctSharp.SketchCurve2d` | `BSpline`, `Bezier`, `CircularArc`, `EllipticArc`, `Evaluate`, `Project`, `Reverse`, `Segment`, `Trim`, `get_AxisAngle`, `get_Degree`, `get_FirstParameter`, `get_Kind`, `get_Knots`, `get_LastParameter`, `get_MajorRadius`, `get_MinorRadius`, `get_Multiplicities`, `get_Periodic`, `get_Poles`, `get_Reversed`, `get_Weights` |
| `OcctSharp.SketchCurveChain2d` | `BuildWire`, `Create`, `get_Curves`, `get_IsClosed` |
| `OcctSharp.SketchCurveExpression2d` | `ContinueNativeRange`, `Derivative`, `Evaluate`, `FromCurve`, `InspectIntersections`, `Offset`, `Project`, `Reverse`, `ToEdge`, `Trim`, `get_Basis`, `get_FirstParameter`, `get_Kind`, `get_LastParameter`, `get_Primitive`, `get_Reversed`, `get_SignedOffset` |
| `OcctSharp.SketchCurveRegularity2d` | `Inspect` |
| `OcctSharp.SketchCurveRegularityResult2d` | `get_Diagnostic`, `get_ExpressionNodeIndex`, `get_FirstParameter`, `get_IntervalsChecked`, `get_IsCertified`, `get_LastParameter`, `get_MinimumTangentialScale`, `get_State` |
| `OcctSharp.SketchEvaluation` | `get_FirstDerivative`, `get_Point` |
| `OcctSharp.SketchExpressionChain2d` | `BuildWire`, `CreateOrdered`, `Measure`, `get_Curves`, `get_IsClosed` |
| `OcctSharp.SketchExpressionOffset2d` | `CreateClosed` |
| `OcctSharp.SketchExpressionOffsetJoint2d` | `get_Kind`, `get_NextParameter`, `get_NextSourceIndex`, `get_PreviousParameter`, `get_PreviousSourceIndex` |
| `OcctSharp.SketchExpressionOffsetResult2d` | `get_Chain`, `get_Joints`, `get_Segments` |
| `OcctSharp.SketchExpressionOffsetSegment2d` | `get_Curve`, `get_Kind`, `get_SourceIndices` |
| `OcctSharp.SketchExpressionProfile2d` | `Create`, `CreateFace` |
| `OcctSharp.SketchExpressionRegion2d` | `Classify`, `get_Depths`, `get_Loops`, `get_ParentIndices`, `get_Profiles` |
| `OcctSharp.SketchIntersection` | `get_FirstNormalizedParameter`, `get_Point`, `get_SecondNormalizedParameter` |
| `OcctSharp.SketchIntersectionInspection` | `get_Endpoints`, `get_HasOverlappingIntervals` |
| `OcctSharp.SketchLoopMeasurement` | `get_SignedArea` |
| `OcctSharp.SketchModeling` | `InspectIntersections` |
| `OcctSharp.SketchNativeCurveNode2d` | `get_Kind`, `get_MajorRadius`, `get_SignedOffset`, `get_XDirection`, `get_YDirection` |
| `OcctSharp.SketchNativeExpressionSnapshot2d` | `Read`, `get_Nodes` |
| `OcctSharp.SketchPlane` | `.ctor`, `get_XY` |
| `OcctSharp.SketchPoint2d` | `.ctor`, `DistanceTo`, `get_X`, `get_Y` |
| `OcctSharp.SketchProfile2d` | `Create`, `CreateFace` |
| `OcctSharp.SketchProjection` | `get_Distance`, `get_NormalizedParameter`, `get_Point` |
| `OcctSharp.SketchVector2d` | `get_Magnitude`, `get_X`, `get_Y` |
| `OcctSharp.StlWriteOptions` | `.ctor` |
| `OcctSharp.SurfaceBoundaryLoop` | `get_IsOuter`, `get_Segments`, `get_SignedUvArea` |
| `OcctSharp.SurfaceBoundarySegment` | `get_Definition`, `get_IsDegenerate`, `get_IsSeam` |
| `OcctSharp.SurfaceCurveDefinition` | `get_IsExactGeometry`, `get_PreservesSourceParameterization` |
| `OcctSharp.SurfaceDerivativeEvaluation` | `get_Point`, `get_UDerivative`, `get_VDerivative` |
| `OcctSharp.SurfaceEvaluation` | `get_Normal`, `get_Point` |
| `OcctSharp.SurfaceModeling` | `CreateAnalyticFace`, `CreateIsoEdge`, `CreateWire`, `GetBoundaryLoops`, `LiftCurve`, `ProjectPoint` |
| `OcctSharp.SurfaceParameterBounds` | `.ctor` |
| `OcctSharp.SurfacePointSolution` | `get_Distance`, `get_DomainState` |
| `OcctSharp.TechnicalDrawing` | `CopyPolylines`, `CreateSection`, `CreateView` |
| `OcctSharp.ToleranceRange` | `get_Maximum` |
| `OcctSharp.TopLocLocation` | `FromTransform`, `ToTransform`, `get_Identity`, `get_IsIdentity` |
| `OcctSharp.TopologyAdjacencyMap` | `GetAncestorIndices`, `GetItemIndices`, `get_Ancestors`, `get_Items` |
| `OcctSharp.TopologyCounts` | `get_CompSolidCount`, `get_EdgeCount`, `get_FaceCount`, `get_SolidCount`, `get_VertexCount`, `get_WireCount`, `op_Inequality`, `set_CompoundCount`, `set_SolidCount` |
| `OcctSharp.Values.Axis3` | `.ctor`, `get_Normal`, `get_Origin`, `get_XDirection`, `get_YDirection` |
| `OcctSharp.Values.Coordinates3d` | `.ctor`, `get_X`, `get_Y`, `get_Z` |
| `OcctSharp.Values.Direction3d` | `.ctor`, `get_X`, `get_Y`, `get_Z` |
| `OcctSharp.ViewerAppearanceProfile` | `.ctor`, `set_AlphaCutoff`, `set_AlphaMode`, `set_Back`, `set_Culling`, `set_DistinguishSides`, `set_Front`, `set_Mapping`, `set_Shading` |
| `OcctSharp.ViewerCameraState` | `get_Eye`, `get_Target`, `get_Up` |
| `OcctSharp.ViewerClipCappingOptions` | `.ctor`, `op_Inequality` |
| `OcctSharp.ViewerClipPlane` | `SetCapping`, `SetEnabled`, `Update`, `get_Capping`, `get_Equation`, `get_IsEnabled` |
| `OcctSharp.ViewerColor` | `.ctor` |
| `OcctSharp.ViewerCubeHit` | `get_Orientation`, `get_Turn` |
| `OcctSharp.ViewerDetectionItem` | `Dispose`, `get_Presentation`, `get_Shape` |
| `OcctSharp.ViewerDimension` | `Dispose`, `Hide` |
| `OcctSharp.ViewerDimensionStyle` | `.ctor`, `set_Color`, `set_Flyout`, `set_Units` |
| `OcctSharp.ViewerInputController` | `MouseWheel`, `PointerMoved`, `PointerPressed`, `PointerReleased` |
| `OcctSharp.ViewerLightDefinition` | `.ctor`, `set_Direction`, `set_Headlight`, `set_Intensity` |
| `OcctSharp.ViewerManipulator` | `Preview`, `SetPart`, `Start`, `Stop`, `Transform`, `get_State` |
| `OcctSharp.ViewerManipulatorOptions` | `.ctor`, `set_ActivationOnDetection`, `set_AdjustPosition`, `set_AdjustSize`, `set_EnabledModes`, `set_Gap`, `set_Position`, `set_Size`, `set_Skin`, `set_ZoomPersistence` |
| `OcctSharp.ViewerManipulatorState` | `get_ActiveMode` |
| `OcctSharp.ViewerPickRay` | `get_Direction`, `get_Origin` |
| `OcctSharp.ViewerPixelImage` | `.ctor` |
| `OcctSharp.ViewerPixelPoint` | `get_X`, `get_Y` |
| `OcctSharp.ViewerPlaneEquation` | `.ctor`, `op_Inequality` |
| `OcctSharp.ViewerPresentation` | `ClearAllSubshapeOverrides`, `CreateManipulator`, `Dispose`, `GetTransform`, `SetColor`, `SetDisplayMode`, `SetOverlay`, `SetSelectionKind`, `SetSubshapeColor`, `SetSubshapeWidth`, `SetTransform`, `SetTransparency` |
| `OcctSharp.ViewerRenderProfile` | `.ctor`, `<Clone>$`, `get_Shading`, `set_Shading` |
| `OcctSharp.ViewerRenderResource` | `Dispose` |
| `OcctSharp.ViewerRendering` | `CreateTexture`, `GetAppearance`, `GetCamera`, `GetProfile`, `ReplaceLightRig`, `ResetAppearance`, `SetAppearance`, `SetCamera`, `SetProfile` |
| `OcctSharp.ViewerReviewCamera` | `.ctor`, `get_Aspect`, `get_AutoFitDepth`, `get_Eye`, `get_FarPlane`, `get_FieldOfViewY`, `get_NearPlane`, `get_Perspective`, `get_Scale`, `get_Target`, `get_Up` |
| `OcctSharp.ViewerReviewMaterial` | `.ctor`, `set_Alpha`, `set_Emission`, `set_IndexOfRefraction`, `set_Metallic`, `set_Roughness` |
| `OcctSharp.ViewerSelectionItem` | `Dispose`, `get_Shape` |
| `OcctSharp.ViewerSource` | `RefreshStyles` |
| `OcctSharp.ViewerTextureMapping` | `.ctor`, `set_Anisotropy`, `set_Filter`, `set_Planar`, `set_PlaneS`, `set_PlaneT`, `set_Repeat`, `set_RotationDegrees`, `set_ScaleS`, `set_ScaleT`, `set_TranslationS`, `set_TranslationT` |
| `OcctSharp.XdeColor` | `.ctor`, `get_Alpha`, `get_Blue`, `get_Green`, `get_Red` |
| `OcctSharp.XdeDocument` | `AddAssembly`, `AddComponent`, `AddShape`, `BeginTransaction`, `CopyPresentationMetadata`, `CopyTransformedDefinition`, `Create`, `Dispose`, `GetFreeShapes`, `GetLabel`, `Open`, `ReadExchange`, `Save`, `WriteIges`, `WriteStep` |
| `OcctSharp.XdeLabel` | `GetComponents`, `GetPresentationColors`, `GetPresentationStyles`, `get_Color`, `get_Entry`, `get_IsAssembly`, `get_Layers`, `get_Location`, `get_Material`, `get_Name`, `get_ReferredShape`, `get_Shape`, `get_ValidationProperties`, `get_VisualMaterial`, `set_Color`, `set_Name` |
| `OcctSharp.XdeMaterial` | `op_Equality` |
| `OcctSharp.XdePresentationColors` | `.ctor`, `get_Curve`, `get_General`, `get_IsVisible`, `get_Surface`, `op_Equality` |
| `OcctSharp.XdePresentationStyle` | `Dispose`, `get_EffectiveColor` |
| `OcctSharp.XdeTransaction` | `Commit` |
| `OcctSharp.XdeValidationProperties` | `get_HasAny` |
| `OcctSharp.XdeVisualMaterial` | `get_BaseColor`, `op_Equality` |
