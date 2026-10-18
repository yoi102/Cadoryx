# 手动清理期间的完整候选入口

不读取、扫描、创建或解析旧仓库 `artifacts`。先核验 `artifact-storage.json` 配置的 G 盘所有权，不可用即停止，不回退 C 盘。默认恢复入口保留精确本地 Preview.91；其他开发包必须先独立接收，再向prepare显式传入接收回执与SHA。本工具不负责发布SDK。

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-current-001 -Family af-current -DirectPhysical
python -B ./tools/FinalCadAcceptance/prepare_direct_candidate.py prepare --run-id af-current-001
python -B ./tools/FinalCadAcceptance/prepare_direct_candidate.py verify --run-id af-current-001
./tools/FinalCadAcceptance/run-direct-candidate.ps1 -RunId af-current-001 -Mode Plan
```

每次使用新 RunId，失败记录和冻结输入也不覆盖。Python需3.12+。源码在 G 盘 `inputs/<run>/source`；bin/obj/编译临时文件只放登记的 build。测试临时文件另放 G 盘 persistent，From 产品与曲线交换证据定向 `.local/evidence/<run>`，不混入可清理 build。

原50项目来自受跟踪的 `capability-evidence/diagnostics/af1080-drawing-terminal-result/preparation.json`，后加3个既有反馈/传输项目与 ExchangeSemanticTests，共54项目。三份原模型源码必须逐字节匹配该历史清单。raw响应记录只用原两处可逆替换，不改提示/断言/预算或HTTP请求，不发模型请求，不记录凭据头。源码、原NuGet.Config和locks不覆盖；新增配置将锁定SHA512的14个91包指向持久本地feed，并核对先前保留的完整13/62清单。

## 重作业交接与实际阶段

2026-10-18 增加根已接回资源的入口：`-RootTakeoverPath <真实接管记录> -RootTakeoverSha256 <准确SHA256>`。它与旧`SdkReturnPath`互斥，要求`heavyOwner=root`、布尔` sdkBuildAllowed=false`及SDK最终返还文件摘要完全匹配。每条命令前重新核对资源记录与消费者；未返还SDK前持续有效。交还时另外保留同名 `.returned.json` 回执（例如 `takeover-006.json` 对应 `takeover-006.returned.json`），原租约字节不改；主入口在初始预检及每条命令前拒绝已返还租约，之后必须接收新交接记录。

用户正在操作独立旧候选时，可通过`-PreserveUserDesktopPaths <准确exe路径>`明确保留它；当前构建目录内的活跃应用始终拒绝。仅允许来自devenv的空闲MSBuild复用节点，采样出现CPU工作即停止。入口不关闭、激活或输入这些窗口，记录独立消费者路径/哈希；此模式仅运行功能构建与回归，不能宣称性能独占或桌面验收。其他编译、原生、testhost和OcctSharp重作业继续互斥。

开发SDK示例（以真实接收回执替换变量，不自行编造）：

```powershell
python -B ./tools/FinalCadAcceptance/prepare_direct_candidate.py prepare --run-id $newRun --sdk-reception $reception --sdk-reception-sha256 $receptionSha
./tools/FinalCadAcceptance/run-direct-candidate.ps1 -RunId $newRun -Mode Build -RootTakeoverPath $takeover -RootTakeoverSha256 $takeoverSha -PreserveUserDesktopPaths $independentUserExe
```

Discover/FullRegression沿用同一准确接管参数。最终审计的packageVersion从冻结应用的runtime-baseline读取，不再把新开发SDK误记为91。SDK完整门禁仍由其交付资格单列。

Plan不启动编译器。其他阶段需SDK会话明确临时返还及准确SHA256，不能复用早期仅授权有限边界reader的回执。回执字段为：

```json
{
  "state": "EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE",
  "grantId": "cadoryx-analytic-owner-direct-g-001",
  "originalGrantSha256": "当前真实grant的SHA256",
  "rootRunId": "af-current-001",
  "rootStages": ["Build", "Discover", "FullRegression"],
  "sdkWillStartBuildNativeDesktop": false,
  "requireExplicitReturnBeforeSdkResume": true
}
```

SDK可只返还部分阶段。回执必须来自实际协调，不能手工伪造；启动前另检查真实消费者为空。根完成后保存 `.local/sdk-coordination/<run>-heavy-return.json` 并明确通知SDK归还；已返还租用不能复用。

```powershell
# 收到真实回执后，把变量换成实际路径及SHA，只执行授权阶段。
./tools/FinalCadAcceptance/run-direct-candidate.ps1 -RunId af-current-001 -Mode Build -SdkReturnPath $sdkReceipt -SdkReturnSha256 $sdkSha
./tools/FinalCadAcceptance/run-direct-candidate.ps1 -RunId af-current-001 -Mode Discover -SdkReturnPath $sdkReceipt -SdkReturnSha256 $sdkSha
./tools/FinalCadAcceptance/run-direct-candidate.ps1 -RunId af-current-001 -Mode FullRegression -SdkReturnPath $sdkReceipt -SdkReturnSha256 $sdkSha
# 等两配置自然终态后独立核对，成功才写新验收回执：
python -B ./tools/FinalCadAcceptance/audit_direct_candidate.py --run-id af-current-001 --save
```

Build用恢复的官方固定10.0.401，仅locked restore，生产solution及54项目两配置均须零警告/错误。Discover比较真实两配置名称/次数、完整SDK载荷和共享生产DLL；FullRegression只排用户延期的原精确STEP24，逐名称/次数核对TRX，记录实际testhost原生模块路径/哈希。内部91消费者身份文件是原qualified91的恢复输入，不是新SDK资格。

各阶段独立保存命令、PID、日志SHA和退出码；失败没有成功汇总。本入口不执行桌面键鼠，不启动真实模型供应商，也不代验窗口/IME/性能/交换或A–F。实际检查点补充真实重放回执、按范围Complete，再调用固定工具Plan（至少保留4个）；手动锁仍在扫描前阻止清理，不能绕过Apply。解锁后依然按Plan→核对→Verify→显式Apply，只删登记旧build，输入与证据保留；重放需重新恢复/编译。

独立auditor逐一重查完整阶段、固定编译器、日志字节、TRX名称/次数/计数器、原精确24未执行、实际62模块及应用/测试SDK载荷与共享DLL。尚未终态时拒绝生成通过文件，继续观察原作业，不重启。11个微小数据夹具覆盖替换/重复/跳过用例、伪造计数、重复testId、外国DLL路径、加载子集及二进制篡改拒绝；这些只验证元数据工具，不是CAD原生功能通过。

## 删除旧build后的精确源码重放

F协议修改可以在独立SDK明确返还`Build/Focused`后执行窄专项：`run-direct-candidate.ps1 -RunId <新id> -Mode Focused`。前置仍是同run完整54项目两配置Build；固定范围为冻结`feedback-focused-classes.json`的20个类，逐配置实际发现再运行，记录原生模块与生产共享DLL。不需要把全量或模型阶段伪装成已获返还。将原SDK回执字节保留为`.local/evidence/<id>/sdk-return.json`，结束后运行`audit_feedback_focused.py --run-id <id> --save`独立核对。xUnit对长参数产生同名显示时必须逐一保留其出现次数、检查唯一testId，不能去重计为通过。此专项不会生成完整回归资格，不能作为Provider父门禁。

不能在工作目录发生后续修改后用普通`prepare`冒充原候选。`replay`从保留的G盘冻结源码复制到新登记run，逐文件保持原baseHead、源码、54项目、四份生成输入和原精确14包引用；不读取或复制旧build。失败的部分复制保留，另用新RunId重试。

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-replay-001 -Family af-exact-replay -DirectPhysical
python -B ./tools/FinalCadAcceptance/prepare_direct_candidate.py replay --run-id af-replay-001 --from-run-id af-current-001
python -B ./tools/FinalCadAcceptance/prepare_direct_candidate.py verify --run-id af-replay-001
./tools/FinalCadAcceptance/run-direct-candidate.ps1 -RunId af-replay-001 -Mode Plan
# 要实际重建/复测，还须这个新run的Build/Discover/FullRegression真实SDK返还；按上文执行全部阶段。
```

`af-replay-001`已实际复制并独立核对1636源码/54项目/4生成输入及原14包引用的字节一致，未构建或执行测试；原输入、原回执和原投影记录保持。投影记录仍如实指向原始生成位置，新`rawProgramSource`只消费与其SHA完全一致的副本。4个路径夹具拒绝旧artifacts、缓存、绝对路径/父目录逃逸；路径拒绝先于stat。重放准备不继承原候选测试通过，必须重新恢复/编译/发现/全量审计。完成原候选登记时，回执应说明使用该新run重放流程，并明确清理二进制后需要重新编译。

## 原八轮实际模型复测

`run-direct-provider.ps1` 复用上述已完成完整回归的冻结Release raw-provider；不重新编译，也不改原三份模型任务源码。Plan可在父回归期间运行，不发模型请求。Run需新的独立登记RunId和SDK明确包含`Provider`阶段的实际返还；Build/Discover/FullRegression返还不能用于模型请求。父完整回归缺少真实终态或独立审计失败时，Run在任何模型请求前停止。

```powershell
./tools/FinalCadAcceptance/run-direct-provider.ps1 -ParentRunId af-current-001 -RunId af-provider-001 -Mode Plan
# 父候选已独立审计、SDK已明确返还Provider阶段且实际消费者空闲后：
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-provider-001 -Family af-provider -DirectPhysical
./tools/FinalCadAcceptance/run-direct-provider.ps1 -ParentRunId af-current-001 -RunId af-provider-001 -Mode Run -SdkReturnPath $providerReceipt -SdkReturnSha256 $providerSha
python -B ./tools/FinalCadAcceptance/audit_direct_provider.py --run-id af-provider-001 --save
```

保持原LMStudio `prism-ml/bonsai-27b@q1_0`、127.0.0.1:15630、8192上下文、1024输出、16工具轮及每轮4分钟，drawing/workspace各8轮顺序执行。实际失败保留，独立的第二场景继续；不能把缺失原生观测或原始响应计为通过。旧Program默认历史场景的3分钟与本次drawing/workspace各自的4分钟不同，入口只选择后两者。

如原模型已卸载，只在新的精确Provider时段及实际消费者空闲后加载。先用 `lms ls --json` 核对目录：本机实际CLI加载键是 `prism-ml/bonsai-27b`，唯一变体才是 `prism-ml/bonsai-27b@q1_0`。将变体字符串直接传给此版CLI会报Model not found；这不代表原文件缺失。只有确认该键仍唯一对应原Q1_0、4734614604字节时才运行：

```powershell
lms load prism-ml/bonsai-27b --context-length 8192 --identifier prism-ml/bonsai-27b --yes
lms ps --json
```

加载后实际identifier、selectedVariant和contextLength必须再次精确匹配，维护运行器也会重新检查；目录歧义、不同量化或不匹配时停止。保留失败加载日志，使用新的命名attempt记录修正，不覆盖先前失败。加载成功不是模型场景通过，不增加原推理预算。

每次记录实际加载62路径/哈希、进程/日志终态、原始HTTP与类型化客户端失败、资产释放和输出文件SHA。独立auditor另核对父回归、共享生产DLL、完整13/62、精确Provider返还、实际请求及推理恢复能力观察。8个轻量元数据测试覆盖部分轮数冒充通过、退出码/资产/模型/预算变化、HTTP截断、双重结果与无能力证据的恢复拒绝；这些不代表真实模型已运行或F批通过。所有结果保存`.local/evidence/<run>`，临时文件用G盘persistent；清理锁继续保留。

## 从本次产品回归准备From窗口36

原恢复24、主壳36和D6观察器已有直接G盘的**构建入口**。当前host003和D6夹具002的源码准备/Plan已经执行，不要重复Start/prepare；实际Build/原生生成/窗口尚未执行，仍需父完整回归和相应新scope。From003命令仍为尚未执行的示例：

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-window-hosts-003 -Family af-window-hosts -DirectPhysical
python -B ./tools/FinalCadAcceptance/prepare_direct_hosts.py prepare --run-id af-window-hosts-003 --parent-run-id af-current-003
./tools/FinalCadAcceptance/build-direct-hosts.ps1 -RunId af-window-hosts-003 -Mode Plan
# 两配置父完整回归独立审计通过、消费者空闲、SDK明确返还本run的HostBuild阶段后才可：
./tools/FinalCadAcceptance/build-direct-hosts.ps1 -RunId af-window-hosts-003 -Mode Build -SdkReturnPath $hostReceipt -SdkReturnSha256 $hostSha
python -B ./tools/FinalCadAcceptance/audit_direct_hosts.py --run-id af-window-hosts-003 --save
```

源码从父冻结快照复制到新的G盘inputs；六个输出仅放登记build，使用固定401和逐项目保留锁后再locked restore。三份原项目及断言不改，D6仅保留此前目标可发现性改动`host.ShowInTaskbar=true`。准备/验证拒绝未知输入和链接，生成锁只允许出现在三个明确项目目录。每次publish后立即固定观察器自身DLL及全部输出名称/摘要，独立审计拒绝篡改、额外/重复/越界条目，并拒绝链接后才逐层访问。审计实际编译命令/退出码、完整父资格和19生产DLL/13SDK/62原生磁盘载荷与语言资源；主壳hook仍运行于原应用，不能用另一应用复制品代验。

历史`af-window-hosts-002`只有13份输入和两配置应用载荷冻结，16项源/载荷元数据及Plan/回执拒绝通过，未编译六个host。后续生命周期修复改变了冻结工具摘要，002已登记source-only被替代，**不是产品运行失败**；与From002的5份输入和12份工具共32文件已归档，旧20项纯元数据检查实际重放通过。后续使用新的host003及From003，当前host003已冻结13输入并通过Plan，尚未编译；恢复001也已准备两份原审计器并通过Plan/回执拒绝，From003仍未准备。较早host001的独立历史归档同样保留。

现有验证器允许带有准确、受控qualification摘要的Completed记录只读复核；prepare及编译/原生生成仍需Active，不能用Completed重新开始作业。39项共享守卫和新增6项恢复投影/路径检查，共45项通过。HostBuild不包含Recovery/Window许可。真实恢复24（48保存/52图像）、主壳36（144帧）、原30秒就绪/900秒恢复/300秒D6条件及后续图像/实际输入门禁均保留。

原D6夹具的**生成器源码**已在受版本控制的`capability-evidence/diagnostics/d6-finite-newbody/FixtureWriter.cs/.csproj`找到。两份字节分别与历史3EE261…/E8AB6E…相同，不必推断几何参数或访问旧目录：

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-d6-fixtures-002 -Family af-d6-fixtures -DirectPhysical
python -B ./tools/FinalCadAcceptance/prepare_direct_d6_fixtures.py prepare --run-id af-d6-fixtures-002 --parent-run-id af-current-003
python -B ./tools/FinalCadAcceptance/prepare_direct_d6_fixtures.py verify --run-id af-d6-fixtures-002
./tools/FinalCadAcceptance/run-direct-d6-fixtures.ps1 -RunId af-d6-fixtures-002 -Mode Plan
# 两配置父审计、新的精确FixtureBuild/FixtureRun返还、消费者空闲后才可依次执行：
./tools/FinalCadAcceptance/run-direct-d6-fixtures.ps1 -RunId af-d6-fixtures-002 -Mode FixtureBuild -SdkReturnPath $fixtureReceipt -SdkReturnSha256 $fixtureSha
python -B ./tools/FinalCadAcceptance/audit_direct_d6_fixtures.py build --run-id af-d6-fixtures-002 --save
./tools/FinalCadAcceptance/run-direct-d6-fixtures.ps1 -RunId af-d6-fixtures-002 -Mode FixtureRun -SdkReturnPath $fixtureReceipt -SdkReturnSha256 $fixtureSha
python -B ./tools/FinalCadAcceptance/audit_direct_d6_fixtures.py runtime --run-id af-d6-fixtures-002 --save
```

此入口仅冻结原源码/项目、父配置4输入及原36有序矩阵。矩阵为三种面×正负方向×三语言×创建/编辑，各确认/取消/关闭12次；不是From的两曲面36矩阵。原矩阵的顺序、路由和旧6文件SHA统一固定，8身份检查覆盖缺失/重复/重排、同计数路由调换、源/摘要篡改和旧路径只作数据。**没有恢复旧ZIP字节，没有编译或生成新6文件**。后续须在两配置父回归通过、SDK明确返还本run FixtureBuild/FixtureRun且消费者空闲后，用固定401消费当前合格载荷重跑原生成器；新生成文件另保留摘要，不能冒称匹配旧GUID/ZIP摘要或继承旧验收。新入口已实现以上目录约束、编译时自身DLL/全输出摘要及运行时执行程序集摘要；6个轻量结果/ZIP元数据夹具通过，只验证审计器。原生62采样缺失即保留为未证明，不伪造通过。尚未实际编译或原生生成。输出在G盘inputs的generated-fixtures独立持久目录，日志在evidence，编译在build；原观察器和30/300秒条件不变。

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-from-window-003 -Family af-from-window -DirectPhysical
python -B ./tools/FinalCadAcceptance/prepare-from-window.py G:/proCache/Cadoryx/inputs/af-from-window-003 --direct-physical --parent-run-id af-current-003
```

该准备入口独立核对已终态Release的TRX、原精确24延期、日志、实际62，以及每份夹具的真实testhost PID与原产品生命周期结果；只从冻结生产来源生成观察器。实际窗口开始前仍需完整两配置父审计、新SDK资源返还及对应窗口构建资格。两曲面×三语言×确认/取消/关闭×创建/编辑共36项，原D6观察器、断言和30/300秒预算不变；不启动编译、窗口或输入。源码和生成项目在G盘inputs，证据在`.local/evidence`，不得用旧artifacts来源。原产品测试的扩展foreign/revision/edit控制只执行于不带洞的Bezier案例，BSpline字段false记为NOT RUN，不能记为失败或通过。首次准备误将该扩展要求套给BSpline的拒绝记录保留，修正范围判定后才完成准备。

From003从当前003真实Release夹具准备后，可绑定两配置实际应用和原构建配置，使用独立From构建入口；历史From002源码准备因工具摘要变更被替代，未编译或运行窗口：

```powershell
python -B ./tools/FinalCadAcceptance/prepare_direct_from_host.py prepare --run-id af-from-window-003
python -B ./tools/FinalCadAcceptance/prepare_direct_from_host.py verify --run-id af-from-window-003
./tools/FinalCadAcceptance/build-direct-from-host.ps1 -RunId af-from-window-003 -Mode Plan
# 本段为尚未执行的新run示例；prepare只执行一次。新的精确HostBuild返还且消费者空闲后才可：
./tools/FinalCadAcceptance/build-direct-from-host.ps1 -RunId af-from-window-003 -Mode Build -SdkReturnPath $fromReceipt -SdkReturnSha256 $fromSha
python -B ./tools/FinalCadAcceptance/audit_direct_from_host.py --run-id af-from-window-003 --save
```

此入口核对原完整有序36、两份真实产品夹具及源码摘要，拒绝重排/同数替换、把BSpline未执行扩展控制改成通过、放宽预算或窗口状态。原构建配置只作逐字节复制；恢复后保留lock并locked restore，固定401、bin/obj/临时文件仅在登记build，编译后固定自身程序集和完整输出清单。历史From002的4项元数据、Plan及缺失/错误回执拒绝记录保留；生命周期修复后共享45项元数据及PS解析通过，新From003的Plan/编译/窗口尚未执行。独立build审计将复核父全量、生产19/SDK13/native62、语言资源、编译命令/终态/日志及载荷摘要，不能据此认定From36窗口通过。固定清理Plan已在手动锁处扫描前拒绝，未Apply。

## 恢复24与主壳36的实际运行

新入口保留两份原审计器的全部断言AST（分别38和29条）；只迁移metadata导入、显示名和审计输出位置。运行前独立重核两配置完整父回归、六host实际构建、自身/完整输出及原生载荷；需要另一个新run的`Recovery`回执，不复用HostBuild或Provider。

```powershell
# 未来host003 source准备后即可冻结审计器；实际Run还须父全量/host构建完整通过。
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-recovery-001 -Family af-recovery -DirectPhysical
python -B ./tools/FinalCadAcceptance/prepare_direct_recovery.py prepare --run-id af-recovery-001 --host-run-id af-window-hosts-003
./tools/FinalCadAcceptance/run-direct-recovery.ps1 -RunId af-recovery-001 -Label recovery24 -Mode Plan
# 收到精确Recovery返还且消费者空闲后，顺序运行两个原矩阵：
./tools/FinalCadAcceptance/run-direct-recovery.ps1 -RunId af-recovery-001 -Label recovery24 -Mode Run -SdkReturnPath $recoveryReceipt -SdkReturnSha256 $recoverySha
python -B ./tools/FinalCadAcceptance/audit_direct_recovery.py --run-id af-recovery-001 --label recovery24 --save
./tools/FinalCadAcceptance/run-direct-recovery.ps1 -RunId af-recovery-001 -Label main-status36 -Mode Run -SdkReturnPath $recoveryReceipt -SdkReturnSha256 $recoverySha
python -B ./tools/FinalCadAcceptance/audit_direct_recovery.py --run-id af-recovery-001 --save
```

原24矩阵的两种native loss、completed/progressive、1/2 pane、三种route不变；主壳仍为三语言×两种loss×三route×失败活动pane0/1。固定401执行真实原观察器或实际应用/原startup hook，临时文件在G persistent，结果/日志/PNG在`.local/evidence/<run>`，只观察自己的进程并采集真实native62。原每项30秒就绪及900秒观察保持；不注入键鼠，不关闭其他用户作业。失败/缺少采样不得计通过。

独立审计先拒绝越界图片/原生路径和父目录逃逸，再执行原断言。重复复核另写一个新的审计回执，不删除旧文件来满足原`not output.exists()`断言。24/48保存/52图像和36/144图像通过后仍需整图直接复查；应用渲染PNG不证明物理输入、显示延迟、实机拔GPU或原本无效context路径。6项投影/路径元数据及PS解析通过后，当前恢复001已实际冻结原67断言并通过Plan，缺失Recovery回执和使用current003不同run/stage回执均在任何observer前拒绝；**尚未编译或运行恢复矩阵**。

## 固定大模型直接性能入口

`inputs/performance-original/MiniPC3.step` 已从Downloads复制并核对原88,258,425字节及SHA256 `F3773A7F37BD0CB8E717E4BE6F1070A72E5C6E7B2F36F26F9501183DF8C4C68E`。这是持久重放输入，不属于可清理build。

```powershell
./tools/FinalCadAcceptance/run-direct.ps1 -DirectPhysical -Mode Plan -ParentRunId af-current-001 -ProviderRunId af-provider-001 -RunId af-performance-001
# 两配置父审计、两模型真实终态审计、新Performance返还及实际空闲后：
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-performance-001 -Family af-performance -DirectPhysical
./tools/FinalCadAcceptance/run-direct.ps1 -DirectPhysical -Mode Run -ParentRunId af-current-001 -ProviderRunId af-provider-001 -RunId af-performance-001 -SdkReturnPath $performanceReceipt -SdkReturnSha256 $performanceSha
python -B ./tools/FinalCadAcceptance/audit_direct_performance.py --run-id af-performance-001 --save
```

原直接benchmark全部14行拒绝/结果断言保留。两次独立进程、各20生命周期、4964可见实例、1185几何/source和双viewport各1个XDE context、6482ms目标及1800s期限不变。正确性PASS与性能目标分列；模型诚实失败不被改记通过，性能仍为独立门禁。新入口钉住实际应用载荷、原62清单、固定401 runtime、进程/终态，临时文件用G盘persistent，结果用`.local/evidence/<run>`。缺失返还或使用FullRegression返还均在应用启动前拒绝。Plan不会启动性能作业。

此入口只运行直接benchmark，不代替两次真实生产打开、全图比较或物理显示延迟。原production-open验证脚本及788×411参考PNG原始字节尚未恢复，已知历史SHA不等于原文件仍在；不伪造恢复记录。

另有新维护入口执行生产应用已有`--m14-open-benchmark`，不重建应用。条件锚定受跟踪的`capability-evidence/diagnostics/af1080-final-ready/performance-freeze.json`；保留两次独立进程、900秒期限、原88MB模型/4964实例/1185实体及几何/source/1个XDE context，以及原完整788×411 PNG SHA256。实际重新渲染文件与原已知摘要比较，必须完全相等；不将新渲染冒称旧文件恢复。脚本另保存实际62模块、进程/退出码/日志及分段时间，独立于直接6482ms目标。

```powershell
./tools/FinalCadAcceptance/run-direct-production-open.ps1 -Mode Plan -ParentRunId af-current-001 -ProviderRunId af-provider-001 -RunId af-open-001
# 同样先完整审计、新Performance返还、实际空闲和登记，使用独立RunId：
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-open-001 -Family af-production-open -DirectPhysical
./tools/FinalCadAcceptance/run-direct-production-open.ps1 -Mode Run -ParentRunId af-current-001 -ProviderRunId af-provider-001 -RunId af-open-001 -SdkReturnPath $openReceipt -SdkReturnSha256 $openSha
python -B ./tools/FinalCadAcceptance/audit_direct_performance.py --run-id af-open-001 --save
```

当前仅Plan、语法和缺失返还拒绝已检查，尚未实际运行。本维护入口是新实现，不声称与已删除旧验证脚本字节一致或继承旧通过；真实当前PNG、原生/资源及分段性能仍须运行后独立审计。应用渲染目标PNG不证明桌面合成或物理显示延迟。

`audit_direct_performance.py`在真实终态后重新核对父完整回归、两模型实际终态、精确Performance返还、编译器/应用/模型载荷及两个独立进程的命令、退出码与实际62原生模块。直接路径逐一核对20个有序周期的双viewport几何/source/context和原6482ms目标；生产打开路径检查完整PNG尺寸/原摘要、日志字节及worker/首显示/全显示计时。8个微小元数据夹具通过，验证完整周期不能被重复行替代、secondary不能缺失、小模型/非法计时拒绝，以及正确性与目标未达分列；这不证明实际性能已运行。
