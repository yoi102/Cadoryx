# Avalonia 界面（Cadoryx.Avalonia）

2026-12-06 用户要求在 WPF 界面（`Cadoryx.wpf`）之外追加一个 Avalonia 界面，范围是“与 WPF 完全对等”，并且要能 NativeAOT 发布。
本文件是移植约定，也是进度记录。没写“已验证”的都不能当作已通过。

## 结构

| 内容 | 位置 |
| --- | --- |
| 应用（WinExe，`PublishAot=true`，win-x64） | `Cadoryx.Avalonia/`，命名空间 `Cadoryx.Ava.*`（不能叫 `Cadoryx.Avalonia`：它会在所有 `Cadoryx.*` 命名空间里遮住 `Avalonia`） |
| 测试（xunit v3 + Avalonia.Headless.XUnit） | `Cadoryx.Tests.Avalonia/`，命名空间 `Cadoryx.Tests.Ava` |
| 视图模型、命令、内核、存储 | 与 WPF 共用，不复制 |

WPF 文件与 Avalonia 文件一一对应：`Cadoryx.wpf/Views/X.xaml(.cs)` → `Cadoryx.Avalonia/Views/X.axaml(.cs)`，子目录相同
（`Dialogs`、`Settings`、`Toolboxes`、`Notifications`）；`Cadoryx.wpf/Controls/X.cs` → `Cadoryx.Avalonia/Controls/X.cs`。
注释保留 WPF 版说明行为来由的部分（含日期），并写明对应的 WPF 文件。

## NativeAOT 规则

- 所有视图和每个 `DataTemplate` 都写 `x:DataType`，只用编译绑定（项目已设 `AvaloniaUseCompiledBindingsByDefault`）。禁止 `ReflectionBinding`。
  这相当于 WPF 版“每个视图都有 d:DataContext”的规则，而且绑定路径错误会变成编译错误。
- 不用反射：不用 `Activator`、`Type.GetType(string)`、`MakeGenericType`、`dynamic`、按名字找属性或命令。需要按名字找命令时写显式表
  （例：`Controls/WindowShortcutBindings.Commands`）。
- JSON 一律用源生成上下文（`JsonSerializerContext`）。共享项目里的选项写成
  `CadJsonMetadata.UseReflection ? CadJsonMetadata.Reflection(new JsonSerializerOptions{…}) : 某Context.Default.Options`，读写都走
  `JsonTypeInfo<T>` 重载（`CadJsonMetadata.TypeInfo<T>(options)`）。`UseReflection` 是特性守卫：AOT 下恒为假，分析器知道反射分支不存在；
  JIT 下行为不变。设 `CADORYX_JSON_SOURCE_GENERATION_ONLY=1` 可以让现有 WPF 测试在 JIT 下跑源生成路径。
- 新加的 DataGrid 要把行类型写进 `Cadoryx.Avalonia/TrimmerRoots.xml`：DataGrid 靠反射读行的属性，不保留时 AOT 版的列全变只读、表头不能排序。
- P/Invoke 优先 `LibraryImport`；回调用 `UnmanagedCallersOnly`。

## XAML 对照

| WPF | Avalonia |
| --- | --- |
| `{I18N {x:Static r:LangKeys.X}}` | `{l:Tr {x:Static r:LangKeys.X}}`（`xmlns:l="using:Cadoryx.Ava.Localization"`，`xmlns:r="using:Cadoryx.Lang"`）；代码里用 `Localizer.Get(key)` 或 `Strings.X` |
| `md:PackIcon Kind="X"` | `mi:MaterialIcon Kind="X"`（`xmlns:mi="using:Material.Icons.Avalonia"`，图标名与 Material Design 相同；个别不同的以编译为准） |
| `mah:NumericUpDown`（double） | `NumericUpDown`，`Value="{Binding P, Converter={x:Static cv:DoubleDecimalConverter.Instance}}"`；`Interval`→`Increment`，`StringFormat`→`FormatString`，`HideUpDownButtons="True"`→`ShowButtonSpinner="False"`。代码里给它赋值、自己写转换器时用 `DoubleDecimalConverter.Written(值)`，不要写 `(decimal)值`：.NET 11 起强制转换得到完整的二进制值，没有 `FormatString` 的框会把 12.7 显示成 12.699999999999999289457264240（2026-12-16） |
| `mah:ColorPicker`（uint 颜色） | `ColorPicker`，`Color="{Binding P, Converter={x:Static cv:UIntColorConverter.Instance}}"` |
| `mah:MetroWindow` | `Window`；编辑器窗口用 `EditorWindows.ShowAsync(window)` 打开（停靠在 3D 视图旁、由主窗口拥有、一次一个） |
| `md:DialogHost.CloseDialogCommand` + 参数 | 代码里 `DialogHost.CloseDialog(this, result)`（`Cadoryx.Ava.Controls.DialogHost`） |
| `Visibility` / `BooleanToVisibilityConverter` | `IsVisible="{Binding B}"`，取反 `{Binding !B}` |
| `DefaultToVisibilityConverter` / `DefaultToBooleanConverter` | `cv:IsSetConverter.Set` / `cv:IsSetConverter.NotSet` |
| `DataTrigger` 样式 | 绑定加转换器，或 `Classes.x="{Binding B}"` 配合选择器样式 |
| `Style="{StaticResource PanelField}"`（HeaderedContentControl） | `Theme="{StaticResource PanelField}"`；`PanelFieldStacked` 同理 |
| `Style="{StaticResource PanelHint}"` | `Classes="PanelHint"`；`PanelSecondaryButton` → `Classes="PanelSecondary"`；主按钮 → `Classes="accent"` |
| 没有样式的 `Button`（Material Design 的隐式样式） | `Classes="Filled"`；`MaterialDesignFlatButton` → `Flat`，`MaterialDesignFlatSecondaryButton` → `FlatSecondary`；不要写对所有 Button 的样式（全局的或视图里只写 `Button` 的选择器，会改到别的控件模板里的按钮）；类已给 Material Design 的高度、内边距、圆角和拉满，按钮的大小、外边距和对齐照写 WPF 的属性，按钮之间的空用外边距而不是面板的 `Spacing`；`Shell/ButtonClassParityTests` 核对每个按钮的外观和大小 |
| `dk:DialogKeys.EnterAction="Confirm"` | `c:DialogKeys.EnterAction="Confirm"`（`xmlns:c="using:Cadoryx.Ava.Controls"`），`BeforePreview` 同理 |
| `RelativeSource AncestorType` 取上层 DataContext | `{Binding $parent[ItemsControl].((vm:T)DataContext).X}` |
| `SelectedValue="{Binding P}"`（下拉框、列表） | 一律写成 `SelectedValue="{Binding P, Converter={x:Static cv:ListValueConverter.Chosen}}"`。Avalonia 的列表每次拿到条目（窗口或面板生成、面板换了文档、视图模型重做列表）都会先清空 `SelectedValue`，双向绑定把这个 null 写回视图模型，随后找回的值抵消不了 null 已经触发的处理（2026-12-16：圆角后弹出全圆角编辑器、选了结果类型后拔模角归零、切换文档后丢掉目标零件和图层、再次打开沿拷贝面扫掠的特征时丢掉拷贝的面）。转换器不把“未选中”写回；`ListValueBindingTests` 逐个检查所有视图。按行绑定（`SelectedItem`）的下拉框，条目和选中行都经过同一个会换的对象（`{Binding Document.…}`，工具表单的草图轮廓、基准面、旋转轴、螺旋平面、弹簧截面）时也要加：换文档时它把 null 写给换走的那个文档，拉伸工具的轮廓就丢了。自己的 DataContext 随文档换的工具视图不受影响（实测）。条目重做后由 `Controls/ListValues` 重新选中同一行。有一行的值就是 null 的下拉框（扫掠支撑面的“无”、移动面的“沿法向”）不能按值绑定：转换器会把选中这一行当成“未选中”。这种下拉框按行绑定到一个忽略 null 的属性（`SelectedItem="{Binding SupportKindChoice}"`、`MoveKindChoice`；孔编辑器的 `SeatChoice` 用空字符串表示“无”，也是同一做法），同一组测试会指出漏改的 |
| 用户起的名字（零件、文件、分支）作菜单项、复选框、单选框、按钮、标签、选项卡的内容 | 两套界面都把名字放进单独的 `TextBlock`，不要直接写 `Content`/`Header`：这些控件把第一个 `_` 当成访问键的标记，“支架_1”会显示成“支架1”。Avalonia 的 `MenuItem` 这样写时读屏软件拿不到名字，要另设 `AutomationProperties.Name`。列表项、下拉框、树、`Expander` 和提示框没有这个问题（2026-12-16） |
| `ToolTip="..."` | `ToolTip.Tip="..."` |
| `AutomationProperties.AutomationId` | 原样保留同样的 Id（测试按 Id 找控件） |
| 滚动条（`MaterialDesignScrollBarMinimal`） | 不用写：`Themes/Panels.axaml` 的全局样式让每个滚动条站在内容旁边（10 px 平直滑块、无箭头、不自动隐藏），表格的表头和行也让开它。Fluent 原来的滚动条浮在内容上、指针移上去还会变宽，盖住右边缘的下拉箭头和数字框的上下按钮（2026-12-16）。列表、树和文本框的模板自己给 `AllowAutoHide` 赋值，普通样式改不动，所以选择器带一个类条件；真要让滚动条浮在内容上的视图加类 `BarOverContent`（目前没有） |
| 表格的表头（`App.xaml` 的 `DataGridColumnHeader` 样式） | 不用写：两套界面的全局样式让表头放不下时在词间折行；`Themes/Panels.axaml` 另把主题给每列留的 32 px 排序箭头位置改成 8 px。窄列和 `*` 列要写 `MinWidth`，放得下表头里最长的词：宽度不够时表格会从各列扣，扣到只剩一个字母。WPF 的表头左右各有 16 px 内边距，也要算进去（2026-12-16） |
| `ctl:ListFormPanel`（列表和所选行的表单） | `c:ListFormPanel`，分法在共享的 `ListFormShare`：放得下两者才并排，否则列表在上、表单在下，列表占高度的 34 %（120 到 220 px） |
| 编辑窗口里的 `TabControl` | 加 `Classes="EditorTabs"`：选项卡高 36、字 14，内容和窗口一样宽。Fluent 的 24 px 选项卡在停靠的窄窗口里会占两行 |
| 折叠区（`PropertySection`，`Expander` 的隐式样式） | 不用写：`Themes/Panels.axaml` 的全局样式。标题在指针移上去、按下和停用时都没有底色（Fluent 给这三种状态单独的底色，深色主题里是黑块，2026-12-16） |
| 主题里带条件的规则（`:selected`、`:disabled`、`:pointerover`、`[属性=值]`） | 不带条件的样式盖不住它们：选择器写上同样的条件，或者改它们用的主题资源（`Styles.Resources`） |
| 主窗口状态栏的提示与按键提示 | `c:MessageAndHintsPanel`、`c:HintRow`，两套界面各有一份，分宽度的规则在共享的 `StatusBarShare`（长提示要多少给多少，按键提示整条让位） |
| 打印（PrintDialog） | Avalonia 没有打印接口：系统打印对话框 + GDI（`Controls/Win32Printing.cs`） |
| `InputGestureText="Alt+←"` | `InputGesture` 留给命令搜索，显示的文字用 `sh:MenuGesture.Text="Alt+←"`（`Controls/Shell/MenuGesture.cs`） |

## 登记

- 视图：在本组的 `Registration.cs` 里用模块初始化器登记，`ViewRegistry.Add<视图模型, 视图>()`。主窗口、对话框宿主、停靠面板都通过
  `ViewLocator` 找视图，不用 WPF 的隐式 DataTemplate。
- 编辑器宿主（`IXEditorHost` 等）：同一个初始化器里 `ServiceRegistry.Add(s => s.AddSingleton<IXHost, XHost>())`，它会覆盖
  默认组装。2026-12-06 全部宿主移植完后，占位类 `UnportedHosts` 已删除。
- 有未保存修改提问的编辑器：`ClosePrompt.Attach(window, editor)`，问题显示在编辑器窗口自己的对话框宿主里。

## 测试

- 每个移植的视图在 `Cadoryx.Tests.Avalonia` 里有无头测试（`[AvaloniaFact]`）：用真实视图模型构造视图、显示在窗口里，检查关键控件和
  WPF 版 `Cadoryx.Tests.UI`、`Cadoryx.Tests.Window`、`Cadoryx.Tests.Unit` 里对同一视图测过的行为。
- 新的编辑窗口要加进 `EditorsB/EditorReachTests.cs`（WPF：`Cadoryx.Tests.Window/EditorReachWindowTests.cs`）：它在三种语言、设计大小到最小尺寸、每个选项卡里
  检查窗口里的控件和文字都看得到或能滚动到，没有互相重叠，表头的词没有切断。它在单独的进程里跑，用真实字体排版。
- 发布版测试 `PublishedApplicationTests` 和 `Viewport/PublishedViewportTests`：`CADORYX_AVALONIA_APP` 指向 NativeAOT 发布目录时，
  在隐藏桌面上用 Mesa 软件 OpenGL 启动 `Cadoryx.Avalonia.exe --self-check`（`Diagnostics/SelfCheck*.cs`、`TitleBarCheck.cs`）：
  - 建方块、存盘读回、导入工作进程读 STEP、原生视口画出方块、用真实服务组装主窗口并在 3D 视图窗格画出方块、删除仍被引用的实体被拒绝；
  - `dwg`：工程图经 ACadSharp 写 DWG、写 DXF 再读回；`datagrid`：参数表的可编辑列和按列排序；
  - `title-bar`：Windows 对标题栏各点的命中（空白处与标题是标题栏，命令是内容，系统按钮不是标题栏）、双击最大化与还原、全屏铺满显示器；
  - `input-*`：向主窗口 3D 视图的原生窗口发鼠标和键盘消息：点选、点空处清除、右拖旋转、中拖平移、滚轮缩放、双击编辑、右键菜单、
    菜单打开时按键只关菜单、F 适配、H/Alt+H、Delete（被引用时拒绝）、G 键盘移动；取消新圆角后命令结束、不再打开别的编辑器
    （`input-fillet-window-alone`）；主窗口的对话框打开时上方没有原生窗口，关闭后视图回到原处（`input-dialog-over-the-view`）。
    每条消息之前先松开线程键盘状态里的所有键：线程开始时带着用户键盘上正按着的键，隐藏桌面又收不到松键（2026-12-16：留着一个 Shift，
    点空处不清除，右键不出菜单，F 变成漫游）；
  - `look-*`：主窗口（含 3D 视图）、3D 视图的右键菜单、文件菜单、功能区按钮的提示框、设置对话框、草图编辑器、工程图窗口，按明暗两种
    主题、中英两种语言（另加浅色日文），以及 125 %（浅色英文）和 150 %（暗色中文）的缩放画成 PNG，逐像素检查（不透明、文字和图标画出、
    3D 视图画出方块、对话框卡片盖住底下、滚动条不压住输入框、按钮、文字和表格单元（`UnderBars`）、主题与语言对；125 %、150 % 的每张图都是 100 % 的按比例放大：各部分误差 4 像素内，缩回 100 %
    后按 12 像素的块比亮度，差 24 以上的块不超过 2 %），并核对中日文字实际排版用的字体。窗口和弹出窗口取合成器的快照
    （`Compositor.CreateCompositionVisualSnapshot`，按自己的缩放，与屏幕同一条绘制路径）；不用 `RenderTargetBitmap`：Avalonia 12.2.1 里
    它在高于 100 % 时把带阴影的 Border 里的内容（对话框卡片）再缩放一次（`ParityRenderingTests` 有对应测试）。快照画不到的部分照屏幕上的位置补上：3D 视图用它自己的截图贴在原生子窗口
    的位置（原生子窗口必须在 Avalonia 给视图留的位置上，误差 1.5 像素内），菜单和提示框是单独的弹出窗口，各自画好后贴到它们在屏幕上的位置。
    每种缩放下还问标题栏空白处和文件菜单的命中，右键菜单要选中点下去的方块（屏幕像素换成视图像素），属性面板要显示它的图层。截图和
    `look.json`（文字被截的地方、字体、3D 视图的位置）留在测试输出的 `published-evidence` 下；
  - `mcp`：启动发布目录里的 `Cadoryx.Mcp.exe`（NativeAOT），经它向主窗口的 MCP 服务（自检专用管道，不碰用户自己的，HTTP 关闭）发
    initialize、tools/list、cad_status；服务未开时与停掉后都回错误，关闭输入后桥接程序正常退出。
- 3D 视图（原生 OCCT 子窗口）在无头平台上不创建；它的行为由发布版自检覆盖。
- 要 Skia 真正画出像素或排版的测试（工程图画布、打印条带、应力图、经 Microsoft Print to PDF 的真实驱动打印、中日文实际用到的字体）
  在单独的测试进程里跑（`DrawingRenderingProcessTests`、`ParityRenderingProcessTests` 启动它们）；没装该打印机或这些字体的机器上那一项跳过。
  `SkiaTestProcess.RunAsync(测试类)` 启动这样的进程；其中 `SkiaTestAppBuilder` 是完整的应用（样式、视图、`UiFonts`）加 Skia，文字与屏幕上一样宽，
  `StatusBarFontTests` 用它量状态栏的每条提示。应用在里面跑过的 `HeadlessUnitTestSession` 不要释放：Avalonia.Headless 12.2.1 会在那里一直等，
  进程随测试结束。
  无头测试只能核对字体属性，不能核对排版实际取的字体（2026-12-08 字体链在无头测试里对、在发布版里不对）。
- 发布目录里要有的文件（`Cadoryx.Mcp.exe` 且无 `Cadoryx.Mcp.dll`、`LICENSE`、`licenses/`）由 `PublishedApplicationTests` 检查；
  `Parity/ThirdPartyNoticesTests` 核对 Avalonia 的第三方声明与它的锁文件一致。
- 测试一次跑一个（程序集级关闭并行）：无头平台只有一个 UI 线程，`TestUserData` 改的是进程级环境变量。
- 画布画了什么，把 `Render` 画进 `DrawingGroup` 来看：Avalonia 12 记下的几何是 `PlatformGeometry`（不是 `LineGeometry`、`EllipseGeometry`），
  按笔和 `Bounds` 判断；文字是 `GlyphRunDrawing`，放在带平移变换的组里，字形的基线位置是相对于组的，要按组的变换分开各段文字
  （`SketchEditorWindowTests.Texts`）。草图编辑器在后台求解时（`IsWorking`）画布不收点击，连续点击之间要等它空闲。
- 发布：`dotnet publish Cadoryx.Avalonia/Cadoryx.Avalonia.csproj -c Release -r win-x64 --artifacts-path <G 盘目录>/ap -o <G 盘目录>/AvaAot`。
  只用 `-o` 时被引用项目的 bin/obj 仍写进各项目自己的目录（C 盘），加 `--artifacts-path` 才全部落在 G 盘；`CadoryxPublishMcpBridge`
  另起的 `Cadoryx.Mcp` 发布也带上同一个目录。编译测试同样：`dotnet build ... --artifacts-path <G 盘目录>/ap -o <G 盘目录>/TestsAva`。
  发布带运行时还原，会给被引用项目的 `packages.lock.json` 临时加上 win-x64 段，这些不入库（与 WPF 和 Debug 构建一致），发布后用
  `git restore` 还原。

## NativeAOT 下的共享层处理

- JSON：各共享项目都有源生成上下文，AOT 下只用它们（`CadJsonMetadata.UseReflection` 为假）；JIT 下仍是原来的反射选项，只是在创建处
  就设为只读（`MakeReadOnly(populateMissingResolver:true)`，与第一次使用时一样，写出的文字不变）。等价测试保证两种写法逐字节相同，
  也与改成 `JsonTypeInfo` 重载之前（`a26b12e1`）写出的相同（`Cadoryx.Tests.Unit/Storage/JsonSourceGenerationEquivalenceTests.cs`、
  `Agents/ViewModelJsonEquivalenceTests.cs`、`Json/`，含 `JsonMetadataEquivalenceTests.cs`）。
- 删除前的引用检查（`Cadoryx.Commands` 的 `DocumentReferences`）靠反射遍历文档快照的字段：字典改走 `IDictionary`，默认的
  `ImmutableArray` 用枚举异常判断（JIT 结果不变）；文档模型 `Cadoryx.Db` 的字段元数据由 `Cadoryx.Avalonia/TrimmerRoots.xml` 保留。
  不保留时，AOT 版会把仍被引用的实体删掉（自检 delete-referenced 曾失败）。
- MessagePipe：2026-12-11 起 WPF 与 Avalonia 均已彻底移除 `MessagePipe` 依赖，统一通过 `IApplicationThemeService.ThemeChanged` 事件同步主题变化。
- 双前端共享基础设施（2026-12-11 抽取）：Win32 原生 3D 子窗口（`Cadoryx.Rendering.Occt/NativeViewportWindow.cs`，`[UnmanagedCallersOnly]` 窗口过程）、自动恢复调度器（`Cadoryx.ViewModels/RecoveryHost.cs`）、侧边栏标签格式化（`SideLabelFormatter`）、可重复命令表（`RepeatableCommands`）与 19 个工程图选择项构建器（`DrawingWindowChoices`）均已合并到共享层，WPF 与 Avalonia 的 `OcctViewportHost` 收敛为 ~105 行薄适配器；`Cadoryx.Avalonia` 已移除对 `Cadoryx.NativeOcct` 的直接项目引用。
- 2026-12-11/12 流程与人体工学对等更新（`6e2b9902`..`d3c2865b`）：Avalonia 同步落地文本框安全快捷键、3D 视口 `WM_DROPFILES` 拖放、工程图缩放/平移/2D 拓扑拾取/拖拽与 ISO 实心箭头、`DialogKeys` `✓`/`✕` 操作芯片（2026-12-14 已按 2026-12-05 的决定移除）、草图 3D 投影底图/约束胶囊/框选/捕捉、遮挡 `SelectOther`、面/边直接建模菜单、爆炸线、配置特征/槽位压缩、非破坏式钣金 3D 展平、CAM 后处理与回放、FEA 安全系数/节点探针/3D 图示、无歧义拓扑重匹配、回滚编辑及 6 个宽编辑器 `MinWidth = 640` 收敛；全部保持编译绑定与零反射 AOT 契约，并更新 `TrimmerRoots.xml` / JSON 源生成上下文。
- 裁剪/AOT 分析警告：Cadoryx 自己的代码 0 条。第三方包的一行汇总（IL2104/IL3053）在各自用到的路径被自检证明之后才关掉：
  MessagePack（save-and-read）、ACadSharp 及 CSMath/CSUtilities（dwg；ACadSharp 整个保留，`TrimmerRootAssembly`，否则写 DWG 时找不到
  无参构造函数）、Avalonia.Controls.DataGrid（datagrid；行类型在 `TrimmerRoots.xml`）、AvalonDock.DependencyInjection（main-window）。
  `-p:TrimmerSingleWarn=false` 能列出汇总后面的明细。
- 界面文字：中文和日文是 `Cadoryx.Lang` 的卫星程序集。NativeAOT 下资源管理器不能从磁盘加载卫星程序集，必须编进 exe；编译器的目标只收
  NuGet 包的卫星，不收被引用项目的，所以项目里的 `CadoryxIlcReferencedSatellites` 目标把它们交给编译器（2026-12-08 之前发布版切到中文
  仍是英文，是 look 截图发现的）。
- MCP 桥接：WPF 用项目引用把 `Cadoryx.Mcp.exe` 带到程序旁边；NativeAOT 下项目引用会把它编进主 exe，所以 `CadoryxPublishMcpBridge`
  目标在发布后把 `Cadoryx.Mcp` 单独以 NativeAOT 发布到同一目录（设置页给出的注册命令指向它）。它唯一一处反射序列化改用源生成的
  `McpBridgeJson`（默认选项下写出的文字相同），项目开了 `IsAotCompatible`。共享视图模型的 `StartMcpService` 可传管道名，只给自检用，
  WPF 照旧用默认名。
- exe 的大小见“进度”；OCCT 原生库另在发布目录。

## 已知差异

2026-12-08 补齐了停靠拖动、标题栏、菜单快捷键文字、菜单占住鼠标、逐页纸张打印、应力图渐变、草图字距、最近颜色、暗色配色、发布版的
中日文界面（卫星程序集）、按语言的字体、随程序发布的 MCP 桥接程序和许可证/第三方声明。还剩的差异：

- 面板停靠：侧栏按钮或面板标题拖到六个区之一（`ToggleDockHost`），右键菜单“移到……/隐藏”也保留。六个区都在侧栏和面板上，文档区
  不是放置区（WPF 相同）；但拖过 3D 视图时，跟随指针的面板名被原生子窗口挡住（WPF 的覆盖层是单独的窗口）。区名跟界面语言（WPF 的
  AvalonDock 只有英文）。布局文件不同：WPF 是 `toolbox-layout-2.json`，
  Avalonia 是 `avalonia-toolbox-layout.json`。
- 主窗口的对话框与 3D 视图：Avalonia 的对话框由主窗口自己画，原生 3D 视图是独立的子窗口，会盖在它上面，所以对话框打开时要藏起来
  （`DialogHost` → `OcctViewportHost.SuspendAll`）。Avalonia 把原生控件放在自己的容器窗口（`AvaloniaDumbWindow`）里，只有控件本身不可见时
  才隐藏容器，所以连控件一起设为不可见（2026-12-16：此前只隐藏原生子窗口，容器窗口停在最后一帧画面上盖住对话框，用户只看到变暗、
  点不动的窗口）。发布版自检的 `input-dialog-over-the-view` 步骤用 Win32 枚举主窗口的子窗口，对话框卡片上方不许有可见的原生窗口。
  WPF 没有这个问题：它的对话框是独立的弹出窗口，在 3D 视图前面（`ADialogOfTheMainWindowLiesInFrontOfTheThreeDView`）；那里 `SuspendAll`
  藏起视图约 50 毫秒后，WPF 的 HwndHost 在下一次布局时又把它显示出来，所以对话框旁边的视图仍可见、可点。
- 标题栏：窗口自己画 30 px 的标题栏（`ExtendClientAreaToDecorationsHint`），左边图标、GitHub、文件菜单，中间标题，右边置顶、主题、语言，
  再右是系统按钮（给它们留了固定的 140 px）。全屏时 Avalonia 可能在顶边弹出带关闭按钮的条，WPF 全屏没有标题栏。
- OCCT 封装的部署清单：NativeAOT 把托管封装编进 exe，发布后目标 `CadoryxDropManagedOcctManifestFiles` 使用平衡 JSON 分词重写器从发布目录清单中精准移除 `kind: managed` 条目（不再依赖多遍正则），原生文件照常校验 SHA256。
- 打印：系统打印对话框 + GDI（`Controls/Win32Printing.cs`）。每张图纸用自己的纸张和方向（每页前用对话框返回的设置的副本 `ResetDC`），
  按条带以打印机全分辨率输出；“缺纸”提问与 WPF 相同。经真实驱动只试过 Microsoft Print to PDF（测试：A4 竖、A3 横两张图纸出成两页、
  各用自己的纸），没在实体打印机上试过；选了“缩放到纸张”时每张都用对话框的纸，只按图纸转方向。
- 静力分析结果图：软件光栅化，逐顶点颜色插值加深度测试；边缘 2×2 超采样（拖动时 1 个），颜色取自 1024 级的色表，与 WPF 的 3D 渲染
  在像素上不完全相同。
- 草图文字：HarfBuzz 排版（含字距）后由 SkiaSharp 取字形轮廓，不是 WPF 的文字排版；只核对过 Arial 的 AV、VA、HH。
- 最近颜色：会话内一张表，所有取色器共用（最新在前、最多十个）；在取色器旁边一行色块，不在下拉里面；没有“最近颜色”标题
  （WPF 的 MahApps 标题是英文，也没翻译）。设置里四个取色器颜色一变就记，其他的在下拉关闭时记，与 WPF 各处的设定相同。
- 主题：Fluent 加强调色代替 Material Design 调色板。暗色的窗口、对话框、功能区、状态栏（#323232）、停靠背景（#252729）、面板卡片
  （#1C1E21，边 #141517）取自 WPF 版的截图。浅色 2026-12-08 与 WPF 的截图逐项对过（`Cadoryx.Tests.Window/LookPictureWindowTests.cs`
  设 `CADORYX_WPF_LOOK` 时在隐藏桌面上画 WPF 的主窗口、设置、草图编辑器、工程图窗口两种主题，并记下 WPF 实际解析出的画刷）：窗口底色
  #F2F2F2、功能区和对话框 #F1F1F1、正文 #E5000000、卡片边 #D1D1D1、文档区是卡片；面板标题栏、侧边按钮、文档标签用 WPF 的灰色各状态
  而不是强调色填满；主窗口标题栏 #002984（失去焦点 #808080）白字，两种主题相同；功能区标签 48 高、整宽下划线，功能区按钮文字用主色；
  暗色的主色是 Material Design 按对比度调过的 #7F86F2 配黑字（`Themes/PrimaryPalette.cs`）；对话框遮罩黑 0x50；模型树选中行
  #1F808080 加主色标记（`Shell/LightThemeLookTests.cs` 按属性值核对）。
  按钮 2026-12-08 按 WPF 视图逐个对过（run `avalonia-buttons-20261208`）。WPF 的隐式按钮样式是 Material Design 的凸起按钮（主色填满），
  Avalonia 的普通按钮是 Fluent 灰；给 Button 加全局样式又会改到别的控件模板里的按钮（标题栏、日历、日期选择、SplitButton、文本框清除），
  所以视图里每个按钮都写明类（`Themes/Panels.axaml`），各样式的值从 Material Design 的样式和模板读出（MaterialDesignThemes 5.4.0）：
  填满 `Filled`（及 `EditorButton`、`RowButton`、`MainAction`、Fluent 的 `accent`）主色白字（暗色黑字），文字居中半粗，不能用时仍是主色、
  整个按钮 38 %（WPF 截图里不能用的“添加视图”浅色 #ADB4DA、暗色 #4F527B；原来是 Fluent 的灰色禁用按钮）；描边 `PanelSecondary`
  （PanelSecondaryButton，即 MaterialDesignOutlinedButton；装配关系、审阅、实例三个 WPF 视图把它设为全部按钮的隐式样式）边和字都是主色
  （原来字是黑/白）；扁平 `Flat`（及 `SecondaryAction`、`TreeSearchAction`）字为主色、半粗；扁平次色 `FlatSecondary`
  （MaterialDesignFlatSecondaryButton：确认、未保存、进度对话框的放弃和取消）字为按背景调过的次色（浅色 #007AC1、暗色 #03A9F4）；
  扁平和描边按钮在指针下用字色的 16 % 打底。原来没有类的 236 个按钮现在 171 个填满、58 个描边、5 个扁平次色、1 个扁平（消息面板的
  清除），只剩主窗口标题栏的图标（WPF 是 MahApps 的窗口命令）；代码里建的实体编辑对话框“取消”填满、导入通知的“取消”扁平。三个描边
  视图原来对所有 Button 的局部样式改成只对它们的类。`Shell/ButtonClassParityTests` 把每个 Avalonia 视图的按钮与同名 WPF 视图的按钮配对
  （自动化 Id、名字、命令、点击处理，再按文字），经 BasedOn 链和视图的隐式样式求出 WPF 的外观，与类对应的外观逐个比；`Shell/ButtonLooks`
  在工程图窗口、草图编辑器、审阅、消息、装配关系面板和未保存文档对话框里按两种主题核对每个显示的按钮画出的颜色和透明度。按对比度调整
  颜色改成 Material Design 的查找（`PrimaryPalette.Adjusted`：原来按十分之一步逐步找，主色结果相同，次色得 #007BC2 而 WPF 是 #007AC1）。
  同日第二步（run `avalonia-buttonsize-20261208`）补上大小、阴影和状态：各类按 Material Design 给 32 高、内边距 16,4、圆角 2（原来是
  Fluent 的 8,5,8,6、不定高、圆角 3），并像 WPF 的按钮一样在所在空间里横竖拉满、内容居中（Fluent 的按钮靠左、竖直居中，草图编辑器的
  “删除所选”因此原来不拉满）；视图自己的样式和属性照 WPF 对应按钮的值。填满按钮带 Material Design Dp2 的阴影（`Themes/ButtonShadows.cs`：
  Avalonia 的模糊和偏移的量法与 WPF 的 DropShadowEffect 不同，按 WPF 画出的像素取模糊 3、下移 1，每个像素与 WPF 差 7 以内），指针下或
  键盘焦点时 180 ms 内加深为全黑、底色仍是主色（原来是主色 90 %、没有阴影）；按下时 Material Design 从按下点在 1.2 s 内扩出反馈色
  26 % 的波纹，这里按下即整块叠上（填满按钮是主色上叠白 26 %，浅色 #717EC8；扁平和描边按钮是字色 38 %），也不像 Fluent 那样按下时
  缩小。`Shell/ButtonClassParityTests` 的第二个测试按同样的配对逐个比高、最小高、宽、最小宽、内边距、外边距、对齐、内容对齐和圆角
  （WPF 一侧经样式链到 Material Design 的值，Avalonia 一侧经类、视图样式和属性到 Fluent 的默认值，Fluent 的默认值由
  `LightThemeLookTests` 核对），并且不许按钮所在的面板用 Spacing（WPF 用外边距）；为此改了消息、导出选项、文字提示对话框的间距和最小
  宽度，装配关系“配合”的最小高度和换行，快捷键设置的工具按钮，起始页按钮的圆角和对齐，进度对话框“取消”的竖直对齐。
  Fluent 的按钮把自己的内容裁在边界内，阴影因此原来一点也没画出来（发布版截图里按钮下面就是底色），这几类按钮现在不裁。应用经 ANGLE
  在 GPU 上用 Skia 画，阴影比测试里 CPU 上的 Skia 四周小半个像素（截图里按钮下方比底色深 54 26 9 2，CPU 上 68 41 16 4，WPF 66 41 19 7），
  所以阴影向外扩半个像素（`ButtonShadows.Spread`）。不能用的填满按钮不画自己的边：GPU 上的 Skia 把 38 % 分别用在
  每样画的东西上，边叠在填充上，按钮四周比填充深一圈（#979FD1，WPF 是均匀的 #ADB4DA）。不画边时填充只盖到边上那个像素的一半，四周反而
  浅一圈（#CACDE0，填充 #AEB4DA），这一点仍与 WPF 不同：让填充铺到边（BackgroundSizing）时 Avalonia 不画阴影，按 GPU 调的半透明边在 CPU
  上又会变深。`Viewport/PublishedLook` 在发布版的浅色截图里把工程图窗口“新建图纸”上下的阴影与 WPF 的比（差 12 以内），并核对
  “添加视图”（不能用）的填充是 WPF 的颜色、四周不比填充深；`Parity/ParityRenderingTests` 用 CPU 上的 Skia 把去掉那半个像素的阴影与 WPF 比，并经合成器
  画一个填满按钮和一个不能用的：阴影与样式给的一样（没有被裁），不能用的是它的 38 %，（CPU 上）边与填充同色。
  输入框同 WPF 一样高（同一 run）：WPF 窗口的字号 12 下 Material Design 的文本框、下拉框是 25 高，MahApps 的数字框（有无上下按钮）28
  （`tools/mdinputs.ps1` 在 WPF 里量出，数字框按 WPF 截图里的位置推出），Fluent 的都是 32，草图编辑器右栏因此比 WPF 长约 35 像素，
  “删除所选”下半截在滚动区外。现在 `App.axaml` 把 Fluent 的 TextControlThemeMinHeight、ComboBoxMinHeight 设为 25 并收小上下内边距，
  数字框 28（`Themes/Panels.axaml`）；字仍是 Fluent 的 14，在框里放得下（`LightThemeLookTests` 核对高度和字的位置）。发布版自检记下
  草图编辑器右栏的可见部分和“删除所选”，`PublishedLook` 核对它整个在可见部分里且与面板同宽。
  还不同的：按下的波纹不从按下点扩散；不能用的填满按钮四周浅一圈（见上）；文本框、下拉框、数字框、复选框的外形是模板不同（Material Design 是下划线式，这里是框）；
  标签的字比 WPF 大（见下），右栏仍比 WPF 长十来像素；编辑器和工程图窗口
  用系统标题栏，WPF 是蓝条；文档标签没有“活动”状态（3D 视图是原生子窗口，跟踪不到它的焦点）；选中行的底色从最左边铺起；面板宽度等
  布局尺寸有几像素的差。Fluent 的字比 MahApps 的大（窗口的字 14，MahApps 是 12；主窗口状态栏 2026-12-16 起是 12，同 WPF），个别固定宽度的控件加宽了（通知位置下拉 300 而不是 260）。数字框的上下按钮按
  MahApps 改成 22 px 宽。
- 字体：WPF 按元素的 `Language`（界面语言，`InterfaceLanguage.cs`）取中日文字体；Avalonia 的文字没有语言，缺字时交给系统回退，
  中文一行曾排成 Meiryo 夹一个繁体 JhengHei UI 的字，日文曾用中文字体。FontFamily 里写的逗号字体链在 Avalonia 12 不参与回退。现在
  应用的 `FontManagerOptions.FontFallbacks` 是随界面语言变的表（`Themes/UiFonts.cs`：中文 Microsoft YaHei UI → Microsoft YaHei → SimSun，
  日文 Yu Gothic UI → Meiryo UI → Meiryo → MS UI Gothic，英文为空即照旧），拉丁字母仍是 Segoe UI；顶层窗口的字体名也随语言变，好让
  已开的窗口换语言后重新排版。Skia 排版测试和发布版截图都核对实际用到的字体。日文界面里只有简体才有的字（如“题”）仍由系统回退取字。
  字形排版仍是 HarfBuzz，与 WPF 的 DirectWrite 在像素上不同。
- 高于 96 dpi 的缩放：自检所在的隐藏桌面只有 96 dpi 的显示器，125 %、150 % 是给窗口发 `WM_DPICHANGED`（新 dpi 和按比例放大的建议
  位置）模拟的：Avalonia 按新缩放重新排版和画，原生 3D 子窗口随之移到新位置（自检核对误差 1.5 像素内）。系统按钮和窗口边框由 Windows
  按显示器的 dpi 画，模拟改不了它们，所以没有核对。模拟后再把窗口调到客户区正好按比例放大：编辑器窗口的标准边框不随消息放大，客户区
  会多出边框的一部分；主窗口自己画边框，Avalonia 按新 dpi 算它；真实的高 dpi 显示器、在不同缩放的显示器之间拖动窗口都没试过。
- 下拉框：Avalonia 的 ComboBox 在选项清空后保留 SelectedValue，但该值的选项再加回来时不再选中它（WPF 会）。属性面板每次选择都重建图层
  列表，选中方块、取消、再选中后图层框是空的（look 截图发现）。`Controls/ListValues.cs` 对所有下拉框补上这一步：没有选中项而值有对应
  选项时选中它，值本身不变；`PropertiesPanelTests` 有对应测试。
- 提示框：Avalonia 和 WPF 一样在指针处打开。自检的桌面不是输入桌面，程序移不动指针，所以截图时临时让提示框在按钮下方打开，之后还原。
- 纹理导入只收 PNG 和 JPEG（与 WPF 相同），用 SkiaSharp 解码。
- 新文档在共享视图模型里算“未保存”，所以关闭全部时会先问（WPF 相同）。

## 进度

2027-01-02（run `wrapper-preview29-20270102`）：升级至 `nuget.org` 上的 OCCT.Wrapper `8.0.1-preview.29`（p114，D198，MIT，双 TFM `net6.0;netstandard2.0` + `occt/native/`）。`licenses/THIRD-PARTY-NOTICES.Avalonia.md` 重新生成并通过 `-Check`；NativeAOT 发布（含 `Cadoryx.Mcp`）0 警告，发布目录根目录 0 个原生 DLL、`occt/native/` 下 77 个原生 DLL、`Foundation.json` 版本 `8.0.1-preview.29` 且 `managed=0`；整套 Avalonia 测试连同发布版自检 259 通过、0 失败（另有 13 项按环境条件跳过）。

2026-12-31（run `wrapper-preview28-20261231`）：升级至 `nuget.org` 上的 OCCT.Wrapper `8.0.1-preview.28`（p113，MIT 许可，双 TFM `net6.0;netstandard2.0`，原生 DLL 统一部署至 `occt/native/` 子目录）。`licenses/THIRD-PARTY-NOTICES.Avalonia.md` 重新生成并通过 `-Check`；`CadoryxDropManagedOcctManifestFiles` 正常剔除双 TFM 清单中的两条 `managed` 条目并保留 `occt/native/` 原生条目。NativeAOT 发布（含 `Cadoryx.Mcp`）0 警告，发布目录根目录 0 个原生 DLL、`occt/native/` 下 77 个原生 DLL；整套 Avalonia 测试连同发布版自检 259 通过、0 失败（另有 13 项按环境条件跳过）。

2026-12-25 / 2026-12-27（run `wrapper-p105-20261225`、`wrapper-nuget-20261227`）：先后改用 OCCT.Wrapper `8.0.1-preview.24`（p105）与 `nuget.org` 上的 `8.0.1-preview.25`（p106，MIT 许可，移除本地 feed）。`licenses/THIRD-PARTY-NOTICES.Avalonia.md` 重新生成并通过 `-Check`，修正 `Cadoryx.Tests.Avalonia/Parity/ThirdPartyNoticesTests.cs` 在首个 `## ` 处停止解析顶层包表格。两次升级后均重新做了 NativeAOT 发布（0 警告），整套 Avalonia 测试连同发布版自检均 259/259 全部通过，0 跳过。

2026-12-11（run `wrapper-p97-20261211`）：改用 OCCT.Wrapper 8.0.1-preview.18（AF_RESUME_PLAN 9.65）。整套 Avalonia 测试 207 个通过、2 个跳过；重新做了 NativeAOT 发布，0 警告，自检 30 步全部通过。
发布版测试有 1 个失败：草图编辑器的“Delete selected”按钮落在面板可见区下面。升级前的提交发布出来也一样，当天在 d5a42a6b 修好。合并后（e3bae828）整套 Avalonia 测试连同两个发布版测试 209 个全部通过，没有跳过，见 AF_RESUME_PLAN 9.66。

2026-12-10（run `sheet-metal-20261210`，四个后台代理的分支合并进 master）：钣金（AF_RESUME_PLAN 9.58–9.63）。每个分支都在两套界面里一起做：
- 边线法兰：新的 `Views/EdgeFlangeToolView.axaml`（边的列表、量法、位置、偏移、释放槽、斜接间隙），在属性面板里；3D 视图右键菜单加了“边线法兰”（`ViewportEdgeFlange`，第 22 行）。
- 草图折弯：新的 `Views/SketchedBendToolView.axaml`（草图、实体、固定侧、角度、翻转、折弯位置、半径、K 系数），在属性面板里。
- 实体转钣金：新的 `Views/SheetMetalConversionToolView.axaml`（厚度和反向、半径、K 系数、切口间隙和边角、释放槽），在属性面板里；固定面、折弯、切口画在视图的基准图元上（`DatumGlyphState.Fixed`、`Marked`）。
- 成形工具：值在属性面板的建模工具表单里（`SheetMetalFormSection`），按钮绑定主界面的 `SheetMetalFormCommand`。
- 三个工具视图都在 `Views/Registration.Panels.cs` 登记，用编译绑定（`x:DataType`）。主窗口的 Enter 和 Esc 依次交给转钣金、草图折弯、边线法兰。
- 功能区钣金组：六个命令都是小按钮，一列三个：钣金、展开、转换；草图折弯、边线法兰、成形工具。一列放 4 个小按钮会超出功能区的行高（`RibbonTests.EveryButtonStaysInItsGroupsRow` 查出）；“钣金”大按钮加两列小按钮又让英文的“高级”选项卡在 1280 px 窗口里放不下（WPF 窗口测试查出），所以“钣金”也改成小按钮，“转换为钣金”在功能区上显示短名 `RibbonSheetMetalConvert`，工具提示仍是全名。
- 名字、绑定和 AutomationId 与 WPF 相同。新测试：`Panels/EdgeFlangeToolPanelTests`、`Panels/SketchedBendToolPanelTests`、`Panels/SheetMetalConversionPanelTests`、`Panels/SheetMetalFormPanelTests`；`EditorLockAndRegistrationTests` 也补了。

整套 Avalonia 测试在 3412314a 和 ce65409a 上都是 207 个通过、2 个跳过，见 AF_RESUME_PLAN 9.63。NativeAOT 发布没有重新做。

2026-12-10（run `drawing-data-20261210`，四个后台代理的分支合并进 master）：工程图和数据（AF_RESUME_PLAN 9.53–9.57）。每个分支都在两套界面里一起做：
- 图纸注释和引线：新的 `Views/TechnicalDrawingNotes.cs`（就地输入、符号按钮、引线的添加、重新拾取、拉直、删除，双击改字）。`TechnicalDrawingWindow.axaml` 加了注释的输入，`Controls/DrawingSheetCanvas.cs` 画填充的箭头和圆点。
- 阶梯剖和旋转剖：新的 `Views/TechnicalDrawingSectionPaths.cs`（逐点画剖切线、Backspace 撤回、“重画剖切线”），视图类型多了两种。
- 零件属性：新的 `Views/CustomPropertiesWindow.axaml`（文件菜单的“属性…”和模型树行的右键菜单打开，每个对象一个窗口）；`Views/TechnicalDrawingPartsListColumns.cs` 是零件表的列；`Toolboxes/BomToolboxView.axaml.cs` 加了属性列。
- 钣金展开图：新的 `Views/TechnicalDrawingFlatPattern.cs`（展开图视图、旋转和翻转、折弯表、展开图上的尺寸）；“导出展开图 DXF…”在文件菜单、3D 视图和模型树的右键菜单里。
- 名字、绑定和 AutomationId 与 WPF 相同。新测试：`Drawings/DrawingNoteWindowTests`、`Drawings/DrawingSectionPathWindowTests`、`Drawings/FlatPatternWindowTests`、`Dialogs/PartPropertyWindowTests`；`DrawingWindowTests`、`ModelTreePanelTests`、`ViewportPaneTests` 也补了。
- 合并时两个窗口的代码文件同时初始化和刷新注释、零件表列和展开图。属性链接在注释里的解析（`DrawingPropertyText.WithResolvedNotes`）两套界面一起用：画、框选和点中都按解析后的文字。

合并后在 master（ce771fa7）上整套 Avalonia 测试 203 个通过、2 个跳过、0 个失败。NativeAOT 发布没有重新做。

2026-12-10（run `notices-sdk11-20261210`）：用户决定改用本机 SDK 11.0.101。两个锁文件（ILCompiler、ILLink 11.0.1）已提交，`licenses/THIRD-PARTY-NOTICES.Avalonia.md` 按 11.0.1 运行时重新生成（多了 ICU 的许可），`global.json` 要求 11.0.101。整套 Avalonia 测试 196 个通过、2 个跳过、0 个失败，`ThirdPartyNoticesTests` 通过。见 AF_RESUME_PLAN 9.52。NativeAOT 发布没有重新做。

2026-12-10（run `part-basics-20261209`，四个后台代理的分支合并进 master）：零件基础的其余部分（AF_RESUME_PLAN 9.47–9.51），每个分支都在两套界面里一起做：
- 基准附着方式：新的 `Views/DatumToolView.axaml`（属性面板里的工具表单，注册在 `Registration.Panels.cs`）；功能区按钮 `DatumPlane`、`DatumAxis`、`DatumPoint`；模型树的“基准”行。
- 特征阵列：`RepetitionEditorWindow.axaml` 加了“重复特征”和各排列方式的输入。表格是 ItemsControl 加数值框，不是 DataGrid，`TrimmerRoots.xml` 不用改。
- 孔标准：`HoleEditorWindow.axaml` 加了标准、类型、规格、配合、紧固件座和长圆孔；新的 `ThreadFeatureEditorWindow.axaml`，功能区按钮 `ThreadFeature`。
- 螺旋线和弹簧：`ModelingToolboxView.axaml` 的表单，功能区按钮 `Helix`、`Spring`。
- 旋转：`ModelingToolboxView.axaml` 加了两侧、两个方向、到面、到顶点。
- 面圆角和全圆角：`FaceFeatureEditorWindow.axaml`。
- 主视图点选：`ViewportPane.axaml.cs` 和 `MainWindow.axaml.cs`。

名字、绑定和 AutomationId 与 WPF 相同。新测试：`EditorsA/FeaturePatternWindowTests`、`EditorsA/HoleStandardWindowTests`、`EditorsB/PartBasicsEditorTests`、`Panels/DatumToolPanelTests`、`Panels/PartBasicsPanelTests`，点选用 `ReceiveModelPick` 送入。

合并后在 master 上整套 Avalonia 测试 195 个通过、2 个跳过；`ThirdPartyNoticesTests` 失败，原因是本机 SDK 11.0.101 改写的锁文件，没有提交，见 9.46。NativeAOT 发布没有重新做。

2026-12-09（run `part-basics-20261209`，在 master 上两套界面一起改）：草图参考尺寸（AF_RESUME_PLAN 9.46）。`Views/SketchEditorWindow.axaml` 加了“驱动 / 参考”按钮 `ToggleReferenceButton`（与 WPF 同名、同绑定 `ToggleReferenceCommand`），`SketchEditorWindow.axaml.cs` 在尺寸变成参考时收起画布上的数值框、双击参考尺寸不打开它，`Controls/SketchCanvas.cs` 把参考尺寸的值画在括号里、银灰色。新测试 `SketchEditorWindowTests.AReferenceDimensionShowsItsValueAndIsNotTyped` 与 WPF 的同名窗口测试对应；`SketchEditorWindowTests` 15 个通过。整套 Avalonia 里 `ThirdPartyNoticesTests` 因本机 SDK 升到 11.0.1、lock 文件被 restore 改写而失败（见 9.46）。

2026-12-09（同一 run，接下一条）：装配的 A1 跟指针预览、A4 在剩余自由度内拖动、A5 的孔和孔边（AF_RESUME_PLAN 9.45），`Views/ViewportPane.axaml.cs` 与 WPF 的 `ViewportPane.xaml.cs` 同样改（插入组件预览的 `ComponentPreviewPointer`、`ComponentInsertion` 的 `PreviewItems`/`PreviewPlacement`，受配合零件的 `AssemblyDragSession`，模型点选带上 `pick.Kind`）；预览和拖动手柄画在共用的 OCCT 视口里。Avalonia 没有这两项的行为测试，两边写法由 UI 的 `AssemblyWorkflowXamlTests` 对照；合并后整套 Avalonia 188 个通过、2 个跳过。

2026-12-09（同一 run，接下一条）：工程图的模型项目（AF_RESUME_PLAN 9.44），两个工程图窗口的“尺寸”页一起加了 `DrawingModelItemSources`、`DrawingModelItemsAllViews`、`DrawingInsertModelItems`、`DrawingRemoveModelItems`，AutomationId 相同；Avalonia `DrawingWindowTests` 加 1 个测试，合并后整套 Avalonia 188 个通过、2 个跳过。

2026-12-09（同一 run，接下一条）：再对比之后的第一步（AF_RESUME_PLAN 9.43）。先补 G8 的钣金“使用草图”按钮（`UseSketchOutlineButton`）在 Avalonia 里缺的 `Filled` 样式，`ButtonClassParityTests` 恢复通过。P12：两套界面的 `Controls/NumberBoxExpressions.cs` 新增附加属性 `Link`（类型 `ParameterLinkSlot`），工具表单的 `ModelingSizeXInput`、`ModelingSizeYInput`、`ModelingSizeZInput`、`ModelingSizeWInput`、`ExtrusionBackwardInput`、`RevolveAngleInput` 和草图编辑器的 `InlineDimensionInput`、`DimensionInput` 绑定它；框里写参数名或含参数的公式后保持关联，框为斜体并以提示显示驱动它的内容。Avalonia 这边用 `ConditionalWeakTable` 记住每个框的跟随者，只在框挂在可视树上时订阅槽，字体用 SetCurrentValue，提示只在框本身没有提示时设置。P13：回退状态下可编辑游标以上、数值在属性面板中的特征，两套界面共用视图模型，没有改 XAML。测试：`AParameterTypedInTheToolFormStaysLinkedToIt`、`AParameterTypedAsTheValueOfADimensionStaysLinked`，整套 Avalonia 187 个通过、2 个跳过。

2026-12-09（同一 run，接下一条）：P11 旋转的添加/切除是一个特征，编辑时结果可在添加和切除之间切换（AF_RESUME_PLAN 9.41；两套界面的 `SketchFeatureResultInput` 移出仅新建时的面板，由 `CanChooseSketchFeatureResult` 决定是否可用）；G8 编辑器里点选而不是输入坐标（9.42）：机构的 `PickJointAxisButton`、`PickLoopAxisButton` 和凸轮表格 `CamTablePanel`，焊件的 `PickPathPointsButton`，钣金的 `SheetOutlineSketchPicker`、`UseSketchOutlineButton`，两套界面自动化 ID 相同；Avalonia 新增 `EditorsB.PickInsteadOfTypingTests`（3 个）和 `PropertiesPanelTests` 的添加/切除切换测试，按类跑通过。NativeAOT 发布这一步没有跑。

2026-12-09（同一 run，接下一条）：第三批的 G4、G5、G6（AF_RESUME_PLAN 9.40），同样两套界面一起改：状态栏的顶点选择级别（`StatusSelectionVertex`）；命令面板列出全部命令，不可用的在后并说明（`CommandPaletteHint`），从面板执行的可重复命令记为上一个命令；开始页的新文档单位（`StartPageNewUnit`）和从模板新建（`StartPageNewFromTemplate`，文件菜单 `FileNewFromTemplate`），设置的常规页有新文档单位、小数位数和自动保存间隔，Avalonia 的 `RecoveryHost` 和 WPF 的一样定时保存。新加 Avalonia 测试 `Shell.CommandSearchTests`；`MainWindowTests.ANewDocumentReplacesTheStartPageWithItsTab` 和 `StatusBarTests` 加了检查。

2026-12-09（run `cad-workflow-20261209`，在 master 上两套界面一起改）：工作流对比（`docs/CAD_WORKFLOW_COMPARISON.md`）的第一批 P2–P10（AF_RESUME_PLAN 9.38）和第三批的 G1、G2、G3、G7（9.39）。Avalonia 部分和 WPF 同时写，自动化 ID 相同：功能区合并后的“拉伸”“旋转”、工具表单的终止条件、草图编辑器的关系按钮和画布上的尺寸数值框、模型树的失败图标、消息面板的时间。新加 Avalonia 测试 `EditorsA.SketchEditorWindowTests.TheRelationsOfTheSelectionAreButtonsAndADimensionIsTypedBesideIt`。NativeAOT 发布留到这一轮最后做。

2026-12-08（第五轮，run `avalonia-firstbatch-20261208`）：WPF 分支“与其他 CAD 对比后的第一批”（`f9d6b3ac`，AF_RESUME_PLAN 9.36）拣选过来，
Avalonia 界面补上对应部分（AF_RESUME_PLAN 9.37）：草图画布上直接输入尺寸和三点圆、椭圆、移动/旋转/缩放的预览，“保留原图元”勾选，
数值框写算式（`Controls/NumberBoxExpressions.cs`），实体编辑的对话框认算式、上功能区（`BodyEditHost` 登记为 `IBodyEditHost`）。
构建输出全部在 G 盘（本 checkout 自己的缓存 `G:\proCache\Cadoryx-nostalgic-mccarthy`），证据在 `.local/evidence/avalonia-firstbatch-20261208`
（不入库）。

- Avalonia：Debug 编译 0 警告 0 错误；NativeAOT 发布 0 警告（`Cadoryx.Avalonia.exe` 130,004,992 字节，`Cadoryx.Mcp.exe` 2,757,120 字节）；
  `Cadoryx.Tests.Avalonia` 对发布版 176 个全过（比第四轮多 5 个新测试，另扩充 1 个，见 AF_RESUME_PLAN 9.37；11 个显式的 Skia 测试照旧由各自进程里的两个
  测试跑过）。发布版自检的 49 张截图由 `PublishedLook` 逐张检查，看过其中的草图编辑器：工具栏排得下（“保留原图元”只在变换工具时显示，
  截图里是“选择”工具）。发布和测试编译后本 worktree 在 C 盘没有 bin/obj。
- 自查时补上：整数的数值框（`ParsingNumberStyle` 不含小数点）把算式的值取整再写回（原先写回小数），和 WPF 不带小数的数值框一样，并加了测试。
- WPF 在 `e9e3ae73` 上重跑（输出在 G 盘）：Release 编译通过；单元 1399 个全过（只用源生成 JSON 时也是 1399）、UI 491 个全过、
  窗口 172 过 1 跳过（`EditorWindowTests.TheWindowsAreDrawnToPicturesInBothThemesForTheComparisonWithAvalonia`，只在要对照截图时跑）、
  集成按命名空间分 8 批共 7,522 个，7,513 过、9 跳过（与第四轮相同的 9 个），8 批都是第一次就过。
- run `avalonia-firstbatch-20261208` 已 Complete（Passed，回执在证据目录 `receipt.json`，测过的源码是 `e9e3ae73` 加证据目录的
  `source.patch`）；清理 Plan 没有目标（本 checkout 的缓存里只有这一个 run，受保护），Verify 0 个目录，没有 Apply，没有删除任何东西。
- 仍没做或没验证的：输入行、预览和标红数值框的样子没有截图对照；粘贴算式和全角字符只有共享层的单元测试；数值框标红的外观
  （Avalonia `DataValidationErrors`）没有和 WPF 对照；没有在真实桌面上手动操作。

2026-12-08（第四轮，run `avalonia-buttonsize-20261208`）：补上第三轮没做的按钮高度、内边距、阴影和状态，输入框的高度和草图编辑器的
“删除所选”（见“已知差异”的主题条），并重跑 WPF 的全部回归。构建输出全部在 G 盘，证据在 `.local/evidence/avalonia-buttonsize-20261208`
（不入库）。

- Avalonia：Debug 编译 0 警告；NativeAOT 发布 0 警告（`Cadoryx.Avalonia.exe` 129,873,920 字节，`Cadoryx.Mcp.exe` 2,757,120 字节）；
  `Cadoryx.Tests.Avalonia` 对发布版 171 个全过（11 个显式的 Skia 测试照旧由各自进程里的两个测试跑过，新增的合成器阴影测试在其中）。
  发布版自检的 49 张截图由 `PublishedLook` 逐张检查，看过其中的草图编辑器（浅色英文、暗色中文 150 %）、工程图窗口和设置对话框：
  按钮 32 高、带阴影，“删除所选”拉满右栏且整个在可见部分里，输入框 25/28 高。发布和测试编译后本 worktree 在 C 盘没有 bin/obj。
- 截图找出并修好：阴影原来一点也没画出来（Fluent 的按钮裁掉了）；应用在 GPU 上画的阴影比测试里浅（向外扩半个像素）；不能用的填满
  按钮四周深一圈（现在是浅一圈，仍与 WPF 不同，见主题条）。
- WPF 和共享层这一轮没改；在 `6d6669b6` 上重跑（输出在 G 盘）：单元 1386 个全过（只用源生成 JSON 时也是 1386）、UI 490 个全过、
  窗口 168 过 1 跳过（`LookPictureWindowTests`，不设 `CADORYX_WPF_LOOK` 时跳过）、集成按命名空间分 8 批共 7,520 个，7,511 过、
  9 跳过（外部程序的 DWG 往返 2 个、CalculiX 对比 4 个、FreeCAD CAM 对比 1 个、原生 64 轮压力 1 个、大装配性能样本 1 个），8 批都是
  第一次跑过，0 失败。
- run `avalonia-buttonsize-20261208` 已 Complete（Passed，回执在证据目录 `receipt.json`，测过的源码是 `6d6669b6` 加证据目录的
  `source.patch`）；清理 Plan 有一个目标：最旧的 avalonia run `avalonia-port-20261206` 的 build 目录（只有可重建的编译输出），Verify
  后 Apply 删除了它（9,979 个文件，9,458,286,523 字节，记录在 `.local/artifact-retention`），那个 run 要重放须重新编译；它的证据目录
  和 build 外的 shell-dumps、shell-results 保留。
- 仍没做或没验证的：真实的高 dpi 显示器（要改系统的显示缩放，没有改；125 %、150 % 仍是模拟的）；按下的波纹不从按下点扩散；输入框
  外形（Material Design 是下划线式）；标签的字 14（WPF 12），右栏仍比 WPF 长十来像素；不能用的填满按钮四周浅一圈。

2026-12-08（第三轮，run `avalonia-buttons-20261208`）：普通按钮按 WPF 视图逐个给了填满、描边或扁平的类（见“已知差异”的主题条），
用 NativeAOT 发布版核对。构建输出全部在 G 盘，证据在 `.local/evidence/avalonia-buttons-20261208`（不入库）。

- Avalonia：Debug 编译 0 警告；NativeAOT 发布 0 警告（`Cadoryx.Avalonia.exe` 129,853,952 字节，`Cadoryx.Mcp.exe` 2,757,120 字节）；
  `Cadoryx.Tests.Avalonia` 对发布版 169 个全过（新增的按钮配对测试一个；9 个显式的 Skia 测试照旧不在主进程里跑，由各自进程里的
  两个测试跑过）。发布版自检的 49 张截图看过：工程图窗口、草图编辑器、主窗口属性面板的按钮在两种主题下与 WPF 截图一样是主色填满、
  描边或扁平，不能用的按钮是浅主色。
- 配对测试改错一个类（去掉文字提示框的一个 `Filled`、把装配关系的“固定”改成 `Filled`）时失败并指出文件和行；改回后逐字节相同。
- WPF 和共享层这一轮没改，WPF 的单元、UI、窗口、集成测试没有重跑。发布和测试编译后本 worktree 在 C 盘没有 bin/obj。
- run `avalonia-buttons-20261208` 已 Complete（Passed，回执在证据目录 `receipt.json`，测过的源码是 `3e0fad88` 加证据目录的
  `source.patch`）；清理 Plan 为零目标（avalonia 类四个 run 都受保护），Verify 0 个目录，没有 Apply。
- 仍没做或没验证的：按钮高度、内边距和凸起阴影（见“已知差异”）；真实的高 dpi 显示器；截图里还看到草图编辑器的“删除所选”不像 WPF
  那样拉满宽度、下半在滚动区外（之前的截图里也是这样，是布局问题，不在本轮）。

2026-12-08（第二轮，run `avalonia-look-20261208`）：截图补上 3D 视图、右键菜单、文件菜单、提示框和 125 %/150 % 缩放，浅色主题
与 WPF 的截图对齐，构建输出全部在 G 盘。证据在 `.local/evidence/avalonia-look-20261208`（不入库）。

- Avalonia：Debug 编译 0 警告；NativeAOT 发布 0 警告（`Cadoryx.Avalonia.exe` 129,826,304 字节，`Cadoryx.Mcp.exe` 2,757,120 字节）；
  `Cadoryx.Tests.Avalonia` 168 个全过（含发布版自检的 7 种截图 × 7 种主题/语言/缩放共 49 张及其逐像素检查，Skia 进程里的 6 个测试）。
- 截图找出并修好：属性面板重新选中方块后图层框是空的（下拉框，见“已知差异”）；150 % 的设置对话框内容被画大（是 `RenderTargetBitmap`
  的问题，屏幕上没有，改用合成器快照取图）；提示框开在屏幕角上（自检移不动指针）；对话框按钮的文字靠左、常规粗细（WPF 居中半粗）。
- 浅色主题对照 WPF 的截图改了 18 处（见“已知差异”的主题条，对比记录在证据目录 `wpf-look/comparison.md`）；改后重新取图看过浅色主窗口
  和暗色设置对话框。WPF 只加了取图用的窗口测试（`LookPictureWindowTests`，不设 `CADORYX_WPF_LOOK` 时跳过），窗口测试 168 过、1 跳过；
  WPF 和共享层的产品代码这一轮没改，单元、UI、集成没有重跑。
- 发布时 `Cadoryx.Mcp` 的子发布也带上 `--artifacts-path`：之后两次发布 C 盘没有新的 bin/obj，原有的也没有被写。第一次发布（修正前）在
  C 盘留下 8 个 bin/obj 目录（130,138,643 字节，证据目录 `c-drive-mcp-output-listed.json`），用户同意后删除（记录
  `c-drive-mcp-output-removed-20261208.json`），本 worktree 在 C 盘不再有 bin/obj。
- 仍没做或没验证的：实体打印机上打印；真实的高 dpi 显示器（125 %、150 % 是模拟的，系统按钮和边框不在其中）；普通按钮和控件外形等
  主题差异（见“已知差异”）。

2026-12-08：补齐“已知差异”开头列出的各项，并用 NativeAOT 发布版逐项核对。证据在 `.local/evidence/avalonia-parity-20261208`（不入库）。

- Avalonia：Debug 编译 0 警告；NativeAOT 发布 0 警告（`Cadoryx.Avalonia.exe` 129,630,720 字节，`Cadoryx.Mcp.exe` 2,757,120 字节）；
  `Cadoryx.Tests.Avalonia` 162 个全过（含发布版自检：标题栏、原生视口输入、中英日截图、MCP；Skia 进程里的打印、真实驱动打印和字体测试）。
- 发布版截图找出并修好两处：中日文字体（见“已知差异”的字体条）；选中实体时切换界面语言，状态栏误报“请选择有效图层”。
  后者是 Avalonia 的停靠区为新语言重建属性面板时，图层下拉框先置空再选回图层；共享的 `PropertiesToolboxViewModel`
  现在把置空当作不是编辑，换回实体的图层，不应用也不报告（WPF 共用这个视图模型，行为相同；集成测试原有的“置空后文档不变、
  面板回到实体的图层”照旧成立）。
- WPF 回归（提交 `fe6769a8` 上，改共享视图模型之前）：四个测试项目 Debug 与 `Cadoryx.wpf` Release 编译通过；单元 1386 全过；
  `CADORYX_JSON_SOURCE_GENERATION_ONLY=1` 下单元也是 1386 全过（12-07 那个失败已修）；UI 490 全过；窗口 168 全过；集成分 8 批
  第一次就全过，共 7511 通过、9 跳过（需外部程序的 CalculiX、FreeCAD、DWG 对比和显式的性能、原生压力测试）、0 失败。
- 改共享视图模型之后（提交 `128d17af` 上）又跑了：单元 1386、UI 490、窗口 168 全过；集成里用到属性面板和切换语言的 58 个全过；
  集成 8 批也重跑了，第一次就全过，同样 7511 通过、9 跳过、0 失败。
- run `avalonia-parity-20261208` 已 Complete（Passed，回执在证据目录 `receipt.json`）；清理 Plan 为零目标（avalonia 类只有两个 run，都受保护），
  Verify 0 个目录，没有 Apply。
- 发布时被引用项目的 Release 输出按 MSBuild 默认写进了各项目自己的 bin/obj（在 C 盘），没有进 G 盘；本 worktree 的 bin/obj 共约 2.37 GB，
  其中 `Cadoryx.Avalonia` 的 Release 约 1.9 GB。先列出（证据目录 `c-drive-build-output-20261208.json`），用户同意后删除了这 52 个
  bin/obj 目录（2,378,530,527 字节，记录 `c-drive-build-output-removed-20261208.json`）；之后的编译或重放会重新还原和编译。
- 仍没做或没验证的：实体打印机上打印；浅色主题与 WPF 的对比（没有 WPF 浅色截图）；高于 96 dpi 的缩放；3D 视图、菜单和提示框
  不在截图里。

2026-12-07：WPF 全部视图已移植（主窗口、功能区、状态栏、停靠面板及其内部视图、3D 视图窗格与径向菜单、全部编辑器窗口、对话框与设置、
工程图窗口、交付与库）。证据在 `.local/evidence/avalonia-port-20261206`（不入库）。

- Avalonia：Debug 编译 0 警告；NativeAOT 发布成功；`Cadoryx.Tests.Avalonia` 124 个全过（含两项发布版测试，隐藏桌面 + Mesa）。
- WPF 回归（共享层改动后，提交 `01da5cb1` 上，UI 失败项的修正在 `23966397`）：四个测试项目 Debug 与 `Cadoryx.wpf` Release 编译通过；
  单元 1353 全过；UI 490 全过（修正一个新测试用了没有界面文字的错误键后）；窗口 168 全过；集成分 8 批第一次就全过，共 7511 通过、9 跳过、0 失败。
- 诊断模式 `CADORYX_JSON_SOURCE_GENERATION_ONLY=1` 下单元测试 1352 过、1 个失败：`AgentToolRetryProtocolTests.CodecKeepsTheExactArgumentExceptionAndArrayElementPointer`
  用只在测试里定义的类型走模型编码器，源生成元数据不认识它；正常模式下通过，生产类型都有元数据。
- 没有自动化测试的：原生 3D 视图里的真实鼠标点选与拖动；界面外观（无头平台不渲染，像素只测了工程图画布和原生视口截图）。
