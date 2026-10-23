# Compound、Loft、Pipe、Sewing 原生调用迁移

2026-10-24：本轮已完成 SDK108.1 对应的受影响应用验收和独立接收。
两配置主程序和55项目构建均0警告/错误，原曲面标志smoke各1项通过。
Release/Debug各946/946全部通过、0失败/跳过，两配置case-preservation均核实原890+48原产品案例+8新增。
两个原测试均自然exit0、TRX和模块记录保留；55锁文件已在两配置通过后同步并重新核对哈希，
1771个现存非文档根源码输入与实际编译快照一致。最终两配置各55程序集均无19个旧工厂
引用、直接原生导入或产品fixture泄漏。原delivery自然完成，独立接收FABA885B重新核对
源码、锁、原案例、包字节、实际载入模块和全部终态；qualification E9DA64A4、归还302A600A，
freshheavy0正式归还。Complete/Passed已执行；清理Plan实际在扫描前被手动锁阻挡，
Verify/Apply NOT RUN、删除0，旧入口未访问。源码、feed、证据和受引用编译输出仍需保留。
公开 SDK 仍为 Preview.85，最近已接受的受影响应用检查点现为108.1；这不代表全应用/A–F通过。

产品代码18处 Compound 调用、12个文件现在直接执行生成器提供的
`TopoDSCompound.Create`、`TopoDSBuilder.MakeCompound/Add`、显式别名和 `ToShape`。
保留原输入求值顺序、空集合策略、单输入 Clone 分支和结果释放；临时原生对象取得
独立结果后释放，异常路径仍由 using 清理。没有新增产品便利函数或原生导入。
迁移工具逐处记录原表达式和展开结果，并逆向重建原文，核对其他代码未变。

测试/诊断23处、14文件只更换接收方，保留原参数和断言。正向几何准备放在内部
`NativeConstructionFixtures`，仅随原测试/诊断项目编译，禁止进入产品程序集。
原生方法的默认业务参数、执行顺序和结果检查在这些消费者中显式编排，不回填到 SDK。
一处反射诊断改为检查原生 Compound 的显式值快照返回类型。
历史固定版本的候选、draft 和 revision 源码不在本轮55项目范围内，不改写历史记录。

本轮受影响验收保留106.4的全部890项案例名称和重复数；另补入受影响但此前未选入的
`FiniteSurfaceFromProductTests` 全48项，并增加8项原生状态/结果寿命/共享释放测试，
目标为 Release/Debug各946项。所有48项原 InlineData、生命周期和几何断言保持不变。
它们的模型/记录写入持久证据目录；编译输出只写入登记的 build。
编译后55程序集检查扩展到19个目标 ShapeFactory 成员，并检查直接原生导入及 fixture 泄漏。
两配置继续运行原曲面标志 smoke，使用精确的13个托管和62个 Release-native 包内容；
这不替代 SDK Debug-native、全应用/A–F、桌面或真实模型性能验证。

证据位置：

| 内容 | 位置或 SHA256前缀 |
| --- | --- |
| 精确14包接收 | `G:\proCache\Cadoryx\persistent\native-construction108-001\reception.json` / FDA7802B |
| 产品/fixture逐处源码记录 | `G:\proCache\Cadoryx\persistent\construction108-source1\audit.json` / 08BA35A5 |
| 新应用专属范围 | `native-construction108-001/resource-scope.json` / 895B6524 |
| 验收配置 | `native-construction108-001/config.json` / 6ED8EB55 |
| 工具14项测试、Python语法检查 | `native-construction108-001/tooling-checkpoint1/audit.json` / 5EE32E97 |
| Release946实际TRX | `validation1/Release/affected.trx` / 69A47934 |
| Debug946实际TRX | `validation1/Debug/affected.trx` / 90A79D76 |
| 两配置构建/运行终态，非最终接收 | `validation1/terminal.json` / F17F2BDF |
| 实际恢复并同步的55锁文件清单 | `validation1/restored-locks.json` / D548706F |
| 最终Release/Debug各55程序集元数据 | `validation1/metadata-Release.json` / 8A6763E8；`metadata-Debug.json` / 6D76DAE2 |
| 正式qualification/资源归还 | `.local/evidence/af-native-construction108-001/qualification.json` / E9DA64A4；`resource-return.json` / 302A600A |
| 独立接收 | `independent-reception1.json` / FABA885B |
| 完整串行交付终态 | `delivery1/terminal.json` / E403874B |

最初 prepare 因其他项目的实际 CMake/Ninja/CL作业拒绝准入，尚未创建范围、切换依赖。
拒绝记录保留；随后 admission1 等待空闲，实际 prepare通过并创建新范围。
`af-native-construction108-001` 已按 DirectPhysical/Pinned登记。旧 artifacts 入口不访问，
源码、feed、失败和TRX留在 build 外；用户状态栏 XAML 的41F81F57哈希保留且不提交。
实际完成后仍须登记 Complete、执行清理 Plan并如实记录手动锁的阻止结果。
