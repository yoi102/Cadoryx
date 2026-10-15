# 当前状态

更新：2026-10-16。**A–F 尚未完成。** 仅原严格 STEP 的精确 24 项和 G（实机、安装及交付）按用户授权延期；其他失败和未验收项继续处理。

本轮实际进展：[F4材料检查](../capability-evidence/diagnostics/f4-material91/verification.json)两配置各5控制通过，三段真实往返各5实例材料匹配，actual62/13准确；原PMI/单位/层级限制保持。[解析From生命周期](../capability-evidence/diagnostics/af-final87/candidate21-analytic-lifecycle-verification.json)两配置各0/27通过、27失败，均在现有只支持Bézier/BSpline的原始系数检查处拒绝，文档/资产/代次保持。原首轮缺少System.IO导入的编译失败保留，第二轮仅补显式导入、两配置零警告/错误；未改公差或把拒绝计为通过。解析支持继续实现，未纳入STEP24延期。

**用户确认仍在手动删除全部旧artifacts，同时明确允许先继续任务；A–F源码实现已恢复，构建/原生/窗口/模型/性能作业继续停止。** 手动清理锁在artifacts外保留，不读写旧产物，不初始化真实G目录/联接。新增[解析方向图证明、原始Form坐标转换和SDK消费草稿](D8_ANALYTIC_FROM_IMPLEMENTATION.md)及正反例测试源码，尚未编译或运行，生产解析路径尚未接入。后续配置为 `G:\proCache\Cadoryx`，本轮已能识别G盘；见[存储与恢复说明](ARTIFACT_STORAGE.md)。SDK92资格仍失败，没有接收新包。

## 当前代码与依赖

开发根消费精确本地 NuGet **OcctSharp 8.0.1-preview.91**，ABI 1.123、bridge 0.138.0；以 [Directory.Build.props](../Directory.Build.props)、各项目锁文件和 [runtime-baseline](../Cadoryx.wpf/runtime-baseline.json) 为准。Cadoryx 不需要 vcpkg，也没有直接引用 SDK 项目。新增 SDK 封装走生成器维护输入，继续由既有 OcctSharp 会话完成；当前不公开发布包。

新源码包含有能力确认的 LM Studio 推理截断恢复，以及后续验收工具准备。**新源码的完整回归和原实际模型流程尚未重跑**，下列候选21结果只证明其冻结来源。

解析From源码继续补了全域区间细分的正间距证明、取消/预算保护，以及圆/椭圆完整参数谐波系数投影和独立非退化检查；当前36个新数学测试声明未编译、未实际发现或执行。[本轮5文件纯语法检查](../capability-evidence/diagnostics/af-final87/analytic-domain-boundary-source-checkpoint.json)通过，生产解析材料路径及Circle/Ellipse原生投影仍未接入；旧实际27项失败保持。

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

1. 用户结束手动删除后，先按[恢复顺序](ARTIFACT_STORAGE.md)检查G盘、精确local91包、10.0.401工具链和协调记录，初始化并验证联接，不能跳过丢失门禁或静默切公共包。再恢复A–F。SDK诊断原CY失败并完成全部Main/Cold、两配置、原生/API/ABI、公共消费者、样例及本地14包资格；明确返还全部资源。返还和资格成功分开核对。
2. 先继续用qualified91验证当前源码，不等待92资格。根两配置构建零警告/错误，实际发现7365，原7358名称/次数及新增精确7项保持；第22候选准备1606来源/54项目，之前已完成两配置54项目构建（零警告/错误）及实际发现；freeze/专项/完整回归尚未完成，产物可能已被手动删除。完成后重跑原八轮模型，保留原预算；92通过并独立接收后再更新根依赖、31锁与运行清单。
3. D8解析From27两配置全部失败，需要扩展解析面完整分支/材料证明；不能删除系数守卫后直接声称支持。显式单位夹具仍等待合格writer包。F4材料比较及五控制已两配置通过，但不证明装配/面身份、单位、PMI等价，见[F4](F4_MEASURED_EXCHANGE.md)。
4. D6完整36窗口矩阵仍只有历史2/36；当前From36、恢复24、主壳36等观察器虽已编译，实际窗口、IME、材质UI、当前性能及物理输入/显示仍待按确切载荷验收。开始桌面输入前提示用户。
5. [A–F跟踪](AF_IMPLEMENTATION_TRACKER.md)及[产品规划第4、5节](CAD_PRODUCT_GAPS.md#4-推荐怎么做下一步)保留全部原范围。历史已验子批A4/B17/C5/D5/E4/F5g不等于六大批完成。

## 提交与清理

旧批量清理已按用户要求停止。手动删除量未知；不再依据目录消失推算工具删除量。历史独立核对的根批次1–2为124目录/7688文件/12.58GiB逻辑长度，SDK先前为4554文件/约1.21GiB；后续额外根批次未独立汇总，SDK扩大清理阶段未执行Apply。307.147GiB只是清理前快照。此前旧obj/.pyc拒绝记录不被新工具绕过，后来受限native范围成功也不覆盖旧拒绝。

新配置、初始化及按登记build整目录清理工具见[README](../tools/ArtifactRetention/README.md)。未来每个检查点执行Plan/核对/Verify/显式Apply，至少保留每类最新四个、活动/固定及最近通过候选，持久包和证据排除。**新工具的生产初始化和删除尚未执行**；当前只测Temp小夹具，旧二进制清理后重放需恢复/编译。NuGet.Config仍为原local91路径，未声称已恢复包或迁移feed。

后续修复了验收Python的G盘联接路径处理，并给候选准备/冻结、恢复发现、local91接收四入口加存储/手动锁守卫。[10项隔离检查](../capability-evidence/diagnostics/artifact-retention/python-junction-verification.json)通过，未执行CAD构建、接收新包或验收当前载荷。

最近已提交检查点包括 `e9c4b0a`（恢复发现/SDK门禁）、`368afc1`（SDK旧清理核对）、`2c38c53`（307GiB清点）、`46c6c7e`（根native批次1–2实际核对）。清理工具/文档形成下一个独立检查点；本轮未推送。

清理前详细状态保存在Git提交 `46c6c7e:docs/STATUS.md`；更早历史见[历史索引](history/README.md)。受跟踪结论保留，原始载荷若被手动删除，需要重新恢复，不能将历史结果冒充当前可重放性。
