# 打开模型与视口显示反馈（2026-10-16）

## 当前状态

本轮新增反馈优先级：PCB STEP 正常打开后视口空白及重复错误，其次是 X-Ray 显示模式与打开文件筛选重复。A–F 仍未全部完成；正常显示故障不属于用户暂缓的原 24 项严格 STEP 测试。

| 项目 | 已确认/已实现 | 尚未完成 |
|---|---|---|
| 打开筛选重复 | `CadFileDialogs.OpenDocument` 曾拼接四份完整筛选：Cadoryx 两次、“所有文件”四次。改用单一组合资源；中/英/日资源静态核对均为 Cadoryx、STEP、IGES、所有文件四个唯一选项；004已完成双配置编译 | 实际文件对话框验收 |
| X-Ray | 增加 `CadDisplayMode.XRay`、功能区按钮、中/英/日标签与 `DISPLAY XRAY`。模型显示采用双面半透明着色；选择项使用橙色。退出时通过合格91的`RefreshStyles`恢复共享来源外观，再重新应用文档材质/贴图。新建与渐进提交共用该逻辑；004命令/视图状态测试已通过，不写文档几何或历史 | 实际透明排序、选中反馈、恢复材质与窗口画面尚未验收。当前实现不是已证实与 ODA 完全一致的视觉效果 |
| PCB STEP 空白 | 原文件已定位且哈希固定。实际原生诊断确认5个没有边界的无限平面导致网格完整性失败；后三个产品原始XY包围盒达±1e100。004已实现有限显示范围元数据、geometry3迁移和相机消费者 | 生成器修复的实际生成/原生与公开消费者资格、新载荷和原生范围检查器接入、原文件窗口重验。旧文件迁移保留unknown，不捏造有限范围；不能仅去掉断言、跳过产品或捕获错误后宣称模型完整 |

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
