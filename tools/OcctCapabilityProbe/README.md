# OCCT 原生能力探针

控制台探针。通过 `../ProbeNative.props` 引用 `Cadoryx.NativeOcct`（OCCT.Wrapper 原生层），另引用 `Cadoryx.Rendering.Occt`；运行时标识为 win-x64，包装器的原生 DLL 放在可执行文件旁。

本目录保留各组场景源码：几何、历史、交换读取、局部轮廓、平面面编辑、实体偏移和制造孔/尺寸特征等。当前运行结果见 [tools 状态](../../docs/TOOLS_STATUS.md)。

这组检查回答当前 Cadoryx 能否使用这些接口，不是所有 OCCT 方法迁移完毕、真实大型模型或全新机器的验收。失败不以已有源码代替实际运行证明。
