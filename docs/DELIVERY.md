# 安装包、许可清单、签名和 CI（R9）

全部脚本都能用 Windows PowerShell 5.1 运行，不需要 pwsh。`tools/ArtifactRetention` 的脚本要求 pwsh 7.4：本机有 7.6.9（不在 PATH，
`G:\proCache\OCCT.CSharp.Wrapper\tools\pwsh-7.6.9\pwsh\pwsh.exe`），`artifacts` 联接已建立并核验。

## 安装包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-installer.ps1 -Application Wpf -Output G:\proCache\Cadoryx\installer-<日期> -ArtifactsPath G:\proCache\Cadoryx\installer-<日期>-build
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-installer.ps1 -Application Avalonia -Output G:\proCache\Cadoryx\installer-ava-<日期> -ArtifactsPath G:\proCache\Cadoryx\installer-ava-<日期>-build
```

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-installer-payload.ps1 -Installer <msi> -Output <新目录>
```

- `-Application Wpf|Avalonia` 分别对应 `installer/Cadoryx.wxs`（打包时自动传入 `-p:CadoryxIncludeDevDiagnostics=false` 剥离开发期冒烟）与 `installer/Cadoryx.Avalonia.wxs`（NativeAOT 按用户安装 MSI）。
- 卸载清理：两份 WiX 清单均配置 `AllowSameVersionUpgrades="yes"`、卸载时清理 `HKCU\Software\Cadoryx` 与 `INSTALLFOLDER`。
- `-ArtifactsPath` 把编译中间文件也放到 G 盘；不给时写进各项目自己的 bin/obj（C 盘）。
- 版本取自 `runtime-baseline.json`。不给 `-Output` 时只用已建立的 `artifacts` 联接，没有联接就停止，不会在 C 盘建目录。
- `verify-installer-payload.ps1` 只解包、逐文件核对哈希，不安装、不写注册表。`verify-installer.ps1` 会真的安装、启动和卸载，留给干净机器。
- 2026-11-25 实际构建一次：`Cadoryx-0.7.21-win-x64.msi`，125,601,610 字节，677 个文件解包后与清单一致，未签名。位于
  `G:\proCache\Cadoryx\installer-20261125-r9b`（登记工具需要 pwsh，所以这次没有登记，也不会被自动清理）。
- 构建发现一个真实缺陷：`Cadoryx.Mcp` 的锁文件没有 win-x64，锁定模式下的自包含还原必然失败。已在项目里声明 `RuntimeIdentifiers` 并更新锁文件。

- 2026-11-26 用登记的运行 `installer-20261126-001` 构建 `Cadoryx-0.7.22-win-x64.msi`，682 个文件解包后与清单一致，未签名。
- **干净机器上的安装没有验证成功**：本机的 Windows 沙盒起不来（`wsb start` 返回 `0x80070490`，用户没有授权查看沙盒窗口），没有改系统设置。
  `verify-installer.ps1` 加了 `-SoftwareOpenGl`，没有显卡驱动的机器上可以带软件 OpenGL 跑启动检查（2026-12-15 第一次用上，见下）。
- 发布目录里的程序用临时用户目录（`CADORYX_USER_DATA`）在本机真实桌面上启动过一次，窗口正常响应，没有用鼠标键盘操作。

- 2026-11-26 第二轮：运行 `installer-20261126-002` 构建 `Cadoryx-0.7.23-win-x64.msi`（提交 `ce6cc84`），682 个文件解包一致；`verify-installer.ps1` 在本机按用户
  **真实安装**：每个文件哈希一致、开始菜单和卸载登记都在、安装后的程序冒烟通过、0 个绑定错误、卸载干净且没动已有的用户数据。冒烟时用临时用户目录
  （`CADORYX_USER_DATA`），按钮用自动化调用（`CADORYX_SMOKE_BUTTON_INPUT=automation-invoke`），没有用真实鼠标。干净机器（沙盒）上仍没有装过。
- 之后又装了一次并启动，第一次申请操作窗口的授权被拒绝，程序关闭并卸载。
- 用户随后允许了操作 Cadoryx 窗口，在本机真实桌面上用真实鼠标键盘操作了安装后的 0.7.23（临时用户目录）：
  - 命令行输入 `HELP` 有输出；建模选项卡的盒体工具在视口里点三下（预览跟随光标）、确认，建出盒体；滚轮缩放、点面选中（出现移动手柄，模型树同步）、
    视图方块切到俯视、Ctrl+Z / Ctrl+Y 撤销重做（实例数 1→0→1）都正常。左键在空白处拖动是框选，不是旋转（工具只能拖左键，没有测右键或中键旋转）。
  - 微软拼音：在模型树搜索框里逐键输入 `lingjian`，候选窗出现在输入框正下方，空格上屏“零件”。用 F2 改名没有测成：F2 被本机另一个程序（PixPin）的全局热键截走。
  - 显卡：默认在 NVIDIA GeForce RTX 5070 Ti 上绘制（nvidia-smi 列出进程）；给这个 exe 设“节能”显卡偏好后重启，3D 引擎负载在 Intel UHD 770 上（GPU Engine 计数器按 LUID 区分），
    盒体同样建出并着色。偏好测完已删除。
  - 强制结束后再启动，弹出“恢复未保存的工作”并列出文档；恢复按钮被一个置顶的其他程序窗口挡住，没有完成恢复（选“稍后”）。
  - 一次失误：测试工具的“打开应用”从开始菜单另起了一个**没有临时用户目录**的实例，它在约 4 秒内重写了用户的 `toolbox-layout.json`，
    并留下一个空的资源缓存目录（`AssetCache\assets-v2-ff508…`），随即被结束；`application-settings.json` 没有变。
  - 测完卸载，卸载干净。
- 同日用户退出了 PixPin（它占着 F2，那个置顶窗口也是它），再装同一个 MSI 到同一位置，用新的临时用户目录补测（`.local/evidence/installer-20261126-002/desktop3`）：
  - 按钮建盒体后，在模型树选中按 F2，名字进入编辑并全选，输入 `Base` 回车，树里成为“Base [Part 1]”，命令记录“Rename instance”；
    再按 F2 用微软拼音逐键输入 `dizuo`，候选窗在编辑框下方，空格上屏、回车，成为“底座 [Part 1]”。
  - 旋转和平移：测试工具只能拖左键，改用 Win32 `mouse_event` 发真实的右键、中键按下与移动。右键拖动视角旋转（视图方块跟着转，松开不弹右键菜单）；
    中键拖动平移，模型跟着光标移动约 400×200 像素，视图方块朝向不变。
  - 恢复：改名后约 30 秒写出恢复快照，强制结束再启动，弹出恢复对话框（1 个文档、2 个快照）；点“恢复副本”，新标签里是盒体，树里是“底座 [Part 1]”，
    提示“已恢复为未保存的副本”。
  - 测完强制结束、卸载，安装目录删除；用户的 `toolbox-layout.json`、`application-settings.json` 和资源缓存这次都没有变化。

- 2026-11-27：运行 `installer-20261127-001` 用 master `3e96c858` 重建 0.7.23 MSI（含功能和界面检查一轮的全部改动），682 个文件解包一致；`verify-installer.ps1` 本机按用户安装第 4 次通过（哈希、开始菜单与卸载登记、冒烟、0 绑定错误、卸载干净）。前 3 次的失败和原因见[恢复计划第 9 节](AF_RESUME_PLAN.md)。
- 2026-11-27：动画检查改为等动画结束后，运行 `installer-20261127-002`（提交 `1eb7afb6`）重建，682 个文件一致，本机按用户安装验证连续 3 次通过；清理计划 0 目标。
- 2026-11-27：冒烟等待加 30 秒上限后，运行 `installer-20261127-003`（提交 `40bdbc6c`）重建，682 个文件一致，本机验证 2 次通过；清理计划删除 `installer-20261126-001` 的构建目录（重放需重新编译）。
- 2026-11-30：界面与手感复查的修复之后，运行 `installer-20261130-001`（提交 `39737b43`）重建，682 个文件一致，本机按用户安装验证 2 次通过；清理计划删除 `installer-20261126-002` 的构建目录（686 个文件、573 MB，重放需重新编译）。
- 2026-12-01：gizmo 放大并与尺寸球分开（[恢复计划 9.2 节](AF_RESUME_PLAN.md)）之后没有重建安装包；`installer-20261130-001` 不含这次改动。
- 2026-12-01：[恢复计划 9.3–9.7 节](AF_RESUME_PLAN.md)的改动之后重建 0.7.23：
  - `installer-20261201-001`（提交 `1d83a5a0`）：682 个文件一致；安装后冒烟在“工作区工具”一步失败——左栏模型树和属性等分时，展开搜索结果和会话历史后模型树只剩约 50 px。提交 `2cdb59a0` 改为 3:2。登记为 Failed。
  - `installer-20261201-002`（`2cdb59a0`）：第一次在通知入场动画检查失败（卡片显示约 1 秒后就开始关闭，宿主窗口随之变小；第二次同一步通过，原因未查明）；第二次在资源步骤失败——冒烟脚本仍把新零件名写进重命名框，提交 `539a610f` 修正。登记为 Failed。
  - `installer-20261201-003`（`539a610f`）：682 个文件一致，本机按用户安装验证 2 次通过（哈希、开始菜单与卸载登记、冒烟、0 绑定错误、卸载干净）。
  - 清理计划 3 个目标：删除了 `installer-20261127-001`、`-002` 的构建目录（各 686 个文件，共 1,151,080,030 字节逻辑大小，重放需重新编译）；删 `installer-20261127-003` 之前用户打开了 Visual Studio（另一个解决方案），它的 MSBuild 节点让工具按规则停止。用户关掉 Visual Studio、构建进程全部退出后，重新生成计划（1 个目标），核对、验证后执行，删除了 `installer-20261127-003` 的构建目录（686 个文件、575,584,417 字节逻辑大小，重放需重新编译；证据和回执保留）。
- 2026-12-15：run `wrapper-p97-followup-20261215` 用 master `8ade6b37`（OCCT.Wrapper preview.18）编译 0.7.28，678 个文件；`verify-installer.ps1` 带 `-SoftwareOpenGl`（Mesa）在隐藏桌面上本机按用户真实安装通过（哈希、开始菜单和卸载登记、冒烟、0 绑定错误、卸载干净、用户数据保留）。机器忙时第一次冒烟超过脚本的 180 秒上限失败，空闲时要 145 秒。见[恢复计划 9.67 节](AF_RESUME_PLAN.md)。

## 签名与时间戳

`-SigningThumbprint` 用当前用户证书存储里的证书**递归**签名自己的全部二进制（包括 `zh-CN`/`ja-JP` 卫星程序集 `Cadoryx.*.exe/dll`）和 MSI；`-TimestampUrl` 加 RFC 3161 时间戳，
并检查签名确实带有时间戳。`verify-installer.ps1` 与 `verify-installer-payload.ps1` 现严格校验证书链为 `Valid`（使用自签测试证书时需显式传入 `-AllowUntrustedTestCert` 放行 `UnknownError`），并对载荷内所有 `Cadoryx.*.exe/dll` 逐一验签。清单记录签名指纹和时间戳服务。正式证书和时间戳服务由用户提供。

2026-11-26：签名部分移到 `scripts/signing.ps1`，加了 `-SigningPfx`（密码从 `CADORYX_PFX_PASSWORD` 读，不出现在我们的命令行里）。`scripts/test-signing.ps1` 在本机
实际跑通：临时生成的代码签名证书（PFX）加本机 RFC 3161 时间戳服务，签名者和时间戳都核对，改一个字节报 `HashMismatch`；不动任何证书存储，不联外网。
证书是自签的，所以 Windows 不信任（`UnknownError`），这里只证明流程。证书存储（`-SigningThumbprint`）仍没有运行过。

2026-11-26 用公共时间戳服务（`test-signing.ps1 -TimestampUrl http://timestamp.digicert.com`，只发出签名的哈希）给 0.7.22 MSI 的副本签名：
时间戳证书由 DigiCert Trusted G4 TimeStamping RSA4096 SHA256 2025 CA1 签发，链到 Windows 信任的 DigiCert Trusted Root G4；改一个字节报 `HashMismatch`。
代码签名证书仍是自签的，正式证书只能由用户提供。结果在 `.local/evidence/signing-public-tsa-20261126/result.txt`。

## 许可清单

`scripts/update-third-party-notices.ps1` 根据还原结果写 `licenses/THIRD-PARTY-NOTICES.md`：30 个随 WPF 程序发布的包（移除 `MessagePipe` 后更新）、版本、许可、版权，以及包里带的
许可文本（OCCT 的 LGPL 2.1 与例外、FreeType、zlib、RapidJSON、Ms-PL 等）。清单随程序安装。`-Check` 只核对；构建安装包前和 CI 里都会核对，
单元测试 `ThirdPartyNoticesTests` 核对锁文件里的包都在清单里。法律审核由用户决定，这里只是如实列出包自己声明的内容。

`-Application Cadoryx.Avalonia` 写 Avalonia 界面的 `licenses/THIRD-PARTY-NOTICES.Avalonia.md`（36 个包，末尾附 NativeAOT 编进程序的 .NET 运行时声明），
由 Avalonia 测试里的 `ThirdPartyNoticesTests` 核对。构建用了 `--artifacts-path` 时加 `-ArtifactsPath <同一目录>`，脚本读那里的还原结果，
而不是项目自己的 obj 文件夹。2026-12-10 起锁文件和这份声明按 SDK 11.0.101（运行时 11.0.1）生成，`global.json` 要求 11.0.101 或更新的补丁版本。

## CI

`scripts/ci.ps1`（支持 `-Quick`、`-ArtifactsPath`、`-PublishAvalonia`、`-BuildTools`，现已纳入 `Cadoryx.Tests.Avalonia` 与 Avalonia 许可清单 `-Check`；全部核心脚本均通过 Windows PowerShell 5.1 语法与联接守卫核验；工程交付对话框现亦支持随包一键导出工程图 PDF/DXF）。OCCT.Wrapper 的包源在 `G:\proCache\Cadoryx\persistent\occt-wrapper-p97\feed`，托管的 CI 机器取不到，
所以没有加 GitHub Actions 工作流：加了也会失败。两种办法，由用户选：

1. 在本机或能访问该目录的机器上装自托管 runner，跑 `ci.ps1`。
2. 把这批包发布到一个私有包源，再改 `NuGet.Config`。
