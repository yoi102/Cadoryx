# 与其他 3D CAD 对比：功能和操作流程（2026-12-09）

用户：“看看所有功能和其他3d的CAD对比下、功能和操作流程能否优化”。这一轮只做对比，没有改代码。

## 依据

- **Cadoryx**：按代码逐条梳理零件建模、装配、工程图和界面交互的实际操作步骤（主窗口功能区 `Cadoryx.wpf/Views/MainRibbonView.xaml`、各编辑窗口、`Cadoryx.ViewModels` 中的流程）。下文引用的行号是 `9c418226` 上的。关键几条（独立草图画布、拉伸只有给定深度、圆角不接预选边、双击编辑的是实体的最后一个特征、配合推断类型且无偏移、工程图标注在三维窗口点选、12 个“应用”按钮）又逐条在代码里核对过。
- **SOLIDWORKS 2025**：`api\redist\SolidWorks.Interop.swcommands.dll` 的 `swCommands_e`（3513 条命令），只读元数据，没有启动程序。
- **FreeCAD 1.1**：`lib\SketcherGui.pyd`、`PartDesignGui.pyd`、`TechDrawGui.pyd` 中的命令名，`Mod\Assembly\JointObject.py` 的 `JointTypes`。
- 标“（常识）”的是在上述文件里没有核对到的说法（多为 Fusion、Onshape 和 SOLIDWORKS 的交互细节）。

## 1. 上一轮（2026-12-08）列出的功能缺项

上一轮的 A 档五项已做（AF_RESUME_PLAN 9.36、9.37）。B–E 档在代码里仍没有（按名称搜过 Helix、CoordinateSystem、FullRound、SketchPattern、Wrap、Dome、RevolvedSurface、ModelItems、ExplodeStep、Parasolid/glTF 等，均无）：

- **B 机械零件**：螺旋线/弹簧/外螺纹；坐标系；面圆角和完整圆角；草图驱动、表格驱动、填充阵列；旋转的双向和“到面”；拉伸曲面、旋转曲面、平面区域、边界曲面、直纹曲面；包覆、压凹、圆顶、弯曲、变形。
- **C 装配**：关联设计（引用另一零件的几何）；对称、宽度、锁定、槽口、路径、线性耦合、垂直等配合；分步爆炸和爆炸线；按特征阵列零部件；更多标准件和孔规格。求解上限现为每块 64 个活动实例、256 个关系，整个装配 1024 个实例（`Cadoryx.Commands/Assemblies/AssemblySolveOptions.cs:7-19`）。
- **D 工程图**：模型尺寸带进图纸；左、下、后投影视图；倒角尺寸和弧长尺寸。
- **E 专业方向**：钣金（折边、转折、斜接法兰等，基板仍逐点输入）、焊件（角撑板、端盖、切割清单）、分析（拔模、斑马纹、曲率、底切、偏差）、Parasolid/ACIS/JT/glTF、宏和脚本。

## 2. 操作流程对比

### 2.1 零件建模（每天都走的路径）

| # | Cadoryx 现在的做法 | 其他 CAD | 证据 |
|---|---|---|---|
| P1 | 草图在独立的 2D 画布窗口里画，画布上看不到模型；在面上画草图时要再开“投影”窗口，从特征下拉框里挑要引用的边 | SW、FreeCAD、Fusion 都在三维视图里正视草图平面来画，模型可见，点模型边即可引用（SW `ConvertEntities`，FreeCAD `Sketcher_External`/`CarbonCopy`） | `Cadoryx.wpf/Controls/SketchCanvas.cs:16`；`Cadoryx.wpf/Views/SketchEditorWindow.xaml:268-276` |
| P2 | 新建草图时基准面从下拉框选并输入原点；“在面上画草图”每次都要求再点一个面，并为每个草图建一个面基准，只接受特征的平面 | 先选基准面或平面，再点“草图”（常识） | `SketchEditorWindow.xaml:134-136`；`Cadoryx.ViewModels/CadDocumentSketchOnFace.cs:23-30,51-73` |
| P3 | 约束：约 31 种关系放在一个下拉框里，选好再按“添加”，图元用 P1、L1 这样的名字 | SW 选中图元后只列出适用的关系（常识）；FreeCAD 每种约束一个按钮和快捷键（`Sketcher_Constrain*`） | `SketchEditorWindow.xaml:148,156`；`Cadoryx.ViewModels/SketchEditorViewModel.cs:99,479-494` |
| P4 | 智能尺寸已有，但数值在侧边框里输入；画布上的尺寸文字不能点开修改 | 放下尺寸就在旁边弹出数值框，双击尺寸修改（SW `SmartDimension`，FreeCAD `Sketcher_Dimension`） | `SketchCanvas.cs:258-266,496-511`；`SketchEditorWindow.xaml:145` |
| P5 | 有两组“拉伸/旋转”：建模选项卡的是表格输入的多边形轮廓（不用草图），草图选项卡的才用草图 | 只有一个拉伸，预选草图直接用 | `MainRibbonView.xaml:492,709`；`Cadoryx.ViewModels/CadDocumentViewModel.cs:551-556` |
| P6 | 草图拉伸的表单只有给定深度；到面、到点、两侧、限制平面在另一个“编辑拉伸”窗口里，目标面从“#拓扑编号”下拉框选，平面和顶点输坐标 | 一个拉伸表单含全部终止条件，到面、到点在视图里点（常识） | `CadDocumentViewModel.cs:76-79`；`Cadoryx.wpf/Views/ExtrusionEditorWindow.xaml:45-102` |
| P7 | 轮廓从下拉框选，不能在视图里点区域 | SW、Fusion 点草图区域（常识） | `Cadoryx.wpf/Views/Toolboxes/ModelingToolboxView.xaml:47-50` |
| P8 | 旋转轴只能是轮廓的局部 Z 轴或预先建好的基准轴，不能点草图线或模型边 | 点草图中心线或模型边（常识） | `Cadoryx.ViewModels/RevolveAxisEditor.cs:29-63` |
| P9 | 圆角、倒角、抽壳、拔模只从选择里取实体，边和面要在编辑窗口自己的小三维视图里重新点；倒角要“边 + 支撑面”；面列表写“Face #编号”，拔模方向输 X/Y/Z | 先选边再点圆角即可；预选的边直接进列表（常识） | `Cadoryx.ViewModels/ContourLocalEditorViewModel.cs:68-80,108-141`；`Cadoryx.ViewModels/FaceFeatureEditorViewModel.cs:23-45` |
| P10 | 视图里双击实体，编辑的是生成这个实体的最后一个特征，不是被点中的面所属的特征 | SW 双击面显示该特征的尺寸，可以直接改（Instant3D，常识） | `Cadoryx.ViewModels/CadDocumentSelection.cs:8-15` |
| P11 | 拉伸选“添加/切除”会存成特征加一个布尔特征两行，事后不能再改“新建/添加/切除” | SW `Extrude`/`Cut-Extrude`、FreeCAD `Pad`/`Pocket`，或 Fusion 的 Join/Cut/New 可事后改（常识） | `Cadoryx.Commands/Features/BodyEditCommands.cs:117-139`；`ModelingToolboxView.xaml:42` |
| P12 | 让尺寸跟随参数，要在参数窗口里从“约束 n”下拉框挑目标再“绑定”；数值框里写参数名只取当时的值 | SW 在尺寸框里写 `="变量"` 即关联（`Add_Equation`、常识）；FreeCAD 任何数值框写 `=` 表达式即关联（常识） | `Cadoryx.ViewModels/ParameterEditorViewModel.cs:63-78,159-171`；`Cadoryx.wpf/Controls/NumberBoxExpressions.cs:11-17` |
| P13 | 编辑窗口打开时主窗口的所有修改都被拒绝；文档一变编辑器就要“关闭后重开”；回退状态下不能编辑之前的特征 | SW 回退后可以编辑回退条之前的特征（`Edit_Rollback`，常识） | `Cadoryx.ViewModels/MainWindowViewModel.cs:985-990`；`CadDocumentViewModel.cs:678` |

一个带尺寸的矩形再拉伸，现在大约 18–20 步（新建草图、选面、矩形两点、两次“尺寸—点—输入”、预览、确认、草图选项卡拉伸、选轮廓、选结果、输深度、Enter）。按上表 P2、P4、P5、P7 改完，大约是 10 步左右，和 SW 相当（估算）。

### 2.2 装配

| # | Cadoryx 现在的做法 | 其他 CAD | 证据 |
|---|---|---|---|
| A1 | 插入已有零件：属性面板 → 展开“实例放置” → 再展开“结构操作” → 下拉选定义 → 插入；必须先选中一个装配，零件放在原点 | 功能区“插入零部件”，零件跟着指针放下（SW `InsertComponents`） | `Cadoryx.wpf/Views/InstancePlacementView.xaml:24,56-81`；`Cadoryx.ViewModels/InstancePlacementViewModel.cs:105,162-168` |
| A2 | 一键配合按几何推断类型，偏移恒为 0，平面贴合总是反向，没有“反向/对齐/距离”可选；带距离或角度的配合要展开折叠的“其他关系，逐步添加” | SW 配合时浮动小条可换类型、反向、输距离（常识）；FreeCAD Joint 任务面板有偏移和翻转（常识） | `Cadoryx.ViewModels/AssemblyConstraintsViewModel.cs:251-267`；`Cadoryx.Db/Assemblies/AssemblyConstraints.cs:447-463`；`AssemblyConstraintsView.xaml:107` |
| A3 | 配合不在模型树里，只在默认折叠的列表里 | SW 模型树有“配合”文件夹，FreeCAD 有 Joints 组（常识） | `Cadoryx.ViewModels/Toolboxes/ModelTreeToolboxViewModel.cs:226-228`；`AssemblyConstraintsView.xaml:24,86-88` |
| A4 | 有任何配合的零件都不出移动 gizmo，不能拖；剩余自由度只有文字说明 | 拖动零件时在剩余自由度内运动（常识） | `Cadoryx.Rendering.Occt/OccurrenceDrag.cs:23-28`；`Cadoryx.Commands/Assemblies/AssemblyCycleSolver.cs:122-127` |
| A5 | 标准件每插入一次都新建一个零件定义，不带螺纹，也不加配合 | SW Toolbox 拖到孔上自动配合，同规格共用（常识） | `Cadoryx.Commands/StandardPartCommands.cs:7-18`；`Cadoryx.Db/StandardParts.cs:11,32-37` |
| A6 | 机构的运动副和配合是两套，运动副在表格里输原点和轴 | FreeCAD 1.x 的 Joint 本身就是运动副（`JointTypes`：Revolute、Slider、Gears、Belt…） | `Cadoryx.wpf/Views/MechanismEditorWindow.xaml:22-57` |
| A7 | 爆炸视图是一个 0–1 滑块，只推开顶层零件，不能保存 | SW 分步爆炸和爆炸线（`Explode_*`），FreeCAD `Assembly_ExplodedView` | `Cadoryx.ViewModels/CadDocumentExplode.cs:10-50` |
| A8 | BOM 只在“文件 → 工程交付”窗口里 | 模型里有 BOM 表，图纸上插 BOM 表（常识） | `Cadoryx.wpf/MainWindow.xaml:115-118` |

### 2.3 工程图

| # | Cadoryx 现在的做法 | 其他 CAD | 证据 |
|---|---|---|---|
| D1 | 加视图：选类型、输入 X/Y 和比例、点“添加视图”；视图不能拖，只能改坐标再点“移动/缩放视图”；没有一键三视图，缺左、下、后视图 | SW `Standard3View`、视图调色板拖放；FreeCAD `TechDraw_ProjectionGroup`、`ProjLeft/ProjRear/ProjBottom` | `Cadoryx.Db/Drawings/TechnicalDrawings.cs:13`；`Cadoryx.wpf/Views/TechnicalDrawingWindow.xaml:214-224` |
| D2 | 标尺寸：点“拾取第一个”，主三维窗口跳到前面，在三维里点；再点“拾取第二个”，再去三维里点；回来点“添加尺寸”。不能在图纸的视图上直接点线 | 在图纸视图上直接点边（SW `SmartDimension`，FreeCAD `TechDraw_Dimension`），并可导入模型尺寸（SW `ModelItems`） | `Cadoryx.wpf/Views/TechnicalDrawingWindow.xaml.cs:486-498` |
| D3 | 12 个“应用”按钮（加“移动/缩放视图”是 13 个），不认 Enter，没有即时预览；其他编辑器 12-05 已改成改了就预览、Enter 生效 | 改了就生效（常识） | `TechnicalDrawingWindow.xaml` 第 115、125、146、157、160、194、221、257、263、266、328、359 行 |
| D4 | 气泡编号手工输入；零件表按气泡编号生成，不来自装配的 BOM | SW 先插 BOM 表再 `AutoBalloon`；FreeCAD `TechDraw_Balloon` | `Cadoryx.wpf/Views/TechnicalDrawingAnnotations.cs:151-163`；`TechnicalDrawings.cs:330` |
| D5 | 剖切面的法向输 X/Y/Z 加偏移 | 在父视图上画剖切线（SW `SectionView`，FreeCAD `TechDraw_SectionView`） | `TechnicalDrawingWindow.xaml:171-197` |

### 2.4 通用交互

| # | Cadoryx 现在的做法 | 其他 CAD | 证据 |
|---|---|---|---|
| G1 | 模型树没有失败或警告图标，只在名字后加“ · 过期”，提示只显示类型 | SW、FreeCAD 失败特征有红色/黄色标记（常识） | `ModelTreeToolboxViewModel.cs:243-260,532-533` |
| G2 | 删除被其他特征用到的特征直接拒绝，没有“一起删除”或跳到相关特征 | SW 删除时询问是否同时删除子特征（常识） | `Cadoryx.Commands/History/DeleteCommands.cs:25-31,109-113` |
| G3 | 模型树搜索只搜实例、定义和实体名字，不搜特征、草图 | 按名字过滤整棵树（常识） | `Cadoryx.Editor/ModelTreeSearch.cs:23,30` |
| G4 | 选择级别只有实体、面、边，没有顶点 | SW、FreeCAD 都能选顶点 | `Cadoryx.Rendering/Scene.cs:45` |
| G5 | F3 命令搜索只列当前能执行的命令，且不含视图和模型树的右键菜单；“重复上一命令”只记功能区上固定一组按钮 | SW 命令搜索列全部命令（常识） | `Cadoryx.wpf/Controls/CommandPalette.cs:100`；`MainRibbonView.xaml.cs:13-33` |
| G6 | 新建文档没有模板或单位选择，单位要事后在文档设置里改；30 秒定时器只写恢复快照，不自动保存 | 新建时选模板（单位、标准）（常识） | `Cadoryx.Editor/Workspace.cs:12`；`Cadoryx.wpf/Services/Application/RecoveryHost.cs:8` |
| G7 | 除导入信息外每条消息都弹通知；消息面板默认关闭，不显示时间 | — | `Cadoryx.wpf/Services/Notifications/CadNotificationService.cs:36-41`；`Cadoryx.wpf/Views/Toolboxes/MessagesToolboxView.xaml:23-35` |
| G8 | 高级编辑器里仍要输编号或坐标：曲面编辑的面编号和自由边编号、钣金基板 `x,y` 文本、机构运动副的原点和轴、凸轮轮廓文本、焊件路径点 | 点选 | `SurfaceEditorWindow.xaml:47-48,69-70,79-80`；`SheetMetalEditorWindow.xaml:43,47`；`MechanismEditorWindow.xaml:42-45,81`；`WeldmentEditorWindow.xaml:46-48,61` |

已经比较好的（不用改）：视图操作和手感（ViewCube、标准视图、套索/圆形选择、径向菜单、G/R 键移动转动、自定义快捷键、行走导航）、右键菜单按选择显示、Esc/Enter 统一、数值框写算式、画草图时直接输入尺寸、一键配合的“两次点击即求解”、工程图和模型自动关联、CAM/静力分析/PDM/MCP 这些多数免费 CAD 没有的模块。

## 3. 建议的分批

- **第一批（零件建模流程，基本只动界面层）**：P5 两组拉伸/旋转合一（预选草图即用），P6 终止条件并入同一表单并在视图里点面/点，P7 在视图里点轮廓区域，P8 点选旋转轴，P9 圆角/倒角/抽壳/拔模接收预选、在主视图里点，P10 双击面编辑该面的特征，P2 选中平面或面后点“草图”直接开始，P3 选中图元后只显示适用的约束按钮，P4 画布上就地输入和双击修改尺寸。
- **第二批（装配和工程图流程）**：A1 功能区“插入零部件”并跟着指针放下，A2 配合后在指针旁给出反向、距离/角度，A3 模型树显示配合，A5 标准件同规格共用并放到孔上自动配合，D1 一键三视图和拖动视图，D2 在图纸视图上点选标注，D3 去掉“应用”改为即时生效和 Enter，D4 从 BOM 生成零件表并自动气泡。
- **第三批（通用）**：G1 失败图标，G2 删除时可一起删除依赖特征，G3 树搜索包括特征和草图，G4 顶点选择，G5 命令搜索列全部命令，G6 新建时选模板和单位，G7 减少弹出通知，G8 剩余的编号和坐标输入改点选，P11 拉伸的添加/切除存成一个特征并可事后改。
- **单独决定（量大或要改内核/数据）**：P1 在三维视图里画草图（或先在草图窗口画出模型投影作底图），A4 在剩余自由度内拖动零件，P12 数值框里写参数名时保持关联，P13 回退状态下编辑之前的特征，A6 配合与运动副合一，以及第 1 节的 B–E 功能缺项。

工作量是粗估，没有逐项核实。AGENTS.md 写明 2026-11-20 起未完成功能全部停止，以上每一项都算新工作，由用户决定做不做。

## 4. 进展（2026-12-09 用户：“全部做”）

- 第一批 P2–P10：已做，见 AF_RESUME_PLAN 9.38。
- 第三批：
  - G1、G2、G3、G7：已做，见 9.39。
  - G4、G5、G6：已做，见 9.40。
  - P11：拉伸和旋转都已做成一个特征，编辑时可在添加和切除之间切换，见 9.38、9.41。
  - G8：已做，见 9.42。上表 G8 一行把曲面编辑器也算进“要输编号”，核对后发现它早已在自己的三维视图里点选面、边和控制点，这一项说多了。凸轮轮廓改为表格，不是点选。
- 第二批（A1、A2、A3、A5、D1–D5）：另行在分支上做，合并后在这里补记。
