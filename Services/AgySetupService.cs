using System.Diagnostics;
using System.Text;

namespace GeminiQuotaTray.Services;

/// <summary>
/// 负责在终端中一键安装并引导登录官方 Antigravity CLI (agy)
/// </summary>
public static class AgySetupService
{
    /// <summary>
    /// 打开 PowerShell 窗口自动安装 agy（如未安装）、补齐用户 PATH 并启动登录流程，待终端退出后返回
    /// </summary>
    public static async Task<bool> RunInstallAndLoginAsync(string? existingAgyPath)
    {
        string script = BuildPowerShellScript(existingAgyPath);
        string encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encodedCommand}",
            UseShellExecute = true
        };

        try
        {
            if (!process.Start())
            {
                return false;
            }

            await process.WaitForExitAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildPowerShellScript(string? existingAgyPath)
    {
        string escapedExisting = (existingAgyPath ?? string.Empty).Replace("'", "''");
        return $@"
$Host.UI.RawUI.WindowTitle = 'GeminiQuotaTray - 安装并登录 Antigravity CLI (agy)'
Write-Host '==================================================' -ForegroundColor Cyan
Write-Host '  Gemini 限额监控 - Antigravity CLI (agy) 向导' -ForegroundColor Cyan
Write-Host '==================================================' -ForegroundColor Cyan
Write-Host ''

$agyPath = '{escapedExisting}'
$defaultBinDir = Join-Path $env:LOCALAPPDATA 'agy\bin'
$defaultExe = Join-Path $defaultBinDir 'agy.exe'

if ([string]::IsNullOrWhiteSpace($agyPath) -or -not (Test-Path $agyPath)) {{
    if (Test-Path $defaultExe) {{
        $agyPath = $defaultExe
    }}
}}

if ([string]::IsNullOrWhiteSpace($agyPath) -or -not (Test-Path $agyPath)) {{
    Write-Host '[1/3] 正在从官方地址安装 Antigravity CLI (agy)...' -ForegroundColor Yellow
    try {{
        irm https://antigravity.google/cli/install.ps1 | iex
    }} catch {{
        Write-Host ""安装失败：$($_.Exception.Message)"" -ForegroundColor Red
        Write-Host '请检查网络后重试，或手动访问 https://antigravity.google/download' -ForegroundColor Yellow
        Read-Host '按回车键关闭窗口'
        exit 1
    }}

    if (Test-Path $defaultExe) {{
        $agyPath = $defaultExe
    }} else {{
        $cmd = Get-Command agy -ErrorAction SilentlyContinue
        if ($cmd) {{ $agyPath = $cmd.Source }}
    }}
}} else {{
    Write-Host ""[1/3] 已检测到 agy：$agyPath"" -ForegroundColor Green
}}

if ([string]::IsNullOrWhiteSpace($agyPath) -or -not (Test-Path $agyPath)) {{
    Write-Host '未能定位安装后的 agy.exe，请检查上方安装日志。' -ForegroundColor Red
    Read-Host '按回车键关闭窗口'
    exit 1
}}

# 顺手将 agy 所在目录加入用户 PATH（避免重复添加）
$binDir = Split-Path -Parent $agyPath
$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
if ([string]::IsNullOrWhiteSpace($userPath)) {{
    [Environment]::SetEnvironmentVariable('Path', $binDir, 'User')
}} elseif (($userPath -split ';') -notcontains $binDir) {{
    [Environment]::SetEnvironmentVariable('Path', ($userPath.TrimEnd(';') + ';' + $binDir), 'User')
    Write-Host ""[2/3] 已将 $binDir 加入用户环境变量 PATH"" -ForegroundColor Green
}}

Write-Host ''
Write-Host '[3/3] 即将启动 agy，请按屏幕提示完成 Google 账号登录。' -ForegroundColor Cyan
Write-Host '      登录成功后，按两次 Ctrl+D（或输入 /exit）退出终端，托盘将自动刷新限额！' -ForegroundColor Green
Write-Host ''

& $agyPath
";
    }
}