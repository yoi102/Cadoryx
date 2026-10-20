# 原生拓扑构造器适配

当前 SDK102.3 的本地受影响验证已经通过，本应用独立接收14包、13托管和62原生
载荷并精确采用102.3。第一轮55项目恢复、Release 编译通过，但后续源码复核发现
面构造标志被错误改成 `true`，因此主动停止本会话测试并封存取消记录。
部分 TRX 为300通过、0失败；进程被主动停止、vstest 退出1，不能计为完整验收。
第二轮独立范围 `native-topology102-002` 已改为 `false`，重建/回归正在执行。
Debug 和最终元数据验收仍待执行。

产品的28处调用（12个文件）改为显式生成的
`BRepBuilderAPIMakeEdge`、`BRepBuilderAPIMakeWire`、
`BRepBuilderAPIMakePolygon`、`BRepBuilderAPIMakeFace` 操作。
构造、逐项 Add、Close、结果读取和释放分别写出。圆使用显式轴和圆值；
面构造显式传入 `false`，保留旧 `FaceBuilder` 的实际默认值。
不能从旧 `CreatePlanarFace` 的名字推断它只接受平面；旧代码实际没有打开 OnlyPlane。
应用选择保留在应用，不增加 SDK 业务工厂。

测试和诊断的68处调用（14个文件）只更换 receiver，参数和断言不变。
内部 `NativeTopologyFixtures` 仅链接到测试/工具，不进入产品程序集。
旧固定候选、drafts 和 revision 输入保留其历史版本。

源码证据位于独立物理 G 目录：
`G:/proCache/Cadoryx/persistent/topology-builders-source1`。
`source-review1.json` 的产品 before 哈希来自原 d4bfc50 的 Git HEAD blob；
不是旧工作树原始字节快照。after 哈希对应改写后的工作树字节。
修正后的源码证据在同级 `topology-builders-source2`，保留原 receiver/断言记录，
另外记录10处显式参数修正及第一轮取消来源。

编译元数据读取器已扩展 `-IncludeTopologyFactories`，检查全部12个退休目标、
直接 OCCT import 和测试夹具泄漏。对旧99.5 Release55个程序集的负例检查
正确发现22个旧拓扑引用；原六基本体模式通过。该结果验证读取器能发现问题，
不能当作新应用的零引用证据。新接收/测试保护工具的11项源码夹具测试通过，
没有加载 SDK 或原生模块。

交付顺序：

1. SDK102.3 双侧验证、14包与干净消费者通过，明确归还资源。
2. `tools/NativeTopologyMigration/qualify_app.py receive` 使用明确的 identity 和
   resource-return SHA 独立核对14包、13托管/62原生载荷和精确依赖，复制到应用独立 feed。
3. `prepare` 冻结工具/源码证据、建立无桌面应用范围，然后更新精确版本/feed。
   用 ArtifactRetention 的 `Start -DirectPhysical -Pinned` 登记独立 G build。
4. 共享 `tools/NativePrimitiveMigration/run.py validation1` 使用经 SHA 核对的
   `CADORYX_PRIMITIVE_REQUAL_CONFIG` 运行55项目 Release/Debug 编译。
   原708项必须逐名、逐数量保留；新受影响类必须额外执行，禁止用总数抵消遗漏。
   第二轮先单独运行圆柱边界的原生标志语义回归，再进入完整受影响范围。
   实际加载的62个原生模块须匹配接收包。
5. `finalize` 对每配置55个最终程序集检查零12旧引用和零产品夹具泄漏，
   保留原始结果、来源和明确资源归还，完成登记后尝试清理计划。

用户状态栏 XAML 保持原始工作树字节且排除提交。
手动清理锁仍有效；旧 artifacts 不访问，生产清理 Apply 不执行。
全应用、A–F、WPF 诊断运行、桌面、大模型、推送和发布均独立计数，当前 NOT RUN。
