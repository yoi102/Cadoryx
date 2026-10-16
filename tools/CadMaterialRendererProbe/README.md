# 原始材质渲染82项输入

2026-10-16从本会话历史工具记录恢复，未访问旧artifacts。`Original82.cs.txt`保持原SDK26材质观察器553行原始CRLF字节，SHA-256为`2B6456BB44CD799261DB6678565620F416BBDE3075039C9C9BD2CB294DECD9CE`，与历史preparation记录相同。原独立props的SHA为`0D6AF3F824B71AE75FE0786768CF7FCB5205344B80C858CC2BD132940105194F`。Git属性禁止自动换行转换。这两个文件是输入载体，没有加入当前solution编译。

原82项包括48个冷/热来源表、描述符及双视口释放边界，加34个Phong/PBR、纹理/样式/映射、拒绝、渐进场景及隐藏面的验证。原源码自行核对30个托管/62个原生来源，实际新候选需绑定其真实应用与完整包闭包；原346张480×320完整渲染图和每项资产归零要求保持，不能用缩略图替代。

未来直接G入口必须冻结原载体，按选择的候选只投影严格SDK版本和说明文字，独立验证可逆投影，再绑定当前实际共享生产程序集、SDK13及native62。不得运行旧`prepare-material.py`或其他依赖旧artifacts的脚本。包闭包若变化，须明确记录新的包身份门禁及完整预期集合，不能沿用旧62的名称来声称新包全部加载。

本轮只恢复源码，没有编译或运行。历史82通过及346图记录不能转成当前候选通过，旧PNG字节也没有因此恢复。新运行需新的受控G输出、准确SDK作业交还、当前父候选完整两配置及原模型终态、空闲消费者，并逐项审计全部实际结果与整图。

直接G源码入口已实现：先用`Manage-ArtifactRuns.ps1 -Mode Start -RunId <新ID> -Family af-material-hosts -DirectPhysical`登记，再运行`python -B tools/FinalCadAcceptance/prepare_direct_material.py prepare --run-id <新ID> --parent-run-id <准确父ID>`。它只准备输入，不编译。当前`af-material-hosts-001`绑定已通过两配置完整7439的`af-current-003`，固定10个源/配置输入、renderer82与只读observer两项目、两配置各30托管/62原生完整预期身份，以及实际应用完整输出摘要。5项变异检查通过；编译入口和运行资格仍需接续，不能执行旧材质脚本。

此消费者创建自己的隐藏HWND并读取应用原生帧缓冲，不注入键鼠；它不能证明桌面合成、物理显示或生产材质面板的真实操作。真实文件选择器、生产命令、三语言/深浅主题与窗口图像继续由`tools/CadMaterialDesktopProbe`及独立实际输入验收完成。应用截图和帧缓冲证据与实际桌面门禁分列，不要求用户打开显示器。
