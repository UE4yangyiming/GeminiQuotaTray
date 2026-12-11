using System.Runtime.InteropServices;
using System.Text;

namespace GeminiQuotaTray.UI;

/// <summary>
/// 检测托盘图标是否位于“^”折叠框（溢出区）中，并返回折叠框所在矩形，
/// 以便详情卡片避开折叠框，避免挡住图标导致无法拖动。
/// </summary>
internal static partial class TrayOverflowHelper
{
    private const uint GaRoot = 2;
    private const int DwmwaCloaked = 14;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(NativePoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    private static readonly string[] OverflowClassNames =
    {
        "TopLevelWindowForOverflowXamlIsland", // Windows 11
        "NotifyIconOverflowWindow"             // Windows 10
    };

    private static readonly string[] TaskbarClassNames =
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd"
    };

    /// <summary>
    /// 若鼠标所指的托盘图标位于折叠框中，返回折叠框屏幕矩形；否则返回 null
    /// </summary>
    public static Rectangle? GetOverflowRectAt(Point cursor, IntPtr excludeHandle)
    {
        try
        {
            // 1) 直接取鼠标下方的顶层窗口
            IntPtr hit = WindowFromPoint(new NativePoint { X = cursor.X, Y = cursor.Y });
            IntPtr root = hit == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hit, GaRoot);
            if (root != IntPtr.Zero && root != excludeHandle)
            {
                string cls = GetClass(root);
                if (OverflowClassNames.Contains(cls) && TryGetVisibleRect(root, out Rectangle r1))
                {
                    return r1;
                }

                // 鼠标不在任务栏上，但在一个较小的弹出窗口里（兼容未知版本的折叠框类名）
                if (!TaskbarClassNames.Contains(cls) && TryGetVisibleRect(root, out Rectangle r2))
                {
                    Rectangle screen = Screen.FromPoint(cursor).Bounds;
                    bool smallPopup = r2.Width < screen.Width / 2 && r2.Height < screen.Height / 2;
                    bool nearBottomOrTop = r2.Bottom >= screen.Bottom - screen.Height / 4
                                           || r2.Top <= screen.Top + screen.Height / 4;
                    if (smallPopup && nearBottomOrTop && r2.Contains(cursor))
                    {
                        return r2;
                    }
                }
            }

            // 2) 兜底：按已知类名查找可见折叠框，且鼠标位于其中
            foreach (string cls in OverflowClassNames)
            {
                IntPtr hwnd = FindWindow(cls, null);
                if (hwnd != IntPtr.Zero && TryGetVisibleRect(hwnd, out Rectangle r)
                    && Rectangle.Inflate(r, 4, 4).Contains(cursor))
                {
                    return r;
                }
            }
        }
        catch
        {
            // 获取失败时退回默认定位
        }

        return null;
    }

    private static string GetClass(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : string.Empty;
    }

    private static bool TryGetVisibleRect(IntPtr hwnd, out Rectangle rect)
    {
        rect = Rectangle.Empty;
        if (!IsWindowVisible(hwnd))
        {
            return false;
        }

        if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        if (!GetWindowRect(hwnd, out NativeRect nr))
        {
            return false;
        }

        rect = Rectangle.FromLTRB(nr.Left, nr.Top, nr.Right, nr.Bottom);
        return rect.Width > 0 && rect.Height > 0;
    }
}
