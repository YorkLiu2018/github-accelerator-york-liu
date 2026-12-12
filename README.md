# GitHub 加速器（GitHubAccelerator）

> 开发者：刘昌元

Windows 下带 GUI 的 GitHub 访问加速工具：多路 DoH 获取候选 IP，实测 TCP/TLS 延迟与证书后，把当前网络最快的官方 IP 写入系统 hosts，点击即可开启或关闭。

- 对所有程序生效：浏览器、`git clone https://...`、VS Code、下载器等，无需逐个配置代理
- 关闭时干净还原 hosts，不修改系统代理，不安装证书，不装驱动，无遥测
- 深色中文界面，大开关，域名/IP/延迟一目了然，系统托盘常驻，自动定时复测

## 快速开始

发布产物：

```text
dist\GitHubAccelerator.exe
```

双击运行（会弹出 UAC，需要管理员权限），点击「开启加速」。关闭时点同一个开关，或使用「还原 hosts」。

系统要求：Windows 10/11 x64；默认发布为框架依赖单文件，需 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)（本机已安装）。需要免运行时的便携版见下方「构建」。

## 它是如何加速的

1. 并发查询阿里、DNSPod、360 三家 DoH（Cloudflare/Google 作为可选源，连通时才启用），并合并内置的 GitHub 官方候选 IP
2. 对每个候选做 TCP 443 连接 + TLS 握手，强制校验证书链与域名，只保留真正可用且未被污染的 IP
3. 每个域名选延迟最低的 1 个地址；IPv6 只有比 IPv4 快 ≥10% 才会胜出
4. 写入 hosts 托管块，刷新 DNS 缓存，并用 GitHub / API / codeload 做 HTTP 连通性验证
5. 开启期间每 30 分钟自动复测；只有新 IP 快 ≥20% 或当前 IP 连续两次验证失败时才替换，IP 无变化时跳过写入，避免网络抖动导致频繁改写

### 能力边界（请务必了解）

本工具解决的是 **DNS 污染、解析到劣质 IP、路由波动** 这类问题。它 **不能** 突破 IP/SNI 级封锁。

在编写本工具的网络环境中实测：

- 可加速：`github.com`、`api.github.com`、`codeload.github.com`、`github.githubassets.com`、`avatars/camo/media/user-images/objects/pkg-containers.githubusercontent.com`、`gist.githubusercontent.com`、`ghcr.io`、`ssh.github.com`
- **无法加速**：`raw.githubusercontent.com` 与 `gist.github.com` —— 这两个域名被 SNI 阻断，hosts 改写无效。界面会如实显示「网络屏蔽」，不会假装成功。

## 使用说明

- **大开关**：开启 = 测速并写入 hosts；关闭 = 移除托管块并还原 hosts
- **重新测速并刷新**：重新探测并更新 IP（仅在已开启时可用）
- **还原 hosts**：应急恢复，只移除本工具的托管块与标记
- **设置**：
  - 启用 IPv6 加速（默认开，自动检测本机 IPv6）
  - 自动定时刷新（默认开，30 分钟，可选 15/30/60）
  - 关闭窗口时最小化到托盘（默认开）
- **托盘**：双击显示主界面；右键可「显示主界面 / 开启或关闭加速 / 退出」。点窗口右上角关闭默认只是最小化到托盘；从托盘「退出」才真正结束程序（退出不会自动关闭加速）
- 单实例运行：重复启动会提示程序已在运行

### 它会改动什么

- `C:\Windows\System32\drivers\etc\hosts`：只增加/移除一个带标记的托管块；若原文件已有同名 GitHub 条目，会在开启期间加前缀临时屏蔽，关闭时精确恢复；开启→关闭后 hosts 逐字节还原
- `%ProgramData%\GitHubAccelerator\backups\`：每次写入前自动备份 hosts，保留最近 10 份
- `%ProgramData%\GitHubAccelerator\logs\`：日志，保留 7 天
- `%ProgramData%\GitHubAccelerator\config.json`：设置

不会修改系统代理、注册表启动项、证书或网络适配器。

## 诊断命令行

无需管理员即可检查解析与测速结果：

```bash
dotnet run --project src/GitHubAccelerator.Cli -c Release -- probe
dotnet run --project src/GitHubAccelerator.Cli -c Release -- verify
dotnet run --project src/GitHubAccelerator.Cli -c Release -- status
```

`apply` / `restore` 会写 hosts，需要管理员权限。

## 构建

需要 .NET 8 SDK。若未安装：

```powershell
winget install Microsoft.DotNet.SDK.8
```

一键构建、测试并发布：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build.ps1
```

产物：`dist\GitHubAccelerator.exe`（框架依赖、单文件）。

自包含便携版（目标机器无需 .NET，体积约 150MB）：

```powershell
dotnet publish src/GitHubAccelerator.App/GitHubAccelerator.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -o dist-portable
```

图标生成：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/make-icon.ps1
```

测试：

```powershell
dotnet test GitHubAccelerator.sln -c Release
```

## 常见问题

**开启后 raw.githubusercontent.com 仍打不开？**
该域名被 SNI 阻断，本地 hosts 无法解决。界面会显示「网络屏蔽」。请使用其他网络通道访问 raw 内容。

**提示 hosts 写入失败？**
确认以管理员身份运行、hosts 未被安全软件锁定；关闭占用 hosts 的编辑器/安全软件后重试。程序不会在你未确认的情况下修改系统。

**开启了但某个域名显示「不可达」？**
你的网络到该域名的候选 IP 暂时不通，可能是网络抖动。点击「重新测速并刷新」，或等待自动复测；已有的可用条目不会被清空。

**如何彻底卸载？**
先点击「还原 hosts」（或托盘关闭加速），再从托盘退出程序，然后删除 exe 与 `%ProgramData%\GitHubAccelerator` 目录即可。没有服务、驱动或启动项残留。

## 安全与隐私

- 只访问公共 DoH 解析器与 GitHub 官方域名，不经过任何第三方中转
- 强制 TLS 证书校验，拒绝任何证书不匹配的 IP
- 不安装证书、不做中间人、不修改系统代理
- 不收集、不上传任何数据；日志与配置仅保存在本机

## 项目结构

```text
src/GitHubAccelerator.Core/   核心：域名目录、DoH、探测、优选、hosts、验证
src/GitHubAccelerator.App/    WPF 界面、托盘、单实例、UAC 清单
src/GitHubAccelerator.Cli/    诊断命令行
tests/GitHubAccelerator.Core.Tests/  xUnit 核心单元测试
tests/GitHubAccelerator.App.Tests/   ViewModel 与开关视觉回归测试（STA/WPF）
docs/superpowers/             设计文档与实现计划
scripts/                      构建与图标脚本
```

设计文档：`docs/superpowers/specs/2026-12-12-github-accelerator-design.md`
