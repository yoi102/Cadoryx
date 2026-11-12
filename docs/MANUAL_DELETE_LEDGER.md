# 手动删除记录

更新：2026-11-12T05:59:54.225701+00:00。本次未删除文件。

## 先看范围

已读取 190 条任务登记：50 个旧 build 进入待删复核队列，1 个因回放依据不足暂缓，139 个按保留规则保护。
本次只读取登记、完成回执和直接回放输入哈希。缓存目录内容、占用大小、目录存在性和当前消费者仍待逐目录核对，大小记为未测量。
手动删除前需确认目录内容均可恢复、没有消费者和唯一数据。当前SWIG迁移任务仍为Active/Pinned，保留其全部输入和证据。
删除范围只到每行末尾的 `build` 整目录，不扩大到父目录。删除后重放需要重新恢复/编译；缺失目录不计为本次释放空间。

## 当前明确保留

- `G:\proCache\Cadoryx\runs\swig-migration-001` 与 `G:\proCache\Cadoryx\persistent\swig-migration-001` 保存当前SWIG迁移登记、源码、原实现依据和preimage。整体迁移仍在进行，集中编译和测试待全部源码切换后执行。
- `G:\proCache\Cadoryx\runs\af-context-full109-001` 保存迁移前契约提示修复的双配置构建及回归记录，继续保留。
- `G:\proCache\Cadoryx\runs\af-fullapp109-001`：原7572通过/1失败候选；失败来源和回放依赖尚在保留。
- `G:\proCache\Cadoryx\runs\af-native-construction109-001`：当前109.2已验收编译基线，仍用于程序集核对和后续消费者。
- `G:\proCache\Cadoryx\persistent`、`G:\proCache\Cadoryx\inputs`、仓库 `.local`：源码、包、模型、工具链、回放输入和失败/测试证据，不能按缓存一并删除。
- OcctSharp 的目录范围由其[手动删除清单](../../OcctSharp/docs/CACHE_DELETION_HANDOFF.md)记录。本次没有重新核对该仓库的目录存在性和大小。
- 原仓库 `artifacts` 的手动清理锁保持，本记录没有访问或检查该入口。

## 旧 build 待删复核队列

下列目录已超过登记保留窗口，且完成回执及直接回放输入哈希通过；仍须完成上面的目录内容和消费者复核。

| 目录完整路径 | 类别 | 完成记录/回放输入 |
| --- | --- | --- |
| `G:\proCache\Cadoryx\runs\af-current-004\build` | af | 105 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-feedback-001\build` | af | 90 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-feedback-003\build` | af | 99 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-feedback-004\build` | af | 103 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-liveclip97-debug-retry-001\build` | af | 5 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-messagepack-001\build` | af | 20 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-messagepack-002\build` | af | 40 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-overlay-managed97-001\build` | af | 4 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-overlay-resource-source-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-pcb4-preliminary-reception-001\build` | af-sdk-reception | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-preview-context97-001\build` | af | 4 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-preview-failure-source-001\build` | af | 1 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-preview-failure-source-002\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-primitive-consumer-inventory-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-provider-001\build` | af-provider | 4 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-provider-007\build` | af | 4 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-components-normalized-reception-001\build` | af-sdk-reception | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-components-stock-reception-001\build` | af-sdk-reception | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-execution5-reception-001\build` | af-sdk-reception | 61 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-pcb-freezer-tool-001\build` | sdk-pcb-source-review | 9 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-pcb-generation-001\build` | sdk-pcb-execution-review | 12 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-pcb-generator-002\build` | sdk-pcb-execution-review | 15 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-pcb-generator-first-001\build` | sdk-pcb-execution-review | 9 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-pcb-repair-source-001\build` | sdk-pcb-source-review | 11 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive-plan-review-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive-runner-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive-runners-review-002\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive-source-reception-001\build` | af | 4 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-deprecated-failure-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-fourth-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-generate-failure-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-headless-failure-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-path-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-printer-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-retry-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-runtime-failure-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-second-failure-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-third-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-toolchain-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-trace-compile-failure-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-trace-entry-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-trace-review-001\build` | af | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-trace2-review-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-trace2-runtime-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-volume-runtime-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-sdk-primitive98-volume-source-001\build` | af | 3 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-ui-feedback-001\build` | af-ui-feedback | 2 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-ui-feedback-002\build` | af-ui-feedback | 14 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-ui-feedback-003\build` | af-ui-feedback | 14 个输入；Completed |
| `G:\proCache\Cadoryx\runs\af-ui-feedback-004\build` | af-ui-feedback | 4 个输入；Completed |

## 暂缓：回放依据需要修复

| 目录完整路径 | 原因 |
| --- | --- |
| `G:\proCache\Cadoryx\runs\af-direct-001\build` | 保留回放输入缺失或哈希改变 |

## 其余保护目录

完整逐条保护原因在 [JSON清单](../capability-evidence/diagnostics/artifact-retention/manual-delete-ledger.json) 的 `protected` 中，包括全部Active/Pinned、每类最新四个和最近通过候选。登记Active并不等于已经核实实际进程还在运行，不能自行当作废弃目录。

便于复制路径的纯文本：[MANUAL_DELETE_CANDIDATES.txt](MANUAL_DELETE_CANDIDATES.txt)。它和本表是同一份待复核队列，未授权自动删除。

更新方式：`python -B tools/ArtifactRetention/Write-ManualDeleteLedger.py`。此入口只读取登记和已有本地回执，不调用Plan/Verify/Apply，不解除手动锁，也没有删除功能。
