# 手动清理期间的完整候选入口

不读取、扫描、创建或解析旧仓库 `artifacts`。先核验 `artifact-storage.json` 配置的 G 盘所有权，不可用即停止，不回退 C 盘。生产仍消费精确本地 Preview.91，本工具不能接收或切换未资格的新 SDK。

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-current-001 -Family af-current -DirectPhysical
python -B ./tools/FinalCadAcceptance/prepare_direct_candidate.py prepare --run-id af-current-001
python -B ./tools/FinalCadAcceptance/prepare_direct_candidate.py verify --run-id af-current-001
./tools/FinalCadAcceptance/run-direct-candidate.ps1 -RunId af-current-001 -Mode Plan
```

每次使用新 RunId，失败记录和冻结输入也不覆盖。Python需3.12+。源码在 G 盘 `inputs/<run>/source`；bin/obj/编译临时文件只放登记的 build。测试临时文件另放 G 盘 persistent，From 产品与曲线交换证据定向 `.local/evidence/<run>`，不混入可清理 build。

原50项目来自受跟踪的 `capability-evidence/diagnostics/af1080-drawing-terminal-result/preparation.json`，后加3个既有反馈/传输项目与 ExchangeSemanticTests，共54项目。三份原模型源码必须逐字节匹配该历史清单。raw响应记录只用原两处可逆替换，不改提示/断言/预算或HTTP请求，不发模型请求，不记录凭据头。源码、原NuGet.Config和locks不覆盖；新增配置将锁定SHA512的14个91包指向持久本地feed，并核对先前保留的完整13/62清单。

## 重作业交接与实际阶段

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

每次记录实际加载62路径/哈希、进程/日志终态、原始HTTP与类型化客户端失败、资产释放和输出文件SHA。独立auditor另核对父回归、共享生产DLL、完整13/62、精确Provider返还、实际请求及推理恢复能力观察。8个轻量元数据测试覆盖部分轮数冒充通过、退出码/资产/模型/预算变化、HTTP截断、双重结果与无能力证据的恢复拒绝；这些不代表真实模型已运行或F批通过。所有结果保存`.local/evidence/<run>`，临时文件用G盘persistent；清理锁继续保留。

## 从本次产品回归准备From窗口36

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-from-window-001 -Family af-from-window -DirectPhysical
python -B ./tools/FinalCadAcceptance/prepare-from-window.py G:/proCache/Cadoryx/inputs/af-from-window-001 --direct-physical --parent-run-id af-current-001
```

该准备入口独立核对已终态Release的TRX、原精确24延期、日志、实际62，以及每份夹具的真实testhost PID与原产品生命周期结果；只从冻结生产来源生成观察器。实际窗口开始前仍需完整两配置父审计、新SDK资源返还及对应窗口构建资格。两曲面×三语言×确认/取消/关闭×创建/编辑共36项，原D6观察器、断言和30/300秒预算不变；不启动编译、窗口或输入。源码和生成项目在G盘inputs，证据在`.local/evidence`，不得用旧artifacts来源。原产品测试的扩展foreign/revision/edit控制只执行于不带洞的Bezier案例，BSpline字段false记为NOT RUN，不能记为失败或通过。首次准备误将该扩展要求套给BSpline的拒绝记录保留，修正范围判定后才完成准备。
