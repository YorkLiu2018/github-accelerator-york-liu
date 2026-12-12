using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Threading;
using GitHubAccelerator.Core;
using GitHubAccelerator.Core.Config;
using GitHubAccelerator.Core.Hosts;
using GitHubAccelerator.Core.Models;
using GitHubAccelerator.Core.Services;

namespace GitHubAccelerator.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private const string IdleHint = "开启后自动选择当前网络最快的 GitHub IP";
    private const string EnabledHint = "点击开关可关闭加速";

    private readonly AcceleratorService _service;
    private readonly HostsFileManager _hosts;
    private readonly AppConfig _config;
    private readonly string _configPath;
    private readonly ObservableLogger _logger;
    private readonly DispatcherTimer _autoRefreshTimer;
    private readonly AsyncRelayCommand _toggleCommand;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _restoreCommand;

    private string _statusText = "未开启";
    private string _statusDetail = IdleHint;
    private string _statusBadgeText = "未开启";
    private string _busyText = IdleHint;
    private bool _isEnabled;
    private bool _isBusy;
    private bool _isSettingsOpen;
    private DateTime? _lastUpdated;

    public MainViewModel(
        AcceleratorService service,
        HostsFileManager hosts,
        AppConfig config,
        string configPath,
        ObservableLogger logger)
    {
        _service = service;
        _hosts = hosts;
        _config = config;
        _configPath = configPath;
        _logger = logger;

        _autoRefreshTimer = new DispatcherTimer();
        _autoRefreshTimer.Tick += async (_, _) =>
        {
            if (IsEnabled && !IsBusy && _config.AutoRefreshEnabled)
            {
                await RefreshCoreAsync();
            }
        };

        _toggleCommand = new AsyncRelayCommand(ToggleAsync, () => !IsBusy);
        _refreshCommand = new AsyncRelayCommand(RefreshCoreAsync, () => !IsBusy && IsEnabled);
        _restoreCommand = new AsyncRelayCommand(RestoreAsync, () => !IsBusy);

        ToggleCommand = _toggleCommand;
        RefreshCommand = _refreshCommand;
        RestoreCommand = _restoreCommand;
        ToggleSettingsCommand = new RelayCommand(() => IsSettingsOpen = !IsSettingsOpen);

        _logger.Logged += AddLog;
        Initialize();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<DomainRowViewModel> Domains { get; } = new();

    public ObservableCollection<string> LogLines { get; } = new();

    public ICommand ToggleCommand { get; }

    public ICommand RefreshCommand { get; }

    public ICommand RestoreCommand { get; }

    public ICommand ToggleSettingsCommand { get; }

    public IReadOnlyList<int> RefreshIntervals { get; } = new[] { 15, 30, 60 };

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public string StatusDetail
    {
        get => _statusDetail;
        private set => SetField(ref _statusDetail, value);
    }

    public string StatusBadgeText
    {
        get => _statusBadgeText;
        private set => SetField(ref _statusBadgeText, value);
    }

    public string BusyText
    {
        get => _busyText;
        private set => SetField(ref _busyText, value);
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        private set
        {
            if (!SetField(ref _isEnabled, value))
            {
                return;
            }

            OnPropertyChanged(nameof(ToggleLabel));
            OnPropertyChanged(nameof(CanToggle));
            _refreshCommand.RaiseCanExecuteChanged();
            UpdateTimer();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetField(ref _isBusy, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanToggle));
            _toggleCommand.RaiseCanExecuteChanged();
            _refreshCommand.RaiseCanExecuteChanged();
            _restoreCommand.RaiseCanExecuteChanged();
        }
    }

    public bool CanToggle => !IsBusy;

    public string ToggleLabel => IsEnabled ? "关闭加速" : "开启加速";

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        private set => SetField(ref _isSettingsOpen, value);
    }

    public string LastUpdatedText => _lastUpdated is null ? "尚未测速" : $"上次更新 {_lastUpdated:HH:mm:ss}";

    public bool EnableIpv6
    {
        get => _config.EnableIpv6;
        set
        {
            if (_config.EnableIpv6 == value)
            {
                return;
            }

            _config.EnableIpv6 = value;
            SaveConfig();
            OnPropertyChanged();
        }
    }

    public bool AutoRefreshEnabled
    {
        get => _config.AutoRefreshEnabled;
        set
        {
            if (_config.AutoRefreshEnabled == value)
            {
                return;
            }

            _config.AutoRefreshEnabled = value;
            SaveConfig();
            OnPropertyChanged();
            UpdateTimer();
        }
    }

    public int AutoRefreshMinutes
    {
        get => _config.AutoRefreshMinutes;
        set
        {
            if (_config.AutoRefreshMinutes == value || !RefreshIntervals.Contains(value))
            {
                return;
            }

            _config.AutoRefreshMinutes = value;
            SaveConfig();
            OnPropertyChanged();
            UpdateTimer();
        }
    }

    public bool MinimizeToTrayOnClose
    {
        get => _config.MinimizeToTrayOnClose;
        set
        {
            if (_config.MinimizeToTrayOnClose == value)
            {
                return;
            }

            _config.MinimizeToTrayOnClose = value;
            SaveConfig();
            OnPropertyChanged();
        }
    }

    public void Shutdown() => _autoRefreshTimer.Stop();

    private void Initialize()
    {
        IsEnabled = _hosts.IsManagedBlockPresent();
        Domains.Clear();

        if (IsEnabled)
        {
            var entries = _hosts.ReadManagedEntries();
            var byHost = entries
                .GroupBy(entry => entry.Host, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().Address, StringComparer.OrdinalIgnoreCase);

            foreach (var domain in DomainCatalog.All)
            {
                Domains.Add(byHost.TryGetValue(domain.Host, out var address)
                    ? new DomainRowViewModel(domain.Host, address.ToString(), "—", "已写入", "Ok", "当前 hosts 中的地址；刷新后显示实时延迟")
                    : new DomainRowViewModel(domain.Host, "—", "—", "未加速", "Neutral", "当前 hosts 中没有该域名"));
            }

            StatusText = "加速已开启";
            StatusBadgeText = "已开启";
            StatusDetail = $"hosts 中已有 {entries.Count} 个域名 · 点击开关可关闭";
            BusyText = EnabledHint;
            AddLog($"检测到托管 hosts 块，共 {entries.Count} 条记录");
        }
        else
        {
            ResetDomainsToIdle();
        }

        UpdateTimer();
    }

    private async Task ToggleAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (IsEnabled)
        {
            await DisableCoreAsync("已关闭加速并还原 hosts");
        }
        else
        {
            await EnableCoreAsync();
        }
    }

    private async Task EnableCoreAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        BusyText = "正在开启…";
        try
        {
            var progress = new Progress<AccelerationProgress>(OnProgress);
            var result = await _service.EnableAsync(progress, CancellationToken.None);
            ApplyResult(result, enableMode: true);
        }
        catch (Exception ex)
        {
            _logger.Error($"开启加速失败: {ex.Message}");
            ReconcileEnabledState();
            StatusText = IsEnabled ? "加速已开启（操作异常）" : "开启失败";
            StatusBadgeText = IsEnabled ? "已开启" : "未开启";
            StatusDetail = ex.Message;
            BusyText = IsEnabled ? EnabledHint : IdleHint;
        }
        finally
        {
            IsBusy = false;
            UpdateTimer();
        }
    }

    private async Task DisableCoreAsync(string logMessage)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        BusyText = "正在关闭并还原 hosts…";
        try
        {
            var ok = await _service.DisableAsync(CancellationToken.None);
            if (ok)
            {
                ReconcileEnabledState();
                _lastUpdated = null;
                OnPropertyChanged(nameof(LastUpdatedText));
                ResetDomainsToIdle();
                StatusText = "未开启";
                StatusBadgeText = "未开启";
                StatusDetail = "已还原 hosts，加速已关闭";
                BusyText = IdleHint;
                AddLog(logMessage);
            }
            else
            {
                StatusText = "关闭失败";
                StatusBadgeText = IsEnabled ? "已开启" : "未开启";
                StatusDetail = "未能还原 hosts，请确认以管理员身份运行且 hosts 未被占用";
                BusyText = IsEnabled ? EnabledHint : IdleHint;
            }
        }
        catch (Exception ex)
        {
            _logger.Error($"关闭加速失败: {ex.Message}");
            ReconcileEnabledState();
            StatusText = "关闭失败";
            StatusBadgeText = IsEnabled ? "已开启" : "未开启";
            StatusDetail = ex.Message;
            BusyText = IsEnabled ? EnabledHint : IdleHint;
        }
        finally
        {
            IsBusy = false;
            UpdateTimer();
        }
    }

    private async Task RefreshCoreAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!IsEnabled)
        {
            AddLog("请先开启加速，再执行测速刷新");
            return;
        }

        IsBusy = true;
        BusyText = "正在重新测速…";
        try
        {
            var progress = new Progress<AccelerationProgress>(OnProgress);
            var result = await _service.RefreshAsync(progress, CancellationToken.None);
            ApplyResult(result, enableMode: false);
        }
        catch (Exception ex)
        {
            _logger.Error($"刷新失败: {ex.Message}");
            ReconcileEnabledState();
            StatusText = "刷新失败";
            StatusDetail = "已保留现有 hosts 配置";
            BusyText = IsEnabled ? EnabledHint : IdleHint;
        }
        finally
        {
            IsBusy = false;
            UpdateTimer();
        }
    }

    private async Task RestoreAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var hadManagedBlock = _hosts.IsManagedBlockPresent();
        IsBusy = true;
        BusyText = "正在还原 hosts…";
        try
        {
            var ok = await _service.DisableAsync(CancellationToken.None);
            ReconcileEnabledState();

            if (ok)
            {
                _lastUpdated = null;
                OnPropertyChanged(nameof(LastUpdatedText));
                ResetDomainsToIdle();
                StatusText = "未开启";
                StatusBadgeText = "未开启";
                StatusDetail = hadManagedBlock ? "已还原 hosts，加速已关闭" : "hosts 已是原始状态，无需还原";
                BusyText = IdleHint;
                AddLog(hadManagedBlock ? "已还原 hosts" : "hosts 已是原始状态");
            }
            else
            {
                StatusText = "还原失败";
                StatusBadgeText = IsEnabled ? "已开启" : "未开启";
                StatusDetail = "未能还原 hosts，请确认以管理员身份运行且 hosts 未被占用";
                BusyText = IsEnabled ? EnabledHint : IdleHint;
            }
        }
        catch (Exception ex)
        {
            _logger.Error($"还原 hosts 失败: {ex.Message}");
            ReconcileEnabledState();
            StatusText = "还原失败";
            StatusBadgeText = IsEnabled ? "已开启" : "未开启";
            StatusDetail = ex.Message;
        }
        finally
        {
            IsBusy = false;
            UpdateTimer();
        }
    }

    private void ApplyResult(AccelerationResult result, bool enableMode)
    {
        var accelerated = result.Outcomes.Count(outcome => outcome.IsAccelerated);
        var blocked = result.Outcomes.Count - accelerated;
        var averageLatency = result.Outcomes
            .Where(outcome => outcome.IsAccelerated && outcome.LatencyMs.HasValue)
            .Select(outcome => outcome.LatencyMs!.Value)
            .DefaultIfEmpty(0)
            .Average();

        if (result.Succeeded)
        {
            UpdateDomains(result.Outcomes);
            IsEnabled = true;
            _lastUpdated = DateTime.Now;
            OnPropertyChanged(nameof(LastUpdatedText));

            StatusText = result.PartiallySucceeded ? "加速已开启（部分）" : "加速已开启";
            StatusBadgeText = "已开启";
            StatusDetail = result.PartiallySucceeded
                ? $"github.com 未加速 · {accelerated} 个域名已加速 · {blocked} 个被网络屏蔽"
                : $"{accelerated} 个域名已加速 · {blocked} 个被网络屏蔽 · 平均 {averageLatency:F0}ms";
            BusyText = EnabledHint;
            AddLog($"加速已开启：{accelerated} 个域名，平均 {averageLatency:F0}ms");
        }
        else
        {
            if (enableMode)
            {
                ResetDomainsToIdle();
            }

            ReconcileEnabledState();
            StatusBadgeText = IsEnabled ? "已开启" : "未开启";
            StatusText = IsEnabled
                ? "加速已开启（操作异常）"
                : enableMode ? "开启失败" : "刷新失败（已保留原配置）";
            StatusDetail = result.Error ?? "未知错误";
            BusyText = IsEnabled ? EnabledHint : IdleHint;
            AddLog($"操作失败：{result.Error}");
        }

        if (result.Verification is not null)
        {
            var failed = result.Verification.Where(check => !check.Success).ToList();
            if (failed.Count == 0)
            {
                AddLog("连通性验证通过（GitHub / API / codeload）");
            }
            else
            {
                foreach (var check in failed)
                {
                    AddLog($"验证未通过：{check.Url} {check.Error ?? check.StatusCode?.ToString()}");
                }
            }
        }

        UpdateTimer();
    }

    private void UpdateDomains(IReadOnlyList<DomainProbeOutcome> outcomes)
    {
        Domains.Clear();
        foreach (var outcome in outcomes)
        {
            var (stateText, stateKind) = outcome.State switch
            {
                ProbeState.Ok => ("已加速", "Ok"),
                ProbeState.SshBannerOk => ("SSH 已加速", "Ok"),
                ProbeState.TlsFailed => ("网络屏蔽", "Blocked"),
                ProbeState.TcpFailed => ("不可达", "Blocked"),
                ProbeState.SshFailed => ("SSH 失败", "Failed"),
                _ => (outcome.State.ToString(), "Neutral"),
            };

            Domains.Add(new DomainRowViewModel(
                outcome.Domain.Host,
                outcome.SelectedAddress?.ToString() ?? "—",
                outcome.LatencyMs is null ? "—" : $"{outcome.LatencyMs}ms",
                stateText,
                stateKind,
                outcome.Message));
        }
    }

    private void ResetDomainsToIdle()
    {
        Domains.Clear();
        foreach (var domain in DomainCatalog.All)
        {
            Domains.Add(new DomainRowViewModel(domain.Host, "—", "—", "未加速", "Neutral", "开启后自动选择最优 IP"));
        }
    }

    private void OnProgress(AccelerationProgress progress)
    {
        BusyText = progress.Stage switch
        {
            "获取候选 IP" => $"正在获取候选 IP {progress.Completed}/{progress.Total}…",
            "正在测速" => $"正在测速 {progress.Completed}/{progress.Total}…",
            "写入 hosts" => "正在写入 hosts…",
            "刷新 DNS" => "正在刷新 DNS 缓存…",
            "验证" => "正在验证连通性…",
            _ => progress.Stage,
        };
    }

    private void AddLog(string message)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                // Teardown/test: fall through and append inline rather than posting to a dead dispatcher.
            }
            else
            {
                dispatcher.BeginInvoke(() => AddLog(message));
                return;
            }
        }

        LogLines.Add(message);
        while (LogLines.Count > 200)
        {
            LogLines.RemoveAt(0);
        }
    }

    private void ReconcileEnabledState()
    {
        var present = _hosts.IsManagedBlockPresent();
        if (IsEnabled != present)
        {
            IsEnabled = present;
        }
    }

    private void UpdateTimer()
    {
        _autoRefreshTimer.Stop();
        if (_config.AutoRefreshEnabled && IsEnabled)
        {
            _autoRefreshTimer.Interval = TimeSpan.FromMinutes(Math.Clamp(_config.AutoRefreshMinutes, 5, 1440));
            _autoRefreshTimer.Start();
        }
    }

    private void SaveConfig()
    {
        try
        {
            ConfigStore.Save(_configPath, _config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error($"保存设置失败: {ex.Message}");
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
