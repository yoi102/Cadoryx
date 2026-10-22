# Interpolate106 原生结果语义应用验收

2026-10-23：对应 SDK106.4 的受影响应用检查点完成。SDK 生成器取消了两条
Interpolate::Curve 的额外 IsDone 参数错误检查，直接保留原 C++ 的
StdFail_NotDone/OcctFailure。应用不增加补偿性组合封装。

精确依赖为 `8.0.1-preview.106.native-interpolate.4`，ABI1.132/bridge0.153.0。
14 包、13 托管模块、62 原生 DLL 独立接收；原有产品调用保持显式原生步骤。
新增四项 2D/3D、周期/非周期案例，核对未 Perform 的原失败、无隐式执行、
执行后的端点以及结果独立生命周期。原 886 项名字和重复次数完整保留。

- Release/Debug：主程序及 55 项目构建均 0 警告/错误；各 890 项通过，0 失败/跳过。
- 两配置各一项曲面标志 smoke 通过；各 55 程序集 metadata 中无 15 个已退役工厂引用、
  直接 OCCT 导入或产品 fixture 泄漏。55 锁文件与实际冻结构建输入一致。
- qualification `5443F5D6`；独立接收 `617F3DD5` 重核原始日志、TRX、
  源码、110 主程序集、两套 13/62 DLL、锁文件和资源归还。新范围开始前要求 fresh0。
- 持久证据：`G:\proCache\Cadoryx\persistent\native-interpolate106-001`；
  入口 `tools/NativeInterpolateMigration/receive_app.py` 可复核，不启动原生测试。
- retention Complete/Passed 已实际运行；清理 Plan 被手动锁阻止在扫描前。
  Verify/Apply NOT RUN，删除 0，旧 artifacts 未访问。

用户 MainStatusBarView.xaml 原 SHA `41F81F57` 保留且不提交。
全应用/A–F、桌面/模型、公开发布及推送 NOT RUN。本次不是整个 SDK 薄包装迁移完成。
