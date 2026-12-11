namespace GeminiQuotaTray.Models;

/// <summary>
/// 限额时间窗口类型
/// </summary>
public enum QuotaWindowKind
{
    Unknown,
    FiveHour,
    Weekly,
    Other
}

/// <summary>
/// 单个限额桶（如 5 小时窗口或周窗口）
/// </summary>
public sealed class QuotaBucket
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public QuotaWindowKind WindowKind { get; init; } = QuotaWindowKind.Unknown;

    /// <summary>
    /// 剩余比例，范围 0.0 ~ 1.0
    /// </summary>
    public double RemainingFraction { get; init; }

    /// <summary>
    /// 剩余百分比（0 ~ 100）
    /// </summary>
    public double RemainingPercent => Math.Clamp(RemainingFraction * 100.0, 0.0, 100.0);

    /// <summary>
    /// 重置时间（UTC 或本地偏移时间）
    /// </summary>
    public DateTimeOffset? ResetTime { get; init; }

    /// <summary>
    /// 是否尚未消耗（接近 100% 满额）
    /// </summary>
    public bool IsUntouched => RemainingFraction >= 0.9995;
}

/// <summary>
/// 模型分组限额（如 Gemini 组、第三方伙伴模型组等）
/// </summary>
public sealed class QuotaGroup
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public bool IsGeminiGroup { get; init; }
    public List<QuotaBucket> Buckets { get; init; } = new();

    public QuotaBucket? FiveHourBucket =>
        Buckets.FirstOrDefault(b => b.WindowKind == QuotaWindowKind.FiveHour);

    public QuotaBucket? WeeklyBucket =>
        Buckets.FirstOrDefault(b => b.WindowKind == QuotaWindowKind.Weekly);
}

/// <summary>
/// 数据采集状态
/// </summary>
public enum QuotaFetchStatus
{
    Loading,
    Ok,
    DemoMode,
    CliNotFound,
    AuthRequired,
    Error
}

/// <summary>
/// 一次完整的限额快照
/// </summary>
public sealed class QuotaSnapshot
{
    public QuotaFetchStatus Status { get; init; } = QuotaFetchStatus.Loading;
    public string StatusMessage { get; init; } = "正在获取限额数据...";
    public string SourceCommand { get; init; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
    public List<QuotaGroup> Groups { get; init; } = new();

    /// <summary>
    /// 获取用于主图标展示的 Gemini 主分组（若无显式 Gemini 分组则取第一个有效分组）
    /// </summary>
    public QuotaGroup? PrimaryGeminiGroup =>
        Groups.FirstOrDefault(g => g.IsGeminiGroup) ?? Groups.FirstOrDefault();

    public double? FiveHourRemainingFraction => PrimaryGeminiGroup?.FiveHourBucket?.RemainingFraction;
    public double? WeeklyRemainingFraction => PrimaryGeminiGroup?.WeeklyBucket?.RemainingFraction;
}

/// <summary>
/// 用户配置项
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// 刷新间隔（分钟），默认 3 分钟
    /// </summary>
    public int RefreshIntervalMinutes { get; set; } = 3;

    /// <summary>
    /// 手动指定的 agy 可执行文件路径（留空则自动查找）
    /// </summary>
    public string CustomAgyPath { get; set; } = string.Empty;

    /// <summary>
    /// 是否强制使用演示预览模式
    /// </summary>
    public bool UseDemoMode { get; set; } = false;

    /// <summary>
    /// 是否开启开机自动启动（默认开启）
    /// </summary>
    public bool AutoStartEnabled { get; set; } = true;
}
