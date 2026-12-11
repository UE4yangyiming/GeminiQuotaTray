using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using GeminiQuotaTray.Models;

namespace GeminiQuotaTray.UI;

/// <summary>
/// 动态绘制高 DPI 系统托盘圆环图标：
/// 外圈圆环表示 5 小时限额剩余比例，居中圆角菱形填充表示周限额剩余比例
/// </summary>
public static partial class TrayIconRenderer
{
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr hIcon);

    /// <summary>
    /// 根据剩余比例返回语义色（充裕=青绿，中等=琥珀黄，偏低=珊瑚红）
    /// </summary>
    public static Color GetQuotaColor(double fraction)
    {
        if (fraction >= 0.50)
        {
            return Color.FromArgb(255, 52, 211, 153); // Emerald 400
        }

        if (fraction >= 0.20)
        {
            return Color.FromArgb(255, 251, 191, 36); // Amber 400
        }

        return Color.FromArgb(255, 239, 68, 68);      // Red 500
    }

    /// <summary>
    /// 渲染新的托盘 Icon（调用方负责释放旧 Icon）
    /// </summary>
    public static Icon RenderIcon(QuotaSnapshot snapshot)
    {
        const int size = 64;
        using var bitmap = new Bitmap(size, size);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        double? fiveHour = snapshot.FiveHourRemainingFraction;
        double? weekly = snapshot.WeeklyRemainingFraction;
        bool hasData = snapshot.Status is QuotaFetchStatus.Ok or QuotaFetchStatus.DemoMode;

        // 1. 外圈底环（浅灰）
        const float ringThickness = 8.5f;
        const float margin = 6.0f;
        var ringRect = new RectangleF(margin, margin, size - margin * 2f, size - margin * 2f);

        using (var trackPen = new Pen(Color.FromArgb(145, 200, 206, 214), ringThickness))
        {
            g.DrawEllipse(trackPen, ringRect);
        }

        // 2. 外圈 5 小时限额进度弧（从 12 点钟方向顺时针绘制）
        if (hasData && fiveHour.HasValue)
        {
            float clamped = (float)Math.Clamp(fiveHour.Value, 0.0, 1.0);
            float sweepAngle = clamped <= 0.001f ? 10f : Math.Max(14f, clamped * 360f);
            Color ringColor = GetQuotaColor(clamped);

            using var arcPen = new Pen(ringColor, ringThickness)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawArc(arcPen, ringRect, -90f, sweepAngle);
        }
        else if (snapshot.Status == QuotaFetchStatus.Loading)
        {
            using var loadingPen = new Pen(Color.FromArgb(255, 96, 165, 250), ringThickness)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawArc(loadingPen, ringRect, -90f, 95f);
        }
        else
        {
            // 未安装/未登录/出错时在顶部画一小段警示标记
            using var warnPen = new Pen(Color.FromArgb(255, 239, 68, 68), ringThickness)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawArc(warnPen, ringRect, -98f, 16f);
        }

        // 3. 居中圆角菱形（表示周限额）
        DrawCenterDiamond(g, size / 2f, size / 2f, 12.5f, hasData ? weekly : null);

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using Icon tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static void DrawCenterDiamond(Graphics g, float cx, float cy, float halfSize, double? weeklyFraction)
    {
        GraphicsState state = g.Save();
        try
        {
            // 先创建旋转 45 度的圆角菱形路径
            using GraphicsPath diamondPath = CreateRotatedRoundedSquarePath(cx, cy, halfSize, 4.2f);

            // 菱形底色
            using (var baseBrush = new SolidBrush(Color.FromArgb(165, 198, 204, 212)))
            {
                g.FillPath(baseBrush, diamondPath);
            }

            // 若有周限额数据，自下而上按比例填充对应语义色
            if (weeklyFraction.HasValue)
            {
                float frac = (float)Math.Clamp(weeklyFraction.Value, 0.0, 1.0);
                RectangleF bounds = diamondPath.GetBounds();
                float fillHeight = bounds.Height * frac;

                if (fillHeight > 0.5f)
                {
                    g.SetClip(diamondPath);
                    var fillRect = new RectangleF(
                        bounds.Left - 2f,
                        bounds.Bottom - fillHeight,
                        bounds.Width + 4f,
                        fillHeight + 2f);

                    using var fillBrush = new SolidBrush(GetQuotaColor(frac));
                    g.FillRectangle(fillBrush, fillRect);
                }
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static GraphicsPath CreateRotatedRoundedSquarePath(float cx, float cy, float halfSize, float radius)
    {
        var path = new GraphicsPath();
        float side = halfSize * 2f;
        float d = radius * 2f;
        float x = -halfSize;
        float y = -halfSize;

        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + side - d, y, d, d, 270, 90);
        path.AddArc(x + side - d, y + side - d, d, d, 0, 90);
        path.AddArc(x, y + side - d, d, d, 90, 90);
        path.CloseFigure();

        using var matrix = new Matrix();
        matrix.Rotate(45f);
        matrix.Translate(cx, cy, MatrixOrder.Append);
        path.Transform(matrix);
        return path;
    }
}
