# Preview.96 原生封盖适配候选

当前已在独立97.4候选编译并接入这份两源适配及应用射线编排：54项目双配置零警告错误、专项各234通过，完整7544双配置仍在运行，真实Viewer/原生逐setter恢复/UI未验。见[当前检查点](../../capability-evidence/diagnostics/af-final87/liveclip-ray97-integration-checkpoint.json)。以下“尚未接入/未编译”保留接入前源码回执的历史范围；原校验器在已接入根目录会按设计拒绝，不能再次应用。

历史只读检查：

```powershell
python -B tools/NativeCappingAdapter/Verify-LiveClipPatchAgainstBase.py --base-root G:/proCache/Cadoryx/inputs/af-clip-state-adapter-source-001/base
```


## 后续活动剖切接口的源码候选

`preview97-liveclip.patch`是另一个尚未接入的两源适配：实时`GetEquation()`复制四系数，`SetEquation(Vector4d)`用于更新/恢复；改用`IsOn()/SetOn(bool)`备份和切换状态。应用事务、完整aspect恢复及原22个fake用例保持。`liveclip-source-pins.json`绑定当前96.3应用基线、G盘副本和已独立接收的五接口维护源码合同。

```powershell
python -B tools/NativeCappingAdapter/Verify-LiveClipPatch.py
```

检查器只读摘要、源码调用边界及`git apply --check`，不应用补丁或加载SDK。已通过源码检查，**没有C#语法、编译、native或UI通过结论**。新97候选的测试夹具编译失败与修订保持独立记录；当前应用仍96.3，新包通过并正式交回资源后才接入。raw接口不更新旧`Equation/IsEnabled`缓存，后续不能混用这些旧缓存作为实际状态。逐setter恢复、同数量/改数量XYZ转换、整个流程是否无中途重画与实际像素仍待验。见[源码回执](../../capability-evidence/diagnostics/af-final87/liveclip-application-source-preparation.json)。

## 已接入的96.3封盖适配历史

`preview96.patch` 保存接入前六份应用源相对Preview.95的修改：独立原生API编排、完整aspect恢复、失败时重建视口，以及14方法/22用例源码。原始源与冻结清单保存在G盘 `inputs/af-cap96-adapter-source-002`。补丁和`source-pins.json`保持当时的源码冻结字节，里面的“未编译/执行0”是历史状态。

当前已独立接收96.3，在新的 `af-cap96-integration-001` G盘候选完成54项目Release/Debug零警告错误构建；两配置专项各226通过，原204项及新增22项实际执行并核对身份。源码和准确依赖已同步回仓库。[当前记录](../../capability-evidence/diagnostics/af-final87/native-capping96-integration-checkpoint.json)仍将完整适用回归列为进行中，实际Viewer、原生每setter/完整回滚和画面尚未验收。不能把fake测试当作原生状态或UI原子性证明。

当前源码已经接入，不能再次应用补丁。对保留的95基线做只读历史检查：

```powershell
python tools/NativeCappingAdapter/Verify-SourcePatchAgainstBase.py --base-root G:/proCache/Cadoryx/inputs/af-ui-full95-003/source
```

该命令复用原始冻结校验器，核对指定基线、冻结副本、补丁摘要及源码用例清单，再执行`git apply --check`。仅检查历史源码身份和补丁适用性，不修改产品文件，不执行编译或测试。`source-pins.json`记录原文件SHA256、新文件须不存在、冻结副本及补丁摘要。缺失输入或摘要变化会失败，不能通过忽略冲突强行应用。原`Verify-SourcePatch.py`未改字节，直接在已接入的当前仓库运行会按设计拒绝不同基线。

本次接入使用独立接收的14个本地开发包、13托管/62原生准确清单及新的007资源记录；旧006租约已返还，不能复用。`.96.native-api.1`有真实崩溃，`.2`有生成器夹具失败，均不接收。96.3只通过已列出的窄开发资格，不等于全SDK或应用/窗口验收；没有公开发布或推送。后续重放须重新登记G盘候选并取得准确资源范围，编译产物被清理后需要重新还原/构建。

备份失败时的owner清理、恢复失败后的重画和原生已提交后的辅助面/重画异常均要求标记应用状态不确定，不能伪造原生context-loss。六花纹映射为5/6/1/3/7/8；实心使用HatchOff，不调用危险花纹getter或SOLID枚举。fake测试不替代真实owner、原生每setter、UI字段/缓存一致性及画面验证。

用户仍使用键鼠，当前不运行窗口验收；旧artifacts手动删除锁保持，不访问旧入口或执行清理Apply。详细待验矩阵见[适配方案](../../docs/OCCT_NATIVE_CAPPING_ADAPTATION.md)。
