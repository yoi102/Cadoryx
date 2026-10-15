# Cadoryx 工作检查点与产物保留

用户要求在合适的检查点提交，并在新候选完成后清理不需要的旧编译产物。清理不能替代 A–F 的实现与验收。

- 当前用户仍在手动删除旧artifacts（里面全部会删），已明确允许先继续任务。不得读写、扫描或重建旧artifacts，不初始化联接；手动锁继续阻止自动清理及旧入口作业。可以用 `-DirectPhysical` 初始化受控G盘物理根并登记独立任务，依赖先核对精确包哈希，源码快照和输出直接使用G盘绝对路径。此模式仅允许Start/Complete，不解除清理锁；构建/原生作业仍须协调SDK资源，桌面输入开始前提示用户。源码实现不能写成编译或验收通过。
- 后续artifacts物理位置为 `artifact-storage.json` 配置的 `G:\proCache\Cadoryx`；通过 `Initialize-ArtifactStorage.ps1` 的Plan/Apply/Verify建立仓库artifacts目录联接。G不可用或入口错误就停止，禁止C盘兜底。每个checkout独立缓存，不能覆盖/移动/删除旧普通入口。
- 新任务使用 `tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start` 登记。build仅放可重建编译输出；源码、模型、本地feed/包、失败记录、TRX、截图和重放输入独立持久保存，不放入build。Complete回执需真实结果、重放命令及保留输入SHA。
- 每次新候选完成相应验收并形成检查点后，必须调用该工具生成新Plan，核对再Verify，然后显式Apply清理登记的旧build整目录。每类至少保留最新四个完成候选、所有活动/固定及最近通过候选。含唯一文件或无法证明可恢复的目录保留；删除后明确记录重放需要重新恢复/编译。
- 旧 `Remove-SupersededNativeOutputs.ps1` 只适用于历史native62重复目录，必须与完整保留NuGet包逐一匹配；拒绝联接，不作为G盘新布局的清理入口，不复用其可能已缺失的硬编码旧索引。
- Apply是单独的显式步骤，要求准确计划SHA256、重新预检和消费者空闲，不能在构建、原生、窗口、模型或性能作业期间执行。
- 服从宿主删除审批。若删除被拒绝，保留拒绝记录并明确报告未删除；不得更换工具、脚本、API或逐文件操作绕过拒绝。2026-10-16旧obj/.pyc范围曾被拒绝，不能以新工具重试绕过；后续另一个受限native范围已成功，不能误写成所有范围均未删除。当前用户手动清理期间不执行生产Apply。
- 使用方法和已知限制见 `tools/ArtifactRetention/README.md`。不要把计划释放量或源码完成写成实际已删除或A–F已完成。
