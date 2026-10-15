# 当前状态

更新：2026-10-16。**A–F 尚未完成。** 仅原严格 STEP 的精确 24 项和 G（实机、安装及交付）按用户授权延期；其他失败和未验收项继续处理。

本轮实际进展：[F4材料检查](../capability-evidence/diagnostics/f4-material91/verification.json)两配置各5控制通过，三段真实往返各5实例材料匹配，actual62/13准确；原PMI/单位/层级限制保持。[解析From生命周期](../capability-evidence/diagnostics/af-final87/candidate21-analytic-lifecycle-verification.json)两配置各0/27通过、27失败，均在现有只支持Bézier/BSpline的原始系数检查处拒绝，文档/资产/代次保持。原首轮缺少System.IO导入的编译失败保留，第二轮仅补显式导入、两配置零警告/错误；未改公差或把拒绝计为通过。解析支持继续实现，未纳入STEP24延期。

SDK已按[原grant显式返还](../artifacts/d8-authored-unit-sdk-grant1/return.json)，根已复核零作业并恢复qualified91验证；当前两配置根发现完成后，另给SDK约5分钟旧缓存清理审计间隙，根新编译/原生受cleanup grant的显式返还门禁保护。92资格仍失败、没有接收新包。

## 当前代码与依赖

开发根消费精确本地 NuGet **OcctSharp 8.0.1-preview.91**，ABI 1.123、bridge 0.138.0；以 [Directory.Build.props](../Directory.Build.props)、各项目锁文件和 [runtime-baseline](../Cadoryx.wpf/runtime-baseline.json) 为准。Cadoryx 不需要 vcpkg，也没有直接引用 SDK 项目。新增 SDK 封装走生成器维护输入，继续由既有 OcctSharp 会话完成；当前不公开发布包。

新源码包含有能力确认的 LM Studio 推理截断恢复，以及后续验收工具准备。**新源码的完整回归和原实际模型流程尚未重跑**，下列候选21结果只证明其冻结来源。

## 已有证据与适用范围

| 对象 | 实际结果 | 限制 |
|---|---|---|
| [候选21完整回归](../capability-evidence/diagnostics/af-final87/candidate21-full-verification.json) | Release、Debug 各7334/7334，零失败/跳过；原7358发现减精确24，actual62匹配 | 冻结1596来源/54项目；不代验新增恢复源码。原Debug1中断原因未知，现场保留，实际通过的是Debug2 |
| [候选21相关专项](../capability-evidence/diagnostics/af-final87/candidate21-focused-verification.json) | 两配置各325/325 | 与完整回归有重叠，不相加 |
| [曲线FromUntil生命周期](../capability-evidence/diagnostics/af-final87/candidate21-curved-lifecycle-verification.json) | 两配置各18/18；3操作×Bézier/BSpline×盘/环/岛，实际生产DLL及62原生已核对 | 证明这些受限Near场景的命令、重放、撤销重做、保存重开和清理；不能推广到任意解析/Far/加权/周期面。独立探针构建有MSB3277警告，应用54项目构建为零警告 |
| [候选21实际模型](../capability-evidence/diagnostics/af-final87/candidate21-provider-verification.json) | 工程图2/8、工作区5/8，均失败；资产关闭后0 | 原8192上下文、1024输出、16工具轮、每轮4分钟保持；原始HTTP、截断及工具拒绝保留 |
| [新增推理恢复专项](../capability-evidence/diagnostics/f5-reasoning-recovery/verification.json) | 两配置各47项通过，原40项名称/次数保持；只占原一次恢复额度 | 原失败请求仅增加reasoning_effort=none后实际40 token给出合法contract，但没有执行工具；不等于八轮流程通过 |
| [local91外部交换](../artifacts/f4-occurrence-external91-1/external-verification1.json) | Source→FreeCAD→Returned实际三阶段已观察 | 两配置三段各5实例的原生坐标材料多重集已匹配；返回层级变化、PMI维度/公差/基准各1→0，身份、样式、物理单位与完整互操作仍未证明 |

## 当前 SDK 资格与资源

[单位writer grant](../artifacts/d8-authored-unit-sdk-grant1/grant.json)仅允许在qualified91基线上隔离完成已有文档的`XdeMetadataContext.SetLengthUnit(double)`生成、资格与本地14包；不混其他整体迁移。

候选92预留 ABI1.124/bridge0.139.0。首轮测试参数重复导致构建失败已保留；Release实际runtime仍有两项原CY初画面未在10秒内稳定失败；SDK报告后续协调器也已自然失败结束，资格仍未通过。已收到并核验grant-bound显式返还，全部reserved=false且零相关作业；根恢复qualified91验证，SDK下轮重作业需重新协调。没有接收92包，生产依赖仍91。

## 下一步与未验收项

1. SDK诊断原CY失败并完成全部Main/Cold、两配置、原生/API/ABI、公共消费者、样例及本地14包资格；明确返还全部资源。返还和资格成功分开核对。
2. 先继续用qualified91验证当前源码，不等待92资格。根两配置构建零警告/错误，实际发现7365，原7358名称/次数及新增精确7项保持；第22候选已冻结1606来源/54项目，候选构建和完整回归尚未运行。完成后重跑原八轮模型，保留原预算；92通过并独立接收后再更新根依赖、31锁与运行清单。
3. D8解析From27两配置全部失败，需要扩展解析面完整分支/材料证明；不能删除系数守卫后直接声称支持。显式单位夹具仍等待合格writer包。F4材料比较及五控制已两配置通过，但不证明装配/面身份、单位、PMI等价，见[F4](F4_MEASURED_EXCHANGE.md)。
4. D6完整36窗口矩阵仍只有历史2/36；当前From36、恢复24、主壳36等观察器虽已编译，实际窗口、IME、材质UI、当前性能及物理输入/显示仍待按确切载荷验收。开始桌面输入前提示用户。
5. [A–F跟踪](AF_IMPLEMENTATION_TRACKER.md)及[产品规划第4、5节](CAD_PRODUCT_GAPS.md#4-推荐怎么做下一步)保留全部原范围。历史已验子批A4/B17/C5/D5/E4/F5g不等于六大批完成。

## 提交与清理

用户随后明确执行固定工具，新受限native输出范围Apply已成功：[旧候选1、2实际删除核对](../capability-evidence/diagnostics/artifact-retention/native-batches1-2.json)共124目录/7688文件/12.58GiB逻辑长度，保留包hash不变。后续批次仍在运行；此前被拒的obj/.pyc没有重试。当前全盘约307.1GiB，bin约245.6GiB为清理前快照。以下“实际删除0”是先前拒绝阶段，不能代表本轮新范围执行结果。

2026-10-16 本次SDK侧旧缓存清理已[独立核对](../capability-evidence/diagnostics/artifact-retention/sdk-cleanup-observation.json)：4554份文件实际不存在，释放1300192841bytes（约1.21GiB），完整结果与计划SHA一致，121份引用回执不变。该清理发生在OcctSharp仓库，未触碰Cadoryx此前被拒绝的目标；Cadoryx本仓库实际删除仍为0。两仓库各有固定清理工具；当前任务恢复前继续等待清理间隙明确返还。

近期本地提交：`3a9af83`（local91/FromUntil）、`7b993ad`（候选21完整资格）、`3f99d0c`（恢复源码）、`6a77685`（能力查询记录）、`bf503bf`（92门禁/F4材料比较源码）、`5c0d87b`（新发现清单核验）。这些提交未推送。

artifacts在2026-10-15清点约293.8GiB，数字是当时快照。[旧缓存清单](../artifacts/cleanup-20261015-1/plan.json)预计净释放7.83GiB并保留105份唯一原包；批量和单一旧obj目录删除均被自动审批以`blocked by policy`拒绝，本轮连仅21个.pyc的目录也被同样拒绝，实际删除0。固定工具已完成：对旧候选1实际Plan/Verify通过62个目录/3844个DLL/6.29GiB重复输出，保留最新四候选，未调用Apply；计划量不等于释放量。用户允许按文件夹清理及固定工具，审批拒绝不得绕过。当前验收产物、本地包、源代码、模型、失败/TRX/截图证据需保留。

过程状态从总览移除，原文保存在Git提交`5c0d87b577871b46f7f22b58a28c7c4eab11a6d7`中，可用`git show 5c0d87b577871b46f7f22b58a28c7c4eab11a6d7:docs/STATUS.md`查看；没有删除原始证据。更早已推送历史见[历史索引](history/README.md)。
