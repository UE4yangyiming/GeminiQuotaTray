using System.Text.Json;
using GeminiQuotaTray.Models;
using Microsoft.Win32;

namespace GeminiQuotaTray.Services;

/// <summary>
/// 管理本地配置文件与 Windows 开机自启注册表项
/// </summary>
public static class SettingsService
{
    private const string RunRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "GeminiQuotaTray";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string ConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GeminiQuotaTray");

    public static string ConfigFilePath => Path.Combine(ConfigDirectory, "config.json");

    /// <summary>
    /// 加载用户配置，失败时返回默认配置
    /// </summary>
    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                string json = File.ReadAllText(ConfigFilePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings != null)
                {
                    settings.RefreshIntervalMinutes = Math.Clamp(settings.RefreshIntervalMinutes, 1, 60);
                    return settings;
                }
            }
        }
        catch
        {
            // 配置损坏时回退默认值
        }

        return new AppSettings();
    }

    /// <summary>
    /// 保存用户配置到本地 JSON
    /// </summary>
    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(ConfigDirectory);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(ConfigFilePath, json);
        }
        catch
        {
            // 忽略写入异常，避免影响托盘主流程
        }
    }

    /// <summary>
    /// 查询是否已开启当前用户开机自启
    /// </summary>
    public static bool IsAutoStartEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: false);
            return key?.GetValue(RunValueName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 设置或取消当前用户开机自启
    /// </summary>
    public static bool SetAutoStart(bool enabled)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunRegistryKeyPath);
            if (key == null)
            {
                return false;
            }

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return false;
                }

                key.SetValue(RunValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
