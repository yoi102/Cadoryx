# OcctSharp 到 OCCT.CSharp.Wrapper 的整体迁移

用户当前目标：将 Cadoryx 现有 OcctSharp 依赖全部改为
`C:\Users\yoiri\source\repos\OCCT.CSharp.Wrapper` 的 SWIG 接口；
**先完成全部源码迁移，再集中还原、编译和检验**。原 A–F 回归不再是当前执行目标。

## 当前实际状态

本轮基于提交 `afce539`，已登记独立任务 `swig-migration-001`。
源码清点只读取 Git 登记的作者文件，排除旧 artifacts、bin/obj、.local 和不可改写的历史证据。
初始共508份作者文件提到OcctSharp：302份C#、42份工程、40份JSON、24份PowerShell、
95份Python、4份文本模板及1份props；其中40个工程直接引用旧包。
这只是迁移范围清单，不能把名称出现次数作为API完成率。
原文档、包、原模型、测试和失败记录继续保留，不改写历史验收。

已进行的源码批量替换：

- 40个直接包消费工程移除旧PackageReference，改用`Cadoryx.NativeOcct`的模块依赖入口；
  另有只含旧metadata的工程一并更新。当前固定目标版本为`8.0.1-preview.2`，尚未还原包。
- `gp_Trsf/gp_Vec/gp_Dir/gp_Ax1/TopLoc_Location`改为SWIG真实类型；
  应用Placement组合按原生SetRotation、SetTranslationPart和SetMirror调用，保留Form及scale。
- Shape类型入口改为真实`TopoDS_Shape`值，基础实体、拓扑和扫掠/放样建模器按原生名称/构造器切换。
  这仍是源码中的批量切换，原copied DTO、拓扑cast及部分参数还待逐组适配，不能据此称调用已全部可用。
- 普通BRep读取/写出、唯一拓扑计数、几何有效性和边界已改写为
  `BRepTools/TopExp/BRepCheck_Analyzer/BRepBndLib`的应用编排。
  体积仍必须迁移原始分跨距、带孔曲边界的稳定矩积分；普通`BRepGProp`不能替代这条契约。
  不增加一层由旧OcctSharp承接调用的兼容实现，不把旧native指针交给SWIG。
- 新写入资产的writer来源改为新Wrapper；旧资产声明继续按实际格式解析，不伪造旧文件来源。
- 拓扑汇总和详细验证转入`NativeTopology`：保留唯一/出现计数的区别、原显式root计数、
  shell闭合检查、vertex/edge/face容差，以及每个唯一成员的全部非NoError状态。
  应用快照使用真实`TopAbs_ShapeEnum/BRepCheck_Status`，无借用native对象或旧SDK DTO。
- 包围盒按原`AddOptimal(shape,box,false,true)`迁移，拒绝void/open边界；
  拉伸按原`Copy=false/Canonize=false`修正，旋转保留角度范围及surface-backed输入要求。
  剖交、普通偏移和抽壳采用原生SWIG建模器；详细历史仍在后续完整迁移范围。
- 测试/诊断共用夹具移到`Cadoryx.NativeFixtures`，使用真实`gp_Pnt/gp_Circ`及
  `TopoDSFunctions`的Edge/Wire/Vertex转换；生产程序集不引入这些夹具。
  原测试名称、64轮并发次数和断言继续保留；改写测试源码不是运行测试。

自干涉迁移需Wrapper新增可写标量引用返回setter。已向Wrapper会话提出精确缺口，
该会话确认将生成`SetStopOnFirstFaulty(bool)`、`SetSelfInterMode(bool)`等入口。
`NativeTopology`按这个源码契约组合深拷贝、串行分析、10项显式开关和完整fault计数。
这些setter不在当前s113已生成API中；必须等统一新生成/包接收后才能集中编译验收。
不能把本段源码写成当前二进制已可用。未设置的默认mode不能替代原自干涉契约。

本轮还确认`DistanceTo`旧实现使用`OcctSharp_PeriodicExactDistance`，不是普通
`BRepExtrema_DistShapeShape`的直接调用。距离及稳定矩积分都必须迁移完整算法，
不能为消除旧名称而降低周期面/跨距/有孔曲边界的原有精确性。

**当前是尚未完成、尚未恢复可编译性的迁移工作树。** 包引用切换和类型别名不构成全部迁移；
旧API命名空间、XDE/Viewer、历史和证明协议仍存在。没有运行restore、编译、测试或native/窗口验收。
不重新启动旧109回归，不将旧PASS回执用于新Wrapper。

## 必须完成的全部范围

| 范围 | 必须替换的内容 | 当前状态 |
| --- | --- | --- |
| 依赖与加载 | 所有活动工程、模块包、native归属、ABI/运行库清单、worker启动与许可证 | 包引用入口已切；本地新包接收、加载/manifest/许可证待完成 |
| 基础值和拓扑 | 数学、变换、拓扑枚举/cast、拷贝、BRep读写、检查/属性 | 已批量改写部分真实调用；剩余copied值和检查协议待完成 |
| 精确建模 | 草图曲线/区域、布尔、拉伸/旋转、孔/螺纹、扫掠/放样、偏移/抽壳/拔模、局部编辑 | 建模器名称/构造器批量切换；所有参数和完整行为继续适配 |
| 历史与持久化 | 原生成/修改/删除历史、共享实例、引用/出现表、proof和迁移 | 待在应用层用原生图/历史重建；不得猜测重绑定或去掉证明要求 |
| XDE与交换 | STEP/IGES/STL、OCAF文件、定义/实例、单位、样式/材质、PMI | 待迁移，原模型和完整往返断言保留 |
| Viewer | 原生窗口/视口、AIS/XCAF、选择/捕捉、相机、材质、剖切封口、测量、网格 | 待迁移，不能用自建简化viewer缩小范围 |
| 所有消费者 | WPF/CLI、worker、原测试、诊断/模板、集成项目及执行器 | 一并列入；不能只切主工程后留下旧DLL脚本 |

SWIG生成器输出是只读参考，不在Cadoryx里复制/改写generated。
原生缺口交给Wrapper会话维护生成器；本轮已由其会话确认并在实际生成源码中找到
`OCCT.TopoDSFunctions`，具有8类cast及Mutable重载共16入口，不是缺失API，后续直接使用该原生转换。
其source-only确认不是当前应用的编译/运行证据。
不得为了消除编译错误使用无类型IntPtr、空实现、恒定成功或回落旧OcctSharp。

## 完整迁移后的集中检验

完成上述所有作者调用和执行器后，先核对剩余旧依赖及准确包/程序集边界，
再在新G盘候选运行全部项目双配置编译、保留原名称/次数的完整测试、原模型/PCB/交换/性能及适用窗口。
原精确STEP24延期和真实既有失败继续独立保留；不能把源码清点或工具检查当运行通过。
桌面输入仍需在开始前提示并遵守用户当前无桌面工作要求。

## 来源与保留

初始清点、作者文件ZIP和每批修改清单放在
`G:\proCache\Cadoryx\persistent\swig-migration-001`，所有新编译输出将只放登记的G盘build。
旧仓库artifacts仍禁止访问；手动清理锁不解除。每次检查点调用固定清理工具，
锁内Plan拒绝时记录未扫描/未删除；待删目录仍交付用户手动清理清单。
