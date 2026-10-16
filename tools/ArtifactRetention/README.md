# 产物存储与固定清理工具

后续产物物理存放在 **`G:\proCache\Cadoryx`**，配置见仓库根 `artifact-storage.json`。当前手动清理期间直接使用该物理目录，仓库 `artifacts` 尚未建立联接；手动删除结束并核对恢复条件后，才建立兼容旧脚本的受控 Windows 目录联接。G 盘不可用或联接错误时停止，禁止退回 C 盘创建普通目录。每个 checkout 使用独立缓存，所有权标记绑定仓库绝对路径。OcctSharp 使用自己的 G 盘目录，由其工具管理。

需要 **PowerShell 7.4+（pwsh）**。用户仍在手动删除全部旧产物，已明确允许继续任务。手动锁继续保护旧入口并阻止自动清理；现在可以使用独立G盘物理模式构建，完全不访问旧artifacts。真实G物理根已初始化核验，尚未创建仓库联接，也未执行生产删除。恢复步骤见 [存储与恢复说明](../../docs/ARTIFACT_STORAGE.md)。

## 手动删除期间：直接使用物理根

```powershell
./tools/ArtifactRetention/Initialize-ArtifactStorage.ps1 -Mode Plan -DirectPhysical
./tools/ArtifactRetention/Initialize-ArtifactStorage.ps1 -Mode Apply -DirectPhysical
./tools/ArtifactRetention/Initialize-ArtifactStorage.ps1 -Mode Verify -DirectPhysical
$run = ./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-next-002 -Family af -DirectPhysical
```

该模式只建立或验证所有权匹配的外部物理目录，不检查、替换或创建仓库artifacts入口。手动锁存在时须明确记录 `directPhysicalWorkAllowed=true`，依据用户已允许继续任务的指示；未知或未允许的锁仍拒绝。只准Start/Complete，Plan/Verify/Apply清理仍全部拒绝。所有权、祖先链接、G可用性及每个run路径检查保持。

源码快照保存于物理根 `inputs/<run>/source`，bin/obj指定为返回的Build；证据及包按下表持久保留。使用绝对路径，不能启动仍硬编码旧artifacts的验收入口。旧Python入口仍保持锁定，不把源码快照默认编译到其自身bin/obj。完成登记同样加 `-DirectPhysical`，生产清理必须等手动锁解除并重新预检。

PowerShell共享守卫现也在任何配置/旧入口属性读取前检查默认模式的手动锁。一次旧性能入口预检暴露了此前锁检查顺序不足：只发生目录属性读取，没有内容扫描、写入或删除；已保留失败并修正。[3项定向夹具](../../capability-evidence/diagnostics/artifact-retention/powershell-prealias-lock-verification.json)证明锁内默认入口不触及配置/alias reader，独立DirectPhysical及无锁模式仍继续原存储核验。可执行`./tools/ArtifactRetention/Test-PreAliasLock.ps1`复查；夹具只在G盘persistent建立小型假根，不创建或检查生产旧入口，不启动原生作业。本轮没有在全量原生作业期间重跑要求消费者空闲的整套14项集成夹具。

`Restore-LocalOcctFeed.ps1` 从全局NuGet缓存核对全部14个local91包SHA512、nuspec身份和原生桥基线，再复制到持久feed；拒绝不同内容的已有包。仓库NuGet.Config已指向 `.local/nuget/occtsharp`，不再依赖被删除的旧feed。脚本不会切换公共包或接收未资格的新版本。

## 初始化

手动删除结束且核对恢复依赖后，先检查；默认 Plan 只读。Apply 不移动、删除或覆盖既有目录，普通 `artifacts`（即使为空）或错误联接均拒绝。用户自行确认并处理旧入口后再初始化；工具不替用户搬移旧数据。

```powershell
./tools/ArtifactRetention/Initialize-ArtifactStorage.ps1 -Mode Plan
./tools/ArtifactRetention/Initialize-ArtifactStorage.ps1 -Mode Apply
./tools/ArtifactRetention/Initialize-ArtifactStorage.ps1 -Mode Verify
```

Apply 要求无手动清理锁、无构建/测试/CAD/SDK消费者。首次初始化只接受空目标或所有权匹配的目标；未标记的非空目录保留待检查。Verify 检查准确目标、项目/checkout所有权、祖先没有其他链接。真实 G 盘不可用不能用 C 目录模拟。

## 新任务：编译输出与证据分开

```powershell
$run = ./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId af-next-001 -Family af
$run # 返回 Build、Evidence、Registry 的绝对路径
```

| 内容 | 位置 | 可自动清理 |
| --- | --- | --- |
| bin、obj、临时编译及发布输出 | G:\proCache\Cadoryx\runs\<id>\build | 仅登记且完成的旧 build 整目录 |
| TRX、日志、失败记录、截图、验收报告、冻结清单 | 仓库 .local\evidence\<id> | 否 |
| 本地 OcctSharp 完整 NuGet 包、恢复输入 | 仓库 .local\nuget\occtsharp 等持久目录 | 否 |
| 源码、原始模型、验收夹具 | 仓库或独立持久位置 | 否 |
| 登记、Plan、删除/失败回执 | 仓库 .local\artifact-retention | 否 |
| 未登记的历史目录 | G 盘根或旧入口 | 否，另行审计 |

把新构建实际输出定向到返回的 `Build`，将测试结果路径定向到 `Evidence`。**源码快照、本地包、唯一文件、模型和证据不得写入 build**。仅将旧脚本导向 G 盘不表示可自动删除；未登记目录不会被新工具删除。`.local` 被 Git 忽略，需要发布的结论另存到受跟踪文档；唯一包/证据还需独立备份。

RunId、Family 使用小写字母、数字、短横线，不用设备保留名。开始即登记 Active；中断任务继续保留，不能假造完成回执解除保护。`Start -Pinned` 可固定保留，本工具不自动取消固定。

## 完成回执

在 Evidence 保存 JSON 回执，记录实际结果、重放命令及独立保留的恢复输入。示例结构（替换为真实路径和 SHA）：

```json
{
  "schema": 1,
  "runId": "af-next-001",
  "outcome": "Passed",
  "replay": {
    "command": "按冻结来源恢复精确包后重新编译并运行原验收命令",
    "inputs": [
      { "path": "C:\\...\\Cadoryx\\.local\\nuget\\occtsharp\\exact.nupkg", "sha256": "实际SHA256" },
      { "path": "C:\\...\\Cadoryx\\.local\\evidence\\af-next-001\\freeze.json", "sha256": "实际SHA256" }
    ]
  }
}
```

工具检查回执和全部恢复输入 SHA，路径不能穿越联接或落在缓存内。操作者负责完整列出精确包、源码版本、配置及重放方法，确认无唯一文件；工具不会从一条命令推断可恢复性。验收失败用 Failed，仍须先把失败证据存到持久目录。

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Complete -RunId $run.RunId `
  -Outcome Passed -QualificationReceipt (Join-Path $run.Evidence 'receipt.json')
```

Complete 只登记完成，不隐式删除。**每次新候选完成相应验收并形成检查点，都必须执行清理流程**；清理不能替代 A–F。

## 每个检查点：Plan → 核对 → Verify → 显式 Apply

```powershell
$plan = ./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Plan -KeepNewest 4
Get-Content -LiteralPath $plan.PlanPath
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Verify -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256
# 核对目标、保护集合、持久证据和恢复输入，消费者退出后单独执行：
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Apply -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256
```

每个 Family 至少保留最新四个 Completed，另保护所有 Active、Pinned 和最近一个 Passed（即使更旧）。目标仅为其他 Completed 的整个 build 目录，空 run 容器和持久证据不删。KeepNewest 可增大，不能低于四。没有目标时返回零目标计划。

Verify/Apply 要求准确计划 SHA256，复核登记/回执/恢复输入、标记和文件元数据快照（名称、长度、mtime；不是逐文件内容哈希）。拒绝子联接、嵌入 Git、越界及被修改的输入。工具不应与写产物任务并发；内置进程检查覆盖 dotnet/testhost/MSBuild/VBCSCompiler/Cadoryx/OcctSharp，无法识别任意名称的第三方消费者，操作者还需核对其已退出。登记/计划操作通过独占锁串行。

Apply 再次预检，每个目标前复核保护集合与快照。`.journal.jsonl` 记录开始/完成，`.result.json` 记录成功整目录及失败；只统计完整删除的逻辑字节，不能当作磁盘可用空间实际增量。部分删除不计整目录成功；仅在残留目录存在时补回缺失标记，便于新计划测量残留，不重建已消失目录。失败后保留记录并重新生成计划。**旧二进制删除后，重放必须重新恢复/编译。**

宿主拒绝时停止并保留拒绝记录，不换工具/脚本/API绕过。新工具不能授权重试此前被拒绝的旧 obj/.pyc 目标。Temp 微小夹具测试删除不代表生产删除成功。

## 自测与旧工具

```powershell
./tools/ArtifactRetention/Test-ArtifactRetention.ps1
```

自测仅在系统 Temp 建假仓库和外部缓存，验证初始化、保留、整目录删除、占用失败及路径/证据/所有权拒绝，保留 verification/failure 回执。不读取生产 artifacts，不需要 G 盘；Apply 测试同样要求消费者空闲。

最初43项隔离检查的[检查清单与源码SHA](../../capability-evidence/diagnostics/artifact-retention/storage-tools-verification.json)保留历史结果；新增直读模式后当前[53项及实际恢复检查](../../capability-evidence/diagnostics/artifact-retention/direct-g-verification.json)通过。真实G物理根现已初始化Verify，独立应用构建已恢复，尚未建立旧入口联接或执行生产删除。

Python验收工具需要3.12+，使用 `artifact_storage.py` 先检查手动锁和准确存储，再把物理G路径转换为稳定的 `artifacts/...` 清单引用。不能将 `.resolve()` 得到的G路径直接对C仓库调用 `relative_to`，也不能为兼容联接放开任意子链接。当前候选准备/冻结、恢复发现和local91接收四入口已接入。隔离联接路径及这四个真实入口的手动锁检查共[10项通过](../../capability-evidence/diagnostics/artifact-retention/python-junction-verification.json)：

```powershell
python -B ./tools/ArtifactRetention/test_artifact_storage.py
```

`Remove-SupersededNativeOutputs.ps1` 是历史工具，仅处理旧候选 workspace/**/bin/**/occt，必须有完整原 NuGet 包逐一匹配62个DLL。默认索引依赖旧 artifacts/cleanup-20261015-1/plan.json，拒绝联接，不适用新的 G 布局；手动删除后索引也可能不存在。它不是通用目录清理工具，不要为复用旧计划放松其守卫。未来使用上述登记流程。
