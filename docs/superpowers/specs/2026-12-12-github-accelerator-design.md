# GitHub 加速器（Windows）设计文档

- 日期：2026-12-12
- 状态：待用户审批
- 产品名：GitHub 加速器（GitHubAccelerator）
- 目标用户：身处中国大陆、使用 Windows 11 的个人开发者（本机用户）

## 1. 背景与目标

### 1.1 为什么做

用户在中国大陆访问 GitHub 网页、克隆仓库、下载 Release 时非常不稳定、缓慢。已在本机实测确认，主要问题不是单一原因：

| 现象 | 实测结果（2026-12-12，本机网络） |
|---|---|
| `github.com` 可访问 | TLS 正常，但页面传输时快时慢（Python 请求 0.93s；curl 有 8s 未收完的情况） |
| `api.github.com`、`codeload.github.com`、`objects.githubusercontent.com` | TLS 正常，HTTP 200 |
| `raw.githubusercontent.com` | TCP 可连，但 **TLS 握手被 SNI 阻断**（换 SNI 可握手，证书不匹配）；hosts 无法解决 |
| `gist.github.com` | 多个候选 IP 均超时/重置，疑似 SNI 阻断；hosts 无法解决 |
| `github.githubassets.com`、`camo/media/user-images.githubusercontent.com`、`pkg-containers.githubusercontent.com`、`ghcr.io`、`ssh.github.com:443` | 实测可用 |
| DoH 源 | 阿里 `dns.alidns.com`、DNSPod `doh.pub`、360 `doh.360.cn` 可用；Cloudflare、Google DoH 被阻断 |
| 系统代理 | 未启用 |

结论：本地工具能显著改善「DNS 污染 + 解析到劣质 IP + 路由波动」这一类问题；**不能**突破 SNI/IP 级封锁。产品必须如实区分「已加速」「当前网络屏蔽」，不能假装 raw/gist 可用。

### 1.2 目标

1. 一键开启 / 关闭 GitHub 加速，GUI 操作，状态清晰。
2. 开启时自动完成：多源获取候选 IP → 实测 TCP + TLS 握手与证书 → 选出当前网络最快可用 IP → 写入系统 hosts → 刷新 DNS → 验证。
3. 加速期间自动定时复测（默认 30 分钟），网络变化后能自动换到更优 IP。
4. 关闭时干净还原 hosts，不留残留、不破坏其他工具的条目。
5. 对每个 GitHub 域名给出真实结果：成功（IP + 延迟）、失败（不可达 / 疑似屏蔽）。
6. 常驻系统托盘；界面中文；需要管理员权限时由清单自动请求 UAC。

### 1.3 成功标准

- 开启后，浏览器、`git clone https://github.com/...`、VS Code 等所有程序自动受益（无需逐个配置代理）。
- 关闭后 `C:\Windows\System32\drivers\etc\hosts` 与开启前逐字节等价（除我们管理的块与标记外无改动）。
- 在实测网络下，`github.com`、`api.github.com`、`codeload.github.com` 等可加速域名能稳定解析到经 TLS 验证的优选 IP。
- 对 `raw.githubusercontent.com` 这类 SNI 阻断域名，界面明确显示「当前网络屏蔽，hosts 加速无效」，不给虚假成功。

### 1.4 非目标

- 不做代理 / VPN / 翻墙；不突破 IP 或 SNI 级封锁。
- 不处理 `*.github.io`（hosts 不支持通配符子域）。
- 不改系统全局代理、不装驱动、不安装证书、不做 TLS 中间人。
- 不支持 macOS / Linux。
- 不做自动更新、账号体系、遥测。

### 1.5 反目标（即使技术上可行也不做）

- 常驻劫持全部流量的本地代理。
- 修改 `WinINET` 系统代理设置。
- 使用第三方中转服务器代理 GitHub 内容。
- 上传任何用户数据。

## 2. 已确认决策

| 决策 | 选择 | 理由 |
|---|---|---|
| 加速原理 | **hosts + 智能优选 IP** | 对全部程序生效、关闭即还原、无需常驻代理、风险最低 |
| 技术栈 | **C# / .NET 8 / WPF** | 原生 Windows 体验、托盘与 UAC 清单成熟、体积小、杀软误报最少 |

## 3. 方案对比（备查）

### 3.1 加速原理

- **A. hosts + 优选 IP（选定）**：多路 DoH + 种子 IP → TCP/TLS 实测 → 写 hosts。简单、可靠、可逆；缺点是 IP 会变化（自动刷新）且无法解决 SNI 阻断。
- B. 本地 DNS/SNI 转发代理：更抗 IP 变化，但需常驻端口、异常退出可能断网、易与其他代理冲突，且同样无法解决 SNI 阻断。
- C. 系统代理 + 公共节点：依赖第三方服务，不可持续。

### 3.2 技术栈

- **C# WPF / .NET 8（选定）**：需 winget 安装 SDK；产物原生、体积小、误报少。
- Python + CustomTkinter / PySide6：免 SDK，但界面观感与打包体验略逊，误报概率更高。
- Electron：界面自由度高，但 150MB+，当前网络下载 Electron 不划算。

## 4. 总体架构

```
┌─────────────────────────────────────────────────────────┐
│ GitHubAccelerator.App (WPF, net8.0-windows, exe)        │
│  MainWindow / ToggleSwitch / DomainList / Log / Settings│
│  TrayIcon (WinForms NotifyIcon)  SingleInstance  UAC    │
│         │                                               │
│         ▼                                               │
│ GitHubAccelerator.Core (net8.0 classlib)                │
│  AcceleratorService  编排：解析→测速→写hosts→刷新→验证  │
│  DomainCatalog       域名目录与种子 IP                  │
│  DohIpResolver       阿里/DNSPod/360(+可选 CF/Google)   │
│  IpProbeService      TCP+TLS 握手、证书校验、延迟评分   │
│  HostsFileManager    块管理、冲突屏蔽、原子写、还原     │
│  DnsFlushService     ipconfig /flushdns + dnsapi        │
│  HttpVerifier        无代理 HTTP 验证                   │
│  AppConfig / Logging                                    │
└─────────────────────────────────────────────────────────┘
              ▲
              │ 复用 Core，便于无 GUI 验证
┌─────────────┴───────────────────────────────────────────┐
│ GitHubAccelerator.Cli (net8.0 控制台，诊断工具)          │
│  probe / verify / apply / restore                       │
└─────────────────────────────────────────────────────────┘
```

### 4.1 项目结构

```
GitHubAccelerator.sln
src/
  GitHubAccelerator.Core/         # 无 UI 依赖，可单测
  GitHubAccelerator.App/          # WPF 主程序 + app.manifest + 托盘
  GitHubAccelerator.Cli/          # 诊断/验证命令行（开发与排障用）
tests/
  GitHubAccelerator.Core.Tests/   # xUnit
docs/superpowers/specs/           # 本文档与后续计划
scripts/
  build.ps1                       # restore/build/test/publish
  make-icon.ps1                   # 生成 assets/app.ico
README.md
```

### 4.2 运行时数据

`%ProgramData%\GitHubAccelerator\`
- `config.json`：设置
- `logs\app-yyyyMMdd.log`：滚动日志，保留 7 天
- `backups\hosts-yyyyMMdd-HHmmss.bak`：每次写入前备份，保留最近 10 份

## 5. 核心逻辑

### 5.1 域名目录

每个域名包含：名称、用途、候选种子 IP（运行时必须通过 TLS 校验才会使用）。

| 域名 | 用途 | 种子 IP（示例，校验后使用） |
|---|---|---|
| github.com | 网页、HTTPS 克隆、SSH(22) | 140.82.112.3 / 140.82.113.3 / 140.82.114.3 / 140.82.121.4 / 20.205.243.166 / 20.247.166.64 |
| api.github.com | API | 140.82.112.6 / 140.82.113.6 / 140.82.116.6 / 20.205.243.168 |
| codeload.github.com | zip/tar 下载 | 140.82.112.9 / 140.82.113.9 / 140.82.114.9 / 20.247.166.65 |
| github.githubassets.com | 网页静态资源 | 185.199.108.215 / .109.215 / .110.215 / .111.215 |
| avatars.githubusercontent.com | 用户头像 | 185.199.108.133 / .109.133 / .110.133 / .111.133 |
| camo.githubusercontent.com | 图片代理 | 同上 |
| media.githubusercontent.com | 媒体文件 | 同上 |
| user-images.githubusercontent.com | 用户图片 | 同上 |
| objects.githubusercontent.com | Release/归档/LFS 对象 | 同上 |
| pkg-containers.githubusercontent.com | Packages 容器 | 185.199.108.154 / .109.154 / .110.154 / .111.154 |
| raw.githubusercontent.com | raw 文件（常被 SNI 阻断） | 185.199.108.133 / .109.133 / .110.133 / .111.133 |
| gist.github.com | Gist 网页（常被阻断） | 140.82.112.3 / 20.205.243.166 |
| gist.githubusercontent.com | Gist raw 内容 | 185.199.108.133 / .109.133 / .110.133 / .111.133 |
| ghcr.io | GitHub Container Registry | 20.205.243.164 / 140.82.121.33 |
| ssh.github.com | SSH over 443 | 20.205.243.160 / 140.82.112.35 / 140.82.113.35 / 140.82.114.35 |

说明：
- 种子 IP 只是候选池，**任何未通过 TLS 证书校验的 IP 一律不会写入 hosts**。
- `ssh.github.com` 不进行 TLS 校验，改为 TCP 连接后读取 SSH banner（`SSH-` 前缀）判定。
- 域名目录是普通 C# 静态数据，新增域名无需改架构。

### 5.2 候选 IP 获取（DohIpResolver）

并发查询，单源超时 3s，全部失败不致命：

1. 阿里 DoH：`https://dns.alidns.com/resolve?name={d}&type={A|AAAA}`（JSON）
2. DNSPod：`https://doh.pub/dns-query?name={d}&type={A|AAAA}`（`Accept: application/dns-json`）
3. 360：`https://doh.360.cn/query?name={d}&type={A|AAAA}`
4. 可选源（启动时探测一次连通性，3s 超时，失败则本次运行禁用）：Cloudflare `https://cloudflare-dns.com/dns-query`、Google `https://dns.google/resolve`
5. 域名种子 IP 始终加入候选池

合并去重，每域名最多取 10 个候选（IPv4 优先，IPv6 单独处理）。解析结果需要过滤：非公网地址、`0.0.0.0`、`127.0.0.1`、`::`、组播/保留地址。

### 5.3 探测与评分（IpProbeService）

对每个候选 IP：
1. TCP connect，超时 2s。
2. 使用 `SslStream` 以域名做 SNI 发起 TLS 握手，超时 4s，启用默认证书链与主机名校验。
3. 记录 TCP 连接耗时、TLS 握手耗时；总分 = TCP + TLS。
4. 每域名并发测试（全局并发上限 16），单域名取总分最低者为最优；保留第二优用于日志。

分类结果：

| 状态 | 判定 |
|---|---|
| OK | TCP 连通且 TLS 证书校验通过 |
| TLS_FAIL | TCP 连通但 TLS 失败（可能 SNI 阻断、证书不匹配或临时故障） |
| TCP_FAIL | TCP 无法建立（IP 不可达） |
| BLOCKED_SUSPECT | 所有候选均 TCP 连通但全部 TLS 失败 → 标记「疑似网络屏蔽」 |
| UNREACHABLE | 所有候选均 TCP 失败 → 标记「不可达」 |

IPv6（可选，默认开启）：
- 先检测本机是否有可用 IPv6（尝试连接一个知名 IPv6 地址，超时 2s）；不可用则跳过 AAAA。
- 对可用 IPv6 的域名，测试 AAAA 候选，通过证书校验才参与最终选择。
- 注意：`github.com` 无 AAAA；IPv6 主要影响 Fastly 系域名（raw 等，可能仍被 SNI 阻断）。

SSH(22) 兼容（仅 `github.com`）：
- 443 校验通过后，再对候选做 TCP 22 端口探测（超时 1.5s）。
- 若至少一个候选的 22 端口可连：`github.com` 的最终选择只在这些候选里取 443 最优，避免加速破坏 `git@github.com` 的 SSH 克隆。
- 若全部候选 22 端口不可连：仍使用 443 最优 IP，并在日志提示「SSH(22) 不可达，如需 SSH 请使用 ssh.github.com:443」。

### 5.4 优选与防抖

地址选择：
- 每个域名最终只写入 **1 条地址**，避免 Windows 默认优先 IPv6 导致实际走慢路径。
- 在通过校验的 IPv4 与 IPv6 候选中比较（TCP+TLS 总耗时）；IPv6 明显更快（快 ≥10%）才选 IPv6，否则选 IPv4；只有 IPv6 可用时才使用 IPv6。
- 「启用 IPv6」开关控制是否收集与测试 AAAA 候选；关闭后只使用 IPv4。

防抖：
- 首次开启：直接使用测速最优 IP。
- 自动刷新时：只有新最优 IP 比当前 IP 快 **≥ 20%**，或当前 IP 连续两次验证失败，才替换 hosts，避免网络抖动导致频繁改写。

### 5.5 hosts 管理（HostsFileManager）

文件：`C:\Windows\System32\drivers\etc\hosts`

托管块（置于文件**最顶部**，确保优先匹配）：

```
# ===== GitHubAccelerator BEGIN (managed) =====
# Updated: 2026-12-12 16:30:00
140.82.112.3 github.com
20.205.243.168 api.github.com
# ===== GitHubAccelerator END =====
```

规则：
1. **读取**：原始字节读取，检测 BOM 与换行风格（CRLF/LF）；使用 UTF-8（无 BOM）写回；若原文件不是合法 UTF-8，则按系统 ANSI 处理并记录警告。
2. **冲突处理**：原文件中未注释的、命中我们托管域名的行，在开启期间前缀 `#!GHACCEL_DISABLED! ` 临时屏蔽（保证无论 Windows 取第一条还是最后一条匹配，都不会冲突）；关闭时精确去除该前缀。其他行一律不动。
3. **标记幂等**：写入前先移除已有的托管块与旧标记，再重新组合，重复开启不会产生重复块。
4. **原子写入**：写入同目录临时文件后 `File.Replace`（保留备份）。
5. **备份**：每次写入前复制到 `%ProgramData%\GitHubAccelerator\backups\`，保留最近 10 份。
6. **还原**：移除托管块 + 去掉 `#!GHACCEL_DISABLED! ` 前缀，刷新 DNS。还原后应与原始内容逐字节一致（单元测试覆盖 CRLF/LF、BOM、无末尾换行等场景）。
7. 需要管理员权限；写失败时给出明确错误（文件被占用 / 杀软拦截 / 权限不足）。
8. 实现时需在 Windows 上做一次实证：确认 hosts 同名多条时的优先规则；无论结果如何，第 2 条规则都能保证我们写入的 IP 生效。

### 5.6 DNS 刷新与验证

- 刷新：`ipconfig /flushdns`（隐藏窗口执行）+ `dnsapi.dll!DnsFlushResolverCache`，任一成功即视为成功。
- 验证（写 hosts 后异步执行，5s 超时，显式禁用系统代理）：
  - `https://github.com/robots.txt` → 2xx/3xx
  - `https://api.github.com/zen`（带 User-Agent）→ 2xx
  - `https://codeload.github.com/github/gitignore/zip/refs/heads/main` 只取响应头 → 2xx/3xx
- 验证失败不回滚（网络本来就可能间歇），但在 UI 标记「验证未通过」并写日志。
- 关闭加速时不需要验证。

### 5.7 自动刷新

- 开启状态下每 30 分钟复测（可在设置中关闭或改 15/30/60 分钟）。
- 复测期间 UI 显示「正在后台刷新」，不阻塞操作。
- 全部域名失败时保留现有 hosts，不清空、不关闭加速。
- 刷新前后对比结果，只有满足 5.4 防抖条件才改写 hosts。

### 5.8 错误处理策略

| 场景 | 行为 |
|---|---|
| 所有 DoH 与种子均不可用 | 开启失败，提示「网络不可用或 DNS 服务不可达」，保持关闭状态 |
| 部分可加速域名无可用 IP | 其余正常写入；失败域名标红并记录日志；整体状态按下方「状态聚合规则」判定（可加速域失败 → 黄色；网络屏蔽 → 仅提示） |
| `github.com` 本身失败 | 仍可开启部分加速，但状态显著提示「核心域名 github.com 未加速」 |
| hosts 写入失败 | 开启失败，显示具体原因与处理建议 |
| 验证失败 | 保持开启，标记警告 |
| 程序异常退出 | hosts 保持最后写入状态；重新打开界面可继续关闭 |
| 进程已在运行 | 单实例检测，提示并退出 |

状态聚合规则：
- 域名分为「可加速域」与「网络屏蔽域」：`BLOCKED_SUSPECT`（全部候选 TCP 可连但 TLS 全失败）与 `UNREACHABLE`（全部候选 TCP 失败）视为网络侧限制，不计入成功分母，界面显示为「网络屏蔽」提示，不把整体状态拖成黄色。
- 绿色「已开启」：`github.com` 成功，且其余所有可加速域名均成功。
- 黄色「已开启（部分）」：`github.com` 成功但有可加速域名失败；或 `github.com` 失败但至少一个其他域名成功。
- 红色（错误）：没有写入任何域名，或 hosts 写入失败。
- 状态文案同时显示两类数量，例如「12 个域名已加速 · 3 个被网络屏蔽」。

## 6. GUI 设计

### 6.1 主窗口（约 780×640，可缩放，深色 GitHub 风格）

```
┌──────────────────────────────────────────────────────────┐
│  ⚡ GitHub 加速器                        ● 已开启   — □ ✕ │
│                                                          │
│  ┌────────────────────────────────────────────────────┐  │
│  │   当前状态：加速已开启                              │  │
│  │   12 个域名已加速 · 3 个被网络屏蔽 · 平均 38ms      │  │
│  │                                                    │  │
│  │            [ ●━━━  开启加速 ]                       │  │
│  │   开启后自动选择当前网络最快的 GitHub IP            │  │
│  └────────────────────────────────────────────────────┘  │
│                                                          │
│  加速域名                              上次更新 16:30    │
│  ┌────────────────────────────────────────────────────┐  │
│  │ github.com              140.82.112.3    32ms   ✓   │  │
│  │ api.github.com          20.205.243.168  35ms   ✓   │  │
│  │ codeload.github.com     ...             41ms   ✓   │  │
│  │ raw.githubusercontent.com   —     网络屏蔽(SNI) ⚠   │  │
│  │ ...                                                │  │
│  └────────────────────────────────────────────────────┘  │
│                                                          │
│  [ 重新测速并刷新 ]   [ 还原 hosts ]            [ 设置 ] │
│                                                          │
│  日志  ▾                                                  │
│  ┌────────────────────────────────────────────────────┐  │
│  │ 16:30:02 已刷新 DNS 缓存                            │  │
│  │ 16:30:01 已写入 12 条记录                           │  │
│  └────────────────────────────────────────────────────┘  │
│  需要管理员权限 · v1.0.0                                  │
└──────────────────────────────────────────────────────────┘
```

### 6.2 状态机

- **未开启**：灰色状态点，开关为关，按钮「开启加速」。
- **处理中**：开关禁用并显示进度文案（「正在获取候选 IP…」「正在测速 7/15…」「正在写入 hosts…」），可用取消（CancellationToken）。
- **已开启**：绿色状态点；所有可加速域名成功（被网络屏蔽的域名只作为提示，不影响绿色）；显示成功域名数、屏蔽数、平均延迟；「重新测速并刷新」「还原 hosts」可用。
- **部分成功**：黄色状态点；可加速域名中有失败，列出失败域名与原因。
- **错误**：红色状态点 + 可展开的错误说明与建议。

### 6.3 交互细节

- 开关是自定义 `ToggleButton`，带滑块动画；点击立即触发开启/关闭流程。
- 关闭过程中先移除 hosts 再刷新 DNS；失败则回到「已开启」状态并提示。
- 「还原 hosts」独立于开关，用于应急恢复（例如用户手动改坏了文件）；成功后有 toast。
- 域名列表按状态排序：OK 在前，屏蔽/失败在后；显示最后一次更新的 IP 与延迟。
- 日志面板默认折叠，最多保留 200 行；同时写入文件日志。
- 设置面板（右侧滑出或对话框）：
  - 启用 IPv6 加速（默认开，自动检测）
  - 自动定时刷新（默认开，30 分钟；可选 15/30/60）
  - 关闭窗口时最小化到托盘（默认开）
- 托盘：图标区分开启/关闭；右键菜单「显示主界面 / 开启加速 / 关闭加速 / 退出」；双击显示主界面。
- 关闭窗口且设置允许时隐藏到托盘；从托盘「退出」才真正退出（退出不自动关闭加速，保持用户预期）。

### 6.4 视觉

- 底色 `#0D1117`，卡片 `#161B22`，边框 `#30363D`，主文字 `#E6EDF3`，次要 `#8B949E`。
- 主色 `#2EA043`（成功/开启），警示 `#D29922`，错误 `#F85149`，链接蓝 `#58A6FF`。
- 字体：Segoe UI（中文回退 Microsoft YaHei UI）；日志 Consolas。
- 圆角 8–12px；窗口使用 DWM 深色标题栏。

## 7. 配置

`%ProgramData%\GitHubAccelerator\config.json`

```json
{
  "enableIpv6": true,
  "autoRefreshEnabled": true,
  "autoRefreshMinutes": 30,
  "minimizeToTrayOnClose": true,
  "logRetentionDays": 7
}
```

- 首次运行写入默认值；损坏时回退默认并记录日志。
- 加速是否开启不需要持久化判断依据：以 hosts 中是否存在托管块为唯一事实来源。

## 8. 安全与隐私

- 仅访问公共 DoH 解析器与 GitHub 官方域名，不经过任何第三方中转。
- 严格校验证书链与主机名，拒绝任何证书不匹配的 IP。
- 不安装证书、不做中间人、不修改系统代理、不安装驱动。
- 仅因写 hosts 与刷新 DNS 需要管理员权限；UAC 清单 `requireAdministrator`。
- 不收集、不上传任何数据；日志仅写本地。

## 9. 测试策略（TDD）

### 9.1 单元测试（GitHubAccelerator.Core.Tests，xUnit）

1. `HostsFileManager`
   - 空文件 / 已有内容 / 已有托管块 / 重复开启 → 组合与移除正确
   - 冲突行加前缀、还原后逐字节一致
   - CRLF、LF、BOM、无末尾换行
   - 原子写入与备份（临时目录，注入路径，不需要管理员）
2. `DohJsonParser`
   - A/AAAA、CNAME 链、Status≠0、空 Answer、畸形 JSON
3. `CandidateSelector`
   - 去重、保留地址过滤、上限截断、IPv4/IPv6 分组
4. `IpRanking`
   - 成功率、延迟排序、20% 防抖逻辑
5. `DomainCatalog`
   - 无重复、名称合法
6. `AppConfig`
   - 默认值、序列化往返、损坏回退

### 9.2 网络集成测试（手动/CLI）

- `GitHubAccelerator.Cli probe`：真实 DoH + 测速，输出表格；不需要管理员。
- `GitHubAccelerator.Cli verify`：真实 HTTP 验证。
- 本机手工验收：管理员运行 App → 开启 → 检查 hosts、`Resolve-DnsName`、浏览器访问 → 关闭 → hosts 还原。

### 9.3 验收清单

- [ ] 开启后 hosts 托管块存在且 IP 经 TLS 验证
- [ ] 浏览器 / git clone / raw（若网络允许）可用
- [ ] 关闭后 hosts 与开启前一致
- [ ] 托盘开关与窗口开关同步
- [ ] 自动刷新不破坏 hosts、不卡 UI
- [ ] 异常退出后重新打开能正确识别状态
- [ ] 在非管理员启动时正确触发 UAC
- [ ] 启用 IPv6 时每个域名只写 1 条地址，且所选地址实测最优（平局优先 IPv4）
- [ ] 网络允许 22 端口时，加速后 `ssh -T git@github.com` 仍可连通

## 10. 构建与交付

- 环境：`winget install Microsoft.DotNet.SDK.8`（本机已有 .NET 8 运行时，无 SDK）。
- 构建：`dotnet build GitHubAccelerator.sln -c Release`。
- 测试：`dotnet test`。
- 发布（默认，依赖本机已装的 .NET 8 Desktop Runtime）：
  ```
  dotnet publish src/GitHubAccelerator.App -c Release -r win-x64 \
    --self-contained false -p:PublishSingleFile=true
  ```
  产物：`dist/GitHubAccelerator.exe`（几 MB）。
- 可选便携版（自包含，约 150MB）命令写入 README。
- 图标：`scripts/make-icon.ps1` 用 System.Drawing 生成 `assets/app.ico`（深色底 + 绿色闪电/加速符号），构建时通过 `<ApplicationIcon>` 引用。
- README（中文）：功能、原理与边界（明确说明 raw/gist 可能无解）、系统要求、使用方法、管理员权限说明、常见问题、如何卸载（先「还原 hosts」再删除程序）。

## 11. 风险与缓解

| 风险 | 影响 | 缓解 |
|---|---|---|
| GFW SNI 阻断 raw/gist | 用户误以为工具无效 | 实测分类 + UI 明确标注「网络屏蔽」，README 说明 |
| GitHub IP 变化 | 加速失效 | 多源 DoH + 种子 IP + 定时复测 + 验证失败自动重测 |
| DoH 提供商返回污染结果 | 写入错误 IP | 强制 TLS 证书校验，全部候选验证 |
| 网络抖动导致频繁改写 | hosts 被反复修改 | 20% 防抖 + 验证失败才替换 |
| hosts 被其他工具/杀软占用 | 写入失败 | 明确错误提示、重试一次、建议临时关闭防护 |
| 长时间运行 hosts 与用户手动修改冲突 | 覆盖用户改动 | 只管理自己的块与前缀标记；关闭时精确还原；每次写入前备份 |
| Windows hosts 同名优先级不确定 | 加速不生效 | 托管块置顶 + 冲突行临时屏蔽（双保险） |
| UAC 每次启动提示 | 体验 | 已知限制；不提供开机自启（hosts 本身持久，无需常驻） |

## 12. 留给构建者的空间

- 具体的 WPF 样式实现、动画细节。
- DoH JSON 的解析实现（System.Text.Json）与源连通性探测顺序。
- 日志格式与文件滚动实现。
- CLI 命令的具体参数与输出格式。
- 图标绘制细节。
- 是否需要实现取消（建议实现）。

## 13. 构建者的默认决定（用户可调整）

1. 产品名使用「GitHub 加速器 / GitHubAccelerator」。
2. 不提供开机自启（hosts 持久生效；避免每次登录 UAC 弹窗）。
3. 关闭窗口默认最小化到托盘；托盘「退出」不自动关闭加速。
4. 自动刷新默认开启、30 分钟。
5. IPv6 默认开启并自动检测。
6. 域名范围限定为第 5.1 节列表，不含 `github.io` 与 npm registry。
7. 默认发布框架依赖的单文件 exe（本机已有运行时）；README 提供自包含发布命令。
8. 加速状态以 hosts 托管块是否存在为准，不单独存布尔值。
9. 被网络屏蔽（TLS 全失败 / TCP 全失败）的域名不计入成功分母，绿色状态在屏蔽存在时仍可达成。
10. 每个域名只写 1 条地址；跨 IPv4/IPv6 择优，差距 <10% 时优先 IPv4。
11. `github.com` 若存在可用 22 端口的候选，则在这些候选里取 443 最优，避免破坏 SSH(22)。
