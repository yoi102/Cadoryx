# 交换观测工具

## STEP 单位声明检查

`verify_unit_syntax.py` 只观察 STEP 语法中的显式长度单位。它不证明几何/PMI与单位上下文对应，不证明物理尺寸或完整交换等价。未支持、冲突或缺失的声明保持 unknown，不默认毫米。

先从仓库根目录登记**全新**任务，再检查计划和运行：

```powershell
./tools/ArtifactRetention/Manage-ArtifactRuns.ps1 -Mode Start -RunId NEW-RUN-ID -Family af-f4-unit-syntax -DirectPhysical
python -B tools/ExchangeOccurrenceProbe/verify_unit_syntax.py --run-id NEW-RUN-ID --mode Plan
python -B tools/ExchangeOccurrenceProbe/verify_unit_syntax.py --run-id NEW-RUN-ID --mode Run
```

将 `NEW-RUN-ID` 替换为小写字母、数字和短横线组成的唯一ID。使用已核对的Python解释器；省略 `--mode` 时仅生成计划。未登记、非Active、已有运行输入/输出的任务会拒绝执行，不覆盖失败或通过记录。

脚本直接使用存储配置指定的G盘物理根，不访问仓库旧artifacts，也不创建联接或解除手动清理锁。G不可用就失败，不回落C盘。布局为：

- `G:\proCache\Cadoryx\inputs\<run>\source`：解析器、十项测试及mm/inch/meter三份原文件，共五份冻结输入。
- `G:\proCache\Cadoryx\persistent\<run>`：三份声明JSON及Python临时目录。
- `.local/evidence/<run>`：实际命令、退出码、标准输出/错误及SHA-256收据。

Run要求十项测试通过、三份声明与预期精确比例一致，并验证三个既有JSON重复写入均被拒绝且摘要保持。入口帮助和参数解析在读取存储前完成。没有编译器、原生CAD、外部CAD或桌面输入。

运行成功后独立核对输入、终态、输出摘要，保存包含重放命令和输入SHA的qualification，再按[保留工具说明](../ArtifactRetention/README.md)完成登记和生成保留计划。当前手动删除锁继续生效，不执行Verify/Apply。Python范围通过不能记作F4或A–F完成。

其他历史交换入口尚未统一迁移，不应在手动清理旧artifacts期间直接运行；受控原生/外部CAD消费者须独立冻结输入、验证精确NuGet包并取得相应资源时段。

## 声明单位的条件材料比较

当前开发SDK96.3已独立验证单位setter和整实体复制变换。项目现在继承仓库的精确`OcctSharpVersion`，编译原`DeclaredUnitMaterialComparison.cs.txt`；该文件头部的Preview.91说明是保留的历史输入，原字节不变。此前独立消费者的双配置各15几何、4匹配和3数值控制已通过；新工具入口已在`af-f4-document96-002`重新构建并独立核对两配置零警告/错误、各5+15控制、3个真实文档对照及四尺度导出重读。另`af-f4-external96-001`四尺度实际FreeCAD往返的16段条件材料比较通过，但PMI尺寸/公差/基准各1→0，不能报告完整互操作通过。首轮001脚本计数错误在native前中止并保留Failed。见[工具证据](../../capability-evidence/diagnostics/af-final87/f4-declared-document96-verification.json)和[外部实测](../../capability-evidence/diagnostics/af-final87/f4-four-unit-external96-verification.json)。

```text
ExchangeOccurrenceProbe compare-declared-material new-report.json source.xbf returned.step G:\proCache\Cadoryx\persistent\NEW-RUN\comparison
ExchangeOccurrenceProbe declared-material-controls new-controls.json G:\proCache\Cadoryx\persistent\NEW-RUN\controls
ExchangeOccurrenceProbe export-step new-observation.json source.xbf new-export.step
```

比较使用两个文档各自读到的单位属性；缺失、非法、无法表示或非identity自由根保持`NotComparable`。只对独立复制后的世界几何按声明比例归一化，保留原BRep并测量双向Boolean差集。结果明确不证明声明与几何物理单位对应，也不推断节点/逐面/PMI身份。`export-step`保留原XBF，拒绝覆盖已有输出，记录原文档与实际重读STEP；失败产物须保留到独立任务证据，不能当作成功输出。

`AuthoredUnitFixture.cs.txt`仍是独立作者事务夹具，不由这个项目编译。它在96.3独立消费者的四尺度/两配置各11快照已通过；不能把给新夹具写单位当作修复旧unknown源文件。以下为接入前历史说明。

## 接入前消费者源码记录

`AuthoredUnitFixture.cs.txt` 和 `DeclaredUnitMaterialComparison.cs.txt` 是未来消费者输入，当前项目不会编译它们。后者需要生成器新增的 `ShapeValueTransforms.ApplyCopy` 经实际资格后才能在独立G盘消费者使用；当前Preview.91不可用。当前第二版包含15个合成几何控制、4个匹配分类与3个数值筛查检查，均未运行；语法检查通过不能当作编译或控制通过。文档入口拒绝非identity自由根；原生遍历尚未证明合成其绝对位置，真实根位置/嵌套控制仍待执行。

原 `MaterialComparison.cs` 仍只比较原生坐标的材料多重集。新模板按显式声明比例进行条件比较，检查原BRep保持并区分测量失败、材料差异与容差内匹配；即使匹配也不证明声明对应实际坐标单位。实际文档与STEP上下文、外部CAD和导入器的单位对应仍需独立证据；不推断层级、共享、PMI或持久身份。
