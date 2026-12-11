using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using GeminiQuotaTray.Models;

namespace GeminiQuotaTray.UI;

/// <summary>
/// 鼠标悬停/点击托盘图标时弹出的现代深色详情卡片（完整支持 Windows 高 DPI 缩放）
/// </summary>
public sealed partial class QuotaPopupForm : Form
{
    private const int LogicalCardWidth = 396;
    private const int LogicalPaddingX = 18;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmRoundCorner = 2;

    private readonly Panel _headerPanel;
    private readonly Label _titleLabel;
    private readonly Label _badgeLabel;
    private readonly Button _refreshButton;
    private readonly Panel _contentPanel;
    private readonly Panel _footerPanel;
    private readonly Label _footerLabel;
    private readonly CheckBox _autoStartCheckBox;
    private readonly Panel _actionPanel;
    private readonly Button _installButton;
    private readonly Button _demoButton;

    private QuotaSnapshot _snapshot = new();
    private bool _isDemoMode;
    private bool _suppressAutoStartEvent;
    private Point? _lastAnchorPoint;
    private Rectangle? _lastAvoidRect;

    public event EventHandler? RefreshRequested;
    public event EventHandler? ToggleDemoRequested;
    public event EventHandler? InstallOrLoginRequested;
    public event EventHandler<bool>? AutoStartToggled;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr hwndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr HwndTopMost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int wsExToolWindow = 0x00000080;
            const int wsExTopMost = 0x00000008;
            const int csDropShadow = 0x00020000;

            CreateParams cp = base.CreateParams;
            cp.ExStyle |= wsExToolWindow | wsExTopMost;
            cp.ClassStyle |= csDropShadow;
            return cp;
        }
    }

    private float DpiScale => DeviceDpi / 96f;
    private int S(int logicalPx) => (int)Math.Round(logicalPx * DpiScale);

    public QuotaPopupForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(24, 26, 32);
        ForeColor = Color.FromArgb(241, 245, 249);
        Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);

        int cardW = S(LogicalCardWidth);
        int padX = S(LogicalPaddingX);
        Size = new Size(cardW, S(260));

        // 顶部标题栏
        _headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = S(52),
            BackColor = Color.Transparent
        };

        _titleLabel = new Label
        {
            Text = "Gemini 限额监控",
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(248, 250, 252),
            AutoSize = true
        };

        _badgeLabel = new Label
        {
            Text = "加载中",
            Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(148, 163, 184),
            BackColor = Color.FromArgb(38, 42, 52),
            AutoSize = true,
            Padding = new Padding(S(6), S(2), S(6), S(2))
        };

        _refreshButton = new Button
        {
            Text = "刷新",
            Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
            ForeColor = Color.FromArgb(203, 213, 225),
            BackColor = Color.FromArgb(38, 42, 52),
            FlatStyle = FlatStyle.Flat,
            Size = new Size(S(62), S(28)),
            Cursor = Cursors.Hand,
            TabStop = false
        };
        _refreshButton.FlatAppearance.BorderColor = Color.FromArgb(64, 70, 86);
        _refreshButton.FlatAppearance.BorderSize = 1;
        _refreshButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(54, 60, 74);
        _refreshButton.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);

        _headerPanel.Controls.Add(_titleLabel);
        _headerPanel.Controls.Add(_badgeLabel);
        _headerPanel.Controls.Add(_refreshButton);

        // 中间动态内容区
        _contentPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent
        };

        // 底部操作按钮区
        _actionPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = S(48),
            BackColor = Color.Transparent,
            Visible = false
        };

        int btnGap = S(10);
        int btnWidth = (cardW - padX * 2 - btnGap) / 2;
        int btnHeight = S(32);

        _installButton = new Button
        {
            Text = "安装 agy CLI",
            Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
            ForeColor = Color.FromArgb(248, 250, 252),
            BackColor = Color.FromArgb(37, 99, 235),
            FlatStyle = FlatStyle.Flat,
            Size = new Size(btnWidth, btnHeight),
            Location = new Point(padX, S(8)),
            Cursor = Cursors.Hand,
            TabStop = false
        };
        _installButton.FlatAppearance.BorderSize = 0;
        _installButton.Click += (_, _) => InstallOrLoginRequested?.Invoke(this, EventArgs.Empty);

        _demoButton = new Button
        {
            Text = "开启演示预览",
            Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
            ForeColor = Color.FromArgb(226, 232, 240),
            BackColor = Color.FromArgb(51, 57, 72),
            FlatStyle = FlatStyle.Flat,
            Size = new Size(btnWidth, btnHeight),
            Location = new Point(padX + btnWidth + btnGap, S(8)),
            Cursor = Cursors.Hand,
            TabStop = false
        };
        _demoButton.FlatAppearance.BorderSize = 0;
        _demoButton.Click += (_, _) => ToggleDemoRequested?.Invoke(this, EventArgs.Empty);

        _actionPanel.Controls.Add(_installButton);
        _actionPanel.Controls.Add(_demoButton);

        // 底部状态栏（左侧状态文本 + 右侧开机自启开关）
        _footerPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = S(36),
            BackColor = Color.FromArgb(19, 21, 27),
            Padding = new Padding(padX, 0, padX, 0)
        };

        _autoStartCheckBox = new CheckBox
        {
            Text = "开机自启",
            Checked = true,
            AutoSize = true,
            Dock = DockStyle.Right,
            Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Regular),
            ForeColor = Color.FromArgb(203, 213, 225),
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand,
            TabStop = false,
            Padding = new Padding(S(8), 0, 0, 0)
        };
        _autoStartCheckBox.CheckedChanged += (_, _) =>
        {
            if (!_suppressAutoStartEvent)
            {
                AutoStartToggled?.Invoke(this, _autoStartCheckBox.Checked);
            }
        };

        _footerLabel = new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Regular),
            ForeColor = Color.FromArgb(148, 163, 184),
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };

        _footerPanel.Controls.Add(_footerLabel);
        _footerPanel.Controls.Add(_autoStartCheckBox);

        Controls.Add(_contentPanel);
        Controls.Add(_actionPanel);
        Controls.Add(_footerPanel);
        Controls.Add(_headerPanel);

        LayoutHeaderControls();
        HandleCreated += (_, _) => TryApplyRoundedCorners();
    }

    /// <summary>
    /// 刷新卡片展示内容并自适应高度
    /// </summary>
    /// <summary>
    /// 同步开机自启复选框状态
    /// </summary>
    public void SetAutoStartChecked(bool enabled)
    {
        _suppressAutoStartEvent = true;
        try
        {
            _autoStartCheckBox.Checked = enabled;
        }
        finally
        {
            _suppressAutoStartEvent = false;
        }
    }

    public void UpdateSnapshot(QuotaSnapshot snapshot, bool isDemoMode, bool isRefreshing = false)
    {
        _snapshot = snapshot;
        _isDemoMode = isDemoMode;

        _refreshButton.Enabled = !isRefreshing;
        _refreshButton.Text = isRefreshing ? "刷新中" : "刷新";

        UpdateBadge(snapshot.Status);
        LayoutHeaderControls();
        RebuildContent();

        _actionPanel.Visible = snapshot.Status is QuotaFetchStatus.CliNotFound or QuotaFetchStatus.AuthRequired or QuotaFetchStatus.DemoMode;
        _installButton.Text = snapshot.Status == QuotaFetchStatus.AuthRequired ? "一键登录 agy" : "一键安装并登录 agy";
        _demoButton.Text = _isDemoMode ? "切回真实数据" : "开启演示预览";

        string timeText = snapshot.UpdatedAt.ToLocalTime().ToString("HH:mm:ss");
        _footerLabel.Text = snapshot.Status switch
        {
            QuotaFetchStatus.Ok => $"更新于 {timeText}",
            QuotaFetchStatus.DemoMode => $"演示模式 · {timeText} · 登录后点右侧切回真实数据",
            _ => $"更新于 {timeText} · 右键托盘可更多设置"
        };

        AdjustWindowHeight();
        Invalidate();
    }

    /// <summary>
    /// 根据锚点位置将卡片定位在任务栏上方且不超出屏幕工作区
    /// </summary>
    public void PositionNearPoint(Point anchor, Rectangle? avoidRect = null)
    {
        _lastAnchorPoint = anchor;
        _lastAvoidRect = avoidRect;
        Screen screen = Screen.FromPoint(anchor);
        Rectangle wa = screen.WorkingArea;
        int gap = S(8);

        bool topSide = anchor.Y < wa.Top + wa.Height / 2;
        int defaultY = topSide ? wa.Top + S(10) : wa.Bottom - Height - S(10);

        if (avoidRect is Rectangle a && a.Width > 0 && a.Height > 0)
        {
            // 图标位于折叠框中：卡片必须避开折叠框，保证图标可以被拖动
            var candidates = new List<Point>();

            // 1. 折叠框上方（任务栏在顶部时为下方）
            int cx = Math.Clamp(a.Left + a.Width / 2 - Width / 2, wa.Left + gap, wa.Right - Width - gap);
            candidates.Add(topSide ? new Point(cx, a.Bottom + gap) : new Point(cx, a.Top - Height - gap));

            // 2. 折叠框左侧 / 3. 折叠框右侧
            int sideY = Math.Clamp(topSide ? a.Top : a.Bottom - Height, wa.Top + gap, wa.Bottom - Height - gap);
            candidates.Add(new Point(a.Left - Width - gap, sideY));
            candidates.Add(new Point(a.Right + gap, sideY));

            foreach (Point p in candidates)
            {
                var r = new Rectangle(p, Size);
                if (r.Left >= wa.Left && r.Right <= wa.Right && r.Top >= wa.Top && r.Bottom <= wa.Bottom
                    && !r.IntersectsWith(a))
                {
                    Location = p;
                    return;
                }
            }

            // 都放不下时：放在折叠框左右两侧中空间更大的一侧（允许部分超出工作区边缘）
            int leftSpace = a.Left - wa.Left;
            int rightSpace = wa.Right - a.Right;
            int fx = leftSpace >= rightSpace ? a.Left - Width - gap : a.Right + gap;
            Location = new Point(fx, sideY);
            return;
        }

        int x = Math.Clamp(anchor.X - Width / 2, wa.Left + gap, wa.Right - Width - gap);
        Location = new Point(x, defaultY);
    }

    /// <summary>
    /// 显示卡片并强制置于最顶层（不抢占焦点），避免被其他窗口压在后面
    /// </summary>
    public void ShowOnTop()
    {
        if (!Visible)
        {
            Show();
        }

        SetWindowPos(Handle, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var borderPen = new Pen(Color.FromArgb(62, 68, 84), 1f);
        e.Graphics.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
    }

    private void LayoutHeaderControls()
    {
        int padX = S(LogicalPaddingX);
        int headerH = _headerPanel.Height;

        _titleLabel.Location = new Point(padX, (headerH - _titleLabel.Height) / 2);
        _badgeLabel.Location = new Point(_titleLabel.Right + S(10), (headerH - _badgeLabel.Height) / 2);
        _refreshButton.Location = new Point(Width - padX - _refreshButton.Width, (headerH - _refreshButton.Height) / 2);
    }

    private void TryApplyRoundedCorners()
    {
        try
        {
            int pref = DwmRoundCorner;
            _ = DwmSetWindowAttribute(Handle, DwmWindowCornerPreference, ref pref, sizeof(int));
        }
        catch
        {
            // 非 Windows 11 系统忽略圆角 API
        }
    }

    private void UpdateBadge(QuotaFetchStatus status)
    {
        switch (status)
        {
            case QuotaFetchStatus.Ok:
                _badgeLabel.Text = "实时";
                _badgeLabel.ForeColor = Color.FromArgb(52, 211, 153);
                _badgeLabel.BackColor = Color.FromArgb(20, 62, 52);
                break;
            case QuotaFetchStatus.DemoMode:
                _badgeLabel.Text = "演示预览";
                _badgeLabel.ForeColor = Color.FromArgb(96, 165, 250);
                _badgeLabel.BackColor = Color.FromArgb(25, 48, 82);
                break;
            case QuotaFetchStatus.Loading:
                _badgeLabel.Text = "同步中";
                _badgeLabel.ForeColor = Color.FromArgb(148, 163, 184);
                _badgeLabel.BackColor = Color.FromArgb(38, 42, 52);
                break;
            case QuotaFetchStatus.CliNotFound:
                _badgeLabel.Text = "未安装 agy";
                _badgeLabel.ForeColor = Color.FromArgb(251, 191, 36);
                _badgeLabel.BackColor = Color.FromArgb(70, 52, 22);
                break;
            case QuotaFetchStatus.AuthRequired:
                _badgeLabel.Text = "需登录";
                _badgeLabel.ForeColor = Color.FromArgb(251, 191, 36);
                _badgeLabel.BackColor = Color.FromArgb(70, 52, 22);
                break;
            default:
                _badgeLabel.Text = "异常";
                _badgeLabel.ForeColor = Color.FromArgb(248, 113, 113);
                _badgeLabel.BackColor = Color.FromArgb(74, 28, 34);
                break;
        }
    }

    private void RebuildContent()
    {
        _contentPanel.SuspendLayout();
        try
        {
            foreach (Control ctrl in _contentPanel.Controls)
            {
                ctrl.Dispose();
            }
            _contentPanel.Controls.Clear();

            int padX = S(LogicalPaddingX);
            int innerWidth = Width - padX * 2;
            int y = S(4);

            if (_snapshot.Groups.Count == 0)
            {
                var infoLabel = new Label
                {
                    Text = _snapshot.StatusMessage,
                    Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular),
                    ForeColor = Color.FromArgb(203, 213, 225),
                    Location = new Point(padX, y + S(4)),
                    MaximumSize = new Size(innerWidth, 0),
                    AutoSize = true
                };
                _contentPanel.Controls.Add(infoLabel);
                y = infoLabel.Bottom + S(12);

                if (_snapshot.Status == QuotaFetchStatus.CliNotFound)
                {
                    var tipLabel = new Label
                    {
                        Text = "快速开始：\n1. 点击下方“一键安装并登录 agy”自动打开终端完成安装与登录\n2. 登录成功后关闭终端，托盘将自动刷新并显示实时限额",
                        Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
                        ForeColor = Color.FromArgb(148, 163, 184),
                        Location = new Point(padX, y),
                        MaximumSize = new Size(innerWidth, 0),
                        AutoSize = true
                    };
                    _contentPanel.Controls.Add(tipLabel);
                }

                return;
            }

            // 优先展示 Gemini 主组，再展示其他模型组
            var orderedGroups = _snapshot.Groups
                .OrderByDescending(g => g.IsGeminiGroup)
                .ToList();

            for (int i = 0; i < orderedGroups.Count; i++)
            {
                QuotaGroup group = orderedGroups[i];
                bool isPrimary = i == 0;

                if (i > 0)
                {
                    var divider = new Panel
                    {
                        BackColor = Color.FromArgb(46, 51, 64),
                        Location = new Point(padX, y + S(2)),
                        Size = new Size(innerWidth, 1)
                    };
                    _contentPanel.Controls.Add(divider);
                    y += S(12);
                }

                var groupTitle = new Label
                {
                    Text = group.DisplayName,
                    Font = new Font("Microsoft YaHei UI", isPrimary ? 9.5f : 8.8f, FontStyle.Bold),
                    ForeColor = isPrimary ? Color.FromArgb(226, 232, 240) : Color.FromArgb(148, 163, 184),
                    AutoSize = true,
                    Location = new Point(padX, y)
                };
                _contentPanel.Controls.Add(groupTitle);
                y = groupTitle.Bottom + S(8);

                var orderedBuckets = group.Buckets
                    .OrderBy(b => b.WindowKind switch
                    {
                        QuotaWindowKind.FiveHour => 0,
                        QuotaWindowKind.Weekly => 1,
                        _ => 2
                    })
                    .ToList();

                foreach (QuotaBucket bucket in orderedBuckets)
                {
                    var row = new QuotaBarRow(bucket, innerWidth, DpiScale)
                    {
                        Location = new Point(padX, y)
                    };
                    _contentPanel.Controls.Add(row);
                    y = row.Bottom + S(10);
                }
            }
        }
        finally
        {
            _contentPanel.ResumeLayout();
        }
    }

    private void AdjustWindowHeight()
    {
        int contentHeight = S(20);
        foreach (Control ctrl in _contentPanel.Controls)
        {
            contentHeight = Math.Max(contentHeight, ctrl.Bottom + S(8));
        }

        int totalHeight = _headerPanel.Height
                          + contentHeight
                          + (_actionPanel.Visible ? _actionPanel.Height : 0)
                          + _footerPanel.Height;

        int minH = S(180);
        int maxH = S(680);
        int newHeight = Math.Clamp(totalHeight, minH, maxH);
        if (Height != newHeight)
        {
            Height = newHeight;
        }

        if (_lastAnchorPoint.HasValue)
        {
            PositionNearPoint(_lastAnchorPoint.Value, _lastAvoidRect);
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // 忽略浏览器启动异常
        }
    }

    /// <summary>
    /// 单个限额条目行：标题、百分比、圆角进度条与重置倒计时（支持高 DPI 缩放）
    /// </summary>
    private sealed class QuotaBarRow : Panel
    {
        private readonly QuotaBucket _bucket;
        private readonly float _scale;

        public QuotaBarRow(QuotaBucket bucket, int width, float dpiScale)
        {
            _bucket = bucket;
            _scale = dpiScale;
            Width = width;
            Height = (int)Math.Round(60 * dpiScale);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
        }

        private float F(float logicalPx) => logicalPx * _scale;

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color accent = TrayIconRenderer.GetQuotaColor(_bucket.RemainingFraction);
            string pctText = $"{_bucket.RemainingPercent:0.#}%";
            string resetText = FormatResetText(_bucket);

            using var titleFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
            using var pctFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            using var subFont = new Font("Microsoft YaHei UI", 8f, FontStyle.Regular);

            using var titleBrush = new SolidBrush(Color.FromArgb(226, 232, 240));
            using var pctBrush = new SolidBrush(accent);
            using var subBrush = new SolidBrush(Color.FromArgb(148, 163, 184));

            // 第一行：左侧标签 + 右侧百分比
            g.DrawString(_bucket.Label, titleFont, titleBrush, 0f, 0f);
            SizeF pctSize = g.MeasureString(pctText, pctFont);
            g.DrawString(pctText, pctFont, pctBrush, Width - pctSize.Width, 0f);

            // 第二行：圆角进度条（根据字体实际高度下移，避免与文字重叠）
            float barY = F(25f);
            float barH = F(8f);
            float radius = F(4f);
            using (GraphicsPath trackPath = CreateRoundedRect(0f, barY, Width, barH, radius))
            using (var trackBrush = new SolidBrush(Color.FromArgb(46, 52, 66)))
            {
                g.FillPath(trackBrush, trackPath);
            }

            float fillWidth = (float)(Width * Math.Clamp(_bucket.RemainingFraction, 0.0, 1.0));
            if (fillWidth > 1f)
            {
                using GraphicsPath fillPath = CreateRoundedRect(0f, barY, Math.Max(barH, fillWidth), barH, radius);
                using var fillBrush = new SolidBrush(accent);
                g.FillPath(fillBrush, fillPath);
            }

            // 第三行：重置倒计时说明
            g.DrawString(resetText, subFont, subBrush, 0f, F(38f));
        }

        private static string FormatResetText(QuotaBucket bucket)
        {
            if (bucket.IsUntouched)
            {
                return "当前满额（尚未开始计费窗口）";
            }

            if (!bucket.ResetTime.HasValue)
            {
                return "重置时间：等待 CLI 返回";
            }

            DateTimeOffset localReset = bucket.ResetTime.Value.ToLocalTime();
            TimeSpan remaining = localReset - DateTimeOffset.Now;
            if (remaining <= TimeSpan.Zero)
            {
                return "即将重置";
            }

            string countdown = remaining.TotalDays >= 1
                ? $"{(int)remaining.TotalDays}天{remaining.Hours}小时"
                : remaining.TotalHours >= 1
                    ? $"{(int)remaining.TotalHours}小时{remaining.Minutes}分"
                    : $"{Math.Max(1, remaining.Minutes)}分钟";

            string exactTime = remaining.TotalDays >= 1
                ? localReset.ToString("MM-dd HH:mm")
                : localReset.ToString("HH:mm");

            return $"{countdown}后重置 ({exactTime})";
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
        {
            float d = Math.Min(r * 2f, Math.Min(w, h));
            var path = new GraphicsPath();
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}