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
  `Services/AppComposition.cs` 里 `UnportedHosts` 的占位。占位只说“Avalonia 界面尚未提供”，全部移植完后应当不再被用到。
- 有未保存修改提问的编辑器：`ClosePrompt.Attach(window, editor)`，问题显示在编辑器窗口自己的对话框宿主里。

## 测试

- 每个移植的视图在 `Cadoryx.Tests.Avalonia` 里有无头测试（`[AvaloniaFact]`）：用真实视图模型构造视图、显示在窗口里，检查关键控件和
  WPF 版 `Cadoryx.Tests.UI`、`Cadoryx.Tests.Window`、`Cadoryx.Tests.Unit` 里对同一视图测过的行为。
- 发布版测试 `PublishedApplicationTests`：`CADORYX_AVALONIA_APP` 指向 NativeAOT 发布目录时，在隐藏桌面上用 Mesa 软件 OpenGL
  启动 `Cadoryx.Avalonia.exe --self-check`，检查建模、存取、导入工作进程和原生视图截图。
- 3D 视图（原生 OCCT 子窗口）在无头平台上不创建；它的行为由发布版自检和后续的隐藏桌面测试覆盖。

## 已知差异

- 面板停靠：WPF 用 AvalonDock 拖动面板换区；Avalonia 版用侧栏按钮的右键菜单“移到……/隐藏”，模型相同（`IDockLayoutService`）。
  布局文件不同：WPF 是 `toolbox-layout-2.json`，Avalonia 是 `avalonia-toolbox-layout.json`。
- 标题栏：WPF 的 MetroWindow 把“文件”菜单、置顶、主题、语言放在标题栏里；Avalonia 版放在系统标题栏下的一行。
- OCCT 封装的部署清单：NativeAOT 把托管封装编进 exe，发布后步骤只从发布目录的清单里去掉 `kind: managed` 条目，原生文件照常校验 SHA256。

## 进度

见 git 历史与 `.local/evidence/avalonia-port-20261206`（不入库）。本节随检查点更新。
