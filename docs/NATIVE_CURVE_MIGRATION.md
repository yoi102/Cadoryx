# 原生曲线104应用适配

本次受影响验收使用独立接收的 `8.0.1-preview.104.native-curves.5`，
ABI `1.132`、bridge `0.152.0`，14个本地包、13个托管模块、62个原生DLL逐项核对。
物理根为 `G:/proCache/Cadoryx/persistent/native-curves104-001`。

`OcctCapabilityProbe` 原三点圆弧组合调用拆为显式 GC maker、Value、
AsGeomCurve、MakeEdge、Edge；原坐标及后续工作流、体积断言和容差保持原样。
新增3个公开包消费者案例覆盖三点圆弧、负下界Bezier的共享修改、显式插值Perform及结果寿命。
没有新增产品便利工厂或应用原生导入。

## 当前验证

- Release/Debug主程序及55项目均编译通过，0警告/错误。
- 两配置原有圆柱曲面false/true标志回归各1项通过。
- Release原883项加新增3项，886/886通过，0失败/跳过。
- Debug原执行被2026-10-21机器重启打断，未取得TRX或退出码，不能计为通过。
- 2026-10-22确认其他编译结束后，恢复工具重新核对全部冻结输入、110主程序集、
  精确包/负载、已完成命令日志及Release结果，只重新运行原完整Debug886筛选条件。
  新证据写入 `validation1/debug-recovery1`，实际886/886通过、0失败/跳过，
  新进程实际加载的62个DLL与接收包一致。原中断日志不覆盖、不改成通过。
- 最终两配置各55程序集元数据审计通过：零15工厂引用、零直接原生导入、零产品fixture泄漏。
- 55个锁文件与冻结构建完全一致，保留登记已Complete/Passed，显式fresh heavy0归还资源。
  qualification SHA-256为 `0089C92DBFAA484910EC7FB2BB6559CBA9614CC60EF2848E4DC040EA67DC2EB7`。

恢复入口为 `tools/NativeCurveMigration/resume_debug.py`。
`finish_recovery.py` 已完成55程序集元数据审计、资源归还和保留登记，
未重跑已通过的Release或重新编译。SDK已接收此检查点并进入独立105退役验证。

完整应用/A–F、桌面、真实模型及公开发布均 **NOT RUN**。
用户原有MainStatusBarView.xaml修改保持原样，不纳入提交。
清理Plan已实际执行并被手动锁阻止在扫描前；旧artifact入口不访问，
清理Verify/Apply **NOT RUN**，删除0。
