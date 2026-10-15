# 当前状态

更新：2026-10-16。**A–F 尚未完成。** 仅原严格 STEP 的精确 24 项和 G（实机、安装及交付）按用户授权延期；其他失败和未验收项继续处理。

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
| [local91外部交换](../artifacts/f4-occurrence-external91-1/external-verification1.json) | Source→FreeCAD→Returned实际三阶段已观察 | 返回层级变化，PMI维度/公差/基准各1→0；完整几何、身份、样式、单位互操作均未证明 |

## 当前 SDK 资格与资源

[单位writer grant](../artifacts/d8-authored-unit-sdk-grant1/grant.json)仅允许在qualified91基线上隔离完成已有文档的`XdeMetadataContext.SetLengthUnit(double)`生成、资格与本地14包；不混其他整体迁移。

候选92预留 ABI1.124/bridge0.139.0。首轮测试参数重复导致构建失败已保留；Release实际runtime仍有两项原CY初画面未在10秒内稳定失败；SDK报告后续协调器也已自然失败结束，资格仍未通过。**尚无grant-bound显式返还**；根侧停止编译、原生、模型、窗口和性能，只做源码及轻量检查。没有接收92包，生产依赖仍91。

## 下一步与未验收项

1. SDK诊断原CY失败并完成全部Main/Cold、两配置、原生/API/ABI、公共消费者、样例及本地14包资格；明确返还全部资源。返还和资格成功分开核对。
2. 独立接收92后更新根依赖、31锁和运行清单。实际发现须保留原7358名称/次数及新增7项恢复用例，预期7365；当前尚未执行发现。用当前源码构造新候选，完成两配置完整回归后重跑原八轮模型，保留原预算。
3. D8解析From27项、显式单位夹具、F4双向材料比较和五项控制均只有源码；新C#未编译/运行。材料匹配不证明装配或面身份、单位、PMI等价，见 [F4](F4_MEASURED_EXCHANGE.md)。
4. D6完整36窗口矩阵仍只有历史2/36；当前From36、恢复24、主壳36等观察器虽已编译，实际窗口、IME、材质UI、当前性能及物理输入/显示仍待按确切载荷验收。开始桌面输入前提示用户。
5. [A–F跟踪](AF_IMPLEMENTATION_TRACKER.md)及[产品规划第4、5节](CAD_PRODUCT_GAPS.md#4-推荐怎么做下一步)保留全部原范围。历史已验子批A4/B17/C5/D5/E4/F5g不等于六大批完成。

## 提交与清理

近期本地提交：`3a9af83`（local91/FromUntil）、`7b993ad`（候选21完整资格）、`3f99d0c`（恢复源码）、`6a77685`（能力查询记录）、`bf503bf`（92门禁/F4材料比较源码）、`5c0d87b`（新发现清单核验）。这些提交未推送。

artifacts在2026-10-15清点约293.8GiB，数字是当时快照。[旧缓存清单](../artifacts/cleanup-20261015-1/plan.json)预计净释放7.83GiB并保留105份唯一原包；批量和单一旧obj目录删除均被自动审批以`blocked by policy`拒绝，本轮连仅21个.pyc的目录也被同样拒绝，实际删除0。固定工具已完成：对旧候选1实际Plan/Verify通过62个目录/3844个DLL/6.29GiB重复输出，保留最新四候选，未调用Apply；计划量不等于释放量。用户允许按文件夹清理及固定工具，审批拒绝不得绕过。当前验收产物、本地包、源代码、模型、失败/TRX/截图证据需保留。

过程状态从总览移除，原文保存在Git提交`5c0d87b577871b46f7f22b58a28c7c4eab11a6d7`中，可用`git show 5c0d87b577871b46f7f22b58a28c7c4eab11a6d7:docs/STATUS.md`查看；没有删除原始证据。更早已推送历史见[历史索引](history/README.md)。
