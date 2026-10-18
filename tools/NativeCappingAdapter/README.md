# Preview.96 原生封盖适配候选

`preview96.patch` 保存尚未接入的六份应用源相对Preview.95工作区的修改：独立原生API编排、完整aspect恢复、失败时重建视口，以及14方法/22预期用例源码。原始源与冻结清单保存在G盘 `inputs/af-cap96-adapter-source-002`。此目录只是可审查的源码候选，**不是已经编译或测试通过的产品实现**。

当前可执行的只读检查：

```powershell
python tools/NativeCappingAdapter/Verify-SourcePatch.py
```

该命令核对原文件、冻结副本、补丁摘要及源码用例清单，再执行`git apply --check`。仅检查源码身份和补丁适用性，不修改产品文件，不证明C#语法或SDK兼容。`source-pins.json`记录原文件SHA256、新文件须不存在、冻结副本及补丁摘要。缺失输入或摘要变化会失败，不能通过忽略冲突强行应用。

实际接入要先独立接收修复后的准确SDK包、取得新的资源返还记录，并按ArtifactRetention登记新的G盘候选。旧006租约已返还，不能复用。`.96.native-api.1`有真实崩溃，`.2`有生成器夹具失败，均不接收；SDK最新报告的新`.3`仍须实际资格，版本名本身不是接收许可。此后才能把补丁应用到新的G盘源码候选，完成双配置编译、实际用例发现/执行、适用完整回归及真实原生/窗口门禁。不得直接将当前工作区依赖切到未接收的新包。

备份失败时的owner清理、恢复失败后的重画和原生已提交后的辅助面/重画异常均要求标记应用状态不确定，不能伪造原生context-loss。六花纹映射为5/6/1/3/7/8；实心使用HatchOff，不调用危险花纹getter或SOLID枚举。fake测试不替代真实owner、原生每setter、UI字段/缓存一致性及画面验证。

用户仍使用键鼠，当前不运行窗口验收；旧artifacts手动删除锁保持，不访问旧入口或执行清理Apply。详细待验矩阵见[适配方案](../../docs/OCCT_NATIVE_CAPPING_ADAPTATION.md)。
