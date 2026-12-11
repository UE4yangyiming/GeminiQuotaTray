# GeminiQuotaTray

**English** · [简体中文](README.zh-CN.md)

A lightweight Windows system tray app that displays your remaining Gemini quota for the **5-hour** and **weekly** windows.

## Download

Download `GeminiQuotaTray.exe` and double-click it on Windows 10 or 11 (x64). The single-file app includes the .NET runtime. [GitHub Releases](https://github.com/UE4yangyiming/GeminiQuotaTray/releases)

## Tray icon

- The outer ring shows the remaining quota for the rolling 5-hour window, starting at the top and filling clockwise.
- The rounded diamond in the center fills from bottom to top to show the remaining weekly quota.
- Green means 50% or more remains, yellow means at least 20% but less than 50%, and red means less than 20% remains. Red can also indicate that `agy` is missing or that you haven't signed in.

## Usage

1. Run `GeminiQuotaTray.exe`. If the icon is hidden under `^` in the Windows notification area, drag it onto the taskbar to keep it visible.
2. Hover over the tray icon to see each model group's remaining quota, a progress bar, and the time until it resets.
3. Right-click the icon to refresh, change the refresh interval (1, 3, 5, or 10 minutes), switch to demo mode, toggle startup with Windows, set the path to `agy.exe`, or exit.

## Set up live quota data

GeminiQuotaTray uses the official Antigravity CLI (`agy`). It tries `agy usage --json` first, then falls back to `agy -p "/usage" --output-format json` and text output.

1. Install the Antigravity CLI (`agy`). [Antigravity download](https://antigravity.google/download)
2. Run `agy` in a terminal and sign in to your Google account.
3. Choose **Refresh Now** (`立即刷新`) from the tray menu or **Refresh** (`刷新`) in the popup. If demo mode is active, select **Switch Back to Live Data** (`切回真实数据`) first.

## Build from source

Requires the [.NET 9 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build -c Release

# Publish a self-contained executable
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

## License

[MIT](LICENSE)
