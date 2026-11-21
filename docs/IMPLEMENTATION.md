# 当前实现与开发入口

当前总览和未完成清单见[进度汇总](STATUS.md)；下方带日期/旧写出版本的 H2、M2、M4 段落保留阶段历史，不代表 2026-09-27 的当前能力或包版本。

2026-09-23 M2-V5 给视口鼠标 Extrude／Revolve 增加实时 OCCT 半透明形体：冻结轮廓与关联草图共用现有配方解析，按约 40 ms 更新；点击后仍由隔离内核生成正式预览，确认前不提交或分配文档资产。锁定 NuGet 的独立消费探针已验证轮廓面拉伸／旋转，见 [视口鼠标建模](VIEWPORT_CONSTRUCTION.md)和[能力核查](OCCT_CAPABILITY_AUDIT.md)。

2026-09-23 H2-C1 增加 `HistoryQuery` 不可变诊断定义、命令、独立 MessagePack 节和统一风格窗口，见 [历史诊断查询](HISTORY_QUERIES.md)；H2-C2 加入跨特征精确边绑定、圆角、过期传播与显式重选，当时写出 0.4.7，见 [跨特征绑定](HISTORY_FEATURE_BINDINGS.md)。以下 H2-B2/B1 记录保留当时的版本与能力边界。

M2-V1 增加 XY 工作网格与鼠标创建：视口相机射线定位起点，Box/Cylinder 通过底面与高度点击更新半透明原生预览，Extrude/Revolve 通过移动确定距离／角度。当前 Box/Cylinder 第三次点击在隔离计算成功后自动提交；Extrude/Revolve 仍进入隔离候选并等待确认。网格现为文档设置，底部状态栏编辑并随 document v8 保存；见 [视口鼠标建模](VIEWPORT_CONSTRUCTION.md)。

H2-B2：OcctSharp.BooleanHistoryModeling 提供同次布尔逐源关系，Cadoryx 经复制及 BRep 重载校验后发布证据，直接 Box → 布尔后继可诊断追踪。消费本地包 `8.0.1-preview.28.cadoryx.h2b2.2`，文件写出版本 0.4.5，history v2 不变；见 [布尔历史](BOOLEAN_HISTORY.md)。以下保留先前阶段背景。

H2-B1 当时：TopologyHistory 支持多输入参数，BooleanCommand 原子接收内核证据，history 文件节升级为 v2，应用写出版本 0.4.4。当时真实 Boolean 历史尚未接入生产解析；H2-B2 后已接入。该阶段协议、迁移和测试边界见 [MULTI_INPUT_HISTORY](MULTI_INPUT_HISTORY.md)。

M4-T1-H2-A 在同一存储写读链上增加 BrepDirectionRoundtrip 的限定单位轴舍入校验，写出 axis-v2 历史并保留旧 v1 可读；未通过的模型仍无映射。旋转重算／旧文件和真实布尔拆分能力边界见 [HISTORY_ROTATION](HISTORY_ROTATION.md)。八节协议及 NuGet 版本不变。

M4-T1-H1 新增 Db/TopologyHistory、Kernel.Occt/OcctLocalHistory 与 OcctHistoryResolver、Editor/TopologyHistoryInspection 和 IO/HistorySections。局部算法在同次调用捕获证据，严格校验 BRep 重载对应后才开放诊断解析；不通过者仍建模但不提供映射。八节持久化和后续门禁见 [算法历史](TOPOLOGY_HISTORY.md)。

当前入口核对：2026-09-27。更长期的目标与环境门禁见[进度汇总](STATUS.md)和[路线图](ROADMAP.md)。

## 模块与主要入口

| 模块 | 核心文件 | 实际职责 |
|---|---|---|
| Db | Identity、Geometry、Model、Features、Sketches、DocumentSnapshot、OccurrencePlacement、EngineeringReview、BillOfMaterials | 强类型 ID、双精度刚体变换、不可变业务图、草图/装配/审阅数据、实例路径与派生 BOM |
| Kernel.Abstractions | Assets、KernelContracts、RecoveryContracts、Delivery | 内容寻址资产、引用租约、几何/交换/存储、恢复与交付契约 |
| Kernel.Occt | OcctGeometryKernel、OcctGeometryBridge | 固定 OcctSharp NuGet、全局串行原生任务、BRep/XDE 适配 |
| Sketching | ManagedSketchConstraintSolver、SketchEquationSystem、SketchSolveContracts | 13 种约束、解析导数/阻尼 SVD、局部 DOF、冗余/冲突与预算；纯托管 |
| Commands | DocumentCommands、RecomputeCommand、ResourceCommands、SketchCommands | 候选状态、归属与锁定检查、基础建模/布尔、属性与资源修改、位姿、依赖闭包重算、草图求解后提交 |
| Editor | DocumentSession、Workspace、Selection、SketchDraft、DocumentRecoveryService | Dispatcher 提交、代际检查、精确历史、草稿几何/历史、保存点、恢复协调和关闭排空 |
| IO | CadDocumentStorage、EngineeringReviewSections、TechnicalDrawingSections、DocumentDeliveryService、EngineeringReport、TechnicalDrawingPdf、SectionMigrations、AssetCatalog、CadRecoveryStore | 十三节 MessagePack、旧格式迁移、按需几何资产、审阅及图纸数据、BOM/HTML/ZIP/PDF 交付、完整性/限额和原子替换 |
| Rendering | Scene、CadCamera | 托管场景、实例路径、最终世界变换和可见性 |
| Rendering.Occt | OcctViewport | 独立 native 显示资产、候选场景替换、选取与照明 |
| ViewModels | MainWindowViewModel、CadDocumentViewModel、DocumentReviewViewModel、DeliveryViewModel、SketchEditorViewModel、Toolboxes | 多文档命令路由、草图/装配/审阅、BOM 预览、交付选项、树/属性与恢复入口 |
| WPF | App、MainWindow、OcctViewportHost、DeliveryWindow、SketchEditorWindow、CadFileDialogs、RecoveryHost、DialogService | DI、停靠、Win32 宿主、MetroWindow、DialogHost 内容、通知、快捷键与定时恢复保护 |
| Tests | Domain / Kernel / Storage / MessagePackStorage / Export / ToolSession / Recovery / DocumentResources / SketchSolver / SketchCommand / SketchStorage | 领域、并发/租约、真实几何、草图求解/命令/存储、资源/位姿、格式、预览与恢复回归 |

## 数据流与生命周期

1. 业务操作捕获不可变快照和输入资产租约；内核从 BRep 字节读取独立形状。
2. 原生结果写成新资产，形成 PreparedDocumentEdit，尚不改变文档。
3. 参数预览将候选完整场景显示为预览，支持删除/空布尔结果和装配实例放置。确认后复用已计算结果；取消释放暂存资产。
4. Session 在所属 Dispatcher 验证 Generation，再提交新 StateId 和历史。Undo/Redo 恢复精确快照，绝不重跑算法。
5. UI Viewer 独立加载显示形状，资源按几何修订复用；新场景准备成功后才替换旧展示。切换标签保留相机和显示模式。
6. 关闭先禁用新操作、处理保存/放弃/取消、等待正在准备的工具结束，通过 Detaching 立即销毁视口，再释放会话；不等待 WPF 的延迟 Unloaded。标签 ID 与持久 DocumentId 分离。

新文档默认未保存。IsDirty 比较 StateId 与保存点；Generation 只增不减。异步保存只标记捕获的状态已保存，期间的新编辑仍保持脏状态。历史默认 50 条及 512 MiB 额外唯一资产预算；提交/撤销/重做/应用预算时裁剪最旧 undo，再裁剪最远 redo。模型树提供本会话限额和清空入口，不修改文档状态或保存点。计量排除当前引用资产，不等于进程内存。模型树检索与世界包围测量的实现与边界见 [M6_WORKSPACE_TOOLS.md](M6_WORKSPACE_TOOLS.md)。

空结果特征仍保留输出 BodyId 与 BodyOutputMetadata；恢复成非空时使用同一个业务体身份、名称、外观、图层和材质。旧文件未包含该可选信息时使用明确缺省值。

## MessagePack 选择与兼容边界

采用 MessagePack NuGet：数值和记录数组紧凑、类型契约明确，C# 工具链成熟。M3-V 已测量当时五节实现的共享实例、25 MB BRep 和 128 MiB 扩展载荷；M4-S1 未重跑六节性能基准，也没有做与 JSON 的同条件性能比较，不能据此宣称固定倍数提升。详见 [格式演进与基准](FORMAT_EVOLUTION.md)。

- 清单保留 JSON，便于诊断；当前十二个业务节使用数字键 DTO；精确 BRep/XDE 不进入反射对象图序列化。
- 当前 containerVersion=1、assetCatalogVersion=1、applicationVersion=0.7.0；features v20、document v20、structure v3、presentation/history/feature-bindings v2、sketches v6、geometry/topology/history-queries/external-parts/engineering-review/drawings v1，均为 MessagePack。document v16→v17 引入工程审阅；桌面存储延迟解压几何，首次使用前验证 payload，保存仍全量验证，见 [M6 收尾](M6_COMPLETION.md)。旧四节 v1/json → v2/messagepack → 提取共享 geometry 表；document v2 → v3 建立空 sketches 表；再迁移 sketches v1→v2、v2→v3 和 features v3→v4，明确草图修订与可选特征引用；document v3→v4 初始化 topology v1，document v4→v5 初始化 history v1，再经 history v1→v2 明确来源参数表；document v5→v6 初始化空 history-queries v1，v6→v7 初始化空 feature-bindings v1，v7→v8 补入默认文档网格；v8→v10 补默认天空渐变，v9→v10 保留单色两端，v10→v11 补默认原点坐标轴，v11→v12 补默认 XY 工作平面及零偏移；features v5→v6 保留原字节并使旧记录的过期位默认为 false，v6→v7 对旧六数字局部配方补第七项 0，v7→v8 补附加边掩码与终点半径 0，v8→v9 为旧绑定圆角补恒定半径模式，v9→v10 保留配方并开放绑定倒角，v10→v11 增加显式单圆关联拉伸，v11→v12 增加明确选择的完整圆孔，v12→v13 增加多边形孔，v13→v14 增加三点圆弧拉伸，v14→v15 增加单圆弧混合闭环，v15→v16 增加多圆弧及曲线孔，v16→v17 增加单层岛屿，v17→v18 增加二次 Bézier 区域；feature-bindings v1→v2 补精确边/面槽位；sketches v2→v3 增加切线与角度约束白名单，v3→v4 保存三点圆弧实体，v4→v5 保存二次 Bézier 实体。
- document v12→v13 在现有文档节内增加装配关系表，旧文件获得空表；v13→v14 为关系追加两个可选局部轴字段。features v18→v19 与 sketches v5→v6 增加受限三次 B 样条区域和草图实体。详细范围见 [M5 装配关系](M5_ASSEMBLY_RELATIONS.md)、[M5 轴关系](M5_AXIS_RELATIONS.md)与[三次 B 样条](CUBIC_SPLINE_AND_FILE_FAULTS.md)。
- M9 的 document v17→v18 保存自由工作平面刚体变换；features v19→v20 保存混合 Bézier／样条段、样条孔及递归孔岛引用。旧格式显式迁移且拒绝新字段伪装旧版本；见 [M9 草图区域](M9_SKETCH_REGIONS.md)。
- AssetFormat 记录媒体类型、编码/格式版本、内核及写出库版本，跟随不可变几何引用。当前锁定包为 OCCT 8.0.1 / OcctSharp 8.0.1-preview.28.cadoryx.topology.1；旧文件缺失的生产者版本保持未知。实际依赖的原生资产先校验描述与文件头，再进入内核。
- Key 与枚举数字是文件协议，不能重新编号或复用。配方有显式白名单。新增字段需要缺省语义或迁移；未知未来必需功能拒绝加载。
- 未知可选节逐字节保留，同时文档只读；避免业务修改后悄悄写回不理解的引用。
- ZIP 默认总解压上限 1 GiB、单资产 256 MiB、单结构节 32 MiB、清单 8 MiB、20 万条目。迁移输出也检查每节和总容量。还检查路径、重复名、声明长度与 SHA-256；这些限额属于当前可配置策略。
- `ReadSettingsAsync` 不初始化 OCCT。桌面默认按需读取 ZIP 几何资产，第一次消费前核对长度、hash 与格式；CLI/默认严格模式在打开时全量验证，保存始终全量验证。首次原生场景提交的大模型延迟仍待优化，见[M6 收尾](M6_COMPLETION.md)。

## 草图编辑与关联特征

“草图”页签可新建/编辑草图、删除未被引用的草图，以及创建草图拉伸/旋转。MetroWindow 编辑器支持点/直线/矩形/圆、捕捉、点拖动、尺寸与 13 种约束、草稿历史、求解诊断和预览/确认/取消。固定零件平面和共享端点身份贯穿保存/恢复。

关联特征记录 SketchId、草图修订和稳定轮廓引用；修改草图会重算依赖特征及后继闭包，整体提交或失败回滚。基础直线/圆形、圆弧混合曲线孔、二次 Bézier、单层岛屿及受限三次 B 样条独立区域已有阶段实现；旋转与拉伸的可用轮廓并不相同。精确范围见[草图编辑器](SKETCH_EDITOR.md)、[扩展曲线区域](EXPANDED_MIXED_CURVE_PROFILES.md)和[样条与岛屿](CUBIC_SPLINE_AND_FILE_FAULTS.md)。

## 导入与导出

导入支持 Cadoryx、STEP/STP、IGES/IGS 和 STL。STEP/IGES 通过 XDE 投影定义、实例、放置、名称及受支持颜色，并嵌入源 XDE 上下文；交换文件由独立读取进程准备，用户取消可终止该进程。STL 只有三角网格，没有装配/精确实体语义；完整 PMI、图层及子面样式并未全部映射。

导出在独立任务上下文操作捕获的文档：STEP/STP、IGES/IGS 重建 XDE，STL 展开实例并离散。三者均支持可见对象过滤。STL 有线性偏差 mm、角度偏差和二进制/ASCII 选项；只写三角网格，没有内在单位、材质、装配和历史。

输出先写目标目录临时文件，原生写出成功且未取消后替换目标。无几何、错误、取消不得破坏旧文件。导出不会把当前 Cadoryx 文档标成已保存。原生长调用只能在支持的边界响应取消。

## 自动快照与恢复

每 30 秒尝试保护脏文档，在独立恢复目录保留最近两份完整快照。下次启动会显示可恢复文档，也可从“文件 → 文档恢复”进入。恢复以未保存副本打开，先在新会话写好快照再清理来源，不覆盖原文件。正常保存和关闭会协调清理自己的记录；最新快照损坏可回退。快照包含已提交模型及精确资产，不包含撤销栈或未确认预览。详见 [恢复实现](RECOVERY.md)。

## 使用与验证

主页可新建、打开、保存、另存为、导出与管理文档资源。右侧建模参数支持目标零件/图层/材料选择和长方体、圆柱、有限闭合多边形拉伸/旋转；预览后确认。模型树勾选支持多体布尔，差集以选择顺序中的第一个体为主体；当前只允许同一零件定义内运算。点击特征可编辑配方并重算后续依赖。属性面板可修改名称、颜色、显隐、图层和材料；选择实例节点可修改父装配局部坐标下的位姿。详见 [资源与实例](RESOURCES_AND_INSTANCES.md)。

左键选取，Ctrl 多选，中键平移，右键旋转，滚轮以光标所指的点为中心缩放；视口里的 Ctrl 组合键走主窗口的快捷键，Esc 取消预览，Delete 删除选中实体，F 适配全部。
主窗口快捷键：Ctrl+N/O/S、Ctrl+Shift+S、Ctrl+Z/Y（Ctrl+Shift+Z 重做）、Ctrl+A 选中全部可见实体、Ctrl+1…7 依次为前/后/左/右/上/下/轴测视图（与 SolidWorks 编号一致）；功能区按钮的提示里显示对应快捷键。
特征编辑窗口里按 Enter：能确认就确认，否则先“求解并预览”（再按一次确认）；多行文本框、展开的下拉框、表格和获得焦点的按钮里 Enter 保持原义。草图窗口仍是 Enter 求解预览。
模型树实体行前的眼睛显示/隐藏实体（可撤销，与属性面板的“可见”相同），Ctrl+单击实体行加入或移出选择。
右键拖动绕光标下的模型点旋转（空白处绕视图中心）；从左往右框选只选完全在框内的对象（蓝框），从右往左还选与框相交的（绿框）；双击实体打开生成它的特征。
视口里按空格或 Enter 重复上一个功能区工具；Ctrl+C/Ctrl+V 复制粘贴选中实体（基本体粘贴为同样的参数化基本体，其它实体粘贴为当前实体的变换特征，原位粘贴并选中，可一步撤销）；Ctrl+Shift+P 按名称搜索功能区命令；状态栏可切换选择实体/面/边。
特征编辑窗口里改值后约 0.5 秒自动重新预览（只由用户输入触发，预览失败不会反复重试）。
2026-11-21 零件特征（3a 节例外）：视口右键选中一个实体可“移动/复制实体…”（平移＋绕 X/Y/Z 旋转，零件坐标；移动为消耗原实体的变换特征，复制保留原实体）、“缩放实体…”（绕指定点等比例）、“分割实体…”（按 XY/XZ/YZ 平面加偏移分成两侧两个实体）；均为历史特征，随上游重算、删除后恢复原实体、可存盘读回。双击（或“编辑特征”）缩放、分割、加厚、拔模、薄壁、曲线驱动阵列和筋特征，会带当前参数重新打开同一对话框并原位重算；分割的两侧共用平面，改一侧即两侧一起改，一步撤销。
“视图”页签新增“爆炸视图”滑块（0–1）：各顶层组件沿离开装配中心的方向推开，只影响显示，不改模型和放置；爆炸时不显示拖动手柄（爆炸位置只是显示），归零后恢复。
工程图新增“辅助视图”：沿输入的方向投影（复用剖视方向输入，不剖切、无剖面线），可存盘读回。
“导出”新增 OBJ 与 3MF（与 STL 相同的三角化设置，毫米，无历史/颜色）；工程图窗口“导出 PDF”的保存对话框可选 DXF（R12 文本，毫米，可见线/虚线/文字分图层，多张图纸左右排列；不含线宽与字体）。
阵列编辑器的线性阵列可填“第二方向数量/间距”，在同一坐标系里垂直于第一方向再阵列一次，得到二维网格（一步撤销）。
拉伸新增“拔模角”（侧面从草图平面起按角度收拢）和“薄壁”（去掉两端面、保留指定壁厚）；视口右键“加厚…”把曲面实体沿法向加厚成实体（单个面可靠；OCCT 无法得到有效实体的多面尖角曲面会明确拒绝）。
建模面板的拉伸/旋转新增结果选项：新实体、添加到选中实体、从选中实体切除（新特征后接布尔，一步撤销）。属性面板对单个实体显示重心（零件坐标）和绕重心的惯量张量（需指定材料）。
模型树里草图挂在第一个使用它的特征下；特征历史末尾有回退控制棒，拖到某个特征上方即回退到它之前、拖到下半部分即其后，拖到最后一个特征之后回到末尾；拖动特征到另一个特征上即重排（依赖不允许时报告原因）。会话历史面板列出可撤销/可重做的每一步，点一步即撤销或重做到那里。
文件菜单有“最近的文件”（最多 10 个，保存在 `%APPDATA%/Cadoryx/recent-files.json`）；把 .cadoryx、STEP、IGES、STL 文件拖到窗口上即可打开，“打开”对话框也列出 STL。

原生宿主会在 DialogHost 打开期间隐藏，关闭后恢复；当前资源、恢复、设置及导出选项均为 DialogHost 内容，系统文件选择器使用 owner。新增独立应用窗口继续采用 `mah:MetroWindow`。

`scripts/verify.ps1 -PublishSmoke` 执行构建、测试、发布和真实窗口冒烟。`--smoke <输出目录>` 仅是开发验收入口，会自动构造测试文档并退出；输出 result.txt、bindings.log、原生视口截图、WPF 外壳截图和三种交换文件。WPF RenderTargetBitmap 不包含 HwndHost 的 OpenGL 内容，需同时检查 viewport.png；外壳截图的空白视口不表示原生渲染失败。

增加 `-RecoverySmoke` 会执行实际 30 秒定时快照、测试进程强制终止、重启恢复窗口、恢复副本另存为和关闭清理，使用隔离目录。该过程及三语言窗口截图见 [恢复验收](RECOVERY.md#可重复验证)。

增加 `-WindowSmoke` 执行 M1-Q 固定源颜色、拾取、捕获丢失以及 12 次浮动/重新停靠/关闭重开验证。`CadAppearance.PreserveSourceStyles` 贯穿源显示、属性编辑、预览与 MessagePack；IGES 一致的面颜色投影为整体颜色，导出报告明确曲面边界。详见 [交换与视口验收](EXCHANGE_AND_VIEWPORT.md)。所有诊断入口的布局与恢复目录现已隔离，不再依赖用户的已保存工具箱布局。

## 尚未完成

M3-V 在 `-WindowSmoke` 中新增三个固定旧文件的 MainWindow 打开、升级保存、关闭/重开和源面颜色验证。存储性能复现命令为 `./scripts/benchmark-storage.ps1`；原始 JSON 结果、内存解释和未覆盖范围见 [格式演进](FORMAT_EVOLUTION.md)。本轮确定性文件故障矩阵覆盖保存中途异常／取消、旧目标保留、临时文件清理、加载资产回滚及恢复负载完成后取消；介质与断电专项尚未进行，见 [阶段文档](CUBIC_SPLINE_AND_FILE_FAULTS.md)。

M10 已实现有界闭环机械配合、真实拓扑基准提取和显式跨文档依赖预览；通用跨重算拓扑命名仍未实现；多视口混合 DPI/RDP、长时间运行尚未取得环境证据。M8 让 88 MB 样本约 1.26 秒出现首个非空视口画面，但内核/存储加载仍约 55 秒、完整场景提交仍约 9.70 秒；后续实体尺寸手柄通过单独发布版窗口冒烟。M9 已完成受限混合样条闭环、样条孔及多层孔岛，不等于任意自由样条拓扑。M11 已实现关联二维工程图的图纸、真实 BRep 隐线投影、尺寸和 PDF/打印；完整 PMI、标准制图模板、外部材料库与纹理/PBR 材质仍未提供。按功能缺口与验收缺口分别整理在[进度汇总](STATUS.md)，M10 装配的实现与验收见[M10 装配](M10_ASSEMBLY.md)，M11 实际范围见[M11 工程图](M11_TECHNICAL_DRAWINGS.md)。

M12 的当前实现增加 `OccurrenceDrag` 的父局部位移换算和约束保护、`OcctViewportOccurrenceHandles` 的原生移动／旋转操纵器及受限等比缩放、Revolve 角度候选手柄，以及 `CADORYX_IMPORT_PROFILE` 分段诊断。操纵器显示由本地 OcctSharp 的 Topmost 层、固定屏幕尺寸与模式部件重算支持；变换提交仍走文档命令。导入复用 `GetTopologySummary().IsValid`，避免对同一 BRep 再运行一遍有效性检查；会话级磁盘缓存不再对每个暂存资产强制刷盘。XDE 继承颜色仍走原有源样式显示，不能为了场景提交数字破坏颜色。当前性能、测试及环境边界以 [M12 交互与性能](M12_INTERACTION_AND_PERFORMANCE.md) 为准；上段 M8 数字是当时的历史结果。

验证是在当前 Windows 机器和本地包基线上完成；独立发布目录使用已安装的 .NET 10 Desktop Runtime。尚未在全新 Windows 虚拟机、混合 DPI、多 GPU/远程桌面或长时间运行条件下验收，也未制作安装器或发布 NuGet。

## M4-T1 拓扑引用阶段记录

新增 Db/TopologyReferences、Kernel.Abstractions/TopologyContracts、Kernel.Occt/OcctTopologyResolver、Commands/TopologyReferenceCommands、Editor/TopologyReferenceInspection 和 IO/TopologySections。支持 Box 的六面与十二边、两种修订策略及六种解析状态，当前通过命令/API 使用。发布冒烟自动生成 topology-result.json 和七节原生文件；面/边交互与局部建模留在 M4-T2。详细范围和用法见 [拓扑引用基础](TOPOLOGY_REFERENCES.md)。

## M4-T2 局部建模入口

Ribbon“局部建模”命令 → LocalFeatureViewModel → LocalFeatureWindow（MetroWindow + 独立 OcctViewportHost）。Box 输出仍由 `LocalFeatureCommand` 直接用 BoxBoundary 语义建模；局部结果的完整原 Box 边可沿唯一历史目标使用 `HistoryFilletCommand` 或带显式支撑面的 `HistoryChamferCommand`。生成边由 Viewport 在原始 BRep 上取得完整拓扑索引，`ExactLocalFeatureCommand` 只在精确资产/指纹核对后调用 OCCT。FeatureRecompute 刷新依赖缓存；上游变化时冻结绑定后继，MetroWindow 对当前上游结果显式重选。该阶段 IO features v10、feature-bindings v2 与旧版显式迁移见 [局部结果精确拓扑](EXACT_LOCAL_TOPOLOGY.md)；多边原始 Box 操作与线性变半径见 [局部建模](LOCAL_FEATURES.md)。后续 features v12 的圆孔拉伸见 [圆孔区域](CIRCULAR_SKETCH_HOLES.md)，features v13 引入的多边形孔见 [多边形草图通孔](POLYGON_SKETCH_HOLES.md)，此前单圆关联拉伸见 [圆形草图区域](CIRCULAR_SKETCH_PROFILES.md)。

M5 收尾新增外部零件冻结快照、显式来源检查/更新/解除链接、角度轴及显式平面基准关系和保守有向关系图调整；协议为 document v16、external-parts v1。真实拓扑基准推导、任意闭环机械配合与准确自由度仍待独立验收，详见 [M5 收尾](M5_COMPLETION.md)。

M6 七项续阶段现已加入精确测量/距离、显示剖切、隔离聚焦、双视口、CLI、磁盘资产与基准报告；入口、契约和本批验证见 [审阅与交付](M6_REVIEW_AND_DELIVERY.md)。WPF 默认使用 DiskAssetStore，CLI 支持独立发布和无界面消费。

M7 工程交付的领域派生数据在 Cadoryx.Db/BillOfMaterials.cs，平台无关服务契约在 Cadoryx.Kernel.Abstractions/Delivery.cs，报告和 ZIP 实现在 Cadoryx.IO。桌面和 CLI 共用服务，源文档十二节及保存点保持不变。具体协议与验收见 [M7_ENGINEERING_DELIVERY.md](M7_ENGINEERING_DELIVERY.md)。

M8 的大场景分批提交由 `OcctViewport` 管理当前批次及原生资源，`ViewportPane` 在 WPF 调度器间隙处理取消/替换并把进度写到状态栏。`SceneEnvelope.FitVisible` 使用各实例已放置包围角点预设相机，避免局部首帧后突然跳到全场景。未更改持久化节、文档脏状态或 OcctSharp 包；范围与真实样本结果见 [M8_LARGE_MODEL_INTERACTION.md](M8_LARGE_MODEL_INTERACTION.md)。

M8 后续实体尺寸手柄以 `SolidDimensionHandles` 描述已有 Box/Cylinder/Extrude 特征在实例世界坐标下的编辑点与轴；`OcctViewport` 显示原生橙色标记并把鼠标位移投影为候选参数，`CadDocumentViewModel` 继续通过原有预览/确认事务重算。此项没有新增文件字段，发布版窗口验收状态见 [实体手柄](M8_SOLID_HANDLES.md)。
2026-11-21 第三批（3a 节例外）：
- 视口右键“曲线驱动阵列…”：选一个同零件草图里首尾相接的曲线链，副本沿曲线等弧长分布（开放曲线首尾各一个，闭合曲线绕一圈），可选“副本随曲线转向”和“合并成一个实体”；草图修改后随之重算。
- 视口右键“筋…”：用草图里首尾相接的直线，按厚度对称于草图平面，向直线一侧（可“填充另一侧”）一直延伸到与实体相交并合并；那一侧没有被实体封闭时明确拒绝。
- 装配“相切”配合：平面面与圆柱面（参考方选平面、移动方选圆柱），圆柱轴线平行于平面且离平面一个半径；单步调整、联合求解、存盘读回都支持。
- 工程图：新增“局部剖视图”（沿给定方向，在投影坐标中的圆内从观察者一侧切到给定深度，切面画剖面线）；“自动标注”为选中视图加上各方向最外两侧平行面之间的总尺寸和端视圆柱面的直径（已有的不重复加，作为普通尺寸随模型刷新）；两平行平面之间的长度尺寸改为按垂直距离测量；新增 ISO 1302 表面粗糙度符号（Ra 值、是否要求去除材料，附着在面上，随模型变化变为待重选，可存盘读回）。
- 在三维视口中直接画草图：功能区“草图”组“在视口中画草图”，在工作平面上逐点单击连成直线（随网格吸附），单击第一个点闭合，Enter 或双击保存为该工作平面上的新草图（一步撤销），Esc 放弃；约束和尺寸仍在草图编辑器里加。
- 检查后修复：复制的实体随剪贴板保存几何数据（源文档关闭或换文档也能粘贴）；智能尺寸先点直线再点空白为长度、点第二条直线为角度；打开、撤销、重做草图后重新计算约束状态；文本框里的 Ctrl+A/C/V/Z/Y 不再作用于模型；取消“在面上建草图”时撤回为它建的基准面；Delete 只在“实体”选择级别且非审阅模式时删实体；按住 Delete/空格/Enter 不重复执行；编辑窗口关闭后停止实时预览、点按钮不再触发实时预览；带装配出现表的导入实体做缩放/分割/拔模/薄壁/加厚后可正常存盘读回；网格阵列改第二方向数量后预览失效、在基准上建网格明确拒绝；拔模和薄壁随拉伸的草图平面更新；分割平面离开实体时该侧为空实体而不是让重算失败，表面实体也可分割；质量属性不再重复出行；惯性积按 ∫xy dm 显示；爆炸视图对没有有限包围盒的组件不再产生 NaN；OBJ/3MF 导出带上螺纹/表达式丢失提示；DXF 只写 R12 头变量、文字高度按字高换算并按宽度上限缩小、反斜杠原样输出；AI 绘图工具只接受前/上/右/轴测视图。

2026-11-21 第三批限制补齐（3a 节例外）：
- 视口草图：功能区新增“圆弧”“圆”“矩形”三个按钮（与“在视口中画草图”同一命令，画的过程中点别的按钮只切换形状，已画的保留）。三点圆弧（起点、终点、弧上一点）接在直线后面成为同一条首尾相连的链，可一直连到第一个点闭合；圆（圆心、圆上一点）和矩形（两个对角点）各自独立。三点共线时提示并等待重新点。预览改用专门的草图覆盖层，之前借用的测量覆盖层最多只接受 3 个点，第 4 个点会抛异常，现已修正。
- 相切配合：两个圆柱面也可以相切。创建时如果较小的圆柱整个落在较大的圆柱以内，按内切（中心距为半径差），否则按外切（半径和）；重选面时保持原来的内外切；单步调整先把轴线转平行，再沿径向移到相切距离；联合求解按轴线平行和中心距两组残差。
- 自动标注：在原有总尺寸和直径之外，加上端视圆柱面轴线到左侧和下侧参考面的孔位尺寸（同一轴线只加一次），以及与页面不成直角的斜面（倒角、斜面）与相邻主方向面之间的角度。总尺寸只取与页面横竖方向一致的面组。长度尺寸的测量补上平面到圆柱轴线（轴线与平面平行）的垂直距离和两条平行轴线之间的距离，原来这两种组合按两个参考点的直线距离计算，没有意义。
- 局部剖视图：可以用多边形（3–256 个角点、不自交，在投影坐标中，窗口里写作 “x,y; x,y; x,y”）代替圆作剖切边界，按棱柱切除并只在边界内画剖面线；边界存进文件（新增可选字段，旧文件照常读）；“编辑视图”改圆心或半径时视图标为需要刷新（原来不会刷新）。
- 文件能力声明：含缩放/分割/拔模/薄壁/加厚/曲线驱动阵列/筋的文件声明 `cadoryx.body-features.1`，含相切配合的声明 `cadoryx.tangent-mates.1`，含辅助视图或局部剖视图的声明 `cadoryx.drawing-view-kinds.1`，旧版本读到时在打开前就明确拒绝；读取时不要求这些声明，在它们出现之前保存的文件照常打开。
- 检查后修复：圆弧接一条直线回到起点也能闭合（D 形）；切换形状留下的单个孤立起点会被丢弃；保存、放弃或退出草图时清掉视口里的草图覆盖层。两个圆柱相切时只有移动方圆柱整个落在参考圆柱以内才按内切，两个等半径圆柱在同一位置按外切；重选面保持原来的内外切。自动标注的主方向面组改为“与页面横竖方向一致，或该组有两个相距大于零的平行面”，所以在页面上转了角度的零件仍有总尺寸。局部剖视图的多边形边界拒绝相邻边原路折回、重复角点以及非相邻边相接或重叠；“编辑视图”可以在多边形和圆之间切换（`EditBreakOutline`），没有变化时不产生新快照。

2026-11-22 第四批限制补齐（3a 节例外）：
- 视口草图：新增“椭圆”（圆心、长轴端点、确定短半轴的一点）和“样条”（逐个单击控制点，连同起点至少四个，选别的形状或保存时结束，单击第一个点闭合）。样条接在直线和圆弧的链后面，与前后段共用端点。画直线时接近水平或竖直（3° 以内）就吸正，并在保存的草图里加上水平或竖直约束（与草图编辑器的推断相同）；首尾相连的端点本来就是同一个点。控制点不足的样条在切换形状时丢弃并提示。
- 相切配合：新增球面和锥面作为装配基准（球面为球心和半径，锥面为锥顶、指向开口的轴线和半锥角，由面上两圈截圆求得）。支持平面与球（球心离平面一个半径）、平面与锥（锥顶在平面上、轴线与平面成半锥角，沿一条母线贴合）、圆柱与球（任一方作参考，球心到轴线为半径和或在孔内时为半径差）、球与球。单步调整、联合求解、重选面、存盘读回都支持。球面不能用于平行、同轴、角度这些按轴线的关系；工程图尺寸不接受锥面，也不允许以球面量角度。使用球面或锥面基准的文件声明 `cadoryx.round-datums.1`。
- 工程图：直径尺寸可以带孔标注（从当前实体证明的孔：通孔或深度、沉孔、沉头、螺纹，按图纸标题栏语言写 THRU/DEPTH/CBORE/CSK 或对应中文、日文），自动标注对孔壁给孔标注，沉孔和沉头的那段圆柱面不再单独标直径；刷新时重新证明孔，孔的规格（螺纹、标准）随孔特征更新，尺寸或拓扑变化则标为需要重选；存盘和打开时与孔表一样核对。倒角的角度尺寸可以同时给出沿相邻面的倒角长度（“7.071 mm x 45°”），长度从视图里沿倒角方向画出的边量取，随视图刷新。含孔标注或倒角长度的文件声明 `cadoryx.dimension-callouts.1`。
- 局部剖视图：在“视图”页的边界设置里点“在图纸上画”，在所选视图上逐个单击角点，再单击第一个角点闭合，坐标写进边界文本框，图纸上同时显示正在画的边界；之后“添加视图”或“编辑视图”使用它。
- 检查后修复：重选尺寸的面时保留孔标注（在新选的孔壁上重新证明）和倒角长度，原来会变回普通直径；一条样条自己也能绕回起点闭合（两端为不同的点，加重合约束）；画局部剖边界时只记视图编号、按视图当前位置换算，切换图纸或视图时放弃，再点按钮可取消；与孔一样大的球放进孔里时目标为球心在轴线上（三行残差），原来会被推出孔外；工程图中平面到球面的长度按到球心的垂直距离量取；重新核对装配基准时也比较半锥角。

2026-11-22 第五批限制补齐（3a 节例外）：
- 视口草图：画线时除水平、竖直外，还推断与前一段直线垂直、与已画的其他直线平行、沿前一段曲线（圆弧、样条）的切线方向（都在 3° 以内吸正）；圆弧起点方向与前一段相差 5° 以内时改成与前一段相切的圆弧；样条的第一个控制点接近前一段的切线方向时放到切线上。单击落在其他轮廓的端点、矩形角点或圆心附近（半个网格以内）时落到该点上。保存时分别加垂直、平行、端点相切（`EndpointTangentConstraint`）和重合约束；两个矩形角点之间不加重合（矩形本身已固定）。求解器只在样条第一段控制线不在首尾连线上时才能保持端点相切，此时省略这条相切约束。画草图时样条控制点显示十字标记，可以按住拖动改形状；与前一段相切的第一个控制点（或下一段相切时的最后一个控制点）只沿切线移动。
- 相切配合：新增锥面与圆柱（任一方作参考；锥顶到圆柱轴线为圆柱半径，锥轴在过圆柱轴线和锥顶的平面里与圆柱轴线成半锥角，向外或在孔内向内倾；目标距离记为锥面中圆圆心到轴线的距离，即圆柱半径加减中圆半径乘半锥角余弦）、锥面与锥面（沿一条母线接触；轴线夹角记为半锥角之和或之差，记在目标角度里）、环面（新的装配基准：中心、轴线、大半径和管半径，由面上一圈纬线和一圈经线求得）与平面（平躺时中心离平面为管半径，立起时为两半径之和）、环面套在圆柱上（同轴，要求大半径减或加管半径等于圆柱半径，否则拒绝）。单步调整、联合求解、重选面、存盘读回都支持；环面不能用于工程图尺寸。
- 工程图：孔标注改用 ISO 129-1 符号（沉孔 ⌴、沉头 ⌵、深度 ↧），通孔没有符号，仍按标题栏语言写 THRU/通孔/貫通；PDF 用 Segoe UI Symbol 输出这些字符，DXF 写 \U+ 转义。自动标注的孔位基准可选左/下侧面、右/上侧面、离孔最近的面，或在尺寸页拾取的面（第一、第二次拾取，每个方向最多一个，必须是该视图主方向上侧视成线的平面）。倒角尺寸写两条边长和角度（“6 x 4 mm, 33.69°”），第一条沿量角度的相邻面，第二条沿倒角另一端画出的边（没有时按与第一面垂直计算）。
- 文件能力：读取时也检查能力声明，声明了却没有对应内容的文件被拒绝；使用了却没声明的也被拒绝。唯一的例外是应用版本早于 0.7.13 的文件（体特征、平面与圆柱相切、圆形边界的局部剖和辅助视图比声明早一个版本出现），这几类内容可以不声明；球、锥、环面基准、孔标注和倒角长度、其他相切组合、多边形边界本来就与声明一起出现，任何版本都必须声明。使用这五类能力的文件保存为 0.7.13。
