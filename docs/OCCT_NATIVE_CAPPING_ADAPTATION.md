# 剖面填充的原生接口适配方案

2026-10-18。基于SDK已提供的首组准确维护源码合同；**尚未获得包含新接口的合格包，应用仍使用Preview.95。本页为方案及待实现测试范围，不是编译、原生或窗口通过记录。**

合同源为OcctSharp的 `docs/NATIVE_API_MIGRATION.md`、维护模板及签名合同。读取时的字节副本保留在G盘 `inputs/af-ui-full95-001/capping-native-contract2`；摘要见 `.local/evidence/af-ui-full95-001/capping-native-contract-source2.json`。SDK后续更新须重新接收，不能凭当前方案猜测新包身份。

2026-10-18 源码接续：已在G盘 `inputs/af-cap96-adapter-source-001/overlay1` 准备6份C#适配源（不是应用工作区修改），并冻结原文件摘要和SDK合同。包含应用事务与提交缓存、完整aspect备份/恢复、六花纹映射及独立的“应用状态不确定”恢复标记，避免伪造原生context-loss。10个测试方法预期17个用例的源码已写，尚未编译、实际发现或执行；没有可用C#语法parser，源码阅读/摘要检查也不构成语法通过。见[源码准备记录](../capability-evidence/diagnostics/af-final87/native-capping96-adapter-source.json)。

SDK报告Preview.96候选ABI1.128/bridge0.144.0的生成器、正常生成及相关编译/无窗口验证正在推进；根尚未接收不可变14包，不把SDK进度计作应用通过。完全隐藏HWND的managed-owner检查因无法证明驱动初始化全程不Map/激活而保留未验；无HWND原生、真实managed Viewer、画面及桌面输入分别记录。当前根只source/light，不复用已返还006。

## 应用负责的状态和操作

现有 `SectionCapAppearance`、`SectionFill`、`SectionHatch` 已属于Cadoryx，继续表示用户设置。移除渲染器对SDK聚合类型 `ViewerClipCappingOptions`、`ViewerClipCappingMode`、`ViewerClipHatchStyle` 和 `ViewerClipPlane.Capping` 的依赖。为每个受控clip保存应用最后提交的设置；它是跳过重复更新和恢复UI的依据，不能冒充原生实时状态。

修改位置包括 `OcctViewport.SetSections` 的同数量更新、创建新clip、更新失败回滚及 `SectionCapping` 映射。仍复用已有clip，保持equation、enabled和所属viewport/UI线程边界；数量变化时先停用旧集，避免活动clip瞬时超过六个。

新合同现为十三个独立操作：原十一项及原生 `Clone`、`SetCappingAspect`。ViewerClipPlane成员仍在facade原程序集。`QuantityColor`/`Graphic3dMaterialAspect`位于 `OcctSharp.OwnedValues`，`Graphic3dClipPlane`/`Graphic3dAspectFillArea3d`/`AspectHatchStyle`位于 `OcctSharp`。颜色和材质使用现有typed owner；getter返回独立拥有的值。通过 `using` 释放颜色及材质，改材质副本后显式 `SetCappingMaterial` 才应用到clip。

应用逐项编排：

1. 先校验用户设置、映射枚举，并为所有将修改的旧clip显式 `Clone()`；从独立clone取得 `CappingAspect()` 和 `IsCapping()`，另保存equation/enabled及应用提交状态。现有原生owner的CappingAspect返回类型可空，应用须显式检查并在缺少aspect时中止准备。全部备份成功才修改活跃clip，getter中途失败时释放已取得的owner，不开始变更。
2. 按应用策略调用 `SetCapping(false)`、`SetCappingColor`、`CappingMaterial`、材质的 `SetDiffuseColor`、`SetCappingMaterial`、`SetCappingHatch`、`SetCappingHatchOn/Off` 及最终 `SetCapping(bool)`。关闭填充可只关闭capping，继续保留用户颜色和花纹选择。
3. UI希望颜色与diffuse一致，所以该同步明确留在Cadoryx。SDK不能自动同步，也不能隐含重画或成组提交。
4. 全部clip更新成功后才提交应用设置，最后显式 `viewer.Redraw()`。更新中途不重画；这不等于原生操作天然原子。
5. 任一步失败时显式 `SetCappingAspect(backupAspect)`、`SetCapping(savedMode)`，再恢复equation/enabled及应用状态并显式Redraw。恢复aspect后不再调用颜色/材质setter，避免破坏其他已恢复字段。回滚再次失败必须保留原失败及恢复失败，标记视口需恢复；不能报告“状态未变”或继续提交成功。

六种UI花纹须显式映射，不能把UI枚举0..5强转为原生枚举：

| Cadoryx | 原生 `AspectHatchStyle` | 原生值 |
| --- | --- | ---: |
| Diagonal45 | Aspect_HS_DIAGONAL_45 | 5 |
| Diagonal135 | Aspect_HS_DIAGONAL_135 | 6 |
| CrossDiagonal | Aspect_HS_GRID_DIAGONAL | 1 |
| Grid | Aspect_HS_GRID | 3 |
| Horizontal | Aspect_HS_HORIZONTAL | 7 |
| Vertical | Aspect_HS_VERTICAL | 8 |

原生13是哨兵；完整枚举0..12属于SDK原始参数域，UI当前只选择上述六种。实际vcpkg8.0.1的 `SetCappingHatch` 实现只改pattern，应用明确调用HatchOn/Off，不依赖头文件概述中的附带效果。

## 完整回滚还需要确认的原生边界

已核对受控vcpkg的 `Graphic3d_ClipPlane.hxx/.cxx`：`SetCappingColor` 同时改InteriorColor和FrontMaterial.SetColor；`SetCappingMaterial` 在非ASPECT材质时还会改InteriorColor。`CappingColor()`按材质种类返回diffuse或InteriorColor。因此十一项getter不能保证捕获完整aspect：ASPECT材质的InteriorColor与diffuse可能原本不同。

SDK已据此补入原生 `ViewerClipPlane.Clone(): Graphic3dClipPlane` 和 `SetCappingAspect(Graphic3dAspectFillArea3d)` 的维护生成合同，原始动作分别一对一调用Clone/SetCappingAspect；没有Capture/Restore组合方法。clone返回独立shared owner且不注册到viewer；原生copy构造分配独立aspect并复制字段，嵌套资源仍依原生语义共享。

应用自己持有clone及aspect包装，恢复后live plane继续保留aspect，临时包装正常Dispose；共享资源的剩余别名必须同步，不假设递归深复制。SDK后续已报告Generator、正常生成及相关编译/无HWND边界验证进展，但根尚未接收新包，真实managed Viewer、应用完整恢复和画面仍未验。源码副本不构成完整回滚成功；接入后还须分别验证编辑字段、渲染器提交缓存及原生实际状态。

## 待实现和执行的测试范围

以下为完整待验范围。已准备的17个用例只覆盖应用事务fake、枚举映射和恢复分类，尚未编译/执行；原生每setter、真实owner和窗口部分仍待另行实现/运行，现有95的各204专项不能代验新接口。

| 范围 | 必须验证的结果 |
| --- | --- |
| 六种花纹 | 每一项映射到准确原生值，拒绝无效值和哨兵；开关独立 |
| None/Solid/Hatch切换 | 保留UI设置，真实native开关/颜色/材质/pattern分别正确；无隐式重画假设 |
| 新clip初始化 | 默认未知原生状态不由nullable DTO伪造；准备失败释放新clip，不改旧集 |
| 同数量拖动 | clip身份复用，equation与启停保持，只修改必要状态 |
| 多clip事务 | 第二或第三clip失败时，已改clip及全部应用提交状态恢复 |
| 每个原生setter失败 | 在每个操作前后注入错误，检查真实原生状态及应用状态分别恢复 |
| 回滚自身失败 | 原始错误与恢复错误均可追溯，不写成功或原子性结论 |
| 材质颜色不一致 | 预置InteriorColor与diffuse不同及不同material type，检查完整aspect恢复 |
| 独立所有权 | color/material getter副本修改不直接改clip；clone及aspect按原生共享语义持有，恢复后释放临时包装不破坏live plane；跨viewer结束与全部owner释放分别核对 |
| 失效和线程 | 错线程、父viewer释放、clip删除后操作拒绝，资源释放无重复 |
| 不变更新 | 未变设置不反复调用setter，滑动不重建clip |
| 真实窗口 | 闭合实体六花纹/实心/关闭、颜色、三个剖面、slab、反向、抓手拖动及Esc；辅助面隐藏后检查真实封口 |

先完成新SDK生成、原生/托管、相关状态与所有权门禁及不可变包的独立接收，再在新的G盘候选应用适配。随后做双配置编译、原专项身份保留、完整适用回归及实际窗口。键鼠仍由用户使用，当前不启动任何窗口验收。其余Ray/Factory/XDE/Sketch等族尚无已验证的准确替换签名，不猜改。
