# MessagePack 3.1.9 依赖修复

2026-10-16：实际构建收到[GHSA-qhrr-8q5h-9q3h](https://github.com/advisories/GHSA-qhrr-8q5h-9q3h)的NU1902警告。公告列出的3.x首个修复版本是3.1.9，公开NuGet索引已核实存在。主IO和8个独立探针的全部9个直接引用已升级，NuGetAudit及原零警告门禁保持。OcctSharp仍为精确本地Preview.91，未改SDK/native包。

保留的实际结果：

- `af-feedback-003`：locked restore退出0，Release核心编译器退出0、零代码错误，但有5个MessagePack安全警告，协调器按原门禁退出1。未继续all54、Debug或专项测试，已登记Completed Failed。
- `af-messagepack-001`：只升级IO后的第一次锁恢复退出0；独立审计发现8个独立探针仍直接固定3.1.8并发出8个NU1902，因此未向仓库应用任何拟变锁，登记Completed Failed。
- `af-messagepack-002`：补齐所有9个直接引用后，固定401在独立G盘副本恢复54项目，退出0，零警告/错误。17份锁的依赖图变更仅限MessagePack、Annotations、Analyzer及IO的对应依赖范围；另17份只是NuGet文本格式重写，与原JSON完全相同，未应用。

[依赖审计](../capability-evidence/diagnostics/af-final87/messagepack319-lock-restore-verification.json)保留原冻结来源、实际命令/日志/退出、全部锁差异、准确资源交接及3个公开包归档。固定401的NuGet元数据API独立重算签名包内容哈希并匹配锁文件；归档原始SHA256/SHA512另行保留，二者没有混用。初版审计器误把字节变更数量当作依赖图变更数量、并把归档哈希等同签名内容哈希，均在写回仓库前停止；纠正及原脚本保留在审计记录中。

后续[af-feedback-004](../capability-evidence/diagnostics/af-final87/direct-feedback004-type-selection-verification.json)已完成生产/full54双配置构建，零警告/错误，原20类专项两配置各412通过。两配置app/test的MessagePack与Annotations运行DLL均逐一匹配保留公包的实际asset及deps声明。**存储格式完整兼容、完整回归、原模型和A–F仍未通过**；专项不代替完整存储回归。没有修改序列化实现、历史文件格式或测试断言；兼容性仍由实际存储及完整回归证明。

冻结源码及恢复工作副本在`G:\proCache\Cadoryx\inputs`，可重建输出在对应`runs\<run>\build`，原失败、锁和包持久保留。没有访问旧artifacts；固定保留Plan在手动锁处扫描前拒绝，未Apply。清理build后重放需要重新恢复/编译。
