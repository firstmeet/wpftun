using System.Text;
using System.Windows;

namespace WpfApp1.Services;

public sealed class WindowPickerService
{
    public WindowSelection PickWindowAtCursor()
    {
        if (!NativeMethods.GetCursorPos(out var point))
        {
            throw new InvalidOperationException("无法获取当前鼠标位置。");
        }

        return PickWindowAt(point.X, point.Y);
    }

    public WindowSelection PickWindowAt(int x, int y)
    {
        var hwnd = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = x, Y = y });
        if (hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("当前鼠标位置没有检测到有效窗口。");
        }

        var rootHwnd = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (rootHwnd == IntPtr.Zero)
        {
            rootHwnd = hwnd;
        }

        NativeMethods.GetWindowThreadProcessId(rootHwnd, out var pid);
        if (pid == 0)
        {
            throw new InvalidOperationException("无法从窗口句柄提取进程 PID。");
        }

        var title = GetWindowTitle(rootHwnd);
        if (!NativeMethods.GetWindowRect(rootHwnd, out var rect))
        {
            throw new InvalidOperationException("无法获取窗口区域。");
        }

        var processName = ProcessTreeMonitor.TryGetProcessName(pid) ?? "未知进程";

        return new WindowSelection(
            rootHwnd,
            pid,
            title,
            processName,
            new Rect(rect.Left, rect.Top, Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top)));
    }

    public Point GetCursorPosition()
    {
        if (!NativeMethods.GetCursorPos(out var point))
        {
            return new Point();
        }

        return new Point(point.X, point.Y);
    }

    public Rect? TryGetBounds(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return null;
        }

        return new Rect(rect.Left, rect.Top, Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top));
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        if (!NativeMethods.IsWindowVisible(hwnd))
        {
            return "不可见窗口";
        }

        var length = NativeMethods.GetWindowTextLength(hwnd);
        var builder = new StringBuilder(Math.Max(256, length + 1));
        _ = NativeMethods.GetWindowText(hwnd, builder, builder.Capacity);

        var title = builder.ToString().Trim();
        return string.IsNullOrWhiteSpace(title) ? "未命名窗口" : title;
    }
}

public sealed record WindowSelection(
    IntPtr Hwnd,
    uint SeedPid,
    string WindowTitle,
    string ProcessName,
    Rect Bounds);
