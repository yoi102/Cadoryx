# D8 解析 From/Until 实现检查点

更新：2026-10-16。用户仍在手动删除全部旧 artifacts，已明确允许先继续任务。本页记录源码实现，不是构建、运行或产品验收通过；旧解析 From27 两配置各0/27的结果保持不变。

## 已写入的应用源码

`Cadoryx.Kernel.Occt/AnalyticDirectionalGraphProof.cs` 为 Plane/Cylinder/Sphere 单独建立方向图证明，不调用只支持 Bézier/BSpline 的系数读取器。

给定完整投影矩形 U×V，射线为 `P(u,v,t)=O+Xu+Yv+Dt`。原始解析坐标系经真实 stored transform 的区间包络求逆后，得到 `q(u,v)+rt`。原始坐标系和射线坐标系的行列式均须能证明不含零；不假设输入轴绝对正交或单位长度，不重新归一化D。

平面使用 `t=-qz/rz`，要求方向横截且只允许唯一的Near分支。圆柱使用局部XY两个径向分量，球使用XYZ三个分量，分别计算：

```text
a = r·r
tc = -(q·r)/a
perpendicular = q + r*tc
clearance = radius² - perpendicular·perpendicular
tNear = tc - sqrt(clearance/a)
tFar  = tc + sqrt(clearance/a)
```

以上内积仅覆盖对应径向维数。整个矩形要求 `a.Low>0`、`clearance.Low>0`；不能由中心点或采样点替代。配平方避免直接计算 `b²-4ac` 的大数消去。区间运算保守包含系数及算术误差；sqrt用Math.Sqrt作为初值，再以BigInteger精确比较二进制数的平方，调整上下端点，不假定libm误差或用三角采样作证明。

两个限制必须使用相同的完整射线矩形；在整个区域上证明From为正、Until-From严格大于原有最小间距、Until在建模上限内。相切、平行、奇异、非有限或无法证明的输入拒绝，不修改公差。

`CertifyCapBranch` 进一步约束原生端盖：在另行证明整块端盖位于原始有限限制面且投影完整覆盖材料之后，以整块端盖的保守包络计算 `dF/dt`。Near须整体严格为负，Far须整体严格为正。不能只用全局高度范围绑定分支，因为不同射线的Near/Far高度范围可能重叠。该检查本身不证明端盖覆盖、原始trim或包络来源。

`OriginalAnalyticFrameProof.cs` 使用原始中心、实际X/Y/Z轴和CombinedSurfaceLocation的Form/Scale/H9/Translation，复用既有固定OCCT版本的stored-transform区间分派。位置应用于中心，位移轴不加平移，不通过中心加轴再相减恢复。局部radius保持原值，组合位置不重复应用成员位置/Datum链。`ProjectedBoundaryCoefficientProof` 的原Form分派体提取为共享函数，原系数路径的各分支运算顺序保持；仍需恢复后的回归验证。

## SDK 源码与消费边界

既有 OcctSharp 会话已保存生成器源码检查点 `3c9aece`，实现独立的 `OriginalAnalyticContexts.Capture(originalGraph,exactFaceMember)` 和原始typed descriptor，不与unit92混合。契约保留原始成员/几何/表示身份、方向、UV/trim/periodic、原轴中心半径及真实stored位置/Datum链；取得owner不以选中Circle/Ellipse边界先通过投影为前提。[源码检查记录](../capability-evidence/diagnostics/af-final87/analytic-graph-source-checkpoint.json)固定了所读SDK提交和6个输入blob；未接收新包或宣布该API已资格通过。

`tools/GeneralSurfaceKernelCandidate/drafts/OriginalAnalyticContextProofReader.cs` 已按该会话首版契约写出转换源码：从精确owner取descriptor/ledger，核对选中成员，转入原始Form区间变换，并保留完整来源描述。**该草稿不在local91生产构建中，也没有加入新SDK PackageReference或使用反射/PInvoke替代缺失API。** SDK首版源码尚未资格通过，契约还需冻结后核对。

Circle/Ellipse原参数精确投影仍未实现或接收；现有 `Project` / `ProjectInContext` 的Line/Bezier/BSpline限制保持。原始owner描述不等于完整trim/material/周期/分支证明。

## 尚未完成的接入及验收

- 应用数学源码和24个正反例测试声明已添加；C#编译、实际发现和测试均未运行。这是新数学测试，与原严格STEP延期24项不同，不能延期跳过。覆盖完整区域、Near/Far、反向方向、原始Form/尺度、轴向圆柱、相切/平行/奇异、不确定矩阵、局部通过但整体交叉、端盖错分支、sqrt二进制极值。
- 5个相关C#文件已用PowerShell实际加载的Roslyn做纯语法解析，零语法错误；没有创建Compilation、语义绑定或执行代码。首次显式加载另一个SDK的Roslyn遇到程序集身份冲突，已记录并改用宿主已加载的解析器，不能把该检查写成.NET10构建或测试通过。
- 生产 `OcctFiniteSpanExtrusion` / `FiniteFromUntilNativeCandidate91` 尚未切换到新解析路径；原系数守卫保留，不能宣称解析From27已修复通过。
- 还需独立接收合格的原始owner API、本地NuGet及精确运行库；接入完整有限trim投影、所有洞/岛的材料覆盖、原生FromUntil、端盖所属分支、输入不变性和文档生命周期。数学Far支持不等于当前命令的Far已开放。
- 原27夹具、原窗口矩阵、完整回归、原预算模型和性能验收仍须恢复后执行。手动删除可能移除其原始载荷，不能仅按旧回执重造同SHA或冒称已原样恢复。
- 本检查点清理：**NOT RUN**。用户手动删除进行中，未生成编译产物，未初始化G或运行生产清理工具。恢复后新候选继续按固定Plan/核对/Verify/显式Apply流程清理。

A–F范围不变，只有原严格STEP精确24项和G延期；本页源码检查点不构成D批或A–F完成。
