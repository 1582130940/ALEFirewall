# ALE Firewall

ALE Firewall 基于 Windows 筛选平台（WFP）的 ALE（应用层强制）授权层，按可执行文件身份添加持久化阻断规则，阻断在路由与 VPN 分流之前生效。

## 功能

- 按可执行文件身份阻断：覆盖出站、入站与 IPv4、IPv6 四条 ALE 授权层，阻断在路由与 VPN 分流之前生效，不受 VPN、TUN 与系统代理影响。
- 规则持久化：规则保存于系统基础筛选引擎（BFE），重启后继续生效。
- 规则管理：读取 WFP ALE 层的全部阻断规则（含 Windows 服务强化等非持久化规则）并标注来源（ALE Firewall、AppBlock、Windows 服务强化或其他程序）；系统规则只读展示，其他程序创建的规则可解除，不会自动改写或重建任何规则。
- 拖放添加：支持拖入可执行文件（.exe）与快捷方式（.lnk），快捷方式会自动解析目标程序。
- 批量操作：支持全选（Ctrl+A）、Delete 键解除、右键菜单、查看详情与双击定位文件。
- 一键扫描：先检查注册表与 Adobe 安装目录，剩余程序再全盘扫描，找到后直接添加阻断规则；若该程序已由其他程序创建阻断规则，则跳过不再重复创建。
- 状态栏：显示设备名称、主 IPv4 地址、防火墙状态与系统代理状态，并提供快捷开关。
- 状态自检：检查 WFP 连通性与程序身份解析，辅助排查环境问题。

## 运行环境

| 项目 | 要求 |
| --- | --- |
| 操作系统 | Windows 10 1903（内部版本 18362）或更高版本（含 Windows 11），64 位 |
| 运行库 | .NET Framework 4.8（Windows 10 1903 及以上版本已内置） |
| 权限 | 图形界面启动时会请求管理员权限；命令行仅部分命令需要 |

## 使用方法

1. 双击 `ALEFirewall-<commit>.exe`，在用户账户控制提示中选择“是”。
2. 点击“添加程序”，或将可执行文件、快捷方式拖入窗口，并按需填写规则名称。
3. 若目标程序正在运行，请重启该程序，使新规则对其生效。
4. 选中规则后，可点击“解除选中”、右键选择“解除阻断”，或直接按 Delete 键。

点击“一键扫描并阻断 Adobe”后，程序会先检查注册表与 Adobe 安装目录，剩余程序再扫描本机磁盘，并直接为匹配到的程序添加阻断规则。在“扫描规则”中可添加、修改或删除条目，也可恢复默认清单。

## 命令行

同一可执行文件，不带参数时打开图形界面，带参数时进入命令行模式。以下用 `ALEFirewall.exe` 代指程序文件。

| 命令 | 说明 |
| --- | --- |
| `ALEFirewall.exe add <路径\|快捷方式> [--name 名称]` | 阻断一个或多个程序 |
| `ALEFirewall.exe del <路径> [路径...]` | 解除指定程序的阻断 |
| `ALEFirewall.exe del --all` | 解除全部阻断 |
| `ALEFirewall.exe rename <路径> [新名称]` | 设置或清除规则名称 |
| `ALEFirewall.exe list` | 查看已阻断的程序 |
| `ALEFirewall.exe scan [--block]` | 扫描本机磁盘查找清单中的程序，加 `--block` 时直接阻断 |
| `ALEFirewall.exe dump` | 输出每条过滤器的标识、授权层及状态 |
| `ALEFirewall.exe purge` | 清理全部阻断规则及自定义子层 |
| `ALEFirewall.exe selftest` | 执行状态自检 |
| `ALEFirewall.exe status` | 查看当前阻断规则统计 |
| `ALEFirewall.exe --help` | 显示用法说明 |
| `ALEFirewall.exe --version` | 显示版本号 |

`--version` 与 `--help` 不需要管理员权限；其余命令会自动请求管理员权限，并在当前终端输出执行结果与退出码。

```powershell
.\ALEFirewall.exe add "C:\Program Files\SomeApp\SomeApp.exe" --name "某软件"
.\ALEFirewall.exe add "$env:USERPROFILE\Desktop\某软件.lnk"
.\ALEFirewall.exe list
.\ALEFirewall.exe del --all
```

## 构建

构建环境需要 Windows 10 或更高版本、.NET SDK 8.0 或更高版本以及 PowerShell 5.1 或更高版本。

```powershell
.\build.ps1
```

生成的可执行文件位于 `dist\ALEFirewall-<commit>.exe`。可选参数：`-Configuration Debug`、`-Commit <sha>`。

## 许可

本项目基于 [MIT](LICENSE) 许可协议开源，允许商业使用、修改与再分发。

## 版权

Copyright © 2026 Albert Xu. All rights reserved.

## 赞赏

如果本项目对你有帮助，欢迎请作者喝杯咖啡。

<img src="assets/reward-qr.jpg" alt="赞赏码" width="320" />
