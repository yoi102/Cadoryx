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
- 第二批：
  - 工程图 D1–D5，连同左/仰/后视图、倒角尺寸、弧长尺寸：合并为 529c257a。
  - 装配 A1–A3、A5、A8：合并为 eda590ca；A1 只做了点击放置，零件不跟指针预览。
  - A4、A6、A7 没做（A4 之后已做，见下一条）。
- 单独决定的 P1、P12、P13，以及第 1 节的 B–E 缺项：再对比（第 5 节）之后，P12 已做，P13 做了回退状态下编辑游标以上的特征（AF_RESUME_PLAN 9.43），工程图的模型项目也已做（9.44）；装配的 A1 预览、A4 拖动、A5 的孔和孔边已做（9.45），A6、A7 没做；P1 和 B–E 还没开始。为 B、E 开的三个后台代理在写代码前就停了，什么也没留下。

## 5. 再对比（2026-12-09，master `eda590ca`；用户：“再对比下”）

### 依据

- **Cadoryx：** 读 `eda590ca` 的代码，没有运行程序。“已做”指代码在、测试过（见 AF_RESUME_PLAN 9.38–9.42 和合并时的测试），不等于在真实桌面上用过。
- **SOLIDWORKS 2025：** 只读了 `api\redist` 下 `SolidWorks.Interop.swconst.dll` 的枚举和 `SolidWorks.Interop.swcommands.dll` 的 `swCommands_e`，没有启动程序。
- **FreeCAD 1.1：** 读了 `lib\*Gui.pyd`、`bin\FreeCADGui.dll` 里的命令名和提示文字，以及 `Mod\` 下的 Python 工作台，没有启动程序。FreeCAD 的 Sheet Metal、Fasteners 等插件本机没装，不算在内。
- 两边的命令由两个只读代理逐条对照 Cadoryx 代码，每项“没有”都按几个名字搜过。下表里影响大的几项（孔规格、阵列、配置、零件属性、基准面种类、草图参考尺寸、图纸注释引线）我又在代码里逐条核对过。
- “影响”一列的高、中、低是判断，不是测量。

### 5.1 第 2 节各项的现状

| # | 现状 | 说明 |
|---|---|---|
| P1 | 未做 | 草图仍在独立的 2D 画布窗口里画（`Cadoryx.wpf/Controls/SketchCanvas.cs`），画布上看不到模型 |
| P2–P10 | 已做 | 9.38；在面上建草图、关系按钮、画布上的尺寸框、一个拉伸/旋转、表单里的终止条件、点区域、点轴、预选、双击面编辑所属特征 |
| P11 | 已做 | 拉伸、旋转的添加/切除都是一个特征，编辑时可切换（9.38、9.41） |
| P12 | 已做（9.43） | 工具表单六个驱动数值框和草图尺寸框里写参数名或含参数的公式，确认时在同一步历史里绑定（单个同量纲参数直接绑定，其他公式建以字段命名的参数）；框为斜体并以提示显示驱动它的内容；输入数字或拖手柄取消关联。回退状态下插入的新特征仍要到参数窗口里绑定 |
| P13 | 部分（9.43） | 回退状态下，游标以上、数值在属性面板里编辑的特征可以修改，其后的特征一并重建，游标留在原位；草图和有自己编辑窗口的特征仍要回到末端。编辑窗口打开时主窗口仍拒绝修改（`IsLockedByEditor`），文档一变编辑器仍要重开 |
| A1 | 已做（9.45） | 功能区“插入零部件”，点视图或面放置；命令运行时零件半透明地跟着指针预览，位置与点击放置相同。预览只平移，不随面的方向转 |
| A2、A3 | 已做 | 配合后的选项条（反向、距离/角度，Enter 生效）；模型树里有配合，失败的标红 |
| A4 | 已做（9.45） | 受配合约束的零件在剩余自由度内拖动：手柄只显示自由的方向，每步重新求解，被带动的零件跟着动；完全约束的不显示手柄并说明 |
| A5 | 已做 | 同规格共用定义；螺栓、螺母、垫圈点孔壁或孔口的边即放入并加同轴、贴合两个配合；草图圆拉伸切除做出的孔也认作圆柱孔（9.45） |
| A6 | 未做 | 配合和机构运动副仍是两套；运动副的轴现在可在主视图里点（G8） |
| A7 | 未做 | 爆炸视图仍是 0–1 滑块（`CadDocumentExplode.cs`） |
| A8 | 已做 | 装配选项卡的“物料清单”面板；不能导出，没有“含隐藏”开关 |
| D1–D5 | 已做 | 一键三视图、点旁边加投影视图、拖动视图、在图纸视图上点线标尺寸、去掉“应用”、BOM 生成零件表和自动气泡、画剖切线 |
| G1–G8 | 已做 | 9.39、9.40、9.42 |

一个带尺寸的矩形再拉伸，原来大约 18–20 步。现在大约 15 步（估算）：
1. 选面，点“草图”。
2. 矩形两点。
3. 两次“选线 → 长度按钮 → 输值 → Enter”。
4. 确认。
5. 点“拉伸”（自动用刚确认的草图）。
6. 输深度，按 Enter。

剩下的差别主要在 P1：草图仍要进出一个单独的窗口。

### 5.2 第 1 节缺项的更正

逐项核对后，第 1 节有几处说得过头：
- **D：** 左/仰/后视图、倒角尺寸、弧长尺寸已经做了（`TechnicalDrawings.cs:15,19`）。
  - 模型尺寸在再对比时还没有：“自动标注”按视图的几何加总体尺寸、孔标注和倒角（`DrawingAutoDimensions.cs`），不是把草图和特征的驱动尺寸带进来。之后已做，工程图窗口的“模型项目”（AF_RESUME_PLAN 9.44）。
- **B 螺纹：** 孔特征已有公制粗牙内螺纹 M3–M16（`MetricThreadHoles.cs`）。仍缺螺旋线、弹簧和外螺纹。2026-12-09 已做螺旋线、弹簧和任意圆柱上的螺纹（AF_RESUME_PLAN 9.49、9.50）。
- **B 直纹曲面：** 放样有“直纹”和片体输出（`GuidedAuthoringRecipes.cs`），只在闭合截面之间，不能从任意边生成。
- **B 变形：** 只能沿法向推动样条面的一个控制点（`SurfaceEditOperation.Deform`），更像 SW 的 Freeform，不是 Deform。
- **E 分析：** 曲面编辑的“连续性分析”按共享边报告间隙、角度和曲率跳变，是数字，没有色图。斑马纹、曲率图、拔模分析和底切分析仍没有。
- **E 焊件切割清单：** 构件报告给出件数、每件切割长度和截面（`OcctWeldments.cs`），但不是表格，也进不了图纸。
- **E 钣金：** 基板已可取自草图（G8），不必再逐点输入。2026-12-10：任意直边上的法兰、草图折弯、实体转钣金和成形工具也有了（AF_RESUME_PLAN 9.59–9.63）。
- **E 宏和脚本：** 已有 MCP 服务、命令行工具 `Cadoryx.Cli` 和程序内命令行，但不能录制宏，也不能运行脚本文件。
- **C 垂直配合：** 轴与轴之间可用 90° 的角度配合代替，面与面之间没有。

其余缺项照旧。

### 5.3 新发现的差距（第 1 节没有列的）

**影响大**
| 方面 | 其他 CAD（证据） | Cadoryx 现在 |
|---|---|---|
| 孔规格 | SW `swWzdHoleStandards_e`（ANSI 英制、DIN、JIS、GB…）、`swWzdGeneralHoleTypes_e`（管螺纹、槽孔）；FreeCAD Hole 的 ISO 细牙、UNC/UNF、BSP/NPT、锥孔（`data/Mod/PartDesign/Resources/Hole/*.json`） | 普通、沉头、锥形沉头三种头部；公制常用间隙孔 M3–M16 和公制粗牙螺纹孔（`HoleRecipe.cs`、`MetricThreadHoles.cs`）。2026-12-09 已做：ISO 公制和统一英制（UNC、UNF、NPT）、过孔配合、管螺纹、紧固件座、长圆孔和任意圆柱上的螺纹（AF_RESUME_PLAN 9.49） |
| 阵列 | SW 第二方向、跳过或改变实例、阵列任意特征或面（`swInstanceToVaryModificationType_e`、`swPatternElementSelection_e`）；FreeCAD `PartDesign_LinearPattern/PolarPattern/Mirrored` 用于任何特征，`MultiTransform` | 一个方向，按数量和间距复制整个实体（`RepetitionRecipe.cs`）；只有拉伸和孔能作为特征重复。2026-12-09 已做：特征阵列有第二方向、多个种子、跳过副本、草图驱动、表格驱动和填充（AF_RESUME_PLAN 9.48） |
| 配置 | SW 配置可压缩特征和零部件、替换零部件、显示状态（`swConfigurationOptions2_e`、`View_Display_States`） | 配置只是一行参数值（`Configurations.cs`） |
| 零件属性和 BOM 列 | SW 自定义属性（零件号、描述…）和可配置的 BOM 列（`swCustomInfoType_e`、`swBomType_e`） | 零件只有名字（`PartDefinition`）；零件表只有序号、名称、数量。2026-12-10 已做：零件、装配和文档的自定义属性（文字、数字、日期、是/否，可链接材料、质量、体积、表面积、零件名、文件名），零件表的列和 BOM 面板的属性列，图纸文字里的 `$PRP:"名称"`（AF_RESUME_PLAN 9.55）；按配置区分的值没做 |
| 剖视图 | SW 阶梯、旋转、半剖、移出剖视（`swCreateSectionViewAtOptions_e`、`AlignedSectionView`、`RemovedSection`）；FreeCAD `TechDraw_ComplexSection` | 一条直剖切线，即一个平面。2026-12-10 已做：阶梯剖和两段的旋转剖，旋转部分上的尺寸按实长量或拒绝（AF_RESUME_PLAN 9.54）；半剖和移出剖视没做 |
| 图纸注释引线 | SW `Note`（带引线和属性链接）；FreeCAD `TechDraw_LeaderLine`、`RichTextAnnotation` | 注释是无引线的文字框；引线只在气泡、基准、形位框、焊接和粗糙度符号上。2026-12-10 已做：图纸注释可带多条引线（实心或开口箭头、圆点、无，可折弯），终点跟着模型，文字可引用零件属性（AF_RESUME_PLAN 9.53、9.57） |
| 基准的附着方式 | FreeCAD 附着引擎的“三点平面”“法向于边”“相切于曲面”“边上的点”等；SW `swRefPlaneReferenceConstraints_e`（相切、垂直、投影）、`swRefPointType_e`（沿曲线、面中心） | 基准面只有偏移、中面、角度，另有法向于轴（`DatumPlanes.cs:8`）；没有三点平面、相切面、法向于曲线的面，也没有边上的点。2026-12-09 已做：由参考构建的基准面、轴、点（三点、相切、法向于曲线、曲线上的点等，AF_RESUME_PLAN 9.47） |
| 钣金法兰 | SW 法兰可加在任何边上（包括法兰上），另有草图折弯、放样折弯、扫描法兰（`EdgeFlange`、`SketchedBend`、`LoftedBend`、`SweptFlange`） | 法兰只能加在基板外形的边上（`SheetMetalRecipe.cs`）。2026-12-10 已做：边线法兰可加在钣金实体的任意直边上，包括法兰上的边（AF_RESUME_PLAN 9.59）；草图折弯（9.60）。弧形边上的法兰、放样折弯、扫描法兰没做，斜接角的展开被拒绝 |
| 钣金展开 | SW 展开图视图（折弯线和注释）、折弯表、展开 DXF（`FlatPattern`、`BendTable`、`swExportFlatPatternViewOptions_e`） | `Flat` 开关把折弯体换成展开体；图纸里没有钣金的内容。2026-12-10 已做：展开图视图（向上、向下折弯线和折弯注释，可转 90° 和翻转）、折弯表、展开图上的尺寸，以及 1:1 的展开 DXF（AF_RESUME_PLAN 9.56） |

**影响中等**
- **草图：**
  - 参考（从动）尺寸：FreeCAD `Sketcher_ToggleDrivingConstraint`。Cadoryx 的约束只有开和关。2026-12-09 已做（AF_RESUME_PLAN 9.46）。
  - 过点样条：FreeCAD `Sketcher_CreateBSplineByInterpolation`。Cadoryx 的 2D 样条只能用控制点画。
  - 草图图片和自动描绘：SW `SketchPicture`、`Autotrace_Sketchpic`。
- **特征：**
  - 拉伸到“离曲面偏移”和“到实体”两种终止条件（SW `swEndConditions_e`）；拔模和薄壁做在拉伸本身里。现在这两项是单独的实体编辑。
  - 分割线、投影曲线、组合曲线。
  - 库特征和设计库。
  - 按面设置外观（FreeCAD `Part_ColorPerFace`），贴图（SW `Edit_Decal`）。
- **曲面：** 等距曲面、用曲面切除、用曲面分割实体（现在只能用平面分割）、中面、取消剪裁、删除孔。
- **钣金：** 实体转钣金、切口、边角释放槽、成形工具和冲压、榫槽。2026-12-10 已做：实体转钣金，带切口和释放槽（AF_RESUME_PLAN 9.61）；凹坑、翻边孔、百叶窗、桥形切口四种成形工具（9.62）。与两墙相切的圆柱面不当作折弯；自定义成形工具、加强筋和榫槽没做。
- **焊件：** 型材库、草图截面、穿透点、剪裁/延伸和多种边角处理。现在是 7 种参数截面沿一条折线扫描，只有斜接。
- **模具：** 分型线、关闭曲面、分型面、型芯和型腔。
- **装配：**
  - 文件间的活引用：外部零件现在是冻结的副本，要手动刷新（`ExternalPartLink.cs`）。
  - 智能紧固件（一次填满所有孔、紧固件组合）。
  - 形成和解散子装配。
  - 柔性子装配。
  - 大装配工具（轻化、包络、另存为零件）。
- **工程图：**
  - 裁剪视图、交替位置视图、着色视图。
  - 通用表、焊接表、冲孔表。
  - 自由中心线、装饰点和装饰圆（FreeCAD `TechDraw_2LineCenterline`、`CosmeticVertex` 等）。
  - 孔和螺栓侧视图里的装饰螺纹线（FreeCAD `TechDraw_ExtensionThreadHoleSide`）。
  - 尺寸文字的前缀、格式和小数位（FreeCAD `ExtensionInsertRepetition`、`CustomizeFormat`）。
- **评估：** 比较文档（SW `BodyComparison`、`gtSwTools_e`）、壁厚分析（SW `gtSWThickChk`）。
- **显示：** 渲染器有路径追踪模式（`Cadoryx.Rendering.Occt/Viewer/ViewerTypes.cs`），但没有命令或界面能用到它。
- **网格：**
  - 不能打开 OBJ、PLY、3MF、OFF 网格（FreeCAD `Mod/Mesh/Init.py`）。
  - STL 进来是不能编辑的网格体：没有修补、简化，也不能转成实体（FreeCAD `Mesh_Evaluation`、`Part_ShapeFromMesh`）。
- **分析和加工：**
  - 静力分析只有单个实体的线性静力。FreeCAD 有频率、热、屈曲、接触，梁、壳单元，以及多个求解器。
  - CAM 只有 2.5 轴的轮廓、型腔、钻孔，只用平底铣刀和钻头，一个通用后处理。FreeCAD CAM 有 Adaptive、螺旋、雕刻等加工方式、各种刀具和约 30 个后处理。

**影响小**
- **草图：** 草图块、交线和轮廓线投影、弧形槽、抛物线/双曲线、草图校验修复。
- **零件：** 齿轮/链轮/轴设计向导（现有直齿轮和齿条），独立的几何检查，布尔碎片/异或，曲线桥接，装配体特征（装配里切除、打孔）。
- **装配：** 万向节、铰链、轮廓中心、磁力等配合，运动导出（动画/视频、马达、弹簧、重力）。
- **工程图：** 链式/面积/路径长度尺寸，图纸上插图片和 SVG 符号，几何图案填充，导出 SVG。
- **其他：**
  - 点云和逆向。
  - IFC、CSG 等格式。
  - 表格导入（CSV/Excel）。
  - 模型树文件夹（现在只有图层）。
  - 三维标注、MBD、3D PDF。
  - 插件 SDK。
  - 导入实体的特征识别。
  - 网格转实体和 SubD。

### 5.4 Cadoryx 有、而对方本身没有的

- **相对 FreeCAD 本体：**
  - 钣金和焊件。
  - 带约束的 3D 草图。
  - 直接编辑（推拉、移动/旋转面、替换面、删除面）。
  - 运动中的碰撞检查和凸轮关系。
  - 图纸上的形位公差框和基准、孔表、修订表、自动气泡、自动标注、原生 DWG 导出。
  - 带引导线和端部相切/曲率的放样。
  - PDM、审阅批注、AI 助手和 MCP。
  - 导出后读回的交换核对。
- **相对 SOLIDWORKS 本体：**
  - 内置 CAM。
  - MCP 服务和内置智能体。
  - 命令行工具和程序内命令行。
  - 交换核对。
  - 不需要服务器的本地库。
  - Avalonia 跨平台界面。

### 5.5 建议的顺序

1. **先把已经开始的收尾：**
   - P12 参数关联、P13 回退后编辑、A1 跟指针预览、A4 在剩余自由度内拖动。
   - A5 认出拉伸切除做出的圆柱孔，也能点孔边。
   - 工程图模型尺寸。
   - 2026-12-09 已做（AF_RESUME_PLAN 9.43–9.45）。剩下 P13 的另一半：编辑窗口打开时主窗口仍拒绝修改，文档一变编辑器要重开；草图和有自己编辑窗口的特征在回退状态下仍不能改。
2. **零件基础：**
   - 孔规格（英制和其他标准、管螺纹、槽孔）。2026-12-09 已做（AF_RESUME_PLAN 9.49）。
   - 阵列：第二方向、任意特征、跳过实例，以及第 1 节的草图/表格/填充阵列。2026-12-09 已做（AF_RESUME_PLAN 9.48）。
   - 基准附着方式。2026-12-09 已做（AF_RESUME_PLAN 9.47）。
   - 草图参考尺寸。2026-12-09 已做（AF_RESUME_PLAN 9.46）：会过约束的尺寸作为参考加入，“驱动 / 参考”按钮切换。
   - 第 1 节的螺旋线和螺纹、面圆角、旋转的两侧和到面。2026-12-09 已做（AF_RESUME_PLAN 9.49、9.50）；弹簧磨平端没做，全圆角只支持两平行侧面加矩形中面。
3. **工程图和数据：**
   - 带引线的注释。 2026-12-10 已做（AF_RESUME_PLAN 9.53）。
   - 阶梯和旋转剖。 2026-12-10 已做（AF_RESUME_PLAN 9.54）；半剖没做，旋转剖只有两段。
   - 零件自定义属性和 BOM 列。 2026-12-10 已做（AF_RESUME_PLAN 9.55）；按配置区分的属性值没做，STEP 不写属性。
   - 钣金展开图视图和展开 DXF。 2026-12-10 已做（AF_RESUME_PLAN 9.56）；弧形边上的法兰不展开，展开（Unfold）实体上的孔边是样条。
4. **钣金：**
   - 任意边上的法兰。 2026-12-10 已做（AF_RESUME_PLAN 9.59）；只加在直边上，斜接角的展开被拒绝。
   - 草图折弯。 2026-12-10 已做（AF_RESUME_PLAN 9.60）。
   - 实体转钣金。 2026-12-10 已做（AF_RESUME_PLAN 9.61）；编辑时不能重选固定面和折弯边，相切的圆柱面不当作折弯。
   - 成形工具。 2026-12-10 已做（AF_RESUME_PLAN 9.62）；四种内置工具，没有自定义成形工具。
   - 其中三种接连用在同一个实体上（转钣金，再加边线法兰，再加成形；展开、重算、存盘）的测试见 AF_RESUME_PLAN 9.63。
5. **配置：** 配置能压缩特征和零部件。
6. **其余：** 第 1 节的 B–E，P1，A6，A7，曲面、模具、网格、分析、加工的扩展，再按用户的取舍排。

工作量都是粗估，每一项仍由用户决定做不做。

## 6. 2026-12-11/12 对标竞品全量流程与人体工学升级（用户：“全部去做 / 去全部做完”）

按检查点 A–F 在 `Cadoryx.wpf` 与 NativeAOT `Cadoryx.Avalonia` 双前端及共享核心/内核/命令层落地以下改进（所有检查点均已编译与对应测试验证，最终全套复验与回执见 `.local/evidence/audit-fixes-20261211/receipt.json`）：

- **Checkpoint A（`6e2b9902`，壳层、AI 助手与导出）**：Avalonia 文本框安全快捷键（输入时不再劫持字母快捷键）；3D 视口 `WM_DROPFILES` 拖放打开/导入；AI 助手按文档持久化会话、停止后文档回滚、一键视口截屏上下文与“撤销上一轮 AI 修改”；功能区显式“曲面”入口；STEP/IGES 导出 PMI 开关；STL 单位/分面参数导入框；工程交付一键打包工程图 PDF/DXF。
- **Checkpoint B（`5c39dd0f`，工程图交互）**：20–1000% 滚轮以光标为中心缩放、适配按钮、中键平移、右键上下文菜单；在 2D 图纸上直接点选几何拓扑添加形位公差/基准/气泡/焊接/粗糙度/孔表；所有符号与表格支持画布直接拖拽移动；悬停轮廓高亮；对齐尺寸界线与 ISO 实心填充箭头（`DrawingPageLayout.Fills`）；可选延迟工程图投影更新（`DeferDrawingUpdates`）与展开尺寸过期导出拦截。
- **Checkpoint C（`1913e853`，实体建模与参数关联）**：`DialogKeys` 紧凑鼠标可点 `✓`/`✕` 操作芯片（双前端）与 3D 拾取触发即时预览（`NotifyExternalInput`）；多边圆角/倒角统一半径与 `ApplyToAllCommand`；单孔特征多点阵列（`HoleRecipe.AdditionalPositions` + “从草图点导入”）；反向/对称/双侧拉伸 3D 拖拽手柄（`ExtrudeBackward`）与面上草图默认“添加”；`EditorParameterLinks` 将 `=表达式` 持久化绑定扩展至孔、轮廓局部、面特征与阵列编辑器。
- **Checkpoint D（`7a2ae8d1`，草图绘制体验 — 补齐 P1 关键路径）**：草图画布直接叠加 3D 模型投影底图并一键点选投影（`ProjectEdge` / `ReadUnderlayEdgesAsync`）；几何约束视觉胶囊徽章（`H/V/⊥/∥/T/=/◎/M/⇄/⚓`）；左右方向框选（左→右蓝窗选 / 右→左绿交叉选）；智能尺寸支持平行线距离与两点水平/垂直定向偏移；强力裁剪滑动轨迹；中点/底图/对齐参考线捕捉；垂直/平行直线推断；快捷键 `X`（构造线）、`A`（切线弧）、样条双击/Enter 结束与二次 Enter / `Ctrl+Enter` 快速确认。
- **Checkpoint E（`99952c93`，遮挡拾取、装配 A6/A7/A8、钣金/CAM/FEA）**：遮挡面/边 `SelectOther` 循环选择（`DetectAllShapesAt` / `SelectDetectedAt`）；面/边本地化直接建模右键菜单；零部件插入 `X/Y/Z` ±90° 预览旋转与首个零部件原子自动固定（`AutoFixFirst` 单步撤销）；可保存分步爆炸视图（2026-12-14 起由检查选项卡“编辑视图”创建与编辑；`ExplodedViewBook` + 持久化节 + 顺序展开，补齐 A7 的分步与保存；爆炸线没有补齐：`ExplodeTrails` 只算出每条线的两个端点，2026-12-15 核对时两个界面的 3D 视图都没有调用它，线画不出来）；BOM 面板“含隐藏”开关与 RFC-4180 CSV 导出（补齐 A8）；配置支持压缩特征与装配槽位（`SuppressedFeatures` / `SuppressedSlots`）；配合一键导入机构运动副（`ImportFromMatesCommand`，补齐 A6）；非破坏式钣金 3D 展平/折回切换（`DevelopFlatBodyAsync`）；CAM 3D 视口拾取、进度条刀路回放与 GRBL / Fanuc / Haas / LinuxCNC 后处理器（含 `G81`/`G83` 固定循环）；FEA 安全系数云图（`SafetyFactor`）、点选节点探针与 3D 载荷/约束箭头图示。
- **Checkpoint F（`d3c2865b`，无歧义拓扑持久性、回滚编辑 P13 与窗口收敛）**：新增 `ITopologyRematcher` / `OcctTopologyRematcher` / `TopologyRematchHelper` 与 `RepairStaleTopologyCommand`，在参数化重建时自动无歧义重匹配轮廓圆角/倒角、面特征、拉伸限制面、历史局部特征、精确基准与草图原生投影（交互会话通过 `MainWindowViewModel.Attach` 默认开启 `AutoRematchTopology = true`，拓扑删除/对称分裂/歧义时诚实冻结 `IsStale = true`，独立 `CadDocumentSession` 默认关闭以保留既有严格冻结测试。2026-12-14 起只接受唯一且反向唯一、半径相近、所在面/线上实体数未增加的候选，非对称分裂、同排相似孔和删除时同样冻结；语义绑定的历史圆角/倒角不做几何猜测）；回滚游标（`FeatureCursor`）以上允许直接编辑草图及全部编辑器窗口特征并保持游标位置，新增 `InsertFeatureAtCursorCommand(..., serial: true)` 串联中段插入（2026-12-14 起界面可用：回滚状态下各编辑入口不再因只读返回，回滚条右键“串联插入”，过期特征右键“修复过期引用”）；6 个宽编辑器窗口在 WPF 与 Avalonia 下统一收敛至 `MinWidth = 640`。
- **仍保留的诚实边界**：草图仍在 2D 草图画布窗口编辑（叠加 3D 投影底图并一键投影），而非原地 3D 视口直接草绘；多实体/接触/非线性 FEA 与 3 轴以上联动 CAM 不在本轮范围内；未对全新干净系统运行 MSI 安装验收，亦未向用户真实桌面发送自动化键鼠输入（之后只有 2026-12-16 经用户同意、在发布版 Avalonia 测试实例上做过一次手动复查，查到的问题见 `docs/STATUS.md`）。
