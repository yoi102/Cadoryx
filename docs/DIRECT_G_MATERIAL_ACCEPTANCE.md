# G 盘材质验收入口

2026-10-16最新来源：[005后续准备核对](../capability-evidence/diagnostics/af-final87/direct-current005-followup-source-verification.json)已将`af-material-hosts-003`、`af-material-renderer-004`、`af-material-ui-002`绑定到当前005及`af-provider-005`/`af-recovery-003`；选择器继续使用精确`af-material-picker-001`输入。原82项/346张480×320、完整71条UI断言和六主题保持，两配置renderer Plan及UI Plan只验证来源。005尚无完整回归终态，host未编译，原模型、渲染和真实UI均未运行。下面003/004的记录只证明其当时准备范围，不能当作005执行结果。

2026-10-16：已准备入口源码、Plan及审计边界检查，**尚未编译或运行材质验收**。A–F未完成。旧`artifacts`正在由用户手动删除，保持清理锁，不访问该目录，不创建联接。源码在G盘`inputs`，编译输出在`G:\proCache\Cadoryx\runs\<run>\build`，失败、截图和重放证据持久保留在仓库`.local/evidence`。

`af-material-hosts-001`固定原82项观察器及只读生产面板观察器的10份输入。原553行源码和props按原SHA恢复，当前91投影仅替换三处SDK身份/说明字面值，逆投影逐字节还原。父候选为`af-current-003`，其两配置完整回归各7439通过；后续原模型003工程图2/8、工作区5/8均失败，保留失败，不以材质验收替代F的模型门禁。

构建入口只接受固定401、两配置真实父回归、准确HostBuild资源返还和空闲消费者。恢复生成的锁文件保存在输入旁，bin/obj和publish输出全部在受控build内。审计核对真实命令、退出码、日志、原30托管/62原生身份、完整输出摘要及预期清单。

```powershell
pwsh -NoProfile -File tools/FinalCadAcceptance/build-direct-material-hosts.ps1 `
  -RunId af-material-hosts-001 -Mode Plan
# 取得本run准确HostBuild scope后使用-Mode Build及其路径/SHA
python -B tools/FinalCadAcceptance/audit_direct_material_hosts.py `
  --run-id af-material-hosts-001 --save
```

原运行001仅有源码准备，因CLI拒绝半份多余参数的守卫修正被002替代；原五份工具字节及Plan另行保留，不是产品失败。独立运行意图`af-material-renderer-002`绑定上述host与原Provider003终态。它的Plan无需启动编译器、原生或窗口；实际运行必须另有该run的MaterialRenderer scope，不能复用HostBuild、Provider或完整回归回执。每配置一次原82，失败目录不可覆盖；新尝试登记新run。

```powershell
pwsh -NoProfile -File tools/FinalCadAcceptance/run-direct-material.ps1 `
  -RunId af-material-renderer-002 -Configuration Release -Mode Plan
# 两配置分别运行；准确MaterialRenderer scope后使用-Mode Run
python -B tools/FinalCadAcceptance/audit_direct_material.py `
  --run-id af-material-renderer-002 --configuration Release --save
```

原程序创建屏幕外隐藏HWND，读取原生帧缓冲，不注入键鼠。完整保留原82有序断言、资产清理、双视口、纹理/着色、高亮恢复、渐进场景及隐藏面条件。审计另核对实际进程加载native62、原30托管、完整346张480×320 PNG的顺序、路径、摘要和完整像素解码。原PNG字节未恢复，只有历史摘要；当前整图视觉复查仍须单列，不能用历史摘要一致或缩略图证明实际面板或物理显示通过。

生产材质面板仍需通过实际UI操作选择纹理、修改材质、应用、保存重开及观察结果；只读StartupHook不替用户操作。开始键鼠验收前提示用户。应用WPF截图、原生帧缓冲、实际桌面合成和物理显示验收分别记录，不要求用户一直亮屏或置顶。

[选择器输入恢复](../capability-evidence/diagnostics/af-final87/direct-material-picker-recovery.json)另从本会话历史配方和两份原回执重建了64×32棋盘PNG及故意损坏PNG。两个文件及全部RGBA像素SHA均与原值相同，Pillow完整解码正常图、拒绝损坏图。输入在`G:\proCache\Cadoryx\inputs\af-material-picker-001\picker`，独立于可清理build。可用`prepare_direct_material_picker.py verify --run-id af-material-picker-001`只读复核。没有执行历史脚本或访问旧artifacts；这是两份选择器输入恢复，原346张渲染图字节仍未恢复，也不表示实际选择器/UI通过。原取消、坏图报错、真实选图解码、草稿不提交、明确添加/应用、分配实体、撤销重做、保存关闭实际重开和三语言明暗主题流程均保留。

轻量检查为原投影5项和结果审计7项，覆盖原有序82/346、失败/资产泄漏、缺失/重复、缩略图、越界路径及错误加载来源。它们是工具边界检查，不能计入产品82或A–F通过。形成检查点后仍调用固定保留工具Plan，KeepNewest至少4；手动锁期间扫描前拒绝，未执行Apply。以后旧build清理后，重放需要重新恢复/编译；源码、包、模型与证据不得随build删除。

## 当前004的完整界面工作流入口

[新源码检查](../capability-evidence/diagnostics/af-final87/direct-current004-material-ui-source-verification.json)已将窗口host004、恢复002、材质host002、renderer003和UI001绑定到实际构建/发现完成的`af-current-004`。这些后续host尚未编译，恢复、材质82和实际界面尚未运行；旧current003来源的准备记录保留，不能当成本候选的资格。

`prepare_direct_material_ui.py`将原完整审计器投影到受控物理路径。原脚本SHA为`4164D395F9F44A23C1FEDA0DA225328ED445FB86C6E789A1FF0045A894D21565`；当前完整脚本共有71个断言，包含全部原状态、身份、资产、保存文件及MessagePack检查，AST逐项保持，元数据替换可逆。只适配已独立核对的构建/选择器元数据，不构造任何UI观察或材质/几何状态。历史说明中的64不是此完整脚本的当前计数。

单一实际生产进程保留60秒就绪、30分钟期限，以及中文暗/亮、英文亮/暗、日文暗/亮的原顺序。完整流程保持选择取消、坏PNG拒绝、真实PNG解码、草稿不提交、明确添加/应用、创建24000mm³实体、分配、撤销重做、保存关闭实际重开和两会话资产归零。阶段07是编辑后尚未应用的只读不变检查点；历史offscreen点击失败保留，不要求重现失败输入。37个必需阶段标记不得缺失或重复，实际输入和整图审阅仍须单独证明。

```powershell
pwsh -NoProfile -File tools/FinalCadAcceptance/run-direct-material-ui.ps1 `
  -RunId af-material-ui-001 -Mode Plan
# 实际Run另需该run的MaterialUI scope，所有前置真实资格及消费者空闲
python -B tools/FinalCadAcceptance/audit_direct_material_ui.py `
  --run-id af-material-ui-001 --save
```

UI入口在启动前要求同父候选双配置全量、原模型两场景真实终态、恢复24/主壳36原断言、准确材质host、两配置82/346审计及准确选择器输入。诚实模型失败保留，不妨碍独立UI诊断，也不因此成为F通过。启动的是实际生产DLL加原只读StartupHook；工具不点击、设置控件、创建模型或填入选择结果，开始键鼠操作前仍须提示用户。71条状态/文件检查通过也不自动等于实际CUA输入、当前整图、物理显示或A–F通过。

7项新增轻量检查覆盖完整断言保持、篡改拒绝、六主题/37阶段、同一真实观察的只读重用、越界观察路径在resolve前拒绝、重复/缺失阶段、错误进程及观察器失败。Plan、PS语法和缺失/错误scope拒绝通过；未启动窗口。每次审计使用新回执，不删除旧文件来重跑原审计器。
