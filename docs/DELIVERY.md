# 安装包、许可清单、签名和 CI（R9）

全部脚本都能用 Windows PowerShell 5.1 运行，不需要 pwsh。`tools/ArtifactRetention` 的脚本仍要求 pwsh 7.4（本机没有），没有改。

## 安装包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-installer.ps1 -Output G:\proCache\Cadoryx\installer-<日期>
```

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-installer-payload.ps1 -Installer <msi> -Output <新目录>
```

- 版本取自 `runtime-baseline.json`。不给 `-Output` 时只用已建立的 `artifacts` 联接，没有联接就停止，不会在 C 盘建目录。
- `verify-installer-payload.ps1` 只解包、逐文件核对哈希，不安装、不写注册表。`verify-installer.ps1` 会真的安装、启动和卸载，留给干净机器。
- 2026-11-25 实际构建一次：`Cadoryx-0.7.21-win-x64.msi`，125,601,610 字节，677 个文件解包后与清单一致，未签名。位于
  `G:\proCache\Cadoryx\installer-20261125-r9b`（登记工具需要 pwsh，所以这次没有登记，也不会被自动清理）。
- 构建发现一个真实缺陷：`Cadoryx.Mcp` 的锁文件没有 win-x64，锁定模式下的自包含还原必然失败。已在项目里声明 `RuntimeIdentifiers` 并更新锁文件。

## 签名与时间戳

`-SigningThumbprint` 用当前用户证书存储里的证书签名自己的程序（`Cadoryx.*.exe/dll`）和 MSI；`-TimestampUrl` 加 RFC 3161 时间戳，
并检查签名确实带有时间戳。清单记录签名指纹和时间戳服务。正式证书和时间戳服务由用户提供；这两条路径**没有运行过**（没有动证书存储）。

## 许可清单

`scripts/update-third-party-notices.ps1` 根据还原结果写 `licenses/THIRD-PARTY-NOTICES.md`：30 个随程序发布的包、版本、许可、版权，以及包里带的
11 份许可文本（OCCT 的 LGPL 2.1 与例外、FreeType、zlib、RapidJSON、Ms-PL 等）。清单随程序安装。`-Check` 只核对；构建安装包前和 CI 里都会核对，
单元测试 `ThirdPartyNoticesTests` 核对锁文件里的包都在清单里。法律审核由用户决定，这里只是如实列出包自己声明的内容。

## CI

`scripts/ci.ps1`（`-Quick` 不跑集成测试）。OCCT.Wrapper 的包源在 `G:\proCache\Cadoryx\persistent\occt-wrapper-p75\feed`，托管的 CI 机器取不到，
所以没有加 GitHub Actions 工作流：加了也会失败。两种办法，由用户选：

1. 在本机或能访问该目录的机器上装自托管 runner，跑 `ci.ps1`。
2. 把这批包发布到一个私有包源，再改 `NuGet.Config`。
