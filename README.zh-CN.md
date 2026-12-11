# GeminiQuotaTray

[English](README.md) · **简体中文**

轻量级 Windows 右下角系统托盘应用，实时显示 Gemini 的 **5 小时限额** 与 **周限额**。

## 图标说明
- **外圈圆环**：5 小时滚动限额剩余比例（从 12 点钟方向顺时针绘制）
- **居中圆角菱形**：周限额剩余比例（自下而上按剩余比例填充）
- **颜色含义**：
  - 绿色：余量 ≥ 50%
  - 黄色：余量 20% ~ 50%
  - 红色：余量 < 20%（或未安装/未登录 `agy`）

## 下载
前往 [Releases](https://github.com/UE4yangyiming/GeminiQuotaTray/releases) 下载 `GeminiQuotaTray.exe`（单文件、自带 .NET 运行时，Windows 10/11 x64 直接双击运行）。

## 使用方式
1. 运行 `GeminiQuotaTray.exe`，右下角系统托盘会出现圆环图标（如被折叠在 `^` 里，可拖到任务栏常显）。
2. 将鼠标悬停（瞄准）在托盘图标上，即可自动弹出详情卡片，查看各模型组剩余百分比、进度条和精确重置倒计时。
3. 右键托盘图标可进行：立即刷新、调整刷新间隔（1/3/5/10 分钟）、切换演示预览模式、开启开机自启、手动指定 `agy.exe` 路径或退出。

## 真实数据源配置
本程序通过官方 Antigravity CLI（`agy`）获取实时限额（优先 `agy usage --json`，自动兼容 `agy -p "/usage" --output-format json` 与文本模式）：
1. 前往 https://antigravity.google/download 安装 Antigravity CLI（`agy`）。
2. 在终端运行 `agy` 完成一次 Google 账号登录。
3. 在悬浮卡片点击“刷新”，或在右键菜单点击“立即刷新”。如果正在使用演示预览，请先点击“切回真实数据”。

## 从源码编译
需要 [.NET 9 SDK](https://dotnet.microsoft.com/download)。
```powershell
dotnet build -c Release

# 发布单文件 exe
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

## 许可证
[MIT](LICENSE)
