using GeminiQuotaTray.Models;
using GeminiQuotaTray.Services;
using GeminiQuotaTray.UI;

namespace GeminiQuotaTray;

/// <summary>
/// 系统托盘应用主控：管理托盘图标、悬停详情卡片、右键菜单与定时刷新
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly AgyQuotaProvider _provider = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly QuotaPopupForm _popupForm;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private readonly System.Windows.Forms.Timer _hoverWatchTimer;

    private readonly ToolStripMenuItem _demoModeItem;
    private readonly ToolStripMenuItem _autoStartItem;
    private readonly Dictionary<int, ToolStripMenuItem> _intervalItems = new();

    private QuotaSnapshot _latestSnapshot = new();
    private Icon? _currentIcon;
    private CancellationTokenSource? _fetchCts;
    private bool _isRefreshing;

    private Point _lastTrayMousePoint;
    private Rectangle? _overflowRect;
    private DateTime _lastHoverActivityUtc = DateTime.MinValue;
    private bool _pinnedByClick;
    private bool _hasShownInitialSetupHint;
    private bool _isRunningSetup;

    public TrayApplicationContext()
    {
        _settings = SettingsService.Load();

        _popupForm = new QuotaPopupForm();
        _popupForm.RefreshRequested += async (_, _) => await RefreshQuotaAsync();
        _popupForm.ToggleDemoRequested += async (_, _) => await ToggleDemoModeAsync();
        _popupForm.AutoStartToggled += (_, enabled) => SetAutoStartEnabled(enabled);
        _popupForm.InstallOrLoginRequested += async (_, _) => await InstallOrLoginAgyAsync();

        // 构建右键菜单
        var contextMenu = new ContextMenuStrip();

        var refreshNowItem = new ToolStripMenuItem("立即刷新");
        refreshNowItem.Click += async (_, _) => await RefreshQuotaAsync();

        var showCardItem = new ToolStripMenuItem("显示限额详情");
        showCardItem.Click += (_, _) => ShowPopupAtCursor(pinned: true);

        var intervalMenu = new ToolStripMenuItem("刷新间隔");
        foreach (int minutes in new[] { 1, 3, 5, 10 })
        {
            var item = new ToolStripMenuItem($"每 {minutes} 分钟")
            {
                Checked = _settings.RefreshIntervalMinutes == minutes
            };
            int captured = minutes;
            item.Click += (_, _) => SetRefreshInterval(captured);
            _intervalItems[minutes] = item;
            intervalMenu.DropDownItems.Add(item);
        }

        _demoModeItem = new ToolStripMenuItem("演示预览模式")
        {
            Checked = _settings.UseDemoMode
        };
        _demoModeItem.Click += async (_, _) => await ToggleDemoModeAsync();

        // 按配置同步开机自启状态（默认开启，并自动修正当前 exe 路径）
        bool autoStartActive = _settings.AutoStartEnabled
            ? SettingsService.SetAutoStart(true)
            : SettingsService.IsAutoStartEnabled();

        _autoStartItem = new ToolStripMenuItem("开机自动启动")
        {
            Checked = autoStartActive
        };
        _autoStartItem.Click += (_, _) => SetAutoStartEnabled(!_autoStartItem.Checked);
        _popupForm.SetAutoStartChecked(autoStartActive);

        var installAgyItem = new ToolStripMenuItem("一键安装 / 登录 agy CLI");
        installAgyItem.Click += async (_, _) => await InstallOrLoginAgyAsync();

        var selectAgyPathItem = new ToolStripMenuItem("指定 agy.exe 路径...");
        selectAgyPathItem.Click += async (_, _) => await SelectCustomAgyPathAsync();

        var exitItem = new ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => ExitThread();

        contextMenu.Items.Add(refreshNowItem);
        contextMenu.Items.Add(showCardItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(intervalMenu);
        contextMenu.Items.Add(_demoModeItem);
        contextMenu.Items.Add(_autoStartItem);
        contextMenu.Items.Add(installAgyItem);
        contextMenu.Items.Add(selectAgyPathItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(exitItem);

        // 初始化托盘图标
        _currentIcon = TrayIconRenderer.RenderIcon(_latestSnapshot);
        _notifyIcon = new NotifyIcon
        {
            Icon = _currentIcon,
            Text = "Gemini 限额监控：正在获取...",
            Visible = true,
            ContextMenuStrip = contextMenu
        };
        _notifyIcon.MouseMove += OnTrayMouseMove;
        _notifyIcon.MouseClick += OnTrayMouseClick;

        // 定时刷新器
        _refreshTimer = new System.Windows.Forms.Timer
        {
            Interval = Math.Max(1, _settings.RefreshIntervalMinutes) * 60_000
        };
        _refreshTimer.Tick += async (_, _) => await RefreshQuotaAsync();
        _refreshTimer.Start();

        // 仅在悬停/展示期间运行的轻量监听定时器（空闲时停止，零 CPU 占用）
        _hoverWatchTimer = new System.Windows.Forms.Timer
        {
            Interval = 180
        };
        _hoverWatchTimer.Tick += OnHoverWatchTick;

        // 启动后立即拉取一次限额
        _ = RefreshQuotaAsync();
    }

    private void OnTrayMouseMove(object? sender, MouseEventArgs e)
    {
        _lastTrayMousePoint = Cursor.Position;
        _lastHoverActivityUtc = DateTime.UtcNow;

        if (!_popupForm.Visible)
        {
            _popupForm.UpdateSnapshot(_latestSnapshot, _settings.UseDemoMode, _isRefreshing);
            PositionAndShowPopup(_lastTrayMousePoint, detectOverflow: true);
        }

        if (!_hoverWatchTimer.Enabled)
        {
            _hoverWatchTimer.Start();
        }
    }

    /// <summary>
    /// 定位并显示卡片：若图标在“^”折叠框中，则避开折叠框，保证图标仍可拖动
    /// </summary>
    private void PositionAndShowPopup(Point anchor, bool detectOverflow)
    {
        IntPtr selfHandle = _popupForm.IsHandleCreated ? _popupForm.Handle : IntPtr.Zero;
        _overflowRect = detectOverflow ? TrayOverflowHelper.GetOverflowRectAt(anchor, selfHandle) : null;
        _popupForm.PositionNearPoint(anchor, _overflowRect);
        _popupForm.ShowOnTop();
    }

    private void OnTrayMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        if (_popupForm.Visible && _pinnedByClick)
        {
            HidePopup();
        }
        else
        {
            ShowPopupAtCursor(pinned: true);
        }
    }

    private void ShowPopupAtCursor(bool pinned)
    {
        _pinnedByClick = pinned;
        _lastTrayMousePoint = Cursor.Position;
        _lastHoverActivityUtc = DateTime.UtcNow;
        _popupForm.UpdateSnapshot(_latestSnapshot, _settings.UseDemoMode, _isRefreshing);
        PositionAndShowPopup(_lastTrayMousePoint, detectOverflow: true);
        if (!_hoverWatchTimer.Enabled)
        {
            _hoverWatchTimer.Start();
        }
    }

    private void OnHoverWatchTick(object? sender, EventArgs e)
    {
        if (!_popupForm.Visible)
        {
            _hoverWatchTimer.Stop();
            _pinnedByClick = false;
            return;
        }

        Point cursor = Cursor.Position;
        Rectangle expandedCard = Rectangle.Inflate(_popupForm.Bounds, 14, 14);
        bool inCard = expandedCard.Contains(cursor);

        // 判断鼠标是否仍在托盘图标附近（约 36px 半径）
        int dx = cursor.X - _lastTrayMousePoint.X;
        int dy = cursor.Y - _lastTrayMousePoint.Y;
        bool nearTrayIcon = (dx * dx + dy * dy) <= 36 * 36;

        if (inCard || nearTrayIcon)
        {
            _lastHoverActivityUtc = DateTime.UtcNow;
            return;
        }

        // 点击固定展示时，允许鼠标离开稍长时间，若点击了其他窗口则关闭
        // 图标在折叠框中时卡片位于折叠框旁边，给鼠标移动到卡片留出更多时间
        double leaveThresholdMs = _pinnedByClick ? 600.0 : (_overflowRect.HasValue ? 500.0 : 350.0);
        if ((DateTime.UtcNow - _lastHoverActivityUtc).TotalMilliseconds >= leaveThresholdMs)
        {
            HidePopup();
        }
    }

    private void HidePopup()
    {
        _pinnedByClick = false;
        _hoverWatchTimer.Stop();
        if (_popupForm.Visible)
        {
            _popupForm.Hide();
        }
    }

    private async Task RefreshQuotaAsync()
    {
        if (_isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        _fetchCts?.Cancel();
        _fetchCts?.Dispose();
        _fetchCts = new CancellationTokenSource();

        if (_popupForm.Visible)
        {
            _popupForm.UpdateSnapshot(_latestSnapshot, _settings.UseDemoMode, isRefreshing: true);
        }

        try
        {
            QuotaSnapshot snapshot = await _provider.FetchAsync(_settings, _fetchCts.Token);
            _latestSnapshot = snapshot;
            ApplySnapshotToTray(snapshot);
            MaybeShowInitialSetupPopup(snapshot);
        }
        catch (OperationCanceledException)
        {
            // 忽略取消
        }
        catch (Exception ex)
        {
            _latestSnapshot = new QuotaSnapshot
            {
                Status = QuotaFetchStatus.Error,
                StatusMessage = $"刷新异常：{ex.Message}",
                UpdatedAt = DateTimeOffset.Now
            };
            ApplySnapshotToTray(_latestSnapshot);
        }
        finally
        {
            _isRefreshing = false;
            if (_popupForm.Visible)
            {
                _popupForm.UpdateSnapshot(_latestSnapshot, _settings.UseDemoMode, isRefreshing: false);
            }
        }
    }

    private void ApplySnapshotToTray(QuotaSnapshot snapshot)
    {
        Icon newIcon = TrayIconRenderer.RenderIcon(snapshot);
        Icon? oldIcon = _currentIcon;
        _currentIcon = newIcon;
        _notifyIcon.Icon = newIcon;
        oldIcon?.Dispose();

        _notifyIcon.Text = BuildShortTooltip(snapshot);

        if (_popupForm.Visible)
        {
            _popupForm.UpdateSnapshot(snapshot, _settings.UseDemoMode, _isRefreshing);
        }
    }

    private static string BuildShortTooltip(QuotaSnapshot snapshot)
    {
        string text;
        if (snapshot.Status is QuotaFetchStatus.Ok or QuotaFetchStatus.DemoMode)
        {
            string fh = snapshot.FiveHourRemainingFraction.HasValue
                ? $"{snapshot.FiveHourRemainingFraction.Value * 100.0:0}%"
                : "--";
            string wk = snapshot.WeeklyRemainingFraction.HasValue
                ? $"{snapshot.WeeklyRemainingFraction.Value * 100.0:0}%"
                : "--";
            string prefix = snapshot.Status == QuotaFetchStatus.DemoMode ? "[演示] " : string.Empty;
            text = $"{prefix}Gemini 5小时:{fh} 周:{wk}";
        }
        else if (snapshot.Status == QuotaFetchStatus.CliNotFound)
        {
            text = "Gemini 限额：未检测到 agy CLI";
        }
        else if (snapshot.Status == QuotaFetchStatus.AuthRequired)
        {
            text = "Gemini 限额：请先运行 agy 登录";
        }
        else
        {
            text = "Gemini 限额：获取失败，悬停查看";
        }

        // NotifyIcon.Text 限制长度（保险起见控制在 63 字符以内）
        return text.Length > 63 ? text[..63] : text;
    }

    private void SetRefreshInterval(int minutes)
    {
        _settings.RefreshIntervalMinutes = minutes;
        SettingsService.Save(_settings);

        _refreshTimer.Interval = minutes * 60_000;
        foreach (KeyValuePair<int, ToolStripMenuItem> pair in _intervalItems)
        {
            pair.Value.Checked = pair.Key == minutes;
        }
    }

    private async Task ToggleDemoModeAsync()
    {
        _settings.UseDemoMode = !_settings.UseDemoMode;
        _demoModeItem.Checked = _settings.UseDemoMode;
        SettingsService.Save(_settings);
        await RefreshQuotaAsync();
    }

    private void SetAutoStartEnabled(bool enabled)
    {
        if (SettingsService.SetAutoStart(enabled))
        {
            _settings.AutoStartEnabled = enabled;
            SettingsService.Save(_settings);
            _autoStartItem.Checked = enabled;
            _popupForm.SetAutoStartChecked(enabled);
        }
        else
        {
            bool actual = SettingsService.IsAutoStartEnabled();
            _autoStartItem.Checked = actual;
            _popupForm.SetAutoStartChecked(actual);
        }
    }

    private void MaybeShowInitialSetupPopup(QuotaSnapshot snapshot)
    {
        if (_hasShownInitialSetupHint)
        {
            return;
        }

        _hasShownInitialSetupHint = true;
        if (snapshot.Status is QuotaFetchStatus.CliNotFound or QuotaFetchStatus.AuthRequired)
        {
            // 新电脑首次双击启动时自动在右下角弹出卡片，方便一键安装/登录 agy
            Rectangle wa = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
            var bottomRightAnchor = new Point(wa.Right - 40, wa.Bottom);
            _pinnedByClick = true;
            _lastTrayMousePoint = bottomRightAnchor;
            _lastHoverActivityUtc = DateTime.UtcNow;
            _popupForm.UpdateSnapshot(snapshot, _settings.UseDemoMode, _isRefreshing);
            PositionAndShowPopup(bottomRightAnchor, detectOverflow: false);
            if (!_hoverWatchTimer.Enabled)
            {
                _hoverWatchTimer.Start();
            }
        }
    }

    private async Task InstallOrLoginAgyAsync()
    {
        if (_isRunningSetup)
        {
            return;
        }

        _isRunningSetup = true;
        try
        {
            string? existing = _provider.ResolveAgyPath(_settings.CustomAgyPath);
            HidePopup();
            bool ok = await AgySetupService.RunInstallAndLoginAsync(existing);
            if (ok)
            {
                _settings.UseDemoMode = false;
                _demoModeItem.Checked = false;
                SettingsService.Save(_settings);
                await RefreshQuotaAsync();
            }
        }
        finally
        {
            _isRunningSetup = false;
        }
    }

    private async Task SelectCustomAgyPathAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择 Antigravity CLI (agy.exe)",
            Filter = "agy 可执行文件|agy.exe;agy.cmd;agy.bat|所有文件|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == DialogResult.OK)
        {
            _settings.CustomAgyPath = dialog.FileName;
            _settings.UseDemoMode = false;
            _demoModeItem.Checked = false;
            SettingsService.Save(_settings);
            await RefreshQuotaAsync();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fetchCts?.Cancel();
            _fetchCts?.Dispose();
            _refreshTimer.Stop();
            _refreshTimer.Dispose();
            _hoverWatchTimer.Stop();
            _hoverWatchTimer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _currentIcon?.Dispose();
            _popupForm.Dispose();
        }

        base.Dispose(disposing);
    }
}
