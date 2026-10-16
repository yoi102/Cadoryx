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

## 尚未接入的消费者源码

`AuthoredUnitFixture.cs.txt` 和 `DeclaredUnitMaterialComparison.cs.txt` 是未来消费者输入，当前项目不会编译它们。后者需要生成器新增的 `ShapeValueTransforms.ApplyCopy` 经实际资格后才能在独立G盘消费者使用；当前Preview.91不可用。当前第二版包含15个合成几何控制、4个匹配分类与3个数值筛查检查，均未运行；语法检查通过不能当作编译或控制通过。文档入口拒绝非identity自由根；原生遍历尚未证明合成其绝对位置，真实根位置/嵌套控制仍待执行。

原 `MaterialComparison.cs` 仍只比较原生坐标的材料多重集。新模板按显式声明比例进行条件比较，检查原BRep保持并区分测量失败、材料差异与容差内匹配；即使匹配也不证明声明对应实际坐标单位。实际文档与STEP上下文、外部CAD和导入器的单位对应仍需独立证据；不推断层级、共享、PMI或持久身份。
