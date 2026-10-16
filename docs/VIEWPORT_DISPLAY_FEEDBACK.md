# 打开模型与视口显示反馈（2026-10-16）

## 当前状态

本轮新增反馈优先级：PCB STEP 正常打开后视口空白及重复错误，其次是 X-Ray 显示模式与打开文件筛选重复。A–F 仍未全部完成；正常显示故障不属于用户暂缓的原 24 项严格 STEP 测试。

| 项目 | 已确认/已实现 | 尚未完成 |
|---|---|---|
| 打开筛选重复 | `CadFileDialogs.OpenDocument` 曾拼接四份完整筛选：Cadoryx 两次、“所有文件”四次。改用单一组合资源；中/英/日资源静态核对均为 Cadoryx、STEP、IGES、所有文件四个唯一选项 | 本轮应用编译和实际文件对话框验收 |
| X-Ray | 增加 `CadDisplayMode.XRay`、功能区按钮、中/英/日标签与 `DISPLAY XRAY`。模型显示采用双面半透明着色；选择项使用橙色。退出时恢复来源外观，再重新应用文档材质/贴图。新建与渐进提交的 presentation 共用该逻辑；不写文档几何或历史 | 新增命令/视图状态测试尚未运行；实际透明排序、选中反馈、恢复材质与窗口画面尚未验收。当前实现不是已证实与 ODA 完全一致的视觉效果 |
| PCB STEP 空白 | 原文件已定位且哈希固定。用户截图中的树已生成；原生错误精确定位到生成器维护的 `PrepareOwnedSourceMesh`：`!operation->IsDone() || !IsTriangulated(shape)`。单个来源创建失败会使本轮场景提交失败；shared wireframe 也先经过此检查 | 实际原生复现、具体失败面与状态、生成器修复、新载荷接入及原文件窗口重验。不能仅去掉断言、跳过产品或捕获错误后宣称模型完整 |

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

`af-viewport-feedback-002` 的源码和精确 14 个 local91 包已冻结到 G 盘独立输入；尚未编译。001仅完成资源静态核对和ResGen生成后由002替代，未启动应用编译；002修正了功能区62px高度内的布局，并在显示切换回滚前保留图形故障观察。此前 `af-feedback-007` 的全部 54 项目 Release/Debug 编译零警告/错误、原 435 加新 2 项专项各 437/437 通过，只覆盖旧冻结来源的 Build/Focused。该结果不覆盖本轮 X-Ray、筛选修订或 PCB 修复，也不是全量/模型/窗口验收。

后续按以下顺序记录实际结果：

1. PCB 原生诊断得到每个真实产品的面数、缺网格面、三角形数、`IsDone`、`GetStatusFlags` 与精确抽样参数；必要时另跑逐面诊断，保留第一次失败。修复走 OcctSharp 维护的生成器模板与正常资格流程。
2. 新应用候选编译与命令测试；运行 X-Ray → Wireframe → X-Ray → Shaded，确认文档快照/历史未改变、事件和显示状态一致、非法模式拒绝。
3. 实际窗口用原 PCB 文件打开；核对四产品可见性、正常着色/线框、内部结构、首帧显示以及无重复失败弹窗。若有真实局部网格损失，必须明确显示损失，不能算完整模型通过。
4. X-Ray 检查已有材质、前后面、贴图与透明度恢复；覆盖来源面颜色/隐藏面、选择/取消选择、新场景、渐进加载、分屏与图形恢复。需要查看真实渲染结果，命令测试不能代替。
5. 中/英/日实际打开对话框各只有四项；验证三个扩展组仍可选择对应文件。

所有新输入和输出直接放受控 G 盘；不访问用户正在删除的旧 artifacts。当前手动锁拒绝清理 Plan，未执行 Verify/Apply 或生产删除。
