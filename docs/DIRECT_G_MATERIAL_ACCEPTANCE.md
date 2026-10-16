# G 盘材质验收入口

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

轻量检查为原投影5项和结果审计7项，覆盖原有序82/346、失败/资产泄漏、缺失/重复、缩略图、越界路径及错误加载来源。它们是工具边界检查，不能计入产品82或A–F通过。形成检查点后仍调用固定保留工具Plan，KeepNewest至少4；手动锁期间扫描前拒绝，未执行Apply。以后旧build清理后，重放需要重新恢复/编译；源码、包、模型与证据不得随build删除。
