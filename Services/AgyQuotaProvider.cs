using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GeminiQuotaTray.Models;

namespace GeminiQuotaTray.Services;

/// <summary>
/// 通过官方 Antigravity CLI (agy) 获取并解析 Gemini 5 小时与周限额数据
/// </summary>
public sealed class AgyQuotaProvider
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// 查找本机 agy 可执行文件路径
    /// </summary>
    public string? ResolveAgyPath(string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            return customPath;
        }

        // 1. 优先从 PATH 查找
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            string[] candidates = ["agy.exe", "agy.cmd", "agy.bat"];
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = dir.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    continue;
                }

                foreach (string name in candidates)
                {
                    try
                    {
                        string fullPath = Path.Combine(trimmed, name);
                        if (File.Exists(fullPath))
                        {
                            return fullPath;
                        }
                    }
                    catch
                    {
                        // 忽略非法路径字符
                    }
                }
            }
        }

        // 2. 检查常见用户安装位置
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] commonPaths =
        [
            Path.Combine(localAppData, "agy", "bin", "agy.exe"),
            Path.Combine(userProfile, ".local", "bin", "agy.exe"),
            Path.Combine(userProfile, ".antigravity", "bin", "agy.exe"),
            Path.Combine(localAppData, "Programs", "antigravity-cli", "agy.exe"),
            Path.Combine(localAppData, "Programs", "antigravity", "agy.exe"),
            Path.Combine(localAppData, "Programs", "antigravity", "bin", "agy.exe"),
            Path.Combine(localAppData, "antigravity", "agy.exe")
        ];

        foreach (string path in commonPaths)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>
    /// 异步采集最新限额快照
    /// </summary>
    public async Task<QuotaSnapshot> FetchAsync(AppSettings settings, CancellationToken ct = default)
    {
        if (settings.UseDemoMode)
        {
            return CreateDemoSnapshot();
        }

        string? agyPath = ResolveAgyPath(settings.CustomAgyPath);
        if (string.IsNullOrWhiteSpace(agyPath))
        {
            return new QuotaSnapshot
            {
                Status = QuotaFetchStatus.CliNotFound,
                StatusMessage = "未检测到 Antigravity CLI (agy)。请先安装并登录 agy，或右键开启“演示预览模式”。",
                UpdatedAt = DateTimeOffset.Now
            };
        }

        // 优先使用 agy usage --json（新版 CLI 官方子命令）
        (int exitCode, string stdout, string stderr) result =
            await RunProcessAsync(agyPath, "usage --json", ct);

        if (TryBuildSnapshotFromOutput(result.stdout, "agy usage --json", out QuotaSnapshot? snapshot))
        {
            return snapshot;
        }

        if (LooksLikeAuthError(result.stdout, result.stderr))
        {
            return BuildAuthRequiredSnapshot(result.stderr, result.stdout);
        }

        // 回退使用 agy -p "/usage" --output-format json
        result = await RunProcessAsync(agyPath, "-p \"/usage\" --output-format json", ct);
        if (TryBuildSnapshotFromOutput(result.stdout, "agy -p \"/usage\" --output-format json", out snapshot))
        {
            return snapshot;
        }

        if (LooksLikeAuthError(result.stdout, result.stderr))
        {
            return BuildAuthRequiredSnapshot(result.stderr, result.stdout);
        }

        // 最后回退到纯文本模式 agy -p "/usage"
        result = await RunProcessAsync(agyPath, "-p \"/usage\"", ct);
        if (TryParseTextUsage(result.stdout, "agy -p \"/usage\"", out snapshot))
        {
            return snapshot;
        }

        if (LooksLikeAuthError(result.stdout, result.stderr))
        {
            return BuildAuthRequiredSnapshot(result.stderr, result.stdout);
        }

        string detail = FirstNonEmptyLine(result.stderr) ?? FirstNonEmptyLine(result.stdout) ?? $"退出码 {result.exitCode}";
        return new QuotaSnapshot
        {
            Status = QuotaFetchStatus.Error,
            StatusMessage = $"获取限额失败：{detail}",
            SourceCommand = agyPath,
            UpdatedAt = DateTimeOffset.Now
        };
    }

    /// <summary>
    /// 生成演示预览快照（用于在未安装 agy 时查看托盘图标与悬浮卡片效果）
    /// </summary>
    public static QuotaSnapshot CreateDemoSnapshot()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        return new QuotaSnapshot
        {
            Status = QuotaFetchStatus.DemoMode,
            StatusMessage = "当前为演示预览数据（安装并登录 agy 后将自动显示真实限额）",
            SourceCommand = "Demo",
            UpdatedAt = now,
            Groups =
            [
                new QuotaGroup
                {
                    Id = "gemini",
                    DisplayName = "Gemini 模型组",
                    IsGeminiGroup = true,
                    Buckets =
                    [
                        new QuotaBucket
                        {
                            Id = "five_hour",
                            Label = "5 小时限额",
                            WindowKind = QuotaWindowKind.FiveHour,
                            RemainingFraction = 0.78,
                            ResetTime = now.AddHours(2).AddMinutes(36)
                        },
                        new QuotaBucket
                        {
                            Id = "weekly",
                            Label = "周限额",
                            WindowKind = QuotaWindowKind.Weekly,
                            RemainingFraction = 0.42,
                            ResetTime = now.AddDays(3).AddHours(5)
                        }
                    ]
                },
                new QuotaGroup
                {
                    Id = "partner",
                    DisplayName = "第三方模型组",
                    IsGeminiGroup = false,
                    Buckets =
                    [
                        new QuotaBucket
                        {
                            Id = "five_hour",
                            Label = "5 小时限额",
                            WindowKind = QuotaWindowKind.FiveHour,
                            RemainingFraction = 1.0,
                            ResetTime = now.AddHours(5)
                        },
                        new QuotaBucket
                        {
                            Id = "weekly",
                            Label = "周限额",
                            WindowKind = QuotaWindowKind.Weekly,
                            RemainingFraction = 0.91,
                            ResetTime = now.AddDays(3).AddHours(5)
                        }
                    ]
                }
            ]
        };
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(
        string fileName,
        string arguments,
        CancellationToken ct)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        try
        {
            if (!process.Start())
            {
                return (-1, string.Empty, "无法启动 agy 进程");
            }
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, ex.Message);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(CommandTimeout);

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            return (process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // 忽略强杀异常
            }

            return (-1, string.Empty, "调用 agy 超时");
        }
    }

    private static bool TryBuildSnapshotFromOutput(string rawOutput, string sourceCmd, out QuotaSnapshot snapshot)
    {
        snapshot = null!;
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return false;
        }

        // 支持普通 JSON 或 NDJSON（逐行尝试，并尝试整段提取）
        foreach (string candidate in EnumerateJsonCandidates(rawOutput))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(candidate);
                List<QuotaGroup> groups = ExtractGroups(doc.RootElement);
                if (groups.Count > 0)
                {
                    snapshot = new QuotaSnapshot
                    {
                        Status = QuotaFetchStatus.Ok,
                        StatusMessage = "已同步最新限额",
                        SourceCommand = sourceCmd,
                        UpdatedAt = DateTimeOffset.Now,
                        Groups = groups
                    };
                    return true;
                }
            }
            catch
            {
                // 尝试下一个候选 JSON 片段
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumerateJsonCandidates(string raw)
    {
        string trimmed = raw.Trim();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            yield return trimmed;
        }

        // 兼容 NDJSON（每行一个 JSON 对象，从后往前通常最新或最完整）
        string[] lines = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            string line = lines[i].Trim();
            if (line.StartsWith('{') && line.EndsWith('}'))
            {
                yield return line;
            }
        }

        // 尝试截取首尾大括号区间
        int firstBrace = trimmed.IndexOf('{');
        int lastBrace = trimmed.LastIndexOf('}');
        if (firstBrace >= 0 && lastBrace > firstBrace)
        {
            yield return trimmed[firstBrace..(lastBrace + 1)];
        }
    }

    private static List<QuotaGroup> ExtractGroups(JsonElement root)
    {
        var result = new List<QuotaGroup>();

        // 1. 优先按标准路径查找 groups 数组
        if (TryFindPropertyRecursive(root, "groups", out JsonElement groupsElem) &&
            groupsElem.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement groupElem in groupsElem.EnumerateArray())
            {
                if (groupElem.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                QuotaGroup? parsed = ParseGroupObject(groupElem, index++);
                if (parsed != null && parsed.Buckets.Count > 0)
                {
                    result.Add(parsed);
                }
            }
        }

        // 2. 若未找到 groups，尝试直接查找顶层 buckets 数组
        if (result.Count == 0 &&
            TryFindPropertyRecursive(root, "buckets", out JsonElement bucketsElem) &&
            bucketsElem.ValueKind == JsonValueKind.Array)
        {
            var buckets = ParseBucketArray(bucketsElem);
            if (buckets.Count > 0)
            {
                result.Add(new QuotaGroup
                {
                    Id = "gemini",
                    DisplayName = "Gemini 模型组",
                    IsGeminiGroup = true,
                    Buckets = buckets
                });
            }
        }

        return result;
    }

    private static QuotaGroup? ParseGroupObject(JsonElement obj, int index)
    {
        string id = GetStringProperty(obj, "id", "group_id", "groupId", "name") ?? $"group_{index}";
        string displayName = GetStringProperty(obj, "display_name", "displayName", "label", "title", "name") ?? id;

        List<QuotaBucket> buckets = new();
        if (TryGetPropertyIgnoreCase(obj, "buckets", out JsonElement bucketsElem) &&
            bucketsElem.ValueKind == JsonValueKind.Array)
        {
            buckets = ParseBucketArray(bucketsElem);
        }

        if (buckets.Count == 0)
        {
            return null;
        }

        bool isGemini = IsGeminiGroupName(id, displayName);
        string friendlyName = isGemini && !displayName.Contains("Gemini", StringComparison.OrdinalIgnoreCase)
            ? $"Gemini ({displayName})"
            : displayName;

        return new QuotaGroup
        {
            Id = id,
            DisplayName = friendlyName,
            IsGeminiGroup = isGemini,
            Buckets = buckets
        };
    }

    private static List<QuotaBucket> ParseBucketArray(JsonElement arrayElem)
    {
        var buckets = new List<QuotaBucket>();
        foreach (JsonElement item in arrayElem.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string id = GetStringProperty(item, "id", "bucket_id", "bucketId", "window", "type", "name") ?? string.Empty;
            string label = GetStringProperty(item, "label", "display_name", "displayName", "title") ?? id;

            double? fraction = GetDoubleProperty(item, "remaining_fraction", "remainingFraction", "fraction");
            if (fraction == null)
            {
                double? pct = GetDoubleProperty(item, "remaining_percent", "remainingPercent", "percent", "remaining");
                if (pct != null)
                {
                    fraction = pct.Value > 1.0 ? pct.Value / 100.0 : pct.Value;
                }
            }

            if (fraction == null)
            {
                continue;
            }

            DateTimeOffset? resetTime = GetDateTimeProperty(item, "reset_time", "resetTime", "resets_at", "resetsAt", "next_reset");
            QuotaWindowKind kind = ClassifyWindow(id, label, resetTime);
            string normalizedLabel = kind switch
            {
                QuotaWindowKind.FiveHour => "5 小时限额",
                QuotaWindowKind.Weekly => "周限额",
                _ => string.IsNullOrWhiteSpace(label) ? "限额" : label
            };

            buckets.Add(new QuotaBucket
            {
                Id = id,
                Label = normalizedLabel,
                WindowKind = kind,
                RemainingFraction = Math.Clamp(fraction.Value, 0.0, 1.0),
                ResetTime = resetTime
            });
        }

        // 若同一组有两个未识别类型的桶，按 resetTime 远近自动区分为 5 小时与周限额
        if (buckets.Count == 2 &&
            buckets.All(b => b.WindowKind is QuotaWindowKind.Unknown or QuotaWindowKind.Other))
        {
            var ordered = buckets
                .OrderBy(b => b.ResetTime ?? DateTimeOffset.MaxValue)
                .ToList();

            return
            [
                new QuotaBucket
                {
                    Id = ordered[0].Id,
                    Label = "5 小时限额",
                    WindowKind = QuotaWindowKind.FiveHour,
                    RemainingFraction = ordered[0].RemainingFraction,
                    ResetTime = ordered[0].ResetTime
                },
                new QuotaBucket
                {
                    Id = ordered[1].Id,
                    Label = "周限额",
                    WindowKind = QuotaWindowKind.Weekly,
                    RemainingFraction = ordered[1].RemainingFraction,
                    ResetTime = ordered[1].ResetTime
                }
            ];
        }

        return buckets;
    }

    private static QuotaWindowKind ClassifyWindow(string id, string label, DateTimeOffset? resetTime)
    {
        string combined = $"{id} {label}".ToLowerInvariant();
        if (combined.Contains("5h") || combined.Contains("5_h") || combined.Contains("5-h") ||
            combined.Contains("five") || combined.Contains("hour") || combined.Contains("short") ||
            combined.Contains("5小时") || combined.Contains("5 小时"))
        {
            return QuotaWindowKind.FiveHour;
        }

        if (combined.Contains("week") || combined.Contains("7d") || combined.Contains("7_d") ||
            combined.Contains("7-d") || combined.Contains("周"))
        {
            return QuotaWindowKind.Weekly;
        }

        if (resetTime.HasValue)
        {
            TimeSpan delta = resetTime.Value - DateTimeOffset.Now;
            if (delta > TimeSpan.Zero && delta <= TimeSpan.FromHours(6))
            {
                return QuotaWindowKind.FiveHour;
            }

            if (delta > TimeSpan.FromHours(12))
            {
                return QuotaWindowKind.Weekly;
            }
        }

        return QuotaWindowKind.Other;
    }

    private static bool IsGeminiGroupName(string id, string displayName)
    {
        string combined = $"{id} {displayName}".ToLowerInvariant();
        if (combined.Contains("gemini") || combined.Contains("1p") || combined.Contains("google"))
        {
            return true;
        }

        if (combined.Contains("3p") || combined.Contains("claude") || combined.Contains("partner") || combined.Contains("third"))
        {
            return false;
        }

        return false;
    }

    /// <summary>
    /// 降级解析纯文本 /usage 输出
    /// </summary>
    private static bool TryParseTextUsage(string rawOutput, string sourceCmd, out QuotaSnapshot snapshot)
    {
        snapshot = null!;
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return false;
        }

        // 匹配类似 "5-Hour Limit: 82%" / "Weekly Limit: 45%"
        Match fiveHourMatch = Regex.Match(
            rawOutput,
            @"(?:5[\s\-]?hour|5小时)[^\d\r\n]{0,40}(\d{1,3}(?:\.\d+)?)\s*%",
            RegexOptions.IgnoreCase);
        Match weeklyMatch = Regex.Match(
            rawOutput,
            @"(?:weekly|7[\s\-]?day|周限额|每周)[^\d\r\n]{0,40}(\d{1,3}(?:\.\d+)?)\s*%",
            RegexOptions.IgnoreCase);

        var buckets = new List<QuotaBucket>();
        if (fiveHourMatch.Success &&
            double.TryParse(fiveHourMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fhPct))
        {
            buckets.Add(new QuotaBucket
            {
                Id = "five_hour",
                Label = "5 小时限额",
                WindowKind = QuotaWindowKind.FiveHour,
                RemainingFraction = Math.Clamp(fhPct / 100.0, 0.0, 1.0)
            });
        }

        if (weeklyMatch.Success &&
            double.TryParse(weeklyMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double wkPct))
        {
            buckets.Add(new QuotaBucket
            {
                Id = "weekly",
                Label = "周限额",
                WindowKind = QuotaWindowKind.Weekly,
                RemainingFraction = Math.Clamp(wkPct / 100.0, 0.0, 1.0)
            });
        }

        if (buckets.Count == 0)
        {
            return false;
        }

        snapshot = new QuotaSnapshot
        {
            Status = QuotaFetchStatus.Ok,
            StatusMessage = "已同步最新限额（文本模式）",
            SourceCommand = sourceCmd,
            UpdatedAt = DateTimeOffset.Now,
            Groups =
            [
                new QuotaGroup
                {
                    Id = "gemini",
                    DisplayName = "Gemini 模型组",
                    IsGeminiGroup = true,
                    Buckets = buckets
                }
            ]
        };
        return true;
    }

    private static bool LooksLikeAuthError(string stdout, string stderr)
    {
        string combined = $"{stdout}\n{stderr}".ToLowerInvariant();
        return combined.Contains("not logged in") ||
               combined.Contains("authenticate") ||
               combined.Contains("login required") ||
               combined.Contains("unauthenticated") ||
               combined.Contains("sign in");
    }

    private static QuotaSnapshot BuildAuthRequiredSnapshot(string stderr, string stdout)
    {
        string hint = FirstNonEmptyLine(stderr) ?? FirstNonEmptyLine(stdout) ?? "需要登录";
        return new QuotaSnapshot
        {
            Status = QuotaFetchStatus.AuthRequired,
            StatusMessage = $"agy 尚未登录，请在终端运行 agy 完成登录（{hint}）",
            UpdatedAt = DateTimeOffset.Now
        };
    }

    private static bool TryFindPropertyRecursive(JsonElement element, string propertyName, out JsonElement found)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropertyIgnoreCase(element, propertyName, out found))
            {
                return true;
            }

            foreach (JsonProperty prop in element.EnumerateObject())
            {
                if (TryFindPropertyRecursive(prop.Value, propertyName, out found))
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (TryFindPropertyRecursive(item, propertyName, out found))
                {
                    return true;
                }
            }
        }

        found = default;
        return false;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in obj.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? GetStringProperty(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
        {
            if (TryGetPropertyIgnoreCase(obj, name, out JsonElement elem) &&
                elem.ValueKind == JsonValueKind.String)
            {
                string? val = elem.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
        }

        return null;
    }

    private static double? GetDoubleProperty(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out JsonElement elem))
            {
                continue;
            }

            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetDouble(out double d))
            {
                return d;
            }

            if (elem.ValueKind == JsonValueKind.String &&
                double.TryParse(elem.GetString()?.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static DateTimeOffset? GetDateTimeProperty(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out JsonElement elem))
            {
                continue;
            }

            if (elem.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(elem.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset dto))
            {
                return dto.ToLocalTime();
            }

            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt64(out long unix))
            {
                return unix > 10_000_000_000
                    ? DateTimeOffset.FromUnixTimeMilliseconds(unix).ToLocalTime()
                    : DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime();
            }
        }

        return null;
    }

    private static string? FirstNonEmptyLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (string line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = line.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                return trimmed.Length > 120 ? trimmed[..120] + "..." : trimmed;
            }
        }

        return null;
    }
}
