# Cadoryx 整体架构

2026-12 更新：当前采用 **WPF（`Cadoryx.wpf`）与 NativeAOT Avalonia（`Cadoryx.Avalonia`）双前端共享内核与 ViewModels** 架构，共 29 个解决方案项目（已移除空项目 `Cadoryx.wpf.Controls` 与 `MessagePipe` 依赖）。主要分层约束包括：
- `Cadoryx.ViewModels` 已与 `Cadoryx.Dwg`、`Cadoryx.Agent.Codex`、`Cadoryx.AI.LmStudio` 和 `MessagePipe` 解耦：通过 `ISketchDwgReader`、`ISheetMetalFlatDxfWriter`、`IApplicationThemeService.ThemeChanged` 与 `Cadoryx.Agent` 共享契约反转依赖，并统一了 `RecoveryHost`、`SideLabelFormatter`、`RepeatableCommands` 与 `DrawingWindowChoices`。
- `Cadoryx.Rendering.Occt` 托管共享的 Win32 原生视口窗口 `NativeViewportWindow`（`[UnmanagedCallersOnly]` 窗口过程），WPF 与 Avalonia 各自仅保留薄宿主适配层。
- `Cadoryx.Avalonia` 不直接引用 `Cadoryx.NativeOcct`；`Cadoryx.wpf` 中的开发期冒烟诊断器与直接 `Cadoryx.NativeOcct` 引用受 MSBuild 属性 `CadoryxIncludeDevDiagnostics` 控制（打包安装器传入 `-p:CadoryxIncludeDevDiagnostics=false` 剥离）。
- 原 2026-09 局部算法历史与多输入协议记录保留如下：局部算法历史证据由 `Kernel.Occt` 在建模时生成，`Db` 随特征持有，`Commands` 原子替换，`Editor` 提供带文档状态的诊断，见 [布尔历史](BOOLEAN_HISTORY.md)、[算法历史](TOPOLOGY_HISTORY.md) 及 [多输入历史](MULTI_INPUT_HISTORY.md)。

## 1. 产品方向与设计决策

目标是可持续增加建模能力的桌面 3D CAD：先跑通模型导入、选择、属性、直接编辑、撤销和保存，再实现草图驱动的参数化零件与装配管理。

确定采用以下边界：

1. `Cadoryx.wpf`（WPF + AvalonDock）与 `Cadoryx.Avalonia`（Avalonia 12 + NativeAOT）负责 Windows 窗口与输入，共享 `Cadoryx.ViewModels`（CommunityToolkit.Mvvm）及 `Cadoryx.Rendering.Occt/NativeViewportWindow`。
2. `CadDocument` 是业务聚合根。业务元数据、装配结构、建模意图由 Cadoryx 管理；不可变几何资产保存精确结果。两者共同构成文档的持久状态。
3. OCCT.Wrapper（SWIG 绑定，命名空间 `OCCT`）是几何内核与 OCCT Viewer 的唯一接入路径，使用 NuGet，由 `Cadoryx.NativeOcct` 引用。Cadoryx 不复制生成绑定、不自行新增 OCCT P/Invoke。
4. 零件定义与装配实例分离；相同零件的多个实例共享几何，通过实例路径区分。
5. 文档命令与编辑器命令分离；预览和鼠标移动不写正式文档历史。
6. 核心层使用自己的双精度数值、强类型 ID 和不可变快照，不引用 WPF、AvalonDock、原生绑定或原生句柄。
7. 不建立两套都能独立修改的特征图 / 撤销栈。OCCT 的 OCAF/XDE 是适配器内部的交换或计算上下文，Cadoryx 控制业务提交和用户历史。
8. 只在能力已验证后启用对应 UI；存在原始绑定不等于已有可交付的交互建模功能。

本轮采用单进程、模块化桌面应用。插件化、远程服务、协同编辑和 CAD 图纸工程化分别在出现真实需求后设计。

## 2. 三个仓库的现状依据

2026-09-11 建立参考基线，2026-09-12 已按以下项目结构实施：

| 仓库 | 当前已看到的内容 | 对 Cadoryx 的意义 |
|---|---|---|
| Cadoryx | 21 个项目，分为客户端、核心、Agent 与测试；保留 WPF、主题/语言/设置与停靠布局 | 组合根注册内核、资产仓、草图求解器、命令行及 AI 连接，每文档显式持有会话 |
| Cadoryx | 文件/历史命令路由到活动文档，树/属性由快照投影，HwndHost 承载真实 OCCT Viewer | 已跑通基础建模、交换、存储与多文档生命周期 |
| Direct2dCad | Db、Commands、Editor、ChangeTracking、Rendering、IO 等层；独立文档/编辑器命令；分节版本化存储 | 借鉴职责和交互流程，不照搬 2D Entity 继承体系 |
| OCCT.Wrapper | .NET、Windows x64；OCCT 类的 SWIG 绑定（命名空间 `OCCT`），分模块包 | 使用适配器封装并明确所有权和线程边界 |

当前 Cadoryx 目录已有 Git 仓库；两个参考仓库作为接入和布局依据，不建立源码项目依赖。

## 3. 项目布局

保持已有根目录下 `Cadoryx.*` 命名方式。以下模块已创建，恢复快照与会话入口已接通；表中预算、完整编辑器命令等扩展职责仍需按路线逐项实施。

| 项目 | 职责 | 允许依赖 |
|---|---|---|
| `Cadoryx.Db` | ID、数值、文档快照、定义/实例、体、资产引用、领域验证 | BCL |
| `Cadoryx.Sketching` | 草图约束方程、托管求解、局部自由度/冗余/冲突报告与预算 | Db、MathNet.Numerics |
| `Cadoryx.Kernel.Abstractions` | 几何计算、交换、结果资产、图纸/DXF 写入契约、能力与诊断契约 | Db |
| `Cadoryx.NativeOcct` | `OCCT.Wrapper` SWIG 适配封装、安全句柄与原生资源生命周期 | OCCT.Wrapper.* |
| `Cadoryx.Kernel.Occt` | Shape/XDE 适配、几何资产、数值与单位转换、受控组合体构建 | Kernel.Abstractions、Db、NativeOcct |
| `Cadoryx.Commands` | 文档命令、准备/提交、草图候选求解、撤销记录和批量策略 | Db、Kernel.Abstractions、Sketching |
| `Cadoryx.Editor` | 每文档会话、选中集、工具状态机、预览、草图 DWG 读取契约、任务协调 | Commands、Db、Kernel.Abstractions、Rendering |
| `Cadoryx.Rendering` | 场景差量、相机/选取/宿主能力契约，无 UI 类型 | Db |
| `Cadoryx.Rendering.Occt` | Viewer、Presentation 缓存、选取映射、OCCT 导航、共享 `NativeViewportWindow` | Rendering、Kernel.Occt |
| `Cadoryx.IO` | 容器、DTO、迁移、资产归档、独立进程安全交换导入、恢复 | Db、Kernel.Abstractions |
| `Cadoryx.Dwg` | ACadSharp DWG/DXF 读写适配器（实现 `ISketchDwgReader` / `ISheetMetalFlatDxfWriter`） | Db、Editor、Kernel.Abstractions |
| `Cadoryx.Pdm` | 本地库/修订与校验和清单管理 | Db |
| `Cadoryx.CommandLine` | 文档命令行语法解析与命令调度 | Db、Commands |
| `Cadoryx.AI.Contracts` / `Cadoryx.Agent` | AI 工具契约、上下文压缩、协议/Codex 共享契约 | Db |
| `Cadoryx.AI.LmStudio` / `Cadoryx.Agent.Codex` | LM Studio HTTP 客户端与 Codex app-server 传输实现（组合根注入） | AI.Contracts、Agent |
| `Cadoryx.Mcp` / `Cadoryx.Cli` | 独立 NativeAOT MCP stdio 桥接程序与批处理 CLI | 各自所需核心层 |
| `Cadoryx.Lang` | 中/英/日三语言本地化资源（`.resx` 与卫星程序集） | BCL |
| `Cadoryx.ViewModels.Services` | 文件对话框、UI 调度、主题/语言事件、消息、应用设置等平台服务契约 | BCL |
| `Cadoryx.ViewModels` | 工作区、文档、树、属性、工具面板与共享前端辅助（`RecoveryHost`、`RepeatableCommands` 等） | Editor、Pdm、CommandLine、Agent、Lang、ViewModels.Services |
| `Cadoryx.wpf` | WPF 组合根、窗口、薄 `OcctViewportHost`、对话框、DI 注册（开发期诊断受 `CadoryxIncludeDevDiagnostics` 门控） | ViewModels、IO、Dwg、Kernel.Occt、Rendering.Occt、LmStudio、Codex、Mcp |
| `Cadoryx.Avalonia` | Avalonia 12 + NativeAOT 组合根、窗口、薄 `OcctViewportHost`、对话框、DI 注册（无直接 `NativeOcct` 引用） | ViewModels、IO、Dwg、Kernel.Occt、Rendering.Occt、LmStudio、Codex |
| `Cadoryx.Tests.*` | Unit、UI、Integration、Window、Avalonia 及 Shared 测试工程 | 对应项目 |

当前 Commands 与 Editor 已独立成项目，分别承载候选编辑/重算和会话提交/历史/保存点。工具参数与预览协调当前位于 CadDocumentViewModel；后续多个前端共用工具时再提取 Editor 工具服务。实际类名、源码入口与完成边界见[实施说明](IMPLEMENTATION.md)。

Sketching 只操作 Db 草图和托管数值，不持有 OCCT 或 UI 对象。M4-S2 已接通独立 MetroWindow 二维编辑、Editor 草稿历史、ViewModel 候选预览，以及 SketchId/修订驱动的拉伸/旋转与后继重算。原冻结多边形仍保留；关联特征只使用明确选择的直线闭环。详见[草图基础](SKETCH_FOUNDATION.md)与[草图编辑](SKETCH_EDITOR.md)。

```mermaid
flowchart TD
    WPF["Cadoryx.wpf 组合根"] --> VM[ViewModels]
    AVA["Cadoryx.Avalonia NativeAOT 组合根"] --> VM
    VM --> E[Editor 会话与工具]
    VM --> AG[Agent 契约]
    E --> C[Commands 文档事务]
    E --> R[Rendering 契约]
    C --> D[Db 业务状态]
    C --> S[Sketching 约束求解]
    S --> D
    C --> K[Kernel.Abstractions]
    K --> D
    R --> D
    WPF --> IO[IO 容器与安全导入]
    AVA --> IO
    WPF --> DWG[Dwg ACadSharp 适配]
    AVA --> DWG
    DWG --> E
    DWG --> K
    WPF --> AI["LmStudio / Codex 适配"]
    AVA --> AI
    AI --> AG
    IO --> D
    IO --> K
    WPF --> KO[Kernel.Occt]
    AVA --> KO
    WPF --> RO["Rendering.Occt 与 NativeViewportWindow"]
    AVA --> RO
    RO --> R
    RO --> KO
    KO --> K
    KO --> O[Cadoryx.NativeOcct]
    O --> N[OCCT.Wrapper NuGet 与 OCCT]
```

箭头表示编译依赖。内核适配器向上返回纯数据和资产引用；UI 不从程序集依赖之外“顺便”取得 `Shape` 或 `XdeLabel`。

## 4. 与 Direct2dCad 的对应关系

| Direct2dCad 概念 | Cadoryx 对应 | 3D 调整 |
|---|---|---|
| CadDocument | CadDocument / DocumentSnapshot | 增加定义图、精确几何资产、特征与结果版本 |
| BlockDefinition / BlockReference | Part/Assembly Definition / ComponentSlot | 定义图为 DAG；选择使用从根出发的完整路径 |
| 2D Entity | Body、Sketch、Datum、Annotation | Face/Edge 是体的子拓扑，通常不是顶级业务实体 |
| Layer / ByLayer | Layer / AppearanceBinding | 作为组织和外观机制，不能代替装配所有权 |
| ICadCommand | 文档命令 | 慢速内核计算需要准备阶段、代际检查和原子提交 |
| ICadEditorCommand | 编辑器命令 | 相机、选择、工具切换独立于模型历史 |
| DirtySet | DocumentChangeSet / SceneDelta | 同时区分定义几何、实例位姿、外观、子拓扑失效 |
| CadCanvas / Direct2D | ViewportHost / OCCT Viewer | OCCT OpenGL、线程亲和、HWND airspace |
| `.d2cad` 分节版本 | `.cadoryx` 清单与分节迁移 | 增加 BRep/网格二进制资产与内核兼容性 |

不直接引用 Direct2dCad 项目。可复用的交互经验、命令约定和布局思路通过 Cadoryx 自己的实现表达。

## 5. 窗口与工作区

```text
┌ 标题 / 文件 / 快捷保存撤销 / 主题语言 ─────────────────────────┐
├ Ribbon：文件｜模型｜草图｜装配｜检查｜视图 ─────────────────────┤
│ 模型树 / 图层  │ 文档标签：零件 A、装配 B             │ 属性    │
│               ├ 视图工具条（独立 WPF 行）───────────┤ 建模任务│
│ 定义/特征模式  │                                    │ 参数输入│
│ 装配实例模式   │        OCCT 原生三维视口            │ 确认取消│
│               │                                    │        │
├───────────────┴────────────────────────────────────┴────────┤
│ 消息 / 命令行 / 建模诊断 / 后台任务                           │
├ 状态：工具提示｜选择｜坐标｜单位｜捕捉｜任务状态 ───────────────┤
```

- `MainWindowViewModel` 负责工作区、活动文档和全局命令路由；不持有 `OcctViewer`、模型 Shape 或所有文档的编辑细节。
- 每个标签绑定 `CadDocumentViewModel`，关联一个 `CadDocumentSession`。同一文档未来可有多个 `ViewportSession`，共享模型状态和文档历史，分别持有相机。
- 模型树是快照投影，不是业务数据库。提供“装配实例树”和“零件特征树”两种视角；可延迟展开、虚拟化，树节点使用业务 ID/实例路径，不以显示名称寻址。
- 属性面板按“文档、定义、实例、体、面/边、草图、特征”选择上下文展示。实例位置和零件尺寸分组；修改共享定义前显示受影响实例数。
- 建模任务面板有输入、验证、预览、确认、取消；Esc 取消当前预览，Enter 在可提交时确认。预览采用本次工具参数快照，与最终命令使用同一参数模型。
- 文档关闭询问由 Session 的保存点和任务状态决定。布局 JSON 只恢复工具箱和视图布局，不能还原已关闭的原生句柄或默认制造文档。
- 独立应用弹窗统一 `mah:MetroWindow`，共用 `Cadoryx.DialogWindowStyle`；owner 与居中位置由各窗口设置。文档资源窗口包含零件/图层/材料，实例局部位置放在属性面板，详见 [资源与实例](RESOURCES_AND_INSTANCES.md)。
- 关闭文档通过 `CadDocumentViewModel.Detaching` 显式释放 native 视口，再释放会话租约；WPF Unloaded 只负责布局卸载，不能作为唯一的关闭释放信号。
- 当前 `ViewportView` 的悬浮 Border 和根 `MaterialDesignEmbeddedDialogHost` 不能直接盖住 HwndHost。视口工具条放独立 Grid 行；确认/进度对话框用 owner Window，或在显示期间隐藏原生视口并使用冻结截图占位，关闭后恢复。普通 WPF 遮罩不能单独承担该流程。
- 浮动停靠、DPI 切换和窗口重建时，允许重建 Viewer 与 Presentation；文档和会话不随 HWND 重建丢失。

## 6. 状态、依赖注入与所有权

| 生命周期 | 服务 / 状态 | 释放者 |
|---|---|---|
| 应用级 Singleton | 设置、主题、语言、消息日志、能力目录、Workspace、内核任务调度器 | App |
| 每个文档 Session | 文档状态、命令历史、保存点、资产仓、任务令牌、编辑上下文 | Workspace.CloseAsync |
| 每个视口 | 相机、宿主句柄、Viewer、Presentation 缓存、检测高亮 | ViewportSession / WPF Host |
| 每次操作 | 输入快照、暂存资产、原生算法和临时 Shape、预览 | 操作作用域 |

不能把 DocumentSession 注册为应用 Singleton；也不能依赖普通 `AddScoped` 自动为 WPF 文档创建作用域。由文档工厂显式 `CreateScope`，关闭后 DisposeAsync。工具箱订阅活动 Session，切换时解除旧订阅；订阅回调携带 DocumentId/Generation，防止旧任务更新新文档。

`DocumentState` 是可持久化内容；`SessionState` 是选择、当前工具、临时相机、运行任务；`ApplicationSettings` 是主题/语言/最近文件；保存的 NamedView 属于文档，用户旋转相机默认不改文档。

## 7. 线程与执行模型

首版采用两个明确的执行通道：

- UI Dispatcher：所有文档提交与用户历史操作，以及 Viewer / Presentation 创建、更新、选取、重绘和销毁。
- 内核队列：首先使用一个全局串行 worker 执行建模/交换；避免尚未验证的 OCCT 全局交换配置并发和同一 Shape 并发访问。任务接收不可变托管快照和独立输入，产生独立结果。

M4-S1 额外使用 Task.Run 执行纯托管草图求解，无需占用 OCCT 队列。每次求解持有独立矩阵和输入快照，受变量/方程/迭代预算约束；结果仍通过同一 Session 代际检查和 Dispatcher 提交，不能从工作线程直接发布文档。

worker 不读取实时可变文档，不调用 Viewer，不把有父对象约束的 XdeLabel 传给 UI。M1 可在 worker 产出 BRep 文件/字节和托管元数据，在 UI 侧建立专用显示形状；这是明确的安全复制边界，之后根据性能验证优化。OCCT 共享底层 TShape 的浅复制不能当作跨线程深隔离。

异步操作捕获 `(DocumentId, Generation, SessionLifetime)`，提交前逐项核对；用户关闭文档、撤销或再次编辑后，旧结果全部丢弃并释放。取消只保证在受支持的边界检查；长耗时原生调用中途不承诺立刻停止。UI 可以立即退出工具，资源清理等待调用返回。需要硬超时/崩溃隔离时再引入独立内核进程。

文档提交发布一个不可变 `DocumentChangeSet`。模型树、属性、渲染、派生统计分别消费差量。不要为每个鼠标移动或每个面发布一次全局消息；临时高亮由视口局部处理。

## 8. 性能与扩展边界

- BRep 是权威几何；三角网格、包围盒、质量属性、缩略图和 GPU 数据是按几何版本缓存的派生结果。
- 场景按“定义 + 几何版本”复用数据；实例位姿变化不重跑布尔、不改定义几何；定义变化更新所有使用它的可见实例。
- 索引维护 `Definition -> ComponentSlots`、`Body -> Assets`、`Feature -> Dependants`、`Layer -> Members`；大型模型树不一次性实例化所有面节点。
- 输入坐标、数学和 BRep 使用 double；渲染 GPU float 数据可在适配器内以局部原点转换，不能回写降精度坐标。
- 命令行、批处理、未来脚本和 AI 操作调用同一应用命令入口，不通过直接写 Db 绕过事务/校验。
- 首版不提供任意脚本执行的表达式求值器。参数表达式使用受限 AST、白名单函数和带量纲的值。

## 已实现的拓扑引用层

M4-T1：Db 保存版本化语义引用；Kernel.Abstractions 的 ITopologyResolver 定义可选解析能力；Occt 适配器在原有串行队列上读取 BRep 和唯一邻接表；Commands 验证唯一解析后注册/重选；Editor 生成带状态身份的诊断报告；IO 保存 topology v1。当前支持 Box 六面/十二边，不承担跨算法历史传播或实例拾取。具体所有权、修订及后续门禁见 [拓扑引用基础](TOPOLOGY_REFERENCES.md)。

M4-T2 通过独立 MetroWindow 承载局部建模视口，避免依赖主窗口选择副本的 native 身份。Viewer 只发出语义值，工作队列重新加载精确源图并解析唯一边；局部特征配方参加现有依赖图与事务。详见 [局部建模](LOCAL_FEATURES.md)。

H2-B3 的历史诊断分为纯托管路径规划和原生证据解析。Kernel.Abstractions 的 `TopologyHistoryPaths` 在不可变依赖图上计算唯一有界路径，不依赖 WPF 或原生绑定；Kernel.Occt 在既有串行队列逐段验证全部操作数和结果，延续同一原生地图的精确槽位。路径分支、证据缺失或拆分／合并都会停止，不能跨过失败段。三个地图以内的逐段作用域控制原生资源生命周期，取消和异常也释放资源。

Editor 的 `TopologyHistoryInspection` 以 DocumentId／StateId 标识诊断时的快照，保护异步界面结果。路径和结果是查询数据，不产生文档事务，也不进入存储节；现有 Commands 重算、撤销和 IO 恢复负责保存权威配方、精确资产和算法证据。详细预算与状态见 [多步历史](HISTORY_CHAINS.md)。
