# G 盘 D6 / From 窗口验收入口

005的[Release/Debug各7472已独立通过](../capability-evidence/diagnostics/af-final87/direct-current005-full-verification.json)，[完成检查点](../capability-evidence/diagnostics/af-final87/direct-current005-completed-checkpoint.json)只涵盖构建/发现/完整回归，未授予后续窗口执行。由本轮testhost34156实际生成的两个span已用于[From005准备](../capability-evidence/diagnostics/af-final87/direct-current005-from36-source-verification.json)：host为`af-from-window-005`，cases为`af-from-window-cases-003`，provider/recovery仍为005/003。原有序36、阶段集合及30/300秒保持，观察器与原004字节相同，BSpline扩展控制仍NOT RUN。HostBuild及case0 Plan通过；没有编译、窗口或键鼠输入，执行仍要求双配置完整资格及单独准确scope。

2026-10-16最新来源：[005后续准备核对](../capability-evidence/diagnostics/af-final87/direct-current005-followup-source-verification.json)已将`af-window-hosts-005`、`af-recovery-003`、`af-d6-fixtures-004`及`af-d6-window-003`绑定到`af-current-005`，原13个输入、恢复24/主壳36、38/29条审计断言、D6有序36及原预算保持。四份准备和对应Plan均只核对来源，没有编译、生成六个D6模型或运行窗口。该记录形成时Release尚未到终态，因此未准备From005；上方已补充本轮真实Release夹具形成的From005来源，未借用004文件。下面003/004记录保留其原父候选范围。

当前004来源见[独立记录](../capability-evidence/diagnostics/af-final87/direct-current004-from-d6-source-verification.json)：D6使用window002/fixture003/host004/恢复002，From使用host004（`af-from-window-004`）/cases002/恢复002，二者均依赖原Provider004的将来真实终态。Release当前7449已独立通过，Debug全量仍在运行。From两夹具来自本次实际Release的testhost55120，仍各名`span.cadoryx`，曲面种类独立存储。新36+36仅source/Plan通过，未编译宿主、未生成D6六模型、未输入或启动窗口，原解析27与BSpline扩展控制继续未验。以下current003准备为保留的前轮来源，不作为本候选运行资格。

2026-10-16：入口源码和元数据守卫已验证，**实际窗口尚未运行**。A–F仍未完成。用户正在手动删除旧 `artifacts`；这些入口不访问旧目录，不建立联接，不解除手动清理锁。构建使用 `G:\proCache\Cadoryx\runs`，持久输入使用 G 盘 `inputs`，证据使用仓库 `.local/evidence`。

`prepare_direct_window.py`、`run-direct-window.ps1` 和 `audit_direct_window.py` 分别负责固定意图、运行单项和独立检查结果。D6绑定原平面/球面/柱面正负六夹具、创建/编辑和三语言的原有序36项，confirm/cancel/close历史分配保持。From独立使用本候选真实测试产生的Bézier/BSpline两份 `span.cadoryx`，按三语言、三关闭路由和创建/编辑组成36项。二者不能互相代验；From结果中的label为文件stem `span`，曲面类型另由意图和精确夹具摘要区分。

当前D6运行源准备为 `af-d6-window-001`：父候选 `af-current-003`、宿主 `af-window-hosts-003`、新夹具 `af-d6-fixtures-002`、恢复 `af-recovery-001`，模型复验计划绑定 `af-provider-003`。原模型003已真实终态：工程图2/8、工作区5/8均失败；六个新D6模型尚未生成，宿主尚未编译，36项窗口均未开始。From宿主 `af-from-window-003` 和独立运行 `af-from-window-cases-001` 已绑定本次实际Release7439终态、PID48736产生的两份产品文档，原观察器/项目字节与前轮保持，两个Plan通过；尚未编译或运行，不能从旧候选继承通过。当前两配置完整回归各7439已终态且独立审计通过；模型失败保留；恢复/实际宿主及窗口门禁仍待运行。

运行前必须取得父候选两配置完整回归、同父候选原工程图和工作区场景的真实终态、恢复24及主壳36原断言通过、对应实际宿主及夹具资格。诚实的模型失败允许继续诊断窗口，但保留失败，不能据窗口通过宣称F通过。每次新Window作业还要取得SDK明确交回的准确run/stage记录，并确认消费者空闲；不能复用Build、FullRegression、Provider或Recovery回执。

源码准备后可以安全查看计划：

```powershell
pwsh -NoProfile -File tools/FinalCadAcceptance/run-direct-window.ps1 `
  -RunId af-d6-window-001 -Index 0 -Mode Plan
```

实际执行使用同一入口的 `-Mode Run -SdkReturnPath <准确文件> -SdkReturnSha256 <准确摘要>`。每次只启动一个case；范围0–35，失败保留原文件，新尝试登记新run，不能覆盖失败目录。固定401运行真实 `WindowHost.dll`，原观察器保持30秒就绪和300秒交互观察条件。协调器360秒看门狗只覆盖启动/交互/关闭，不改变观察器内部30/300秒限制。

宿主不注入输入。操作前提示用户，通过Computer Use选择实际返回且唯一的生产模态窗口，逐步观察后再动作；诊断nativeHandle不能用来构造输入目标。观察器验证实际控件状态、确认/取消/关闭、撤销重做、保存重开、资产归零和空binding日志。运行器另捕获该PID真实加载native62，审计器对比完整磁盘SDK13/native62及精确宿主。

```powershell
python -B tools/FinalCadAcceptance/audit_direct_window.py `
  --run-id af-d6-window-001 --index 0 --save
```

审计保留D6原六状态和From各作者阶段十状态；保存路径、实际进程、原始参数、日志、交接记录、候选摘要及原生路径逐项核对。每次审计写新回执，不删除旧证据。结果仍明确要求独立的实际输入与整图复查；控件/文档检查不代表物理显示延迟、性能或完整A–F通过。BSpline扩展控制仍是原测试NOT RUN，不能随窗口准备改成PASS。

9项轻量检查覆盖原D6状态集合/矩阵、From阶段与span身份、错误索引/父候选、重复或缺失轨迹、资产泄漏、外部保存/原生路径，以及恢复重复审计的稳定身份。PS语法检查、Plan和缺失/错误run-stage交接拒绝均已通过；这些结果均不是窗口验收。

每次形成候选检查点仍调用固定清理Plan，至少保留最新四个。手动锁期间Plan在扫描前拒绝，不运行Apply，也不重试历史删除拒绝范围。今后清理build后，重放须重新恢复/编译，源码、包、模型、失败及截图证据持久保存。
