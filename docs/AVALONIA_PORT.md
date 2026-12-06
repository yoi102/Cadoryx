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
- JSON 一律用源生成上下文（`JsonSerializerContext`）。共享项目里的 JSON 通过 `Cadoryx.Db.CadJsonMetadata` 选择：AOT 下只用源生成元数据，
  JIT 下行为不变；设 `CADORYX_JSON_SOURCE_GENERATION_ONLY=1` 可以让现有 WPF 测试在 JIT 下跑源生成路径。
- P/Invoke 优先 `LibraryImport`；回调用 `UnmanagedCallersOnly`。

## XAML 对照

| WPF | Avalonia |
| --- | --- |
| `{I18N {x:Static r:LangKeys.X}}` | `{l:Tr {x:Static r:LangKeys.X}}`（`xmlns:l="using:Cadoryx.Ava.Localization"`，`xmlns:r="using:Cadoryx.Lang"`）；代码里用 `Localizer.Get(key)` 或 `Strings.X` |
| `md:PackIcon Kind="X"` | `mi:MaterialIcon Kind="X"`（`xmlns:mi="using:Material.Icons.Avalonia"`，图标名与 Material Design 相同；个别不同的以编译为准） |
| `mah:NumericUpDown`（double） | `NumericUpDown`，`Value="{Binding P, Converter={x:Static cv:DoubleDecimalConverter.Instance}}"`；`Interval`→`Increment`，`StringFormat`→`FormatString`，`HideUpDownButtons="True"`→`ShowButtonSpinner="False"` |
| `mah:ColorPicker`（uint 颜色） | `ColorPicker`，`Color="{Binding P, Converter={x:Static cv:UIntColorConverter.Instance}}"` |
| `mah:MetroWindow` | `Window`；编辑器窗口用 `EditorWindows.ShowAsync(window)` 打开（停靠在 3D 视图旁、由主窗口拥有、一次一个） |
| `md:DialogHost.CloseDialogCommand` + 参数 | 代码里 `DialogHost.CloseDialog(this, result)`（`Cadoryx.Ava.Controls.DialogHost`） |
| `Visibility` / `BooleanToVisibilityConverter` | `IsVisible="{Binding B}"`，取反 `{Binding !B}` |
| `DefaultToVisibilityConverter` / `DefaultToBooleanConverter` | `cv:IsSetConverter.Set` / `cv:IsSetConverter.NotSet` |
| `DataTrigger` 样式 | 绑定加转换器，或 `Classes.x="{Binding B}"` 配合选择器样式 |
| `Style="{StaticResource PanelField}"`（HeaderedContentControl） | `Theme="{StaticResource PanelField}"`；`PanelFieldStacked` 同理 |
| `Style="{StaticResource PanelHint}"` | `Classes="PanelHint"`；`PanelSecondaryButton` → `Classes="PanelSecondary"`；主按钮 → `Classes="accent"` |
| `dk:DialogKeys.EnterAction="Confirm"` | `c:DialogKeys.EnterAction="Confirm"`（`xmlns:c="using:Cadoryx.Ava.Controls"`），`BeforePreview` 同理 |
| `RelativeSource AncestorType` 取上层 DataContext | `{Binding $parent[ItemsControl].((vm:T)DataContext).X}` |
| `ToolTip="..."` | `ToolTip.Tip="..."` |
| `AutomationProperties.AutomationId` | 原样保留同样的 Id（测试按 Id 找控件） |
| 打印（PrintDialog） | Avalonia 没有打印接口：先导出 PDF，再交给 Windows 的打印（见各视图说明） |

## 登记

- 视图：在本组的 `Registration.cs` 里用模块初始化器登记，`ViewRegistry.Add<视图模型, 视图>()`。主窗口、对话框宿主、停靠面板都通过
  `ViewLocator` 找视图，不用 WPF 的隐式 DataTemplate。
- 编辑器宿主（`IXEditorHost` 等）：同一个初始化器里 `ServiceRegistry.Add(s => s.AddSingleton<IXHost, XHost>())`，它会覆盖
  默认组装。2026-12-06 全部宿主移植完后，占位类 `UnportedHosts` 已删除。
- 有未保存修改提问的编辑器：`ClosePrompt.Attach(window, editor)`，问题显示在编辑器窗口自己的对话框宿主里。

## 测试

- 每个移植的视图在 `Cadoryx.Tests.Avalonia` 里有无头测试（`[AvaloniaFact]`）：用真实视图模型构造视图、显示在窗口里，检查关键控件和
  WPF 版 `Cadoryx.Tests.UI`、`Cadoryx.Tests.Window`、`Cadoryx.Tests.Unit` 里对同一视图测过的行为。
- 发布版测试 `PublishedApplicationTests` 和 `Viewport/PublishedViewportTests`：`CADORYX_AVALONIA_APP` 指向 NativeAOT 发布目录时，
  在隐藏桌面上用 Mesa 软件 OpenGL 启动 `Cadoryx.Avalonia.exe --self-check`，六步：建方块、存盘读回、导入工作进程读 STEP、原生视口
  画出方块、用真实服务组装主窗口并在文档的 3D 视图窗格画出方块、删除仍被引用的实体被拒绝。截图逐像素检查。
- 3D 视图（原生 OCCT 子窗口）在无头平台上不创建；它的行为由发布版自检覆盖，视口里的真实点选没有自动化测试。
- 测试一次跑一个（程序集级关闭并行）：无头平台只有一个 UI 线程，`TestUserData` 改的是进程级环境变量。
- 发布：`dotnet publish Cadoryx.Avalonia/Cadoryx.Avalonia.csproj -c Release -r win-x64 -o <G 盘目录>`。发布带运行时还原，会给被引用项目的
  `packages.lock.json` 临时加上 win-x64 段，这些不入库（与 WPF 和 Debug 构建一致），发布后用 `git restore` 还原。

## NativeAOT 下的共享层处理

- JSON：各共享项目都有源生成上下文，由 `CadJsonMetadata.Choose` 在 AOT 下选用；JIT 下仍是原来的反射选项。等价测试保证两种写法逐字节相同
  （`Cadoryx.Tests.Unit/Storage/JsonSourceGenerationEquivalenceTests.cs`、`Agents/ViewModelJsonEquivalenceTests.cs`、`Json/`）。
- 删除前的引用检查（`Cadoryx.Commands` 的 `DocumentReferences`）靠反射遍历文档快照的字段：字典改走 `IDictionary`，默认的
  `ImmutableArray` 用枚举异常判断（JIT 结果不变）；文档模型 `Cadoryx.Db` 的字段元数据由 `Cadoryx.Avalonia/TrimmerRoots.xml` 保留。
  不保留时，AOT 版会把仍被引用的实体删掉（自检 delete-referenced 曾失败）。
- MessagePipe：依赖注入在 AOT 下造不出它的开放泛型消息代理，共享视图模型也不用主题消息，Avalonia 版不引用 MessagePipe，主题服务改发普通事件。
- 发布仍有约 220 条裁剪/AOT 分析警告，主要是共享项目里仍走“选项”重载的 JSON 调用（选项里已是源生成元数据，运行时不受影响）以及第三方包。
- exe 约 127 MB（含全部视图和 OCCT 托管封装编译结果）；OCCT 原生库另在发布目录。

## 已知差异

- 面板停靠：WPF 用 AvalonDock 拖动面板换区；Avalonia 版用侧栏按钮的右键菜单“移到……/隐藏”，模型相同（`IDockLayoutService`）。
  布局文件不同：WPF 是 `toolbox-layout-2.json`，Avalonia 是 `avalonia-toolbox-layout.json`。
- 标题栏：WPF 的 MetroWindow 把“文件”菜单、置顶、主题、语言放在标题栏里；Avalonia 版放在系统标题栏下的一行。
- OCCT 封装的部署清单：NativeAOT 把托管封装编进 exe，发布后步骤只从发布目录的清单里去掉 `kind: managed` 条目，原生文件照常校验 SHA256。
- 打印：没有 Avalonia 打印接口，走系统打印对话框 + GDI（`Controls/Win32Printing.cs`）。工程图一个打印任务只用一种纸张，方向不同的
  图纸转 90°；单页位图上限约 4800 万像素，超大图纸高分辨率时降分辨率。
- 菜单：视口右键菜单在点击处打开，不像 WPF 那样占住鼠标；导航开始时自行关闭。菜单快捷键文字用键名（Alt+Left、Delete、NumPad9）。
- 静力分析结果图用软件投影，每个三角形一种颜色（WPF 是平滑渐变）；草图文字轮廓由 SkiaSharp 生成，没有字距调整。
- 纹理导入只收 PNG 和 JPEG（与 WPF 相同），用 SkiaSharp 解码。颜色选择器没有“最近使用的颜色”。
- 主题：Fluent 的明暗加强调色代替 Material Design 调色板；Avalonia 12 的 Fluent 缺的几个 WinUI 画刷名在 `App.axaml` 里补上。
- 新文档在共享视图模型里算“未保存”，所以关闭全部时会先问（WPF 相同）。

## 进度

2026-12-07：WPF 全部视图已移植（主窗口、功能区、状态栏、停靠面板及其内部视图、3D 视图窗格与径向菜单、全部编辑器窗口、对话框与设置、
工程图窗口、交付与库）。证据在 `.local/evidence/avalonia-port-20261206`（不入库）。

- Avalonia：Debug 编译 0 警告；NativeAOT 发布成功；`Cadoryx.Tests.Avalonia` 124 个全过（含两项发布版测试，隐藏桌面 + Mesa）。
- WPF 回归（共享层改动后，提交 `01da5cb1` 上，UI 失败项的修正在 `23966397`）：四个测试项目 Debug 与 `Cadoryx.wpf` Release 编译通过；
  单元 1353 全过；UI 490 全过（修正一个新测试用了没有界面文字的错误键后）；窗口 168 全过；集成分 8 批第一次就全过，共 7511 通过、9 跳过、0 失败。
- 诊断模式 `CADORYX_JSON_SOURCE_GENERATION_ONLY=1` 下单元测试 1352 过、1 个失败：`AgentToolRetryProtocolTests.CodecKeepsTheExactArgumentExceptionAndArrayElementPointer`
  用只在测试里定义的类型走模型编码器，源生成元数据不认识它；正常模式下通过，生产类型都有元数据。
- 没有自动化测试的：原生 3D 视图里的真实鼠标点选与拖动；界面外观（无头平台不渲染，像素只测了工程图画布和原生视口截图）。
