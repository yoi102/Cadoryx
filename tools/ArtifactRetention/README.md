# 旧候选编译产物清理

`Remove-SupersededNativeOutputs.ps1`只处理`artifacts/af-final87-N/workspace/**/bin/**/occt`中的重复原生输出目录。默认保留最新四个候选；当前候选之外的源码、TRX、日志、截图、模型、本地feed和包均不作为目标。

每个目标必须恰好包含62个普通DLL，没有子目录、链接或junction。工具根据候选的SDK接收清单，在独立保留的原始`OcctSharp.Native.win-x64`包中找到完整副本，核对包SHA256和每个DLL的长度/SHA256；没有完整相同保留包或含唯一文件的目录跳过。包一直保留，旧候选要重放时需要重新恢复/编译。

## 使用

在仓库根目录运行PowerShell，先生成计划。每次使用新的计划路径，不覆盖旧计划。

```powershell
./tools/ArtifactRetention/Remove-SupersededNativeOutputs.ps1 -Mode Plan -PlanPath artifacts/retention-new/plan.json
```

可用`-Candidate 1,2`限制本次检查范围；`-KeepNewest 4`至少保留四个候选。默认原包索引为`artifacts/cleanup-20261015-1/plan.json`，可用`-RetainedPackageIndex`传入另一份含`retainedPackages`路径和SHA256的保留索引。

核对输出的目标、跳过原因和保留包后，用计划文件的实际SHA256验证。Verify不删除文件。

```powershell
./tools/ArtifactRetention/Remove-SupersededNativeOutputs.ps1 -Mode Verify -PlanPath artifacts/retention-new/plan.json -PlanSha256 '<计划SHA256>'
```

Apply是单独的显式操作，同样要求计划SHA256，会重新读取保留包、核对全部目标和最新保护集合；若有dotnet/testhost/MSBuild/Cadoryx/OcctSharp消费者运行则拒绝。全部预检通过后才逐目录删除，结果写入计划旁的`.applied.json`。它不停止进程，不自动删除其他缓存，也不自动进入Apply模式。

```powershell
./tools/ArtifactRetention/Remove-SupersededNativeOutputs.ps1 -Mode Apply -PlanPath artifacts/retention-new/plan.json -PlanSha256 '<计划SHA256>'
```

新候选完成后，重新Plan和Verify，再单独执行Apply；不要复用旧计划。清理会使旧二进制目录缺失，不能把旧运行记录误写为仍有可直接运行的完整载荷。

## 当前限制

2026-10-16，宿主自动审批连仅有21个`.pyc`的`artifacts/__pycache__`删除也以`blocked by policy`拒绝。此前旧obj批量及单目录删除同样被拒绝。当前只允许完成工具源码和不删除文件的计划/验证；**不得调用Apply作为绕过已拒绝删除的办法**。创建工具不表示已经清理成功；实际删除量必须以成功回执为准。
