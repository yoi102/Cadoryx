# SDK109.2 当前应用完整测试回归

本轮补齐 `Cadoryx.Tests` 的完整回归门禁，不代表 A–F、桌面、模型或完整互操作验收通过。
SDK109.2 的两配置主程序及55项目构建、各946项受影响测试已独立接收；
新入口重核原1771份编译输入、55锁、两配置各55程序集及精确14包，
将测试运行目录复制到新登记的 G 盘 build，不重复编译未变动的产品源码。

入口为 `tools/FullAppRegression/run.py`。`af-fullapp109-001` 已按 DirectPhysical/Pinned 登记；
运行目录在 `G:\proCache\Cadoryx\runs\af-fullapp109-001\build`，
源码、包引用、发现、日志、TRX和模块观察保留于
`G:\proCache\Cadoryx\persistent\af-fullapp109-001`，不访问旧 artifacts。
`preparation2.json` 保留执行前的中断状态记录修正；第一份准备记录和驱动源码完整保留。
6项工具测试通过，覆盖延期范围扩大、遗漏旧测试、重复计数和部分TRX拒绝。
首轮工具夹具的反斜杠期望错误已保留并修正，不是应用测试失败。

执行前必须取得当前SDK会话的明确资源返还，并固定新的本轮资源范围。
两配置均实际 `/ListTests`，要求先前7568个完整发现名称及重复数全部保留；
只按原 `step24-user-deferral.json` 的24个准确显示名称排除，不能按方法扩大过滤。
所有其余当前发现项必须执行、通过，并核对TRX结果、定义、入口及实际所属testhost的62个原生模块。
任何新失败完整保留并停止资格接收，不能扩大延期集或以新增测试抵消遗漏。

当前状态：原协调器会话62620自然退出1；Release发现7597项，保留原7568项名称/次数，
只排除原24项，实际7573项中7572通过、1失败、0跳过，耗时43分38秒。Debug未执行。
失败是`DrawingContractRequestGuideTests.AnOversizedCompleteContractIsOmittedAsAWholeRatherThanPublishedAsInvalidJson`：
超大契约及成对调用已整段省略，但其专用提示未包含原通用“latest complete tool feedback”标记。
原TRX、日志、own62、源码及失败完成回执全部保留，001不重跑或覆盖，也不扩大24延期。

最小修复只更新`AgentRequestContextBuilder`的一条提示，同时说明通用反馈和工程图契约均已省略，
要求重新读取契约；不修改原测试、预算、配对移除或重复提示抑制行为。
4份Python AST、原11项工具检查及1771输入的单文件差异检查通过，仍不是产品编译/运行通过。
新`af-context-full109-001`独立登记并使用`rebuild_context.py`：重建主程序和原55项目双配置，
主程序及原55项目Release/Debug均实际零警告/错误，双配置各55程序集metadata通过；
六类原上下文/契约用例每配置108/108通过，包含本次原失败用例，原测试源码保持。
协调器64261在完整测试启动前发现其他项目的原生消费者PID49128，守卫拒绝继续；
此时没有创建完整Release发现/执行目录，也没有完整TRX，不能把专项写成全量通过。
原预检拒绝独立保留。`resume_context.py`只等待实际消费者自然结束，在fresh0后复用本次构建，
运行新目录的完整7573×2及独立接收；不终止其他项目、不重复编译、不重启已开始的测试。
模型入口用`--parent-run-id af-context-full109-001`选择这份新完整父回归；失败父候选不能授权请求。
用户状态栏修改保持原样；不操作桌面、不加载模型、不发布或推送。
手动清理锁仍阻止生产清理；清理Plan的拒绝记录不表示已扫描或删除。
