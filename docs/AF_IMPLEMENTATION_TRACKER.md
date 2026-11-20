# A–F 全量实施跟踪

> **2026-11-20 起停止全部未完成功能**（用户：“把没做完的功能全部不做了”）。本文中“继续/待验/后续扩展/另立契约/研究”的项目都已不做，不再是待办；清单与边界见 [A–F 第二版第 3a 节](AF_ACCEPTANCE_V2.md#3a-2026-11-20-停止全部未完成功能)。下文其余内容是历史记录。

> **2026-11-19 起验收按[第二版规则](AF_ACCEPTANCE_V2.md)执行。** 用户授权调整 A–F 规定：桌面窗口改为自动 UI 测试，
> 取消外部进程守卫、SDK 资源归还与本地包资格门禁，模型和性能门禁降为参考，完整回归改为 Debug 全量 + Release 构建。
> 下文是第一版规则下的历史记录，失败与未运行结论原样保留，但不再作为完成条件。

## 当前检查点（2026-10-29）

应用当前使用本地SDK109.2，构造入口退役后的两配置55项目构建、各946项受影响测试、
各55程序集metadata及55锁已独立接收（`379f35b`）；这些是受影响验收，不是完整A–F。
[本轮完整测试回归](FULL_APP109_REGRESSION.md)复用相同已核验载荷，在新G盘运行目录实际发现7597项，
旧7568项名称和次数全部保持，只延期原精确24项，本轮每配置需执行7573项。
Release原进程已自然exit1：7572通过/1失败/0跳过，已观察own62；Debug未执行。
失败为超大工程图契约省略提示缺少原通用工具反馈标记，001的源码/TRX/日志和Failed回执保留。
单条产品提示修复已在新`af-context-full109-001`完成主程序/原55双配置零警告错误构建、
各55metadata和原上下文/契约专项各108/108。原断言、预算和精确24延期保持。
全量启动前资源守卫发现其他项目原生进程；拒绝记录保留，当前只等待其自然结束，
然后复用本次构建跑完整7573×2及独立接收。尚无新完整回归通过结论。

SDK会话已实际完成变换生成器前置检查：Release/Debug各658项、两轮455文件保持；
四类原生变换所有者和`Form()`状态修复仍未完成。本轮应用测试期间SDK已归还资源、仅做源码。
新API按需走生成器及本地NuGet；迁移本身不能替代下列真实操作、性能、模型和交换门禁。
以下2026-10-19逐轮记录保留历史时点；当前顺序以本文“接下来按什么顺序做”为准。

[98.7完整执行范围](../capability-evidence/diagnostics/af-final87/primitive98-volume-full-execution-handoff.json)已在[独立源码检查](../capability-evidence/diagnostics/af-final87/primitive98-volume-full-source-review.json)后交接：51准确Git输入、22语法/78工具检查，原完整Main/Cold矩阵保持；19原输入和全部6生成器输入不变，诊断采用已通过probe的精确源码及两helper/控制输入。新候选须实际完成每lane原576/48、22 stock组/30 shipping检查、API/exports、14包与Facade11/Direct9真实producer，另各15同helper体积控制；此刻执行待验，不能继承局部probe资格。root010返还已精确绑定，根source/light，原.1–.6及trace失败全保留。

A批[辅助资源清理代码已实际编译](../capability-evidence/diagnostics/af-final87/overlay-failure-resource-managed-verification.json)：两份测量/剖面改动已纳入精确97.4新G快照，Cadoryx.Tests及依赖双配置均零警告/错误，现有11个预览资源故障注入每配置11通过；1753源码和TRX/程序集/磁盘13+62载荷已独立核对。11项验证的是共享托管资源边界，不是原生测量/剖面失败操作或画面，完整54/完整回归未跑。root010已终态/fresh0显式返还；SDK新.7仍在准备源码/入口，不能自动开始重作业。

[配对诊断实际结果](../capability-evidence/diagnostics/af-final87/primitive98-paired-volume-runtime-review.json)已独立核验：host构建/运行0，15同helper控制与原5组/10case通过，负高度圆柱两端同类异常及空原消息、六对成功体积相同，8490固定输入/61模块符合。原.6仍失败；下一候选须正式纳入诊断修复并重跑完整Main/Cold/Runtime/包矩阵，不能adopt局部probe。SDK此刻source/light准备.7，重资源已临时返还root010进行97.4两份清理源码的双配置托管编译/11专项；实际结果待取得。

A批[测量/剖面辅助资源修复](../capability-evidence/diagnostics/af-final87/overlay-failure-resource-source-review.json)已写源码：先创建变换后创建球体；清理失败不能跳过shape释放或替换原错误，继续清理其他辅助图形。仅三份冻结源码Roslyn语法通过，编译/托管故障注入回归/native/窗口仍待下一候选，不继承旧97.4资格。

[配对probe独立源码检查通过](../capability-evidence/diagnostics/af-final87/primitive98-paired-volume-source-review.json)：10准确Git输入、6 Python语法及5+7纯源码/授权检查实际通过，原四处修改可逆恢复原字节。15个C++控制与真实两端几何调用同一比较helper，尚未实际运行；[一次局部执行范围](../capability-evidence/diagnostics/af-final87/primitive98-paired-volume-execution-handoff.json)已交接SDK，不重建完整.7或接包，原失败保持。

2026-10-19 [基础maker阻挡已定位到原始体积对照](../capability-evidence/diagnostics/af-final87/primitive98-trace2-runtime-localization.json)：局部host编译成功、stock退出1；负高度Cylinder(2,-3)在原始OCCT体积计算抛出空消息Standard_ConstructionError，绑定体积尚未执行。正高度已走完两端体积与资源释放。根独立核对61个provider前后实际模块及8487固定输入字节。此项只完成限定诊断，不是SDK或A–F通过；trace1额外DynamicType诊断查询的编译失败完整保留。下一步先审最小配对体积probe：分别捕获stock/binding结果，成功时保留原容差与NaN拒绝，异常时比较类型/原消息，单边失败必须拒绝，同一C++比较helper执行篡改控制。尚未授权probe实际运行或完整.7重建，应用14处maker仍待合格SDK包；根source/light，桌面及旧artifacts保持。

98.6已出现[真实stock运行失败](../capability-evidence/diagnostics/af-final87/primitive98-original-stock-runtime-failure.json)：主构建及host编译均通过，实际stock退出1，只有Box组PASS，Cylinder组PASS前发生空消息Standard_Failure；根核对实际provider61前后快照及所有退出/源/载荷身份，没有据此猜测具体失败调用。[限定局部trace](../capability-evidence/diagnostics/af-final87/primitive98-trace-execution-handoff.json)已独立审查并交接：17插入正/逆向恢复原字节，原条件/参数/断言/调用顺序不变；完整7Git输入、5 Python语法和4纯授权夹具通过。仅允许新G host链接原210对象/52imports跑一次并核对前后输入/模块，不盲目进入新.7、不重建SDK、不把trace当原阶段资格。SDK保留重资源，根source/light，实际定位待验。

98.5实际[新失败](../capability-evidence/diagnostics/af-final87/primitive98-deprecated-diagnostic-failure.json)：主原生62/托管13构建和诊断configure通过，说明路径修复生效；首个host build因`Standard_Failure::GetMessageString()`弃用警告在`/W4 /WX`下成为C4996/C2220而失败，未运行stock/Runtime/Cold/包。新source4只有1/20诊断输入的异常打印改为`what()`，其余19/全部6生成器输入/原断言保持；25执行器与20源共45个Git对象、全部原矩阵/工具/12身份预览已核对，冻结重放语法/67合成及原CMake夹具通过。[98.6精确交接](../capability-evidence/diagnostics/af-final87/primitive98-printer-execution-handoff.json)保持警告门禁和全部原验收，不手改旧生成catch，不宣称新诊断已编译或运行。SDK重资源，根source/light。

98.5后续：[路径传输修复源码审查](../capability-evidence/diagnostics/af-final87/primitive98-path-source-review.json)确认产品source3/20输入、Python及全部原矩阵不变；24执行器来源匹配Git，native适配器只有递归file-ref路径和manifest参数的正斜杠序列化变化。实际冻结重放17 Python/4 PowerShell/2 C#语法及66合成用例通过；原CMake元数据片段旧格式退出1、新格式退出0，无编译器，476实际嵌套引用的物理目标/SHA字段保持。该检查不重哈希所有object字节，不加载产品native。[新98.5精确范围](../capability-evidence/diagnostics/af-final87/primitive98-path-execution-handoff.json)已交接SDK独立接收/fresh0及完整原矩阵，实际资格待取得；98.4实际失败和此前通过的构建各保留原终态。

当前SDK：[98.4 Main原生/托管编译实际通过](../capability-evidence/diagnostics/af-final87/primitive98-headless-path-failure.json)，自然终态、所有journal/audit及磁盘62原生/13托管均经根独立核对。首个HeadlessPrimitive在CMake configure时因诊断清单反斜杠路径不符合`G:/proCache/`门禁而退出1，host未编译/执行，没有stock模块、Runtime、Cold或包通过结论。210对象/52imports仅核对元数据数量，未独立重哈希全部对象。SDK只准备路径序列化修复与98.5全新矩阵，产品source3保持、原断言不缩减；根继续source/light，不操作桌面或旧artifacts。

SDK当前执行范围更新为[98.4精确工具身份修订](../capability-evidence/diagnostics/af-final87/primitive98-toolchain-execution-handoff.json)。旧计划锁定Python与本机更新后字节不同，首次Receive在资源观察/候选创建/产品作业前拒绝；原输出摘录保留。根确认计划只有Python SHA变化，23份执行器来源/全部heavy执行内核及12资源/10元数据保持；实际精确3.12.14冻结重放16 Python/4 PowerShell/2 C#语法和64合成检查通过，仍只具源码资格。同一98.4身份/全新路径和全部原矩阵不变，root009已返还且根source/light，不借机追加构建或桌面操作。

2026-10-19 [预览修复实际托管验证](../capability-evidence/diagnostics/af-final87/viewport-preview-failure-managed-verification.json)：在SDK明确临时返还后，root009使用独立G快照及精确97.4包，`Cadoryx.Tests`与依赖Release/Debug实际编译均零警告/错误；新11个预览资源故障注入用例每配置 **11/11**、零失败/跳过。源码、TRX定义/执行/入口/storage、程序集及磁盘13托管/62原生字节已独立核对，磁盘载荷不代表调用原生。完整54项目/完整回归、上下文运行复验、真实模型/native/窗口均未运行。首次审计对TRX类名格式的错误假设保留，按实际完整命名空间核对后通过，没有重跑或放宽测试。

[98.3生成阶段失败](../capability-evidence/diagnostics/af-final87/primitive98-generate-runner-failure.json)也已独立核对：Main生成器双配置各576通过，发现及两次正常生成退出0；449实际文件/28849 IDs、四对报告、446保持/3扩展、原Ray及8 receiver闭包符合窄比较，但整Generate因报告reader的大小写路径错误仍为Failed，未进入native/Runtime/包。已独立接收[报告读取修复及61合成检查](../capability-evidence/diagnostics/af-final87/primitive98-fourth-source-review.json)，产品source3保持；root009真实终态/fresh0并返还后，[98.4全新Main/Cold范围](../capability-evidence/diagnostics/af-final87/primitive98-fourth-execution-handoff.json)已交接。SDK持重资源，根source/light；新候选全部原门禁保持，A–F未完成。

2026-10-19 [第三个基础maker候选](../capability-evidence/diagnostics/af-final87/primitive98-third-execution-handoff-corrected.json)已交接精确执行范围。98.2实际Release编译零警告/错误，Generator为 **575通过/1失败/共576**；原558名称保留，TRX定义/执行/入口对应，失败断言为变换后的继承声明漂移未被拒绝，见[独立失败审计](../capability-evidence/diagnostics/af-final87/primitive98-second-generator-test-failure.json)。Debug/生成/native/Runtime/包均未执行。[维护修复审查](../capability-evidence/diagnostics/af-final87/primitive98-third-source-review.json)确认只在原完整继承profile范围同时校验raw/canonical证据；原断言保持、同一Fact新增构造器static/const负例，原576门禁不变。42源码Git对象、全部原执行矩阵及12身份预览独立核对，冻结副本15 Python/4 PowerShell/2 C#语法与59合成检查通过；仍只具源码资格。SDK持续持重资源，98.3实际资格待取得。

A批[预览失败路径修复](../capability-evidence/diagnostics/af-final87/viewport-preview-failure-source-review.json)已写入源码：构造预览和特征预览先准备shape/presentation/外观，再交接两个owner；准备失败释放全部已返回的新资源，保留旧预览，并在清理前记录图形故障。提交后的清理/Redraw错误保留，明确标记已提交，不宣称回滚。新增11个预期故障注入用例；3份冻结源码Roslyn语法零诊断，**尚未编译、发现或执行测试/native/窗口**。首次语法宿主参数类型错误及新尝试均保留。此源码与072600a一起进入下个应用候选，旧7544完整结果不代验新增源码。

2026-10-19 [基础 maker 重试检查点](../capability-evidence/diagnostics/af-final87/primitive98-retry-execution-handoff.json)：98.1实际在Generator测试项目Release编译时因CA1869失败；restore和生成器程序集编译通过，但没有测试TRX，正常生成/native/Runtime/包均未执行，见[原失败](../capability-evidence/diagnostics/af-final87/primitive98-first-generator-build-failure.json)。[新源码独立审查](../capability-evidence/diagnostics/af-final87/primitive98-retry-source-review.json)确认20输入中只复用测试的JsonSerializerOptions，其余19输入、6份产品生成器输入和全部断言保持；22份执行器源码与Git对象匹配，冻结副本实际重跑15 Python/4 PowerShell/2 C#语法和59合成检查通过。另一次源码提案的Windows换行哈希失败保留，未执行产品。新精确范围分配98.2/ABI1.130/bridge0.146.0及全新Main/Cold路径，保持原576/48和全部stock、shipping、14包、真实producer条件；SDK独立接收/fresh0后才运行。SDK持续持重资源，根仅source/light；应用仍97.4，不能把源码检查当作新包或A–F通过。

2026-10-19 [下一批执行交接](../capability-evidence/diagnostics/af-final87/primitive98-execution-handoff.json)：当前作业已按真实范围完成登记，模型恢复原loaded0，根fresh消费者0后正式返还008；新scope明确分配本地98.native-primitives.1/ABI1.130/bridge0.146.0并接受已审Main/Cold矩阵。SDK仍须独立接收scope/return/runner与fresh0才能开始，交接记录本身不是已开始或通过；根此后仅source/light。新上下文修复提交072600a仅67专项，完整/模型/窗口待验；旧失败、原24和G延期保持。

2026-10-18 当前97.4应用检查点：[独立记录](../capability-evidence/diagnostics/af-final87/liveclip-ray97-integration-checkpoint.json)确认14包/13托管/62原生、ABI1.129/bridge0.145.0；根重哈希449个实际生成文件，原441文件及28842稳定ID完整保持，两次449清单/28846 IDs相同。54项目Release/Debug均零警告错误，各发现7568，原7560完整保留；专项各 **234/234**、原226+新增8个原生射线用例实际通过，TRX身份/actual62/disk13/共享17 DLL核对。39个源码、依赖/runtime及31锁文件已同步回仓库：剖切使用实时GetEquation/IsOn和直接setter；测量使用原生intersector，由应用控制范围/命中数、每次独立Load及复制首命中，不在SDK增加组合recipe。首轮001仅应用命名空间拼写导致Release编译2错误，失败保留；002修正后通过上述范围。**完整适用回归每配置7544项正在运行，不能写为通过；只延期原24项。** 原始四号PCB97复验已准备并排在完整终态后，尚未执行。成功live managedViewer、整个流程无中途重画/回滚、窗口和完整A–F仍待验，G暂缓；用户状态栏改动保留、未操作桌面或旧artifacts，SDKsource/light，根持新008。


2026-10-18 活动剖切接续：[两源应用适配副本](../capability-evidence/diagnostics/af-final87/liveclip-application-source-preparation.json)已在G盘准备，使用实时GetEquation/IsOn及直接SetEquation(Vector4d)/SetOn进行更新与恢复，避免混用旧last-success缓存。源码摘要、精确替换可逆性及补丁适用性通过；未应用到产品、未做C#语法/编译/native/UI验证，原22个fake用例保持且本轮未重跑。SDK报告新97.1测试夹具枚举名导致CS0117，失败现场保留，修订97.2独立候选进行中；根尚未接收新包或新运行结果。应用仍96.3，SDK持heavy，根source/light；手动清理锁下Plan扫描前拒绝，无删除，A–F未完成。


2026-10-18 新工具与外部往返检查点：`ExchangeOccurrenceProbe`已接入`compare-declared-material`、`declared-material-controls`和`export-step`，继承仓库精确SDK96.3；保留原材料比较和原模板字节。新独立G盘任务双配置均零警告/错误，实际5原材料+15声明单位控制、3个真实XBF对照及四尺度XBF→STEP五world实例条件材料匹配通过，见[工具验证](../capability-evidence/diagnostics/af-final87/f4-declared-document96-verification.json)。随后四个明确新作者样本实际经离屏FreeCAD1.1.3/OCCT7.8.1 LinkGroup往返，36命令退出0；两配置各对作者XBF/写出STEP→返回STEP共16段条件材料比较均5/5匹配，见[外部实测](../capability-evidence/diagnostics/af-final87/f4-four-unit-external96-verification.json)。返回PMI尺寸/公差/基准各1→0，真实丢失保留；不证明任意源物理单位、逐面身份或完整互操作。首轮001脚本计数异常在native前中止，已登记Failed，修正后另建002，不覆盖失败。两个新通过run已按窄范围Complete，清理Plan仍在手动锁处扫描前拒绝，0删除。

SDK后续[Ray17维护输入](../capability-evidence/diagnostics/af-final87/sdk-ray-maintained-source-reception.json)和[活动剖切22维护输入](../capability-evidence/diagnostics/af-final87/sdk-clip-state-source-reception.json)已独立接收，均只有源码资格，未生成/编译/运行或新包。全部根重作业终态及fresh消费者0后，007已正式返还，SDK持新Ray+liveClip执行范围；根仅source/light，应用依赖仍96.3。用户状态栏改动保持，桌面未操作，A–F未完成。


2026-10-18 当前96.3终态：[独立完整检查点](../capability-evidence/diagnostics/af-final87/native96-full-pcb-f4-checkpoint.json)已核对54项目双配置零警告/错误，Release/Debug完整适用回归各 **7536/7536**、零失败/跳过，原7538发现完整保留并新增22项；仅原精确24项延期。TRX定义/执行/入口/storage、实际62模块、13托管及应用/测试共享载荷均核对。原始PCB四号文件在96.3下无窗口导入、保存重开通过：143源定义/30零件/95展开实例，应用144定义，逐实例名称/源entry/world矩阵及全部重开场景值保持，资产0。F4三消费者双配置构建及每配置5原材料、15声明单位几何、4匹配分类、3数值控制通过；四个明确新作者尺度各11场景快照、每快照5个世界BRep逐字节保持，撤销/重做/XBF通过。这些不证明真实画面、声明与几何的物理单位对应、旧unknown文件恢复或外部完整互操作。三个run已按各自窄范围Complete Passed；**A–F仍未完成**。旧方程/启停API隐式Redraw缺口仍在，SDK继续source/light，根持007；未操作桌面或旧artifacts。清理Plan在手动锁处扫描前拒绝，未Verify/Apply或删除。用户状态栏改动保持。

以下按时间保留此前快照；“正在运行”“尚未编译”等描述仅对应各自记录时点。

2026-10-18 96.3应用接入：[独立检查点](../capability-evidence/diagnostics/af-final87/native-capping96-integration-checkpoint.json)确认14包/13托管/62原生准确身份，54项目双配置均零警告错误；各发现7560项，原7538保留并新增22个剖切应用用例，两配置专项各226通过（原204完整保留）。六源适配、准确依赖和31锁已同步回仓库；业务组合、diffuse同步、重画及完整aspect恢复放在Cadoryx。每配置7536项的完整适用回归已启动，不能写为通过；实际Viewer/每setter恢复、UI字段与缓存一致性、窗口/性能/交换及完整A–F仍待验。007资源由根持有，SDK只source/light；未操作桌面、未访问或删除旧artifacts，用户状态栏改动保留。

2026-10-18 SDK96.3生成阶段：[根独立接收记录](../capability-evidence/diagnostics/af-final87/sdk-native96-3-generator-reception.json)核对Release/Debug各535通过、原532名称/次数及TRX定义/执行/入口/storage；两轮441文件清单和完整28,842稳定ID数组相同，对95清单5项摘要变化、436项不变。本次只重核元数据和命令日志摘要，没有重哈希编译DLL、生成文件或完整源码载荷，也没有运行原生。native/managed/Runtime及14包资格尚未接收；应用仍95，适配补丁未应用/编译，SDK继续持有重资源，A–F未完成。

2026-10-18 封盖恢复源码检查点：SDK `.96.native-api.1` 在SOLID后读空hatch真实崩溃，明确不接收；`.2` 生成器夹具失败也保留，新冻结 `.3` 仍待资格及不可变包。应用保持95，新6源副本补齐备份owner清理失败、恢复Redraw失败和提交后辅助面/重画失败的恢复标记，测试源码增至14方法/22预期用例，均未编译/发现/执行。[可审查补丁](../tools/NativeCappingAdapter/README.md)通过适用性检查，不能计为运行通过。根继续source/light，不抢SDK重资源或用户键鼠；A–F仍未完成，旧artifacts未访问或删除。

2026-10-18 Preview.96接续：SDK持有新资源，根仅source/light。[原生封盖适配副本](OCCT_NATIVE_CAPPING_ADAPTATION.md)已准备6份源和17预期用例源码，未应用/编译/发现/执行，当前依赖仍95；SDK新包尚未接收。此前204与原4 headless结论仅覆盖95，不能代验96接口。A–F仍未完成，桌面输入继续等待用户空出键鼠。

2026-10-18 无桌面检查点：原始 `(4).step` 已通过应用导入和原生文件保存重开，独立完整XDE树证明143源定义=113装配+30零件、95展开几何实例；应用144定义（加根包装）/30体/95实例逐零件拓扑计数、逐实例名称/源entry/世界矩阵匹配，全部场景值重开保持，资产引用归零，实际62模块匹配。[无窗口证据](../capability-evidence/diagnostics/af-final87/pcb4-headless95-verification.json)。旧89/143夹具统计错误及失败已保留，不能把197次去重访问当展开叶数。完整回归001实际7514=7482通过/32旧schema断言失败，Debug未跑；[失败记录](../capability-evidence/diagnostics/af-final87/ui-full95-first-failure.json)不改写为通过。003只修正geometry期望2→3，其余原断言/产品源码保持；54项目双配置构建均零警告/错误，两配置专项各 **204/204**、零失败/跳过，原32项及原交互68项均完整通过；[独立检查点](../capability-evidence/diagnostics/af-final87/ui-full95-storage-feedback-checkpoint.json)核对TRX定义/执行/入口、程序集路径及真实62模块。修正后的完整7514双配置尚未运行，不能用专项代验。新13项原生封盖接口的[应用适配方案](OCCT_NATIVE_CAPPING_ADAPTATION.md)已准备，SDK仍只有源码检查点，当前依赖95不切换；根已结束重作业并显式交还资源供其继续原生接口迁移资格，已返还006租约禁止复用。窗口与完整A–F未完成，G暂缓；用户使用键鼠期间没有桌面输入。旧artifacts手动锁保持，无删除。

2026-10-18 SDK边界补充：用户已要求 OcctSharp 保持 C++ 原生 API 粒度，业务组合放在 Cadoryx；不再要求SDK新增组合便捷封装。已整理[当前调用清单与迁移约束](OCCT_NATIVE_API_MIGRATION.md)，交现有SDK会话确认准确替换签名；当前95依赖不猜改，完整回归继续独立执行。

2026-10-18 最新检查点：已独立接收并接入本地开发包 `8.0.1-preview.95.cadoryx.step-assembly.1`（ABI 1.127、bridge 0.143.0），核对14包/13托管/62原生及31份锁文件。候选008核心 Release/Debug 均零警告、零错误，专项各 **68/68**、零失败/跳过；独立核对原59名称/次数完整保留、新增9项实际执行及TRX定义/执行/入口身份。退出统一列表、独立Box/Cylinder移动、XYZ剖切/抓手、原生填充和三类测量已编译并有专项覆盖。窗口曾显示3份未保存列表，但用户接管后未按验收序列继续，因此本轮窗口未通过；用户要求先做无桌面工作，现不操作键鼠或关闭用户窗口。独立54项目候选 `af-ui-full95-001` 的Release/Debug核心及全54构建均已完成，四次均零警告/错误；发现及完整回归仍在进行。原始(2)/(4)的最终95读取/XBF证据已接收，应用显示仍待验；各26条BSpline及902条单位诊断保留，Board仍非实体。[检查点证据](../capability-evidence/diagnostics/af-final87/ui-feedback95-core-checkpoint.json)。A–F仍未完成，G暂缓；手动清理锁保持，未访问旧artifacts或删除。

以下按时间保留此前记录；涉及“依赖94/95待交付/源码尚未编译”的描述仅对应各自历史时点。

2026-10-18 最新接续：当前应用依赖已为开发包94，旧四产品PCB文件显示和X射线可读性已有后续检查点；下方“生产仍91/等待退出Windhawk”均为历史记录。最新装配 `(4).step` 已由修复后的95 Main1原生reader配94诊断宿主读到55非空/有效/有限根、143定义、142组件，见[独立先行读取接收](../capability-evidence/diagnostics/af-final87/pcb4-preliminary-reception.json)。这不是最终95包或应用窗口通过；Board仍为257壳/0实体，XBF仅保存、残余诊断未捕获。SDK正在完成最终95候选与包消费者；根只做源码和轻量接收。统一退出列表、实体移动范围、XYZ剖切/填充、三类测量及悬停捕捉的范围与未验项见[当前交互工作流](VIEWPORT_REVIEW_WORKFLOW.md)。最新应用源码未重新编译/窗口验收，A–F仍进行中，G暂缓，旧artifacts手动锁保持。

2026-10-17 接续：开发包 `8.0.1-preview.94.cadoryx.pcb.1` 已生成，14包/托管13/原生62字节及闭合依赖检查通过；对合格91公开API +398/-0、原生导出 +20/-0。新身份Release构建及相关功能用例已运行，但实际模块发现 Windhawk 注入，两个包消费者均被原严格环境条件拒绝，尚未完成干净环境资格。已询问用户能否临时停止并在验收后恢复该服务，未改动服务；生产仍91、应用未切包/未窗口验收，A–F未完成。详见 [显示反馈进展](VIEWPORT_DISPLAY_FEEDBACK.md#原生修复的实际结果)。

[视口004检查点](../capability-evidence/diagnostics/af-final87/direct-viewport004-checkpoint-verification.json)：当前54项目双配置零警告/错误，各7506发现及526专项通过。X-Ray命令测试和有限显示范围/相机/geometry3迁移的7项新测试已执行；退出X-Ray恢复共享来源样式。PCB正常打开仍未修复，生成器和新原生范围API尚待实际资格与接入；实际窗口、性能、模型和完整交换继续保留。生产仍Preview.91，手动清理锁在Plan扫描前拒绝，未删除。以下007及更早记录均保留为相应来源的历史证据。

[反馈007专项验证](../capability-evidence/diagnostics/af-final87/direct-feedback007-focused-verification.json)已完成：全部54项目Release/Debug均零警告/错误，原20类专项各 **437/437**、零失败/跳过。[独立身份复核](../capability-evidence/diagnostics/af-final87/direct-feedback007-additional-verification.json)确认原435名称/次数保留，加新来源说明Theory两行，双配置TRX定义/执行/入口与真实测试程序集对应。该冻结来源包含三处完整来源行说明；查询/owner/预算逻辑不变。实际62原生/13 SDK/17共享程序集核对通过。[检查点](../capability-evidence/diagnostics/af-final87/direct-feedback007-completed-checkpoint.json)已Complete Passed，仅限Build/Focused；Plan手动锁前拒绝，0删除，fresh消费者0后明确返还SDK。007来源的全量回归/原模型/窗口/性能尚未运行，不能沿用005完整回归当007已通过。

[SDK联合生成接收](../capability-evidence/diagnostics/af-final87/direct-sdk-combined-generation-reception-verification.json)只读核对真实AST116263声明、430份生成文件、稳定28842 IDs及两次生成一致；511项Generator TRX身份/程序集与原505+新6已独立核对。接收范围已Complete，专用测试进程退出JSON未在接收集，native/runtime/Debug/Cold/包仍未验收；不能当作新SDK已交付。

[当前用户视口反馈](VIEWPORT_DISPLAY_FEEDBACK.md)：打开筛选重复和X-Ray已修改源码、未完成编译/窗口验收。实际PCB STEP出现树已生成但视口空白和重复三角化错误，正在以原输入独立诊断；不是延期的原24严格STEP项。根保持source/light，SDK优先该诊断；没有复用007关闭租约。

[反馈006专项验证](../capability-evidence/diagnostics/af-final87/direct-feedback006-focused-verification.json)已实际通过：全部54项目Release/Debug均零警告、零错误，原20类专项两配置各 **435/435**、零失败/跳过。[独立身份复核](../capability-evidence/diagnostics/af-final87/direct-feedback006-additional-verification.json)确认原412名称/次数完整保留，加新增9方法/23行，原测试源仅增加partial声明。实际62原生模块、13 SDK程序集及17份应用/测试共享程序集一致。同源005的[双配置完整回归](../capability-evidence/diagnostics/af-final87/direct-current005-full-verification.json)已各自然exit0并独立核对 **7472/7472**、零失败/跳过；[附加审计](../capability-evidence/diagnostics/af-final87/direct-current005-full-additional-verification.json)核对原7449+23、TRX三方身份及MessagePack实包资产。[完成检查点](../capability-evidence/diagnostics/af-final87/direct-current005-completed-checkpoint.json)保留1416重放引用，已Completed Passed并正式返还。实际模型及窗口/性能尚未运行。

[反馈005构建失败](../capability-evidence/diagnostics/af-final87/direct-feedback005-build-failure.json)继续保留：锁定还原0，Release核心构建0警告/1错误，新增测试把`missing.Names`误引用为`missing.AuthorNames`；全部54/Debug/专项未运行，整体Completed Failed。006只修正这一测试属性引用，未修改005冻结源或重写其失败。

更新：2026-10-16。目标仍是完成 A–F；**尚未完成**。仅 G（实机、安装及交付）和[原严格 STEP 精确 24 项](../capability-evidence/diagnostics/af1081-local86/step24-user-deferral.json)按用户要求暂缓。其他失败、窗口验收或 SDK 缺口没有延期。

原模型005已[自然终态并独立审计](../capability-evidence/diagnostics/af-final87/direct-provider005-completed-failure-verification.json)：工程图 **4/8 FAIL**、工作区 **8/8 PASS**，各关闭资产0，实际62模块/HTTP及预算证据完整，2241重放引用保留，整体登记Completed Failed。比004工程图2/8推进两轮，仍未通过；[第5轮诊断](../capability-evidence/diagnostics/af-final87/direct-provider005-drawing-read-loop-analysis.json)发现完整CylinderFace原始选择已在模型上下文中，模型仍反复读取早期页面，没有创建要求的孔表。准备澄清completeSourceItems里的真实完整选择与分页位置提示，尚无新修订编译或模型通过。原模型已卸载恢复初始loaded0，fresh consumer0后正式返还。加载键修正和首次CLI失败[分别保留](../capability-evidence/diagnostics/af-final87/direct-provider005-load-and-start-verification.json)；下方只读就绪段为加载前历史记录。

## 当前接续状态（2026-10-19）

当前依赖为97.4。上次会话中断后，旧队列进程均不存在；Release完整7544已独立审计，Debug旧尝试没有exit/TRX终态，不能计为通过。已在独立重试中完成Debug7544/7544，原Release7544/7544保持；两份完整TRX定义/执行/入口/storage、原7536+新8和actual62均已独立核对，见[恢复后的完整审计](../capability-evidence/diagnostics/af-final87/liveclip97-full-recovered-verification.json)。旧中断原样保留，仅原精确24项延期。

| 范围 | 已取得的证据 | 剩余工作 |
|---|---|---|
| SDK与剖切适配 | 97.4的14包/13托管/62原生、ABI1.129/bridge0.145.0已接收；54项目双配置零警告错误；各发现7568、专项234通过；Release完整7544通过 | 完整适用回归两配置各7544通过；真实Viewer/每setter恢复、UI字段和提交缓存、完整画面仍未验 |
| 原始PCB四号文件 | 96.3无窗口144定义/30体/95实例，逐实例名称、来源和world矩阵及原生保存重开通过 | [97.4原探针](../capability-evidence/diagnostics/af-final87/pcb4-headless97-verification.json)也已通过无窗口144/30/95及全部场景值保存重开、资产0；实际presentation画面仍未验，计数不代替显示 |
| 退出与视口交互 | 统一未保存列表、独立Box移动、XYZ剖切/抓手/填充、三类测量已接入；四阶段clip观察器已编译；新预览失败资源路径实际托管编译双配置零警告错误，新11例各通过 | 预览故障注入证明托管资源与错误处理，不证明真实画面或native回滚；完整回归、实际窗口/鼠标、材质和恢复矩阵仍待验 |
| F4单位与交换 | 96.3双配置材料/单位事务及四尺度外部FreeCAD往返已实际完成，见F4实测文档 | 原PMI尺寸/公差/基准各1→0的损失保留；物理单位对应、逐面身份与完整互操作仍未证明，本轮97不冒用96结果 |
| 后续原生API迁移 | 应用已迁移97原生射线和活动剖切；98.3 Main实际生成器双配置各576通过，两轮生成命令退出0；报告reader修复及61合成检查已独立接收，产品source3保持 | 98.1编译、98.2生成器断言、98.3生成审计失败保留；新98.4已交接，完整生成门禁/native/Runtime48/MainCold/14包仍待验。14处Box/Cylinder/Sphere/Cone调用尚未替换；不手改生成输出或猜改应用 |
| 性能、模型与其余A–F | 原预算/模型/提示/断言保持；来源分页澄清已在973a6e2实现，并纳入当前编译及专项 | 模型006在推理前被执行器Windows路径比较拒绝，已恢复原loaded0并保留Failed；修正规范化后新007已终态：工作区8/8通过、工程图完成2轮后失败，模型恢复原loaded0。新contract保留修复仅两配置各67专项通过，完整/原模型/窗口待验；MiniPC3的6482ms目标/两次打开/2×20生命周期、D6/From、B/C/E完整行为及工程图/交换仍须完成，G暂缓 |

本批[97最终检查点](../capability-evidence/diagnostics/af-final87/native97-full-pcb-model-context-checkpoint.json)的登记和真实范围已完成。98.1实际编译失败后，根独立接收最小修复并签发98.2精确scope及绑定原008返还的amendment；SDK持续持重资源，根没有重新接管或运行产品。旧artifacts手动锁保持，不扫描、重建或清理；用户状态栏改动保留。以下为前期原时点记录。

## 前期完整基线与模型结果（保留原时点）

| 工作 | 当前实际结果 | 还差什么 |
|---|---|---|
| author修复完整回归 | `af-current-005`精确重放006源码；全部54项目Release/Debug均零警告/错误，各7496发现，仅排原精确24。[双配置完整7472](../capability-evidence/diagnostics/af-final87/direct-current005-full-verification.json)各自然exit0/零失败跳过，原7449+23、TRX三方身份、actual62/SDK13/共享17及8份MessagePack实包资产独立核对 | [已完成范围](../capability-evidence/diagnostics/af-final87/direct-current005-completed-checkpoint.json)仅Build/Discover/FullRegression；1416重放引用保留，登记Completed Passed/fresh consumer0/正式返还。接着按独立exact Provider范围复验原模型，窗口/性能/交换仍未验收 |
| 前一轮双配置完整基线 | `af-current-004` 生产/全部54项目双配置均零警告/错误；各发现7473，仅排原精确24，Release、Debug **各7449/7449**，零失败/跳过，均自然退出0且独立审计 | 仅Build/Discover/FullRegression登记Completed Passed，105重放引用保留；消费者0后已正式返还。模型004已按独立结果记录，窗口、性能和完整交换仍须实际验收 |
| 工程图与工作区 AI | [最新模型005](../capability-evidence/diagnostics/af-final87/direct-provider005-completed-failure-verification.json)：工程图 **4/8失败**、工作区 **8/8通过**，各资产0；整体Completed Failed，原预算/模型不变，2241引用保留并正式返还 | 工程图第5轮未创建孔表：已有完整CylinderFace证据仍重复读早期来源页。澄清完整来源行与分页提示后仍需编译、原预算8轮重验；不自动填身份、不重复执行已完成作者动作、不提高预算 |
| 当前窗口/材质 | 005的恢复24、主壳36、D6原36、材质82/346及完整UI71条断言已重新冻结并核对；七份准备/十个Plan均只做来源验证。新增[本轮实际产品夹具对应的From36](../capability-evidence/diagnostics/af-final87/direct-current005-from36-source-verification.json)，两份来源/两个Plan通过 | From005使用本轮Release testhost34156实际生成的两个span文件，BSpline扩展控制仍NOT RUN。后续host尚未编译，矩阵尚未运行；材质整图与picker/六主题/保存重开仍待实际验收。源码或元数据检查不计窗口通过 |
| 大模型性能 | 原 MiniPC3 输入已在 G 盘持久保存；直接2×20周期及生产打开2次的入口已准备 | 当前载荷尚未运行；保留6482ms目标、1800/900秒期限、原完整PNG条件，正确性和性能目标分列 |
| 解析 From 与交换 | 生产仍锁定 OcctSharp Preview.91 / ABI1.123 / bridge0.138.0。原解析From27未重验；F4实际外部往返存在PMI损失、层级变化；已核对整实体缩放公共路径缺口并授权最小生成器桥的维护源码 | 合格的原始BSpline owner/投影API、作者单位setter及整实体变换桥的实际包、应用接入与原生命周期验证；完整单位/身份/样式/PMI互操作仍未证明 |

[两配置完整审计](../capability-evidence/diagnostics/af-final87/direct-current004-full-verification.json)记录各7449/7449、actual62/SDK13/共享17；[额外身份与包资产复核](../capability-evidence/diagnostics/af-final87/direct-current004-full-additional-verification.json)核对两配置TestDefinition/Execution/TestEntry、codeBase/storage及原7439+10和8份MessagePack3.1.9磁盘资产。Release41.7521分钟、Debug40.8093分钟；[登记与正式返还](../capability-evidence/diagnostics/af-final87/direct-current004-checkpoint-verification.json)只证明本范围，不证明模型或A–F完成。

[模型004实际结果](../capability-evidence/diagnostics/af-final87/direct-provider004-verification.json)与[工程图失败分析](../capability-evidence/diagnostics/af-final87/direct-provider004-failure-analysis.json)保留95次真实请求/响应及实际工具回执。view3054、dimension2261字符contract已完整进入typed/wire请求；当前七次创建拒绝不能归因于契约截断，其他尺寸字段与原生创建尚未验证。

[嵌套author字段反馈源码](../capability-evidence/diagnostics/af-final87/drawing-author-field-source-verification.json)已补codec-owned JSON Pointer和缺失字段合同，保留原ArgumentException类型/消息与身份/所有者守卫顺序。下一次HTTP参数提示只在当前轮成功契约、明确调用类型、原始JSON实际缺字段三者一致时启用，不读取附带schema来补值。006实际发现及执行确认新增9方法/23行并入原F协议partial类，原20类清单和旧断言不变，两配置各435/435；1701冻结源码、固定401编译器、精确91包均核对。[登记与返还](../capability-evidence/diagnostics/af-final87/direct-feedback006-checkpoint-verification.json)保留135重放引用，登记Completed Passed仅限Build/Focused；**完整回归正由同源005执行，原模型仍未复验**，当前实际模型结论仍是004工程图2/8失败、工作区8/8通过。

[005后续来源核对](../capability-evidence/diagnostics/af-final87/direct-current005-followup-source-verification.json)保留13个host输入、恢复38/主壳29条原AST断言、D6原有序36矩阵/四个夹具输入、材质原82/346及完整UI71条断言/六主题，全部绑定005。七份准备记录与十个Plan均未编译或启动新的模型/窗口/原生作业；恢复30/900秒、D6 30/300秒、材质UI60秒/30分钟预算保持。辅助Plan收集器曾误把两条JSON记录当单条解析，失败及前两份实际exit0输出保留；修正后的收集器只继续余下八个Plan，独立审计完整解码全部记录，没有重跑或覆盖既有输出。该记录形成时From005尚未准备；现已按下述本轮真实Release产物另立来源，未借用004文件。

Release实际终态后，[From005来源](../capability-evidence/diagnostics/af-final87/direct-current005-from36-source-verification.json)已绑定`af-from-window-005`/`af-from-window-cases-003`，两个span均由testhost34156原生重放、撤销和保存重开生成，曲面种类独立于同名文件标签。观察器C#与原004逐字节相同，有序36、10个原阶段及30/300秒保持；Bezier三个扩展控制真值保留，BSpline三个false仍是NOT RUN。只准备与Plan，实际构建、输入和窗口仍需双配置完整资格与新的准确scope。

[模型005只读就绪检查](../capability-evidence/diagnostics/af-final87/direct-provider005-model-readiness.json)发现服务仍在15630端口，但已加载模型为0；本地目录仍有唯一原Bonsai27B Q1_0变体，与模型004的identifier/selectedVariant一致。先等005双配置完整终态、独立审计及新的Provider范围，再加载同一变体和8192上下文，由原运行器重新检查实际加载状态；本次未加载、未推理，也不以目录存在作为模型验收。

[F4声明观察工具修复](../capability-evidence/diagnostics/af-final87/f4-step-unit-observer-conflict-verification.json)实际复现五个冲突/重复单位假阳性后改为unknown；Python十方法通过，原八方法和三份合法单位文件保持。[独立G盘重放](../capability-evidence/diagnostics/af-final87/f4-step-unit-observer-g-replay-verification.json)在事先登记后再次核对旧exit1/五负例、修复exit0/十方法，登记Completed Passed仅限此Python工具；Plan在手动锁扫描前拒绝，无删除。005完整回归源已冻结，未包含这次工具修订；没有新原生、模型或窗口作业，物理单位与几何对应仍待实际证明。

## 六批原范围与剩余工作

[F4消费者第二版](../capability-evidence/diagnostics/af-final87/f4-declared-unit-material-source2-verification.json)已修正SDK源码审查发现的Cut可变输入隔离、自由根位置边界、积分收敛估计及持有列表失败释放。15几何/4匹配/3数值控制已写未跑，真实带位置根/嵌套文档也未验；只有G盘冻结源码语法通过。下面第一版13控制记录作为历史源码状态保留，不是当前实际几何验收。

[新整实体变换桥源码已接收](../capability-evidence/diagnostics/af-final87/sdk-shape-value-transform-source-reception.json)：19维护源/8stager/4追加测试及3024继承代码LF摘要已核对，只允许新Main/Cold源码组合，实际联合执行仍等005终态和正式资源返还。[F4条件材料消费者](../capability-evidence/diagnostics/af-final87/f4-declared-unit-material-source-verification.json)已写成独立非编译模板，语法通过；13合成控制和新API运行仍未做，所有结果明确不证明坐标单位对应。当前91和原生坐标材料门禁保持。G盘单位检查入口及文档已提交`ad1c475`；清理Plan继续在手动锁处拒绝，没有扫描旧artifacts或删除。

| 批次 | 已有实现及本次能确认的自动覆盖 | 仍须完成或证明 |
|---|---|---|
| A 已有操作与等待 | A4；已有圆盘、窗口、恢复和大模型历史证据 | 当前载荷的实际键鼠/IME、取消/失败原子性、恢复/主壳/材质窗口；固定大模型重复性能、首画面与完整显示分段计时。应用截图、桌面合成和物理显示延迟分列 |
| B 日常草图与旋转 | B1–B17及B18有界曲线/关联/关系；当前两配置各有代表性5份测试源 **75项通过**，涵盖修剪/延伸、闭环偏移、原生投影、曲线旋转、G2与下游图纸一致性 | 按G03/G04/G06逐项核对其余范围；非法轮廓拒绝、预览/取消/撤销/保存重开及真实指针流程。75项只是代表性来源映射，不能据此宣布B全部完成 |
| C 参数与重复设计 | C1–C5；当前两配置各有代表性6份测试源 **90项通过**，涵盖表达式、原子重算、关联基准、装配镜像、复制历史与孔阵列编辑 | 当前组合的所有驱动字段、循环/过期/非法值拒绝、旧文件迁移及实际编辑器流程；装配副本/历史/样式边界不能推断为逐面继承。90项不代表完整C验收 |
| D 常用实体扩展 | D1–D5历史子批；D6/D7和local91通用FromUntil已合入 | 当前D6 36及独立From36窗口、解析From27、更广起止曲面；扫掠/放样、抽壳/拔模的真实BRep正反例、编辑、后继引用与持久化。Near18不代验解析/Far/加权/周期面 |
| E 复杂建模与装配 | E1–E4及E5有界删除面历史；当前两配置各有代表性5份测试源 **56项通过**，涵盖回滚、停止历史路径、删除面证明、32实例/128关系、奇异/零空间 | 按G05/G15/G16/G17/G18核对其余复杂来源、编辑和装配样本；缺证明就冻结并明确重选，不以近似值写精确模型，不将局部满足报告为全局唯一。56项不代表完整E验收 |
| F 制造与互操作 | F1–F3h工程图、F5a–F5g命令；F4已有真实外部三段往返。模型005真实结果见上表 | 模型005工程图失败后的修复和原八轮复验、变更后图纸/尺寸一致性、过期内容拒绝、PDF/实纸比例及完整交换损失报告。当前PMI、身份、单位与样式问题不能以材料多重集匹配代验 |
| G 实机、安装及交付 | 用户明确暂缓 | 不计入本轮；本地构建不等于安装、签名、公开发布或新机器验收 |

[B/C/E当前双配置来源映射](../capability-evidence/diagnostics/af-final87/direct-current004-bce-both-traceability.json)逐份核对16个测试源与冻结候选摘要，以两份实际TRX定义的class/method关联各221个已通过结果，名称/次数相同；partial文件只计自身方法。该映射用于明确现有覆盖，**不是穷尽覆盖率、桌面验收或新增产品测试**。较早Release-only映射作为当时记录保留。

## 接下来按什么顺序做

1. 修复109.2全量首次7572通过/1失败中的契约省略提示，完成新候选55双配置构建、原上下文/契约用例，再跑完整每配置7573项及最终源码/载荷/TRX接收；旧7544和946受影响资格不能替代。仅原24延期，保留所有历史失败和中断，不拼接部分运行。
2. 在当前完整回归后，用原8192/1024/16轮、每轮4分钟和原8+8提示/断言复验模型工作区/工程图。最后模型007为工作区8/8、工程图完成2轮后失败；上下文contract修复虽有专项，真实模型仍须重跑，结束恢复原loaded状态。PCB新版载荷的无窗口导入/保存重开也需核验；[当前PCB入口](PCB109_ACCEPTANCE.md)已完成源码/5工具检查，保留原三份探针，不继承97运行结果或当前画面资格。
3. SDK并行准备四类原生变换所有者，保留原生状态、错误及操作粒度；当前110仅生成器前置验证通过，尚无合格新包。按实际需要接收本地包并迁移调用，不公开发布，不用SDK局部通过宣称A–F完成。
4. 用户空出键鼠后，开始前提示，再做退出列表/独立移动/剖切四阶段/三类测量、恢复/主壳/材质、D6和From各36实际窗口。继续无桌面工作期间不启动这些窗口。
5. 完成原MiniPC性能2×20与生产打开2次，以及解析From27/更广曲面；报告实测时间、正确性、资源生命周期和性能是否达到目标。[当前55项目性能入口](PERFORMANCE109_ACCEPTANCE.md)已有源码/14工具检查，原输入、预算和整图条件保持；实际基准会创建WPF窗口，当前无桌面工作期间不运行。
6. 对照[产品规划第4、5节](CAD_PRODUCT_GAPS.md#4-推荐怎么做下一步)逐项补齐B/C/E及F剩余行为。代表性测试、SDK组件或部分成功均不作为完整A–F通过；只有原24及G延期。

## SDK、验收和清理边界

- [单位+整实体变换桥联合Main/Cold源码](../capability-evidence/diagnostics/af-final87/sdk-unit-shape-copy-main-cold-source-reception.json)已由根独立接收：3713份canonical归档来源，u7/u8各3724实际文件，共7448逐项实哈希、无额外文件/联接，两份清单完全相同；464 Generator源、两既有overlay及原7 Runtime/新4测试来源保持。原unit21/63+64、native8/managed16、完整suites和原19桌面门禁仍需执行。本次根未重复重哈希旧u5/u6或2179个冻结93重叠来源，不将SDK此前核对冒充新独立结果。新身份UNASSIGNED、AST/生成/编译/原生/包均NOT RUN，生产仍91。执行顺序为Provider005原模型复验优先，其终态审计/正式归还后再单独授权联合SDK完整范围。

- BSpline q6实际Release编译/运行及26原断言通过，但因4份Windhawk模块未满足原module门禁，整体资格失败；DebugNative/managed57未跑。[独立复核](../capability-evidence/diagnostics/af-final87/sdk-q6-native26-module-failure-review.json)不等于新API交付。原19桌面门禁、framebuffer和物理显示分别报告，不要求用户必须常亮显示器。
- [新的完整单位scope](../capability-evidence/diagnostics/af-final87/sdk-unit-current-source-full-scope.json)已授权SDK按完整范围执行，不继承旧组件scope。[根来源复核](../capability-evidence/diagnostics/af-final87/sdk-unit-current-source-delta-review.json)实际核对3672归档/2179旧来源；[Main/Cold冻结复核](../capability-evidence/diagnostics/af-final87/sdk-unit-main-cold-source-review.json)保留当时各3682实际文件来源。[独立生成器复核](../capability-evidence/diagnostics/af-final87/sdk-unit-generator-four-suites-review.json)核对8c2567d源Main/Cold×Release/Debug各505/505及TRX三方身份、原505名称/次数和命令终态，原504通过/1失败记录保留。后续af86428来源冻结不继承此测试身份。原stock fixture producer和历史回执已恢复，CRLF源码哈希与当时编译回执一致；[四份XBF字节重建复核](../capability-evidence/diagnostics/af-final87/sdk-unit-fixture-reconstruction-review.json)确认实际configure/build/runtime均0，原始重放输出保留，日期头恢复10/14后只改变偏移77的一字节，四份完整哈希逐一等于历史回执。此为源码重放及精确字节重建，未访问旧目录，不是把legacy absent改名当作none；重建文件实际重新打开、生产native8/managed16、安装头AST、完整Runtime/14本地包及F4仍待取得，没有发布或生产切包授权。
- [整实体缩放API来源复核](../capability-evidence/diagnostics/af-final87/sdk-uniform-scale-api-source-review.json)接收十三个精确91 DLL/包、53034离线签名及九份来源pin，未找到已资格的可控制整实体scale路径；四份工作区LF差异明确保留。[最小桥source-only范围](../capability-evidence/diagnostics/af-final87/sdk-shape-value-transform-source-scope.json)只允许SDK维护生成器支持桥及测试源，不扩展unit执行范围，不构建/生成/打包、不切应用或发布。实际执行另取新范围，原unit21/63+64/native8/managed16/完整Generator/Runtime/19桌面门禁/MainCold及14包要求保持，并增加整实体/mesh/生命周期/失败原子性等实际门禁。
- 当前窗口/材料执行说明见[窗口入口](DIRECT_G_WINDOW_ACCEPTANCE.md)、[材质入口](DIRECT_G_MATERIAL_ACCEPTANCE.md)，解析缺口见[D8](D8_ANALYTIC_FROM_IMPLEMENTATION.md)，交换见[F4](F4_MEASURED_EXCHANGE.md)。受跟踪失败和未运行结论保留。
- 用户仍在手动删除旧`artifacts`：不读写、扫描、重建或建立联接。新build直接放`G:\proCache\Cadoryx\runs`，来源/包/模型/证据独立保留。
- 此前检查点`acfc9a1`/`6c6b7c4`已提交；本次完整通过记录形成新检查点，本阶段未推送。固定清理Plan至少保留四个候选；本轮Plan在手动锁处扫描前拒绝，未Verify/Apply，没有实际删除。清理不能替代A–F。

## 历史

本页此前详细过程保存在本地Git提交`acfc9a1`：`git show acfc9a1:docs/AF_IMPLEMENTATION_TRACKER.md`；未推送，不称为远端存档。更早来源见[历史索引](history/README.md)。新通过不改写旧失败；用户手动删除后，旧原始二进制/TRX/图像/包是否仍在未知，不能只凭历史回执宣称可重放。旧build清理后重放需要恢复/编译。
