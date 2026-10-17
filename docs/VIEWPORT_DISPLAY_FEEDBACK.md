# 打开模型与视口显示反馈（2026-10-16）

## 当前状态

X射线后续004实际验证已完成：[新证据](../capability-evidence/diagnostics/af-final87/direct-xray94-readability-verification.json)包含两配置54项目零警告/错误、各531专项及原526保留，1714源中只有外观文件改变。窗口002对保存的四产品PCB实际观察更清楚的板体/孔边和选择高亮，聚焦视口后Escape清除选择、切回着色恢复原色。4张完整JPEG已解码查看；未进行与ODA视觉比对，也不代替用户最终质量认可。55根装配输入的54空产品仍未修复；SDK已取得单独七进程stock-only诊断资源，根不并行构建或运行原生作业。

用户后续反馈：当前X射线透明度过高、难以辨认，此视觉质量未验收；另一个输入 `C:\Users\yoiri\Downloads\ArduinoUnoRev3PCB (2).step`（6,336,037字节，SHA256 `F6D751B50DF58CE316AE4C7624678F17AA89621D42CFB495373ADBEB5A6330C5`）截图显示55实例但仅板体可见，正在独立诊断。它与下文四产品原文件不同，原文件通过不覆盖该装配输入；不得据此宣布STEP零部件问题全部修复。

已独立复现的[SDK94读取结果](../capability-evidence/diagnostics/af-final87/pcb-components94-reproduction.json)：默认`ReadExchange`和`ReadStep(ReadColors:false)`各自返回55个自由根，Board为177面，其余54个产品均零顶点/边/面、空compound且`IsAssembly=false`；各自实际62原生路径/哈希匹配、无Windhawk。首轮诊断器直接读取空形状bounds而退出1，失败保留；后两轮只在诊断器中记录每个bounds异常后继续遍历，没有改生产读取行为。原STEP文本含143产品/143产品定义/142 NAUO装配关系/204实体/3546面，没有OFFSET_CURVE_3D；这不是“源文件只有名称”的证据，也不能把原生读空解释成视口隐藏。现有SDK会话在查stock转移/读取参数/表示关系，尚未完成原生对照及修复。

X射线源码已将默认不透明度由`.22`提高到`.6`，选中由`.45`到`.82`，底色由`(.45,.65,.8)`加深为`(.32,.5,.66)`；双面透明和源样式恢复路径保持。新004两配置构建中，实际画面须重新检查，旧531通过不能代替这个新源码的验收。

2026-10-17：开发SDK94已接入，原始PCB在当前003实际窗口显示正常，并完成保存/关闭/重开。Release/Debug各531专项通过；完整回归及完整SDK交付未完成。下述窗口结论只覆盖本次原文件、当前视角与操作，不能代替完整材质/透明排序矩阵或宣称与ODA一致。[证据](../capability-evidence/diagnostics/af-final87/direct-pcb94-app-checkpoint-verification.json)。

本轮新增反馈优先级：PCB STEP 正常打开后视口空白及重复错误，其次是 X-Ray 显示模式与打开文件筛选重复。A–F 仍未全部完成；正常显示故障不属于用户暂缓的原 24 项严格 STEP 测试。

| 项目 | 已确认/已实现 | 尚未完成 |
|---|---|---|
| 打开筛选重复 | 单一组合资源提供Cadoryx、STEP、IGES、所有文件四个唯一选项；实际中文文件对话框菜单已观察并保留完整截图 | 英文/日文实际系统对话框未逐个验收，资源静态检查已保留 |
| X-Ray | 双面半透明显示、功能区按钮和`DISPLAY XRAY`已实现；实际PCB半透明、选择高亮、切回着色并Escape取消选择后原色恢复均已观察。切换不编辑几何/历史的命令测试通过 | 完整透明排序、纹理/PBR矩阵、其他模型及与ODA的视觉对照仍未完成 |
| PCB STEP 空白 | SDK生成器修复按新开发身份94接入；`StoreShape`保存原始物理bounds，另复制有限显示范围并计入BoundsMs。四产品全部保留；原STEP实际窗口正常显示，保存/关闭至零资产/重开副本正常 | 当前003完整回归、大模型性能和完整SDK门禁仍待运行。旧文件迁移保留unknown，不捏造有限范围 |

## SDK94应用检查点

- SDK14包、托管13、原生62的精确摘要已接收，使用G盘持久开发feed；这是用户允许的开发期本地NuGet，没有公共发布或完整SDK交付声明。
- 新应用003的固定.NET10.0.401、54项目两配置构建均零警告/错误；发现各7511，28类专项各531通过、零失败/跳过。原526名称/次数全部保留，新增5例覆盖有限体、纯无限面、有限/无限混合、真实空布尔结果和live-null拒绝，资产释放断言保持。
- 前驱002的空夹具错误把null形状当成空布尔结果，另原生采样器误固定旧准备摘要，失败TRX/日志均保留；003用不相交实体的Common结果验证真正空结果，另单独验证null拒绝，并固定003自身采样输入，没有放宽显示策略。
- 实际窗口使用003 Release输出；原输入SHA仍为下文`6FE5...`，实际原生62全量路径/摘要匹配，无Windhawk。捕获消息中没有Error/Warning；四实例、五定义与五资产正常，关闭至零资产来自状态栏观察，不冒充完整进程生命周期插桩。
- 完整窗口截图来自Computer Use，传输编码为JPEG，已全部解码并人工查看；没有宣称PNG无损逐像素一致。UIA把同一文件对话框同时列于直属和owner分支，审计分别检查两个相同索引的四项列表；首轮审计错误按单列表计算，原审计脚本保留，修正只影响审计器。
- 验收副本：`G:\proCache\Cadoryx\persistent\af-pcb-window-001\pcb.cadoryx`。重放应从精确14包和保留源码重新构建003；不能依赖未来可能被清理的build。旧artifacts未访问、自动清理仍锁定。

此前SDK接续过程及失败记录如下，时间较早的“仍91/未接收”不覆盖上述新检查点。

## 原始 PCB 输入

- 文件：`C:\Users\yoiri\Downloads\2ArduinoUnoRev3PCB.step`
- 长度：8,717,902 bytes。
- SHA256：`6FE5EB2FEF630DB6CF88327DE46525088D301D179682E2E4FD391EA1CEC42F76`。
- SDK 会话静态解析：4 个产品、963 个 `ADVANCED_FACE`。Board 为 360 面闭壳实体；TopElectric、BottomElectric、TopSilk 分别为 194、119、290 个单面开壳。此为 STEP 文本结构证据，不是 OCCT 实际读取/三角化通过；不能将本文件诊断成“整体没有面”。
- 原生诊断的独立授权：`.local/sdk-coordination/pcb-mesh-diagnostic-grant-001.json`，SHA256 `8F0FBCF439AC3F757B8E2C1895F81F1F548F429E0310631ACACEA2F4A3757C31`。要求原输入、同读取参数/抽样参数、serial 与 owned parallel 独立副本对比、真实模块/退出记录及失败面边界。SDK 生成器变更须另存冻结来源，不能覆盖现有候选。

## 原文件的实际原生诊断

[独立接收结果](../capability-evidence/diagnostics/af-final87/direct-pcb-mesh-diagnostic-reception-verification.json)：诊断程序自然退出0，实际通过原生62模块的路径/哈希核对，未观察到Windhawk模块。真实Preview.91公开读取入口完成ReadStep及BinXCAF保存/关闭/重开；private mesh helper为当前维护源码，未证明它与历史91源码逐字节一致，也没有执行公共viewer Compute/窗口画面验收。

实际OCCT读取产生966个面（与静态STEP计数963区分）：Board360、TopElectric195、BottomElectric121、TopSilk290。四个独立网格路径均得到961个有网格面/93,049个三角形；TopElectric缺1、BottomElectric缺1、TopSilk缺3。串行/并行结果相同，普通factory均IsDone=true，后三者status=4（IMeshData_Failure）。5个缺失面均为无边的平面，UV范围为两向±2e100，报告面积8e100；其BRepCheck有效不代表存在有限显示区域。没有证据把故障归因于并行竞争。维护helper在三个薄面产品上抛出截图同文错误，原厂Tessellate阶段不抛此错误，但仍没有这5个网格。

所有原始public BRep及每个网格副本的源BRep均保持原字节。此接收仅确认诊断事实：尚未修改生成器、接入合格新包或证明原文件能在实际窗口显示。下一步明确区分无边界无限平面与必须生成网格的有限面，并检查bounds/FitAll；不能笼统按无边或面积大跳过有限面。

## 本轮验证边界与后续验收

### 原生修复的实际结果

2026-10-17 接续：[execution5 独立接收](../capability-evidence/diagnostics/af-final87/sdk-pcb-execution5-verification.json)已核对新原生 bridge `21952F7C`。原 27 项托管专项全部通过（保留上一轮失败及原名称/次数）；原生复制 14、单位 8、网格策略 9、公开范围 6 和原 PCB 四产品均通过各自执行与实际模块检查。Generator Release/Debug 各 516/516；所有物理托管模块、facade 和 solution 的 Release 编译退出 0。新精度分支保留 checked96 校验，仅精确均匀对角矩阵使用 OCCT SetScale/SetTranslationPart，四项 stock 对照通过。

此结果是相关 Main 无窗口资格，完整 Runtime/Debug/Cold、独立包消费者与原 PCB 应用窗口仍未完成。已从原始归档与受审生成器修复重建新的两份 3747 文件来源，预留开发身份 `8.0.1-preview.94.cadoryx.pcb.1` / ABI 1.126 / bridge 0.141.0，Release 原生/全部托管模块/facade/solution 构建已通过，Generator 双配置各516/516，原27托管及原生复制14/范围6/原PCB功能执行正常；14个新包已生成且字节和闭合依赖已核对，公开API对91为+398/-0、原生导出+20/-0。但新进程均观察到 Windhawk DLL：dotnet 和独立 apphost 两个消费者被严格环境条件拒绝。此前功能退出0不等于当前干净环境资格通过；失败与注入路径均保留。已询问用户能否临时停止并在验收后恢复Windhawk；未执行服务改动，未接收新包为可切换依赖，应用仍 Preview.91。接收工具新增显式开发包入口，必须核对受固定摘要保护的接收回执、14 包/托管13/原生62、运行时及锁文件；7 项新边界测试、原 12 项包检查工具测试通过。C# 消费者状态标签的兼容调整尚待新应用构建。旧 artifacts 未访问，Plan 在手动锁处拒绝，未删除。

[原PCB公开读取与当前helper](../capability-evidence/diagnostics/af-final87/sdk-pcb-native-runtime-verification.json)已在旧91、新生成bridge两独立进程中通过。4个产品966面保持，961个有限面生成93049个三角形；5个缺网格面逐一证明是exact Geom_Plane、无wire/edge/vertex、原始及face UV两向±2e100。helper无异常，所需有限部分cache fresh、第二次不重网格；原BRep、Free标志、样式、位置和物理bounds保持。新公开API返回有限显示范围，原三薄层±1e100物理bounds不改写。

[9项策略](../capability-evidence/diagnostics/af-final87/sdk-pcb-native-policy9-verification.json)和[公开C ABI 6类用例](../capability-evidence/diagnostics/af-final87/sdk-presentation-bounds-native6-verification.json)均实际通过，后者独立PID29436有自身before/after真实62模块采样。原生Release库实际链接成功，41570 exports，保留两条上游弃用警告；不是零warning的原生构建。完整managed/Debug/Cold、包和公开viewer/window仍未完成。

托管编译首次发现原copy模板缺`#nullable enable`并保留失败；维护模板修复的22项工具/source检查通过，新来源重新生成/编译，不能把这些源码检查记成托管已通过。SDK持续scope004允许在原unit/copy+PCB范围内连续处理必要生成器修复，每次新来源先固定manifest、保留旧失败；原完整门禁和测试断言保持。应用仍91，原PCB实际窗口未重验。

[修正后的完整Generator双配置](../capability-evidence/diagnostics/af-final87/sdk-pcb-generator-both516-verification.json)已实际通过：各516/516、零失败/跳过、零编译警告/错误。根独立核对原516名称/次数、全部TRX定义/执行/入口和实际测试DLL，以及两份冻结的469项Generator与测试源码。该阶段已完成，不代表正常生成、原生9/6、PCB画面或完整SDK资格通过；SDK继续执行这些门禁。

[首轮实际Generator失败](../capability-evidence/diagnostics/af-final87/sdk-pcb-generator-first-failure-verification.json)已独立验证：Release编译零警告/错误，516项中514通过、2失败，原先模板哈希未同步被严格保护拒绝；Debug/AST/native尚未运行。失败来源和TRX保留。[维护契约最小修复](../capability-evidence/diagnostics/af-final87/sdk-pcb-template-admission-source-verification.json)只更新owned mesh那一行的模板摘要，历史来源摘要与原516项测试源码保持；13项freezer加6项源码/facade检查通过。新scope003使用新pf2来源，重新执行完整516两配置后再推进，不修改原失败来源。

[新版修复源码独立接收](../capability-evidence/diagnostics/af-final87/sdk-pcb-free-flag-source-reception-verification.json)核对3736份归档，按原完整unit/copy基线重建3746份候选来源，原419份清单内生成文件、profile和reader保持。15项源码工具测试通过。网格检查已改用located/oriented形状值列表，避免`TopoDS_Builder::Add`修改共享`Free`标志；原7项原生策略保留，新增共享状态/位置和自由边缓存2项反例。这里记录的是源码接收，9项原生策略、6类bounds C ABI、3项managed bounds及原完整unit/copy交付仍须实际执行。新scope002已明确交给SDK独占重作业；不启动可见窗口/输入，准备好后先提示用户。生产未切包。

当前[004检查点](../capability-evidence/diagnostics/af-final87/direct-viewport004-checkpoint-verification.json)的1708源码和14个精确local91包已独立核对；全部54项目Release/Debug编译零警告/错误，各7506项发现保留原7496，各526项专项通过、零失败/跳过，保留原437。004新增的X-Ray命令测试及7项有限范围/相机/存储测试已执行；不是全量、模型、窗口或PCB显示验收。001/002/003均以源码检查范围完成后被后续来源替代，没有借用004结果声称它们执行了构建。

后续按以下顺序记录实际结果：

1. PCB 原生诊断得到每个真实产品的面数、缺网格面、三角形数、`IsDone`、`GetStatusFlags` 与精确抽样参数；必要时另跑逐面诊断，保留第一次失败。修复走 OcctSharp 维护的生成器模板与正常资格流程。
2. 新应用候选编译与命令测试；运行 X-Ray → Wireframe → X-Ray → Shaded，确认文档快照/历史未改变、事件和显示状态一致、非法模式拒绝。
3. 实际窗口用原 PCB 文件打开；核对四产品可见性、正常着色/线框、内部结构、首帧显示以及无重复失败弹窗。若有真实局部网格损失，必须明确显示损失，不能算完整模型通过。
4. X-Ray 检查已有材质、前后面、贴图与透明度恢复；覆盖来源面颜色/隐藏面、选择/取消选择、新场景、渐进加载、分屏与图形恢复。需要查看真实渲染结果，命令测试不能代替。
5. 中/英/日实际打开对话框各只有四项；验证三个扩展组仍可选择对应文件。

所有新输入和输出直接放受控 G 盘；不访问用户正在删除的旧 artifacts。当前手动锁拒绝清理 Plan，未执行 Verify/Apply 或生产删除。
