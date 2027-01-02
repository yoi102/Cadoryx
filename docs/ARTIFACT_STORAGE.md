# 产物位置、清理与手动删除后的恢复

更新：2026-10-16。用户要求以后生成的 artifacts 放在 G:\proCache，并在每次新候选检查点调用固定清理工具。**A–F 仍是总目标，尚未完成；本次存储工作不代表功能验收完成。**

## 位置与职责

`artifact-storage.json` 指定物理根 **G:\proCache\Cadoryx**，仓库 artifacts 通过目录联接指向它，旧脚本路径保持可用。不要在 G 不可用时创建 C 盘替代目录。不同 checkout 也不能共用同一物理缓存，标记验证仓库绝对路径。

新编译输出统一登记为 `runs/<id>/build`，只放可重建的 bin/obj/临时发布输出。永久需要的源码、模型、本地 NuGet 包和验收证据分开保留，不进入可删 build；清理记录、回执和证据在被 Git 忽略的 `.local` 中，受跟踪文档另存结论。需要备份的文件不能把“被忽略”当作“已备份”。具体命令和目录表见 [固定工具说明](../tools/ArtifactRetention/README.md)。

## 当前手动清理状态

> **2026-11-20 手动删除已结束。** 用户把剩余部分交给代理：旧 `artifacts` 仅剩 `sdk-cleanup-binary-idle-slot2/return.json`，已连目录一起删除，
> 手动清理锁已移除。同时删除了 G 盘 `runs/p60-port-001/build`（任务先登记为 Completed/Failed）、未登记的 `runs/swig801-win-001`，
> 以及 persistent 下 p60 包/缓存和旧单包缓存（swig801/-r2/-r3、occt-csharp-wrapper），G 盘可用空间 239G→246G。
> 记录见 `.local/artifact-retention/manual-cleanup-completed-20261120.json`。
> **2026-11-22 用户确认的删除**（记录 `.local/artifact-retention/manual-cleanup-20261122.json`）：G 盘 `occt-csharp-wrapper`（旧单包
> preview.2 的编译输出，6.1G）、`inputs`（139 个 10 月旧任务的源码快照，1.4G，这些任务已无法按原样重放）、persistent 下的
> `occt-wrapper-p63` 和 `nuget-packages-p63`、`runs/p63-port-001/build`（改用 p68；p63 的 9 个包仍在全局 NuGet 缓存中，本 checkout
> 强制还原 0 错误），以及仓库内各项目的 `bin/Release`、`obj/Release`（1.5G）。登记的清理工具需要 PowerShell 7.4，本机未安装，
> 按其规则此时没有目标，这些都是用户逐项确认后直接删除的。G 盘可用空间 109G→118G。旧 local91 前提已随依赖迁到 p63 而失效。
> **2026-11-23 改用 p75 后按用户要求删除旧版本**（记录 `.local/artifact-retention/manual-cleanup-20261123.json`）：persistent 下的
> `occt-wrapper-p68`、`occt-wrapper-p70`，以及全局 NuGet 缓存中 6 个 `occt.wrapper.*` 包的 8.0.1-preview.2/.3/.4（约 950M，本机只有
> Cadoryx 还原过它们）。删除后强制还原 0 错误、Debug 构建 0 错误。`fa2bec7` 之前的提交无法再从本机的 Cadoryx feed 还原，需从 wrapper
> 的归档（p70 在 `feeds\8.0.1-preview.4-p70`，p68 在 `evidence-archive-20261122\w66`）取包或重新编译。
> **2026-12-11 改用 p97（8.0.1-preview.18）**：包复制到 persistent 下的 `occt-wrapper-p97`。`occt-wrapper-p75` 保留，没有删除：包装仓库的 `feeds` 里已经没有 p75，
> 重放升级前的提交只能从这里取包。
> **2026-12-25 改用 p105（8.0.1-preview.24）**：包复制到 persistent 下的 `occt-wrapper-p105`（SHA256 逐个核对）。`occt-wrapper-p97` 与 `occt-wrapper-p75` 保留，没有删除，以便重放升级前的提交。
> **2026-12-27 改用 nuget.org 的 8.0.1-preview.25（p106，MIT）**：`NuGet.Config` 移除本地 feed，所有包（含 `OCCT.Wrapper.*`）统一直接从 `https://api.nuget.org/v3/index.json` 还原；历史本地 feed 保留在 persistent 目录，仅用于重放此前提交。
> **2026-12-31 升级至 nuget.org 的 8.0.1-preview.28（p113，MIT，双 TFM + `occt/native/` 原生子目录）**：继续仅通过 `https://api.nuget.org/v3/index.json` 还原，无本地 feed；原生 DLL 全部部署在 `occt/native/`，根目录不再散放原生 DLL。
> **2027-01-02 升级至 nuget.org 的 8.0.1-preview.29（p114，MIT，D198 按 profile 区分包 ID + 双 TFM + `occt/native/` 原生子目录）**：继续仅通过 `https://api.nuget.org/v3/index.json` 还原 `OCCT.Wrapper.*`，无本地 feed。
> 仓库 artifacts 联接尚未建立。存放在旧 artifacts 中的历史 build 和载荷都已不存在，重放需要重新恢复和编译。下文是删除结束前的记录。

用户确认仍在手动删除全部旧 artifacts，并明确允许继续任务。旧入口及自动清理保持锁定；先前把任务限制为源码工作的策略现已收窄为保护旧目录。`-DirectPhysical` 可以在受控G物理根中独立恢复、构建和无窗口测试，无须等待旧目录删除结束；不读写或扫描旧artifacts，不创建联接。SDK资源继续协调，桌面输入开始前提示用户。

2026-10-16 已验证真实G盘（NTFS，检查时约904GiB可用），初始化并Verify了 `G:\proCache\Cadoryx` 的checkout所有权标记。仓库旧入口尚未联接或迁移，手动锁保留。新增直读模式后53项隔离工具检查通过，其中覆盖手动锁下独立Start/Complete、保留普通旧入口、拒绝所有清理模式。工具不会覆盖外来非空目标，也不自动搬移数据。

验收Python脚本另有联接适配：先验证手动锁及准确存储，再把物理G路径转为稳定的仓库 `artifacts/...` 引用，避免 `.resolve()` 后相对C仓库计算路径失败。准备/冻结、恢复发现和local91接收四入口已接入，10项纯工具隔离测试通过；没有运行当前CAD验收或接收新包。

当时增加的完整候选直读入口（其工具目录已从仓库删除）：`af-current-001` 已在G盘冻结当前源码、从受跟踪历史清单恢复50+4项目范围，并核对14个精确91包与原三份模型源码。Plan和输入Verify已通过，尚未据此宣称构建/发现/全量通过。Python直读模式不检查旧alias，手动锁下仍需directPhysicalWorkAllowed=true；普通旧入口及自动清理保持锁定。实际编译/发现/回归必须另有绑定本run及阶段的SDK显式返还，旧reader窄授权不能复用。

手动删除量未知，不能把文件消失全部记成工具清理成功。历史可独立核对的根批次1–2是124目录/7688文件/13,508,526,272逻辑字节（12.58GiB）；SDK先前核对是4554文件/1,300,192,841逻辑字节。根后续批次在停止前的额外量未独立汇总；SDK扩大清理阶段未执行Apply。307.147GiB是清理前扫描快照，不是当前占用。历史回执和旧拒绝可从Git历史查阅，不能伪造被手动删除的原始载荷。

## 继续 A–F 前的恢复顺序

以下旧入口/联接的恢复顺序在手动删除结束后执行。独立物理模式已先恢复精确依赖并继续A–F，无须移除手动锁或检查旧入口；两条路径不能混用。

1. 用户明确结束手动删除后，核对所有消费者空闲。检查手动锁说明，记录恢复检查结果后才移除该锁；删除超时或 G 盘暂不可用不能自动解除它。
2. 确认真实 G 盘挂载可用。自行核对并处理原 artifacts 普通入口；初始化工具只接受入口不存在或正确联接。依次执行 Initialize 的 Plan/Apply/Verify，不迁移或覆盖未知数据。若初始化失败，停止，不用 C 盘兜底。
3. 当前原生依赖为 **OCCT.Wrapper 8.0.1-preview.29**（`Directory.Build.props` 的 `OcctWrapperVersion`）。`NuGet.Config` 将全部包（含 `OCCT.Wrapper.*`）统一指向 `https://api.nuget.org/v3/index.json`，不再依赖本机 G 盘本地 feed；原生库部署于 `occt/native/` 子目录；以各项目锁文件为准，不能静默切换包源。
4. 已从官方10.0发布元数据恢复固定 **10.0.401**，安装包SHA512核对后解压至 `G:\proCache\Cadoryx\persistent\toolchains\dotnet10-401\runtime`，实际版本及dotnet.exe哈希已记录。`Resolve-FinalStableDotnet -DirectPhysical` 只读取此受控位置，检查所有权/版本/可执行文件哈希；不依赖旧artifacts工具链，不替换为preview。
5. 盘点grant/return、候选冻结清单、原生/API清单、模型、探针、TRX和截图。部分门禁脚本原先就在 artifacts，不能因为记录缺失就跳过互斥/资格条件；需重新建立可信的持久协调记录和当前工作脚本。
6. 重新登记当前候选，建立可重放的源码及输入清单，恢复构建，再分别执行完整回归及剩余真实模型/窗口/性能验收。旧候选21测试结果只证明其历史冻结来源；候选22此前仅完成两配置54项目构建及发现，没有完整回归资格。不得声称已自动恢复其二进制或验收载荷。

当前独立任务 `af-direct-001` 已登记，2683文件源码快照位于G物理根inputs，编译输出位于runs内build，清单和日志位于 `.local/evidence/af-direct-001`。本次先使用已安装稳定SDK10.0.402（符合global.json的latestPatch）进行补充检查，**不冒充原固定10.0.401资格**；固定资格工具链随后已恢复，下一次编译使用它。未进行生产清理。仅原严格STEP精确24项和G（实机/安装/交付）延期，其余A–F缺口见 [跟踪表](AF_IMPLEMENTATION_TRACKER.md)。

## 固定保留策略

以后每个候选完成相应验收并形成检查点：保存证据/恢复输入，Complete，生成新Plan，核对并Verify，再在消费者空闲时显式Apply。每类至少保留最新四个完成候选，以及活动、固定和最近通过候选。只删登记的旧build整目录；未登记历史目录、唯一数据和持久证据保留另审。删除后重放必须重新恢复/编译。

宿主拒绝某个删除范围时保留拒绝记录并停止，不用新工具绕过。此前被拒的旧obj/.pyc与后来成功的受限native范围是不同事件，不能写成所有删除都被禁止，也不能把计划量写成实际释放量。
