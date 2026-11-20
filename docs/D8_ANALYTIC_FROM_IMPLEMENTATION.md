# D8 解析 From/Until 实现检查点

更新：2026-10-16。用户仍在手动删除全部旧 artifacts，已明确允许继续任务。独立G快照已开始实际构建/测试，旧解析 From27 两配置各0/27的结果保持不变；数学专项通过不代表原生解析编辑已通过。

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

顺序检查进一步采用覆盖全域的区间细分，避免把相交的全局高度hull误当作不相容：例如 `From=200+u`、`Until=210+u`、`u∈[-100,100]`，全局高度范围相交但每条射线的间距恒为10。每次把一个闭矩形替换为覆盖它的两个闭子矩形，必须全部通过才能发布证书；没有点采样或丢弃未证明区域。默认4096个检查单元、深度24，上限16384/32；预算耗尽、无法继续分割或任何区域未证明时返回失败且不发布部分间距证书。取消在入口和每个检查单元传播，不能转成完成或验证失败。

`CertifyCapBranch` 进一步约束原生端盖：在另行证明整块端盖位于原始有限限制面且投影完整覆盖材料之后，以整块端盖的保守包络计算 `dF/dt`。Near须整体严格为负，Far须整体严格为正。不能只用全局高度范围绑定分支，因为不同射线的Near/Far高度范围可能重叠。该检查本身不证明端盖覆盖、原始trim或包络来源。

`OriginalAnalyticFrameProof.cs` 使用原始中心、实际X/Y/Z轴和CombinedSurfaceLocation的Form/Scale/H9/Translation，复用既有固定OCCT版本的stored-transform区间分派。位置应用于中心，位移轴不加平移，不通过中心加轴再相减恢复。局部radius保持原值，组合位置不重复应用成员位置/Datum链。`ProjectedBoundaryCoefficientProof` 的原Form分派体提取为共享函数，原系数路径的各分支运算顺序保持；仍需恢复后的回归验证。

## 圆与椭圆的完整参数系数

`HarmonicBoundaryProjectionProof.cs` 单独处理数学形式 `C+A*cos(u)+B*sin(u)`。原始中心、X/Y方向和双半径先形成保守系数，再复用真实Form/Scale/H9/Translation分派；不从世界副本推回原始值。支持带区间误差的系数输入，原始参数范围必须保持，不能暗改phase、unwrap周期或以代表值拟合。

将线性方向投影分别作用于C/A/B，以 `|cos(u)|≤1`、`|sin(u)|≤1` 对三个误差项同时作全参数上界，保持原有 `1e-7` 误差预算和 `1e-6` 归一化方向条件。常数/余弦/正弦误差都要检查，不能因圆闭合端点相合而遗漏中间偏离。

`CertifyRegularity` 另检验投影A/B的Gram矩阵严格正定，证明整个数学参数域的导数非零。正确的系数投影也可能压成一条线，不能仅凭投影误差通过便接受材料边界；非退化证明同样不代表只绕行一次、trim/seam处理或原生有效性。

上述数学证书不直接证明实际OCCT求值：Circle/Ellipse的世界副本Transform会缩放半径并处理方向，不能当作原始点的逐点变换。还需绑定原始occurrence、实际投影基底/参数、固定版本求值和舍入语义。当前没有开放Circle/Ellipse投影分派，也没有据此构造新的原生材料。

## 投影椭圆的相位与参数映射

`HarmonicBoundaryParameterMapProof.cs` 已实现canonical ellipse回到原始参数的独立数学证明。实际原生基底为 `C+X*cos(t)+Y*sin(t)`，明确映射 `t=u-phase`；以严格Taylor区间得到sin/cos包络，转换为原始u的系数 `A=X*cos(phase)-Y*sin(phase)`、`B=X*sin(phase)+Y*cos(phase)`。不把native范围当作原范围，不暗中wrap周期；递增参数映射不替代原始边的拓扑方向。

证明逐位核对实际native端点的浮点减法、exactMapped端点包络，并用整个原区间上最大绝对参数处的浮点间距界覆盖所有 `u-phase` 舍入。原生X/Y系数给出全角度速度上界，将参数误差转换为全域图像误差。最后把独立系数误差的严格sqrt上界与map图像误差相加，再按原投影公差比较；不能只证端点、漏计map误差或依赖SDK给的通过标记。

固定401专项 `af-phase-001` 已完成Release/Debug各 **29/29**，零失败/跳过、零编译警告/错误：包括外部SDK实际两配置各7条conic getter重查、相位/范围/包络/全域误差篡改、浮点误差预算及Taylor参考。测试源码链接进友元测试程序集，引用独立保留的local91 Kernel/Db作为数学基底；**没有重建生产Kernel或执行新的native owner调用**。这29项与旧36项独立，不能写成65项已两配置全量通过。完整原生求值舍入、trim/material及文档生命周期仍未证明。见[专项证据](../capability-evidence/diagnostics/af-final87/analytic-phase-map-verification.json)。

## SDK 源码与消费边界

既有 OcctSharp 会话已保存生成器源码检查点 `3c9aece`，实现独立的 `OriginalAnalyticContexts.Capture(originalGraph,exactFaceMember)` 和原始typed descriptor，不与unit92混合。契约保留原始成员/几何/表示身份、方向、UV/trim/periodic、原轴中心半径及真实stored位置/Datum链；取得owner不以选中Circle/Ellipse边界先通过投影为前提。[源码检查记录](../capability-evidence/diagnostics/af-final87/analytic-graph-source-checkpoint.json)固定了所读SDK提交和6个输入blob；未接收新包或宣布该API已资格通过。

`tools/GeneralSurfaceKernelCandidate/drafts/OriginalAnalyticContextProofReader.cs` 已按该会话首版契约写出转换源码：从精确owner取descriptor/ledger，核对选中成员，转入原始Form区间变换，并保留完整来源描述。**该草稿不在local91生产构建中，也没有加入新SDK PackageReference或使用反射/PInvoke替代缺失API。** SDK首版源码尚未资格通过，契约还需冻结后核对。

SDK随后保存 `c0aa37a` 的完整原始boundary owner生成器输入，以及 `fa8c7b2` 的真实Line/Conic投影核心。后者以原始参数构造degree1 BSpline或真实Geom_Ellipse，显式保留 `t=u-phase`，没有拟合、ProjLib、圆化或暗改参数范围。根已独立核对冻结输入、终态TRX、原测试名称/次数、原生结果/审计哈希、编译配置及保留运行库输入：Generator两配置各467/467、原465完整保留；原生核心两配置各18/18，Decimal各9条记录、6项篡改拒绝。原始失败保留，不能将重试通过改写为首次成功。

核心证据为 `G:\proCache\OcctSharp\persistent\analytic-owner-direct-g-001\harmonic-core-1\validation.json`，SHA256 `ED376389EE79578C1ACABB2A2128C9147CA4113006BD601E5F26B07EE0AC284F`。其实际内核来自外部combined OCCT SDK，Release为/O2、Debug为/Od和Debug库，生产bridge没有加载。**这不是完整SDK原生owner/ABI/API/包/消费者资格，也不是vcpkg最终可还原证明**。未接收新包，应用现有 `Project` / `ProjectInContext` 限制保持。

应用接入要求另行绑定实际投影getter、phase、原始/native区间、exactMapped端点包络和全域参数/图像误差；现有同原参数系数证明不能直接把canonical ellipse的native参数当u。归一化方向门槛仍按实际normal/direction坐标证明，不能以gp_Dir数学上绝对单位的假设放宽1e-6阈值。这些反馈已交给SDK会话，实际owner发布/复制/释放与完整材料/求值舍入证明仍待完成。

未在根持久输入中找到额外完整qualified91 SDK源码冻结。根保留14包、运行库与应用源码，不是原2893输入的SDK冻结；维护Git树同样不能冒称原冻结。后续冻结明确的新隔离维护来源并重新完整资格，与现存91包比较API/ABI/PE和行为，不伪造旧SHA一致性。SDK仍持有独占重作业lane，根不并发启动编译、原生、窗口或性能任务。

后续SDK已提供候选 `OriginalAnalyticBoundaryContext.Project` / `OriginalAnalyticBoundaryProjection` 的具体记录签名，保留SourceOccurrenceIndex、源身份、实际椭圆getters、Phase、原始/native区间及全域误差。`drafts/OriginalProjectedConicProofReader.cs` 按该接口读取同一owner的记录，以调用方请求的投影frame独立校验，另有实际Cylinder及foreign owner拒绝测试草稿。新reader和该原生测试仍排除在local91构建之外，仅通过语法检查；待合格SDK包做真实消费者编译和native运行。SDK曾显式短时归还lane供上述29项数学检查，根结束并核对零作业后已明确交回，没有与SDK重作业并发。

`drafts/OriginalProjectedLineProofReader.cs` 补齐同一候选接口的直线消费：绑定原始line/trim/combined位置与投影owner；原始位置对world-line参数的缩放观测不被误作投影参数。实际复制原生曲线后读取完整degree1非有理BSpline的两pole、两knot、重数与权重，逐位核对owner getter及原始有限区间；独立检查全区间非零速度，再复用完整仿射系数投影证明。Cylinder测试草稿现在要求2条Line及2条Conic全部通过，未知类型不能continue丢行。**本轮只解析该reader及测试源码，零语法错误；未编译或调用新owner，也没有生产接入或新增通过计数。** SDK仍在独占vcpkg实际恢复阶段，根不并发重作业。

最终建边还要用现有 `GetEdgeCurveSnapshot` 检查实际BRep范围/方向，不能把传给 `ModelingBuilders.Edge` 的NativeFirst/Last当成最终范围证据。周期曲线可能被建边器规整；尚未证明的周期移位不能暗中接受。以上reader不替代该门禁或完整outer/hole/material验证。

后续SDK执行了真实source-linked friend消费者。attempt1首次编译发现本草稿误写 `CurveGeometryType.BSpline`，已改为SDK实际既有的 `BSplineCurve`；未给SDK添加别名或shim，原失败保留。fresh attempt2采用指定TestSDK17.14.1/xunit2.9.3/runner3.1.5，Release/Debug各 **3/3**：两项根reader原生测试（捕获/释放，以及完整Cylinder2Line+2Conic和foreign owner拒绝）加独立载荷身份测试。根独立核对7份实际源码、2份数学基底、各13新SDK托管DLL、完整84原生DLL和实际84模块路径/哈希，以及两份原始TRX和退出码；见[消费者预检证据](../capability-evidence/diagnostics/af-final87/sdk93-reader-precheck-verification.json)。这不是完整生产Kernel重建或应用接入。209份preparation输入中208份保持不变；唯一变化是SDK在测试结束后部署清理保护策略，新增6个protectedGroups。根重新核对原策略重建字节、变更后冻结字节、唯一JSON差异及原preparation SHA，已解释该非编译配置变化，未把209份写成全部未变；精确消费manifest与原preparation保持原样。

## 实际有限边和完整投影环域

新增候选消费源码 `OriginalProjectedFiniteEdge93` / `OriginalAnalyticProjectedDomain93`，仍排除在local91生产构建之外。Conic reader现在也复制真实原生ellipse并逐位核对中心、三轴、双半径、周期及基底范围。有限边使用认证的NativeFirst/Last建边，然后回读实际BRep家族、有限范围及原始方向；周期规整产生的范围变化仍拒绝，尚不接受未经证明的周期移位。

Wire组装没有承诺保留每条输入edge的TShape。最初以IsSame作跨构造对应的规则在真实Release8项中造成2项完整域失败，原始记录保留；**GetSubShapes自身保留explorer的TopoDS值，不能将其解释为深拷贝几何**，CreateWire原生实现也没有显式deep-copy，未对更精确的内部原因插桩。修正后独立读取每条实际BRep边的完整ellipse或degree1非有理BSpline基底，逐位比较所有轴/半径或pole/knot/权重/重数，并包含有限范围和方向。每个环要求唯一、穷尽的一对一完整表示对应；最终face还回读逐环分组、wire数、有效性和自交。该对应只证明生成的验证几何，不提供原模型历史或引用自动重绑定。

独立G任务 `af-projection-001` 使用固定401、实际候选93的13个托管与84个原生DLL及两份保留91数学基底，最终Release/Debug各 **9/9**，零失败/跳过及编译警告/错误。覆盖2Line+2Conic、非零canonical phase的oblique ellipse、实际范围/方向/半径篡改拒绝、完整Cylinder域、带洞平面84面积及取消输入不变。根重新核对215冻结输入、真实TRX/退出码、各15份托管载荷、84份磁盘及实际加载模块路径/哈希，见[有限投影专项](../capability-evidence/diagnostics/af-final87/finite-analytic-projection-verification.json)。首轮6过2失败、中间Release8过均保留；最终源码后仅精确更正identity归因注释，Roslyn非trivia等价，原回执/冻结字节不改。

这9项是边界构造专项，**没有重建生产Kernel、接收最终NuGet或通过原解析From27**。原生求值舍入、完整射线区域/分支、原生FromUntil材料以及生命周期仍需证明。SDK临时返还期间执行，根已确认零重进程并显式交回独占lane。完成登记与固定清理Plan已调用；手动清理锁在清单扫描前停止Plan，未执行生产删除或访问旧artifacts。

## 新候选接收工具与当前兼容证据

SDK目前保留Preview.93 / ABI1.125 / bridge0.140.0身份，Main原生Release/Debug已链接。根轻量核对了精确91的13个托管DLL调用新桥的两配置单位对照：各14条观察完全等于原91 oracle，包含有效单位精确bits、缺省及原错误反馈，dispose计数各2；新目录完整84 DLL的大小/哈希与manifest匹配，实际加载53模块的路径/哈希也匹配。这53只是该consumer的加载子集。两配置真实PE均41567，保留原41550导出并新增相同17项；这些不代替完整Runtime、新owner、Cold、包或应用验收。

旧 `sdk_package_evidence.inspect_packages` 的native62合同保持原样。新增 `sdk_delivery_package_evidence.inspect_delivery_packages` 要求调用者提供已独立认证的完整managed/native SHA256清单，逐包核对14个ID/精确版本/依赖、13个托管DLL以及完整原生集合；不以加载模块列表推断闭包，也不用简单把62换成84。检查全部包SHA、内容SHA、Windows大小写冲突及archive布局；返回通用native键和实际数量，不把84标作native62。父接收入口仍必须验证完整SDK资格、清单来源、ABI/版本、显式资源返还及消费者资格，helper本身不批准交付或切依赖。

[检查证据](../capability-evidence/diagnostics/af-final87/delivery-package-inspector-verification.json)：12个微小ZIP隔离测试通过，包括84完整集、53不能替代84、旧62门禁保持、篡改/缺失清单/浮动依赖/路径和大小写拒绝；另对实际保留91的14包/managed13/native62检查通过。**尚未检查或接收93最终NuGet包，生产仍91**。这批工作不运行SDK/native，不占用SDK独占编译时段。

SDK请求的两份exact general Line夹具已在tracked测试输入及G冻结快照找到，SHA分别为 `A84C63013177A7414EFD8D7A448048B1C9CCF8C072F3099A62811236612A11CB`（Bezier，764字节）和 `80C14A9AE1A13407480853B78AD67C7FD1EF7E535A7168FBFE982D57B7DD4115`（BSpline，794字节）。旧四类material.brep和作者原freeze/observations链未在根持久输入找到；已通知SDK独立重建新输入并执行，不能冒称恢复旧SHA或继承旧PASS。检查未访问旧artifacts。

SDK报告Main完整Release Runtime为2473执行、2454通过、19失败、零跳过；19项记录为 `BatchAUDesktopCapture.CaptureFrame` 的 `0x887A0027` DXGI Acquire超时；原日志未记录成功帧数，不能断言发生于首帧或一定为锁屏原因。原失败/原用例和预算保留，桌面状态确认后重验；尚未计为完整Runtime通过，也不属于用户延期的STEP24。SDK继续Cold及无桌面检查，应用保持91，等待完整SDK资格、最终14包及显式资源返还。

随后两项原CY变体按原断言/预算做了[定向取帧诊断](../capability-evidence/diagnostics/af-final87/sdk93-cy-first-acquire-diagnostic.json)：共5项，3份原生身份/buffer控制通过、2项CY失败、0跳过，退出1。根独立核对TRX/Acquire JSONL：两个CY均在session1的attempt1超时，成功取得和完成帧数均0，故仅本轮明确首次无帧；不能据此改写原19项阶段。本轮没有缓存图像可用，缓存协议没有替代像素验收。Default桌面、visible且未cloaked窗口及attached DISPLAY1只描述抽样软件状态，不证明物理亮屏或根因；84实际模块与保留完整清单及磁盘逐一匹配。相同条件下停止重复窗口，不运行完整矩阵；SDK继续独立的无桌面输入工具准备，完整资格仍未通过。

[SDK新组件复核](../capability-evidence/diagnostics/af-final87/sdk-bspline-native-codec-components-review.json)已由根核对：完整父体加实际生成增量、namespace-only隔离及所有包装/断言方法体保留，固定401两配置各32/32（原28+新4），真实参数化12组Theory的displayName与原方法、定义/执行/entry/codeBase/storage/程序集摘要耦合。首轮不完整父类/包重名及extern alias生成引用失败均保留。R/D实际affine/speed C++编译/链接/运行均零警告/错误；根重跑冻结exact Fraction/Cox/Bernstein数学审计，每配置8组getter、**合计34** closed leaves，真实C0错误span亦拒绝。97项selected-provider只是输入清单，未证明实际装载；真实C ABI→托管owner、whole-BSpline owner/lifetime、原命名空间产品构建及完整SDK93仍未通过。原From27与cap关联没有重验，应用仍91；根当前003全量运行期间SDK仅源码/轻元数据。

## 尚未完成的接入及验收

[实际端盖清点](../capability-evidence/diagnostics/af-final87/actual-cap-inventory-verification.json)已执行冻结source3，根独立核对218输入（212源/副本、6明确新写配置）、每配置453份记录、原3用例TRX/退出码及完整15managed/actual84。Release/Debug各3/3仅是诊断通过：Cylinder、Sphere各10结果面、四原输入均未变，捕获拒绝0、投影拒绝各7；原解析From27未重放，端盖关联仍UNPROVED。

Cylinder结果face8的两边真实适配为BSplineCurve/native6，owner行是一outer一hole、参数0..1、方向0/1，非seam/degenerate；当前Project整体报Unsupported original curve family。其他侧面发生Line/Conic塌缩，不能一并放开，也不能凭surface同族就证明Until cap。新增需求仅针对已观察6族，没有盲扩Bezier5或其他族。

既有SDK会话正按生成器维护输入准备显式`CaptureWithBSplineCoefficients`、原始`GetOriginalBSplineCoefficients(index)`及独立`ProjectWithBSplines`协议。名称属于源码方案，尚不可供生产使用。旧Capture/Project、Line/Conic API/wire和8192-word边界保持，新大载荷独立有界。在Copy/Transform前读取原degree、dense poles/Weight(i)、knots/mults、IsRational/periodic/closed、basis/trim/有限range及原Form位置链，再用独立clone原生getter逐位复核；不以IsRational推断丢掉weights。投影绑定同一owner全部occurrence、参数映射/误差及实际native getter，不拟合、采样、圆化或丢行，塌缩仍整体拒绝。BRep重载后不复用旧ID猜成员，不加应用PInvoke或手改生成输出。

SDK后续固定401[管理组合器专项](../capability-evidence/diagnostics/af-final87/bspline-managed-component-verification.json)已由根独立核对：Release/Debug编译零警告/错误、各12/12（新增4/父组件8），真实TRX名称、testId/executionId/definition/entry与实际测试程序集路径/SHA耦合。源码归档3594输入中3592逐字节匹配，2份恢复后的packages.lock仅序列化换行/BOM不同，规范化文本和依赖JSON相同、实际字节另行保留；13份既有维护输入与3个raw资源pin也已核对。四项新测试执行的是组合器和文本锚点/资源拒绝逻辑，**不是生成出的codec、托管包装层或C++ getter的编译/执行**，没有提供新原生API或Sdk93完整资格。独立投影、实际clone/错误/速度/生命周期及原From27仍待实现和实测；应用继续精确91。

后续冻结`261012a`的[七类Generator20专项](../capability-evidence/diagnostics/af-final87/sdk-bspline-managed20-verification.json)已由根独立核对：固定401两配置各20/20，编译零警告/错误；3644引用及真实TRX名称/次数/testId/executionId/definition/entry/codeBase与程序集摘要匹配。3621归档来源中3619字节相同，两份lock仅BOM/换行变化、规范化文本和依赖JSON相同并另保留实际字节。首轮managed3因31个NuGet本地化资源路径过长在复制阶段失败，未执行20测试；managed4缩短缓存路径后才通过，原失败保留。仍不是生成出的codec或新C++/API资格，SDK在限定组件窗口继续。

[源码栈复核](../capability-evidence/diagnostics/af-final87/sdk-bspline-source-stack-review.json)另核对affine/speed/whole-owner三份冻结回执的106来源副本与16证据摘要。完整owner保留旧Line/Conic分派、独立8拟议导出及所有原occurrence；塌缩或未证明行整体拒绝。闭knot-span速度证据只涉及实际getter系数的数学曲线，包含C0两侧，排除native evaluator舍入、C1、注入性和材料覆盖。当前codec只核对schema/分区及报告数值，并不独立重算叶片界或核对叶区间属于声明span；真实原生回执还须getter-based数值与period/span覆盖审计，已通知SDK。应用原解析From27与cap关联仍未证明，不能据此删除守卫。

- 独立G快照af-direct-001已使用local91、稳定SDK10.0.402完成Release测试项目及依赖编译，零警告/错误；数学专项实际36/36通过，零失败/跳过。这些不是原解析27生命周期或原严格STEP延期24项。覆盖完整区域、Near/Far、反向方向、原始Form/尺度、轴向圆柱、相切/平行/奇异、不确定矩阵、局部通过但整体交叉、端盖错分支、sqrt二进制极值、闭合端点误导、投影退化及参数相位变化。
- 5个相关C#文件已用PowerShell实际加载的Roslyn做纯语法解析，零语法错误；没有创建Compilation、语义绑定或执行代码。首次显式加载另一个SDK的Roslyn遇到程序集身份冲突，已记录并改用宿主已加载的解析器，不能把该检查写成.NET10构建或测试通过。
- 本轮变更的5个文件另做了新一轮纯语法解析；初轮新增测试的 `from with` 被解析为查询表达式，已改名后重新解析零错误。源码哈希、未运行项目及精确有理数参考记录见[本轮源码检查点](../capability-evidence/diagnostics/af-final87/analytic-domain-boundary-source-checkpoint.json)。
- 生产 `OcctFiniteSpanExtrusion` / `FiniteFromUntilNativeCandidate91` 已增加可选私有partial接缝和具备完整职责的限制面策略。local91没有解析策略实现，编译器移除可选调用，原系数取得、注入性、顺序、原生构造、整块材料/端盖和输入不变检查继续执行。未来策略必须提供完整来源检查、投影、顺序和端盖分支证明，不能以默认空实现绕过。原生材料仍只有原FromUntil构造路径，不能宣称解析From27已修复通过。
- 同一Release402快照完成现有From/Until和通用曲面142/142回归，零失败/跳过；48个产品场景含36个成功生命周期与12个原子拒绝。实际testhost62原生模块路径/哈希及输出managed13均已逐包核对，完整证据/重放输入在持久目录，见[检查摘要](../capability-evidence/diagnostics/artifact-retention/direct-g-verification.json)。这只证明当前通用路径的补充回归，不代验未来解析策略或固定401两配置全量。
- SDK消费草稿增加原始analytic+boundary owner读取、原conic完整occurrence/trim/位置参数观测绑定，以及真实Cylinder owner的未来原生测试源码；均未加入local91构建。新增7文件已纯语法解析零错误；该检查不证明未来API语义或原生资格。
- 还需独立接收合格的原始owner API、本地NuGet及精确运行库；接入完整有限trim投影、所有洞/岛的材料覆盖、原生FromUntil、端盖所属分支、输入不变性和文档生命周期。数学Far支持不等于当前命令的Far已开放。
- 原27夹具、原窗口矩阵、完整回归、原预算模型和性能验收仍须恢复后执行。手动删除可能移除其原始载荷，不能仅按旧回执重造同SHA或冒称已原样恢复。
- 上一源码检查点已调用固定清理Plan，在手动锁处停止；本轮独立G构建不解除清理锁。物理G根现已初始化，旧入口未访问或联接，没有生产删除。完成检查点继续调用Plan并记录守卫结果，不将其写成宿主审批拒绝或实际清理。

A–F范围不变，只有原严格STEP精确24项和G延期；本页源码检查点不构成D批或A–F完成。
# 2026-10-29 当前接入核对

当前109.2生产源码仍未实现`TryConfirmOriginalAnalyticSpanLimit`和
`TryCreateAnalyticLimitDomainProof`两个可选接入点，默认路径继续执行原始系数守卫。
原解析From27仍未接入并取得通过；Near18、局部数学证明、端盖清点及旧组件结果不能替代它。

早期候选在真实Cylinder端盖观察到native6 BSpline边界，旧Project整体拒绝。
根已重核当前合格14个包和全部13份托管载荷字节；三种拟议准确方法名
`CaptureWithBSplineCoefficients`、`GetOriginalBSplineCoefficients`、`ProjectWithBSplines`
均不在这13份托管DLL的UTF8名称中。这排除准确名称的声明，**不排除不同名称的等价API**；
仅凭XML文档缺项不能判断API缺失，等价能力及最小生成器交付已请OcctSharp会话核对。

接入仍须证明原始degree/poles/全部weights/knots/multiplicities、周期/闭合/range、
真实Form/位置链，以及全部occurrence、参数映射、分支、孔岛与材料覆盖。
不能靠同类曲面、近似投影、放开系数守卫或去掉原断言接收结果。
当前无编译/原生执行或From27通过声明；下列旧记录保留各自来源，不作为109的新资格。

