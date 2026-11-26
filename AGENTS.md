# Cadoryx 工作检查点与产物保留

用户要求在合适的检查点提交，并在新候选完成后清理不需要的旧编译产物。2026-11-20 起未完成功能全部停止（见 `docs/AF_ACCEPTANCE_V2.md` 第 3a 节）。

- 2026-11-20 旧artifacts手动删除已结束：用户把剩余部分交给代理删完，仓库 `artifacts` 目录已删除，手动清理锁已移除（记录 `.local/artifact-retention/manual-cleanup-completed-20261120.json`）。2026-11-25 已用 pwsh 7.6.9（`G:\proCache\OCCT.CSharp.Wrapper\tools\pwsh-7.6.9\pwsh\pwsh.exe`，不在 PATH）建立并核验仓库 artifacts 目录联接，53 项自测通过，清理计划为零目标；不要用 `git clean -x` 或递归删除动这个联接。桌面输入开始前提示用户。源码实现不能写成编译或验收通过。
- 后续artifacts物理位置为 `artifact-storage.json` 配置的 `G:\proCache\Cadoryx`；通过 `Initialize-ArtifactStorage.ps1` 的Plan/Apply/Verify建立仓库artifacts目录联接。G不可用或入口错误就停止，禁止C盘兜底。每个checkout独立缓存。
- 新任务使用 `tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start` 登记。build仅放可重建编译输出；源码、模型、本地feed/包、失败记录、TRX、截图和重放输入独立持久保存，不放入build。Complete回执需真实结果、重放命令及保留输入SHA。
- 每次新候选完成相应验收并形成检查点后，必须调用该工具生成新Plan，核对再Verify，然后显式Apply清理登记的旧build整目录。每类至少保留最新四个完成候选、所有活动/固定及最近通过候选。含唯一文件或无法证明可恢复的目录保留；删除后明确记录重放需要重新恢复/编译。
- 2026-11-26 用户要求仓库不再有任何依赖旧原生绑定的东西：旧的native62清理脚本 `Remove-SupersededNativeOutputs.ps1`、本地feed恢复脚本及相关历史记录已从仓库删除，不要恢复或另写替代品；清理只走 `Manage-ArtifactRuns.ps1`。
- Apply是单独的显式步骤，要求准确计划SHA256、重新预检和消费者空闲，不能在构建、原生、窗口、模型或性能作业期间执行。
- 服从宿主删除审批。若删除被拒绝，保留拒绝记录并明确报告未删除；不得更换工具、脚本、API或逐文件操作绕过拒绝。2026-10-16旧obj/.pyc范围曾被拒绝，不能以新工具重试绕过；后续另一个受限native范围已成功，不能误写成所有范围均未删除。
- 使用方法和已知限制见 `tools/ArtifactRetention/README.md`。不要把计划释放量或源码完成写成实际已删除或A–F已完成。
