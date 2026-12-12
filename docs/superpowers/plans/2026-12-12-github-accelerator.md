# GitHub 加速器 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 交付一个 Windows GUI 应用：一键开启/关闭 GitHub 加速，自动优选 IP 写入 hosts，关闭时干净还原。

**Architecture:** WPF 前端 + 无 UI 依赖的 Core 类库；Core 负责 DoH 解析、TCP/TLS 探测、优选与防抖、hosts 组合与原子写入、DNS 刷新、HTTP 验证；另有 CLI 诊断项目复用 Core，便于无 GUI 验证。

**Tech Stack:** C# 12 / .NET 8 / WPF / WinForms NotifyIcon / xUnit / System.Text.Json

**Spec:** `docs/superpowers/specs/2026-12-12-github-accelerator-design.md`

## Global Constraints

- 仅支持 Windows 10/11 x64；构建需 .NET 8 SDK；运行需 .NET 8 Desktop Runtime（默认框架依赖发布）。
- 产品名：GitHub 加速器；exe 名 `GitHubAccelerator.exe`；界面中文。
- 应用清单 `requireAdministrator`；Core 与 CLI 不强制管理员（CLI 的 apply/restore 需管理员）。
- 除 .NET 自带库外，App/Core **不引入任何第三方运行时依赖**；测试项目仅用 xUnit。
- 不修改系统代理、不安装证书、不装驱动、不收集遥测。
- 域名目录固定为设计文档 5.1 节的 15 个域名。
- 超时：DoH 3s，TCP 443 2s，TLS 4s，SSH(22) 1.5s，HTTP 验证 5s；探测全局并发 16。
- 防抖阈值 20%；IPv6 胜出阈值 10%；自动刷新默认 30 分钟。
- hosts 托管块标记与冲突前缀必须逐字符一致：
  - `# ===== GitHubAccelerator BEGIN (managed) =====`
  - `# ===== GitHubAccelerator END =====`
  - `#!GHACCEL_DISABLED! `
- 运行时数据目录 `%ProgramData%\GitHubAccelerator\`；测试全部使用临时目录。
- 实施过程使用 TDD；每个任务结束提交一次（本地提交，不推送）。

## Review Focus

- hosts 中已存在 GitHub520/其他工具写入的同名条目时：加速后由我们的 IP 生效，关闭后原条目逐字符恢复。
- 全部候选 TLS 失败的域名（真实网络中的 raw/gist）：标记为网络屏蔽，不显示为加速成功，也不阻止绿色状态。
- 无管理员权限或 hosts 被杀软占用：开启失败且给出明确原因，绝不留下半写入的 hosts。
- 自动刷新时网络抖动或某域名暂时失败：保留现有条目，不把可用配置清空。
- IPv6 可用但更慢 / github.com 无 AAAA：每个域名只写 1 条地址，差距 <10% 时选 IPv4。
- CRLF/LF、UTF-8 BOM、无末尾换行的 hosts：开启→关闭后内容逐字节一致。

---

### Task 1: 解决方案脚手架与构建基线

**Files:**
- Create: `GitHubAccelerator.sln`, `src/GitHubAccelerator.Core/GitHubAccelerator.Core.csproj`, `src/GitHubAccelerator.App/GitHubAccelerator.App.csproj`, `src/GitHubAccelerator.Cli/GitHubAccelerator.Cli.csproj`, `tests/GitHubAccelerator.Core.Tests/GitHubAccelerator.Core.Tests.csproj`, `.gitignore`

**Interfaces:**
- Produces: 可 `dotnet build`/`dotnet test` 的空解决方案；Core 目标 `net8.0`，App 目标 `net8.0-windows`。

- [ ] **Step 1: 安装 .NET 8 SDK**

优先 `winget install Microsoft.DotNet.SDK.8 --silent --accept-package-agreements --accept-source-agreements`；若需要 UAC 或失败，改用：
`powershell -NoProfile -Command "& { $d='%LOCALAPPDATA%\Microsoft\dotnet'; Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile $env:TEMP\dotnet-install.ps1; & $env:TEMP\dotnet-install.ps1 -Channel 8.0 -InstallDir $d }"`，并把该目录加入当前 shell PATH。
验证：`dotnet --list-sdks` 输出 8.x。

- [ ] **Step 2: 创建解决方案与项目**

```bash
dotnet new sln -n GitHubAccelerator
dotnet new classlib -n GitHubAccelerator.Core -o src/GitHubAccelerator.Core -f net8.0
dotnet new wpf -n GitHubAccelerator.App -o src/GitHubAccelerator.App -f net8.0
dotnet new console -n GitHubAccelerator.Cli -o src/GitHubAccelerator.Cli -f net8.0
dotnet new xunit -n GitHubAccelerator.Core.Tests -o tests/GitHubAccelerator.Core.Tests -f net8.0
dotnet sln add src/GitHubAccelerator.Core src/GitHubAccelerator.App src/GitHubAccelerator.Cli tests/GitHubAccelerator.Core.Tests
dotnet add src/GitHubAccelerator.App reference src/GitHubAccelerator.Core
dotnet add src/GitHubAccelerator.Cli reference src/GitHubAccelerator.Core
dotnet add tests/GitHubAccelerator.Core.Tests reference src/GitHubAccelerator.Core
```

编辑 App csproj：`<TargetFramework>net8.0-windows</TargetFramework>`、`<UseWPF>true</UseWPF>`、`<UseWindowsForms>true</UseWindowsForms>`、`<ApplicationManifest>app.manifest</ApplicationManifest>`、`<ApplicationIcon>assets\app.ico</ApplicationIcon>`（图标文件在 Task 10 创建前可先移除该行）。
创建 `.gitignore`：忽略 `bin/ obj/ dist/ .vs/ *.user`。

- [ ] **Step 3: 验证构建与测试**

Run: `dotnet build GitHubAccelerator.sln -c Release` → 0 errors。
Run: `dotnet test` → 1 个模板测试通过（随后删除模板测试）。

- [ ] **Step 4: Commit**

```bash
git add -A && git commit -m "chore: scaffold .NET 8 solution"
```

---

### Task 2: 域名目录与核心模型

**Files:**
- Create: `src/GitHubAccelerator.Core/Models/DomainSpec.cs`, `Models/ProbeModels.cs`, `Models/HostsEntry.cs`, `DomainCatalog.cs`
- Test: `tests/GitHubAccelerator.Core.Tests/DomainCatalogTests.cs`

**Interfaces:**
- Produces:
  - `enum DomainKind { Https, Ssh }`
  - `record DomainSpec(string Host, string Purpose, DomainKind Kind, IReadOnlyList<string> SeedIps)`
  - `static class DomainCatalog { static IReadOnlyList<DomainSpec> All { get; } }`
  - `enum ProbeState { Ok, TlsFailed, TcpFailed, SshBannerOk, SshFailed }`
  - `record IpProbeResult(string Host, IPAddress Address, ProbeState State, long TcpMs, long TlsMs, long TotalMs)`
  - `record DomainProbeOutcome(DomainSpec Domain, ProbeState State, IPAddress? SelectedAddress, long? LatencyMs, int CandidateCount, int ValidCount, string Message)`，只读属性 `bool IsAccelerated => State is ProbeState.Ok or ProbeState.SshBannerOk`
  - `record HostsEntry(string Host, IPAddress Address)`

- [ ] **Step 1: 写失败测试**

`DomainCatalogTests.cs` 断言：
```csharp
Assert.Equal(15, DomainCatalog.All.Count);
Assert.Equal(15, DomainCatalog.All.Select(d => d.Host).Distinct(StringComparer.OrdinalIgnoreCase).Count());
Assert.All(DomainCatalog.All, d => Assert.True(Uri.CheckHostName(d.Host) != UriHostNameType.Unknown));
Assert.Equal(1, DomainCatalog.All.Count(d => d.Kind == DomainKind.Ssh)); // 仅 ssh.github.com
```
`github.com` 的 SSH(22) 兼容由探测规则处理，其 Kind 仍为 `Https`。
另断言每个种子字符串均可被 `IPAddress.TryParse` 解析，且不含私网/回环地址。

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test --filter DomainCatalogTests` → 编译失败/找不到类型。

- [ ] **Step 3: 实现模型与目录**

按设计文档 5.1 原样录入 15 个域名与种子 IP；`DomainCatalog` 用 `static readonly DomainSpec[]`。

- [ ] **Step 4: 运行测试通过**

Run: `dotnet test --filter DomainCatalogTests` → PASS。

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat: add domain catalog and core models"
```

---

### Task 3: DoH 解析与候选 IP 解析器

**Files:**
- Create: `src/GitHubAccelerator.Core/Dns/DohJsonParser.cs`, `Dns/IIpResolver.cs`, `Dns/DohIpResolver.cs`
- Test: `tests/GitHubAccelerator.Core.Tests/DohJsonParserTests.cs`, `DohIpResolverTests.cs`

**Interfaces:**
- Produces:
  - `static IReadOnlyList<IPAddress> DohJsonParser.Parse(string json, string expectedHost)`
  - `interface IIpResolver { Task<IReadOnlyList<IPAddress>> ResolveAsync(DomainSpec domain, bool includeIpv6, CancellationToken ct); }`
  - `sealed class DohIpResolver : IIpResolver`，构造 `(HttpClient http, IAppLogger logger)`；内部固定源：
    - `https://dns.alidns.com/resolve`
    - `https://doh.pub/dns-query`
    - `https://doh.360.cn/query`
    - 可选健康检查通过才启用：`https://cloudflare-dns.com/dns-query`、`https://dns.google/resolve`
  - 每域名最多 12 个候选：种子优先，其次 DoH；IPv4 与 IPv6 都保留（供跨族择优）。

- [ ] **Step 1: 写失败测试**

`DohJsonParserTests` 覆盖：
```csharp
// A + CNAME + Status=0 → 返回 2 个 IPv4
// AAAA → 返回 IPv6
// Status=2 或空 Answer → 空列表
// 非法 JSON → 空列表且不抛异常
// 0.0.0.0 / 127.0.0.1 / ::1 / fe80::1 / 192.168.1.1 被过滤（过滤在 resolver）
```
`DohIpResolverTests` 用桩 `HttpMessageHandler` 返回固定 JSON：断言三源结果去重、种子去重后总候选 ≤12、`includeIpv6=false` 时不请求 AAAA、`0.0.0.0` 与私网被过滤、单源异常不影响其他源。

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test --filter "DohJsonParserTests|DohIpResolverTests"` → FAIL。

- [ ] **Step 3: 实现**

`DohJsonParser` 用 `JsonDocument`：`Status==0` 时遍历 `Answer`，`type==1/28` 且 `data` 可解析为 IP 才返回。
`DohIpResolver`：并行请求各源，`new CancellationTokenSource(TimeSpan.FromSeconds(3))` 链接外部 token；`Accept: application/dns-json`；异常吞掉并记 Warn；合并 `domain.SeedIps`；用 `IsPublicAddress` 过滤（IPv4 排除 0/8、10/8、127/8、169.254/16、172.16/12、192.168/16、224/4、240/4；IPv6 排除 ::1、fc00::/7、fe80::/10、ff00::/8）；去重后种子优先，取前 12。

- [ ] **Step 4: 运行测试通过**

Run: `dotnet test --filter "DohJsonParserTests|DohIpResolverTests"` → PASS。

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat: add DoH resolver with multi-source candidate merge"
```

---

### Task 4: hosts 文档组合（纯函数，核心可逆性）

**Files:**
- Create: `src/GitHubAccelerator.Core/Hosts/HostsFileComposer.cs`
- Test: `tests/GitHubAccelerator.Core.Tests/HostsFileComposerTests.cs`

**Interfaces:**
- Produces:
  - `static class HostsFileComposer`
    - `const string BeginMarker`, `EndMarker`, `DisabledPrefix`
    - `static string Apply(string originalText, IReadOnlyList<HostsEntry> entries, DateTimeOffset updatedAt)`
    - `static string RemoveManagedBlock(string text, out bool changed)`
    - `static bool ContainsManagedBlock(string text)`
    - `static IReadOnlyList<HostsEntry> ReadManagedEntries(string text)`

- [ ] **Step 1: 写失败测试**

断言：
1. 空文本 `Apply` 后包含 Begin/End 与 `IP host` 行。
2. 普通注释与无关注释行原样保留。
3. 原文件已有 `140.82.112.3 github.com`（未注释）→ Apply 后该行变为 `#!GHACCEL_DISABLED! 140.82.112.3 github.com`。
4. 对 Apply 结果再 Apply 一次 → 只有一个托管块，且原文件仍只有一份（幂等）。
5. `RemoveManagedBlock(Apply(original))` == `original`（逐字符，覆盖：空、CRLF、LF、无末尾换行）。
6. 含禁用前缀的行在 Remove 时恢复（`RemoveManagedBlock(Apply(x))` 中包含原冲突行的正确形式）。
7. 用户已有 `#!GHACCEL_DISABLED!` 开头的手写行不做二次处理。

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test --filter HostsFileComposerTests` → FAIL。

- [ ] **Step 3: 实现**

算法：
- `RemoveManagedBlock`：按行扫描找到 BeginMarker 行与 EndMarker 行，删除从 Begin 行首到 End 行尾并连同其后一个换行符；支持多块；然后对剩余每行去除一次 `DisabledPrefix`（行首精确匹配）。
- `Apply`：`var baseText = RemoveManagedBlock(originalText, out _)` → 将 baseText 中非注释且主机名命中 `entries` 的行加前缀（保留行首空白：在首个非空白字符前插入前缀）→ 用检测到的换行符（含 `\r\n` 则 CRLF，否则 `\n`）拼接托管块 + baseText。
- 主机名解析：按空白/制表符分割，跳过空行与 `#` 开头行，取第 2 个及之后 token（hosts 一行可多主机名）。
- `ReadManagedEntries`：只在 Begin/End 之间解析 `IP host`。

- [ ] **Step 4: 运行测试通过**

Run: `dotnet test --filter HostsFileComposerTests` → PASS。

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat: add reversible hosts document composer"
```

---

### Task 5: hosts 文件管理、备份、配置与日志

**Files:**
- Create: `src/GitHubAccelerator.Core/Hosts/HostsFileManager.cs`, `Infrastructure/AppPaths.cs`, `Infrastructure/IAppLogger.cs`, `Infrastructure/FileLogger.cs`, `Config/AppConfig.cs`, `Config/ConfigStore.cs`
- Test: `tests/GitHubAccelerator.Core.Tests/HostsFileManagerTests.cs`, `ConfigStoreTests.cs`

**Interfaces:**
- Produces:
  - `sealed class HostsFileManager(string hostsPath, string backupDirectory, IAppLogger logger)`
    - `Task<HostsApplyResult> ApplyAsync(IReadOnlyList<HostsEntry> entries, CancellationToken ct)`
    - `Task<HostsRestoreResult> RestoreAsync(CancellationToken ct)`
    - `bool IsManagedBlockPresent()`
    - `IReadOnlyList<HostsEntry> ReadManagedEntries()`
  - `record HostsApplyResult(bool Success, string? Error, string? BackupPath)`
  - `record HostsRestoreResult(bool Success, bool Changed, string? Error)`
  - `interface IAppLogger { void Info(string m); void Warn(string m); void Error(string m); }`
  - `sealed class FileLogger(string directory, int retentionDays = 7) : IAppLogger`
  - `sealed class AppConfig { bool EnableIpv6 = true; bool AutoRefreshEnabled = true; int AutoRefreshMinutes = 30; bool MinimizeToTrayOnClose = true; }`
  - `static AppConfig ConfigStore.Load(string path)`, `static void Save(string path, AppConfig config)`

- [ ] **Step 1: 写失败测试**

`HostsFileManagerTests`（临时目录）：
- Apply 后文件含托管块，备份目录有 1 个 `.bak` 文件。
- Apply → Restore 后文件字节与原始一致（覆盖 UTF-8 无 BOM、带 BOM、CRLF、LF、无末尾换行）。
- 连续 Apply 11 次 → 备份最多保留 10 份。
- 原始文件包含冲突行 → Apply 后冲突行被前缀，Restore 后恢复。
- 目标文件只读/被独占打开 → Apply 返回 `Success=false` 且有 Error，文件内容不变。

`ConfigStoreTests`：文件不存在返回默认值；Save→Load 往返；损坏 JSON 返回默认值不抛异常。

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test --filter "HostsFileManagerTests|ConfigStoreTests"` → FAIL。

- [ ] **Step 3: 实现**

- 读取：`File.ReadAllBytes`；检测 UTF-8 BOM；严格 UTF-8 解码，失败回退 `Encoding.Latin1`；记录换行风格。
- 写入：确保目录存在 → 备份现有文件（`hosts-yyyyMMdd-HHmmss.bak`，清理超过 10 份）→ 写临时文件（同目录，UTF-8 无 BOM，保留原 BOM 状态）→ `File.Replace(tmp, hosts, null, true)`；目标不存在则 `File.Move`。
- 捕获 `UnauthorizedAccessException` / `IOException` 并返回失败。
- `FileLogger`：追加 `yyyy-MM-dd.log`，写锁，启动时删除 7 天前日志；写失败静默（避免日志拖垮主流程）。

- [ ] **Step 4: 运行测试通过**

Run: `dotnet test --filter "HostsFileManagerTests|ConfigStoreTests"` → PASS。

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat: add hosts file manager, config and file logger"
```

---

### Task 6: 探测服务与优选规则

**Files:**
- Create: `src/GitHubAccelerator.Core/Probing/IIpProbe.cs`, `Probing/IpProbe.cs`, `Probing/SelectionRules.cs`, `Probing/HostsUpdatePlanner.cs`
- Test: `tests/GitHubAccelerator.Core.Tests/SelectionRulesTests.cs`, `HostsUpdatePlannerTests.cs`

**Interfaces:**
- Produces:
  - `interface IIpProbe { Task<IpProbeResult> ProbeHttpsAsync(DomainSpec domain, IPAddress ip, CancellationToken ct); Task<bool> ProbePort22Async(IPAddress ip, CancellationToken ct); }`
  - `sealed class IpProbe : IIpProbe`
  - `static class SelectionRules`
    - `static DomainProbeOutcome Select(DomainSpec domain, IReadOnlyList<IpProbeResult> httpsResults, IReadOnlyDictionary<IPAddress,bool>? port22)` 
    - `static bool ShouldReplace(long? currentLatencyMs, long candidateLatencyMs)` → `current is null || candidate < current * 0.8`
  - `static class HostsUpdatePlanner { static IReadOnlyList<HostsEntry> Plan(IReadOnlyList<DomainSpec> domains, IReadOnlyList<DomainProbeOutcome> outcomes, IReadOnlyDictionary<string, IPAddress> currentEntries); }`

- [ ] **Step 1: 写失败测试（纯逻辑）**

`SelectionRulesTests`：
- 只有 IPv4 有效 → 选 IPv4，State=Ok。
- IPv6 比 IPv4 快 5% → 选 IPv4；快 20% → 选 IPv6。
- 全部 TLS 失败且 TCP 有耗时 → State=TlsFailed、ValidCount=0。
- 全部 TCP 失败 → State=TcpFailed。
- github.com 同时传入 port22：候选 A 443 最优但 22 失败，候选 B 慢 10% 但 22 成功 → 选 B；全部 22 失败 → 仍选 443 最优。
- 空候选 → State=TcpFailed。

`HostsUpdatePlannerTests`：
- 新域 → 写入最优。
- 当前 IP 仍有效、新最优快 15% → 保留当前；快 25% → 替换。
- 当前 IP 失效 → 替换。
- 当前有 IP、本次该域无有效候选 → 保留当前（不清空）。
- Ssh 域写入 ssh.github.com 地址。

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test --filter "SelectionRulesTests|HostsUpdatePlannerTests"` → FAIL。

- [ ] **Step 3: 实现**

`IpProbe`：
- 443：`TcpClient(ip.AddressFamily)`，`ConnectAsync(ip, 443, linkedCts.Token)` 超时 2s；成功后 `SslStream`，`AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = domain.Host }, token)` 超时 4s；默认证书校验；stopwatch 记 TcpMs/TlsMs。
- 22：`ConnectAsync(ip, 22, cts)` 超时 1.5s，成功即 true。
- Ssh 域（ssh.github.com）：连接 443 并读取最多 64 字节，以 `SSH-` 开头判定 `SshBannerOk`。
- 异常映射：连接阶段失败 → TcpFailed；TLS 阶段失败 → TlsFailed；不抛出。

`SelectionRules.Select`：按上述规则实现跨族选择与 22 端口过滤；Message 用中文说明原因。

- [ ] **Step 4: 运行测试通过**

Run: `dotnet test --filter "SelectionRulesTests|HostsUpdatePlannerTests"` → PASS。

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat: add probe service and IP selection rules"
```

---

### Task 7: 编排服务、DNS 刷新与 HTTP 验证

**Files:**
- Create: `src/GitHubAccelerator.Core/Services/AcceleratorService.cs`, `Services/DnsFlushService.cs`, `Services/HttpVerifier.cs`
- Test: `tests/GitHubAccelerator.Core.Tests/AcceleratorServiceTests.cs`, `HttpVerifierTests.cs`

**Interfaces:**
- Produces:
  - `record AccelerationProgress(int Completed, int Total, string Stage)`
  - `record VerifyCheck(string Url, bool Success, int? StatusCode, long ElapsedMs, string? Error)`
  - `record AccelerationResult(bool Succeeded, bool PartiallySucceeded, IReadOnlyList<DomainProbeOutcome> Outcomes, IReadOnlyList<VerifyCheck>? Verification, string? Error)`
  - `interface IDnsFlushService { Task<bool> FlushAsync(CancellationToken ct); }` + `DnsFlushService`
  - `interface IHttpVerifier { Task<IReadOnlyList<VerifyCheck>> VerifyAsync(CancellationToken ct); }` + `HttpVerifier`
  - `sealed class AcceleratorService(IIpResolver resolver, IIpProbe probe, HostsFileManager hosts, IDnsFlushService flush, IHttpVerifier verifier, IAppLogger logger)`：
    - `Task<AccelerationResult> EnableAsync(IProgress<AccelerationProgress> progress, CancellationToken ct)`
    - `Task<AccelerationResult> RefreshAsync(IProgress<AccelerationProgress> progress, CancellationToken ct)`
    - `Task<bool> DisableAsync(CancellationToken ct)`
    - `Task<IReadOnlyList<DomainProbeOutcome>> ProbeAllAsync(IProgress<AccelerationProgress>, CancellationToken)`

- [ ] **Step 1: 写失败测试**

`AcceleratorServiceTests` 使用假 resolver/probe/hosts 路径/flush/verifier：
- Enable：全部域成功 → 调用 Apply，然后 Flush，然后 Verify；结果 Succeeded=true。
- 全部域失败 → 不写 hosts，Succeeded=false，带错误信息。
- github.com 失败但其他成功 → PartiallySucceeded=true。
- 仅 raw 失败（TLS 全失败）→ PartiallySucceeded=false（视为网络屏蔽）。
- Refresh：某域无有效候选但当前有 IP → 不清除；当前 IP 失效 → 替换。
- Disable：调用 Restore + Flush。

`HttpVerifierTests` 桩 handler：三个 URL 均请求；`UseProxy=false`；返回 200 → Success；超时/异常 → Success=false 且带 Error。

- [ ] **Step 2: 运行确认失败**

Run: `dotnet test --filter "AcceleratorServiceTests|HttpVerifierTests"` → FAIL。

- [ ] **Step 3: 实现**

- 编排：并行解析（进度 Stage="获取候选 IP"）→ 并行为每个域探测候选（Stage="测速"，`SemaphoreSlim(16)`）→ 对 github.com 补测 22 → `SelectionRules` → 进度 Stage="写入 hosts" → Apply → 刷新 DNS → 进度 Stage="验证" → HttpVerifier。
- Refresh 读取当前托管条目并传给 `HostsUpdatePlanner`；无有效候选的域保留当前条目。
- Enable 若零个成功条目 → 直接失败，不写 hosts。
- `DnsFlushService`：隐藏执行 `ipconfig /flushdns`，再 P/Invoke `dnsapi.dll!DnsFlushResolverCache`；任一成功即 true。
- `HttpVerifier`：`SocketsHttpHandler { UseProxy = false }`，5s 超时，UA `GitHubAccelerator/1.0`；检查 `https://github.com/robots.txt`、`https://api.github.com/zen`、`https://codeload.github.com/github/gitignore/zip/refs/heads/main`（只读响应头）。

- [ ] **Step 4: 运行测试通过**

Run: `dotnet test` → 全部 PASS。

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat: add accelerator orchestration, DNS flush and verification"
```

---

### Task 8: CLI 诊断工具 + 真实网络验证

**Files:**
- Modify: `src/GitHubAccelerator.Cli/Program.cs`, `src/GitHubAccelerator.Cli/GitHubAccelerator.Cli.csproj`

**Interfaces:**
- Consumes: Core 全部接口。
- Produces: 命令 `probe`、`verify`、`status`、`apply`、`restore`；退出码 0 成功、1 失败。

- [ ] **Step 1: 实现 CLI（诊断优先，不做 TDD）**

组合根：`HttpClient(new SocketsHttpHandler { UseProxy = false })`、`DohIpResolver`、`IpProbe`、`HostsFileManager(真实路径, ProgramData 备份目录)`、`DnsFlushService`、`HttpVerifier`、`FileLogger(%LOCALAPPDATA%\GitHubAccelerator\logs)`。
输出示例：`github.com  OK  20.247.166.64  32ms`；失败域显示原因。`apply`/`restore` 捕获权限错误并提示以管理员运行。

- [ ] **Step 2: 构建并运行 probe**

Run: `dotnet run --project src/GitHubAccelerator.Cli -- probe`
Expected（本机当前网络）：`github.com`、`api.github.com`、`codeload.github.com` 为 OK；`raw.githubusercontent.com`、`gist.github.com` 显示 TLS 失败/网络屏蔽；退出码 0。若种子 IP 全部失效，根据输出调整种子 IP 后重跑。

- [ ] **Step 3: 运行 verify**

Run: `dotnet run --project src/GitHubAccelerator.Cli -- verify`
Expected: 三项检查中至少 `github.com` 为 OK。

- [ ] **Step 4: Commit**

```bash
git add -A && git commit -m "feat: add diagnostic CLI and validate against live network"
```

---

### Task 9: WPF 主界面

**Files:**
- Create: `src/GitHubAccelerator.App/App.xaml`, `App.xaml.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`, `ViewModels/MainViewModel.cs`, `ViewModels/DomainRowViewModel.cs`, `ViewModels/RelayCommand.cs`, `Converters/BoolToBrushConverter.cs`, `Converters/StateToBrushConverter.cs`
- Modify: none

**Interfaces:**
- Consumes: `AcceleratorService`、`HostsFileManager`、`AppConfig`、`ConfigStore`、`FileLogger`。
- Produces: 可交互主窗口；VM 属性 `IsEnabled`、`IsBusy`、`StatusText`、`StatusDetail`、`Domains`、`LogLines`、`Settings`；命令 `ToggleCommand`、`RefreshCommand`、`RestoreCommand`。

- [ ] **Step 1: 实现主题与布局**

按设计文档 6.1/6.4 实现：深色配色、卡片、大号自定义 ToggleButton（`ControlTemplate` + 滑块动画）、状态点、域名列表（`ItemsControl` + `ScrollViewer`）、日志面板（折叠）、按钮区。窗口 `MinWidth=680 MinHeight=520`，默认 780×640。

- [ ] **Step 2: 实现 ViewModel**

- 启动：`HostsFileManager.IsManagedBlockPresent()` 决定初始 IsEnabled；读取托管条目填充列表（IP 可见、延迟未知）。
- Toggle：开启 → `EnableAsync`；关闭 → `DisableAsync`；期间 IsBusy=true，按钮禁用；`Progress` 更新 BusyText；结果更新 DomainRows 与状态文案。
- Refresh：`RefreshAsync`；Restore：`RestoreAsync`。
- 日志：`ObservableLogger` 同时写 UI 集合（最多 200 行）与 FileLogger。
- 状态文案按设计 5.8 聚合规则：github.com OK 且无异常失败 → 绿色；github.com 失败但其他 OK → 黄色；全失败 → 红色。
- 设置变更立即 `ConfigStore.Save`。

- [ ] **Step 3: 构建**

Run: `dotnet build src/GitHubAccelerator.App -c Release` → 0 errors。

- [ ] **Step 4: 启动冒烟（若环境允许）**

Run: `dotnet run --project src/GitHubAccelerator.App`（会触发 UAC；若无法交互则跳过并记录待人工验证）。
Expected: 窗口正常显示，无绑定错误（检查输出调试日志）。

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat: add WPF main window and view model"
```

---

### Task 10: 托盘、单实例、设置与图标

**Files:**
- Create: `src/GitHubAccelerator.App/Tray/TrayIconController.cs`, `src/GitHubAccelerator.App/app.manifest`, `scripts/make-icon.ps1`, `assets/app.ico`
- Modify: `App.xaml.cs`, `MainWindow.xaml.cs`, `MainViewModel.cs`

**Interfaces:**
- Produces: 托盘菜单「显示主界面 / 开启加速 / 关闭加速 / 退出」；单实例互斥；关闭窗口最小化到托盘；UAC 清单。

- [ ] **Step 1: 生成图标**

实现 `scripts/make-icon.ps1`：System.Drawing 绘制 256×256 深色圆角方块 + 绿色闪电，保存 PNG，再封装为 ICO（ICO 头 + PNG 数据），输出 `assets/app.ico`。运行脚本并确认文件生成。

- [ ] **Step 2: 实现托盘与单实例**

- `TrayIconController`：WinForms `NotifyIcon`，加载 `assets/app.ico`，双击显示窗口，菜单项根据 IsEnabled 更新为「关闭加速/开启加速」；气泡提示仅首次最小化时显示。
- `App.OnStartup`：`Mutex("Global\\GitHubAccelerator.SingleInstance")`，已存在则 MessageBox 并 Shutdown；`ShutdownMode=OnExplicitShutdown`。
- 窗口 Closing：若配置允许且非退出 → `e.Cancel=true; Hide()`；托盘退出设置标志后 `Shutdown()`。

- [ ] **Step 3: 添加 app.manifest**

`requestedExecutionLevel level="requireAdministrator" uiAccess="false"`；`dpiAware` PerMonitorV2；`supportedOS` Windows 10/11。

- [ ] **Step 4: 构建并检查清单**

Run: `dotnet build src/GitHubAccelerator.App -c Release`。
用 `mt.exe`（若有）或 PowerShell 读取 exe 资源清单，确认 requireAdministrator；否则启动时人工确认 UAC。

- [ ] **Step 5: Commit**

```bash
git add -A && git commit -m "feat: add tray, single instance, manifest and app icon"
```

---

### Task 11: 发布脚本、README 与端到端验收

**Files:**
- Create: `scripts/build.ps1`, `README.md`
- Modify: `.gitignore`（加入 `dist/`）

**Interfaces:**
- Produces: `dist/GitHubAccelerator.exe`（框架依赖单文件）。

- [ ] **Step 1: 编写构建脚本并发布**

`scripts/build.ps1`：`dotnet restore` → `dotnet build -c Release` → `dotnet test` → `dotnet publish src/GitHubAccelerator.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist`。
Run: `powershell -ExecutionPolicy Bypass -File scripts/build.ps1` → `dist/GitHubAccelerator.exe` 存在。

- [ ] **Step 2: 编写 README（中文）**

内容：功能、原理与边界（raw/gist 可能被 SNI 阻断）、系统要求、运行方式（管理员）、开启/关闭、托盘、自动刷新、常见问题、卸载（先还原 hosts）、自包含发布命令、开发构建说明。

- [ ] **Step 3: 端到端验收**

- `dotnet run --project src/GitHubAccelerator.Cli -- probe` → 核心域 OK，raw/gist 报告网络屏蔽。
- 若当前 shell 为管理员：`... apply` → 检查 hosts 托管块 → `... restore` → 确认 hosts 与之前一致；否则交由用户用 GUI 验证。
- 启动 `dist/GitHubAccelerator.exe`（UAC），窗口出现；开启 → 浏览器访问 GitHub；关闭 → hosts 还原。
- 记录验收结果。

- [ ] **Step 4: Commit**

```bash
git add -A && git commit -m "chore: add build script, README and release artifacts"
```

---

## Self-Review Notes

- Spec 覆盖：原理/域名/DoH/探测/hosts/刷新/验证/GUI/托盘/配置/安全/测试/构建均有对应任务。
- 类型一致性：`DomainProbeOutcome`、`HostsEntry`、`ProbeState` 在任务 2 定义，任务 6/7/9 复用同名。
- Review Focus 六项分别由任务 4/5（hosts 与 CRLF/BOM/冲突）、任务 6（屏蔽分类、IPv6、防抖）、任务 7（刷新保留）、任务 5/7（写入失败）覆盖。
- 任务 8 是真实网络检查点，若种子 IP 失效需在任务 8 内修正后再继续。
