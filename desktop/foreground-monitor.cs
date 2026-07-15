using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class ForegroundMonitor
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr handle, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private const uint MonitorDefaultToNearest = 2;

    private static string JsonEscape(string value)
    {
        if (String.IsNullOrEmpty(value)) return String.Empty;
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
    }

    private static string ProcessName(uint processId)
    {
        try { return Process.GetProcessById((int)processId).ProcessName ?? String.Empty; }
        catch { return String.Empty; }
    }

    private static string WindowClass(IntPtr handle)
    {
        var value = new StringBuilder(256);
        return GetClassName(handle, value, value.Capacity) > 0 ? value.ToString() : String.Empty;
    }

    private static bool IsDesktopShell(string processName, string className)
    {
        if (String.Equals(processName, "explorer", StringComparison.OrdinalIgnoreCase)) return true;
        return String.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase)
            || String.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase)
            || String.Equals(className, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
            || String.Equals(className, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadState(int ignoredProcessId)
    {
        var handle = GetForegroundWindow();
        var active = false;
        var processName = String.Empty;
        var className = String.Empty;
        var coverage = 0.0;

        if (handle != IntPtr.Zero && IsWindowVisible(handle) && !IsIconic(handle))
        {
            uint processId;
            GetWindowThreadProcessId(handle, out processId);
            processName = ProcessName(processId);
            className = WindowClass(handle);

            Rect windowRect;
            var monitorHandle = MonitorFromWindow(handle, MonitorDefaultToNearest);
            var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if ((int)processId != ignoredProcessId
                && !IsDesktopShell(processName, className)
                && GetWindowRect(handle, out windowRect)
                && monitorHandle != IntPtr.Zero
                && GetMonitorInfo(monitorHandle, ref monitorInfo))
            {
                var monitorWidth = Math.Max(1, monitorInfo.Monitor.Right - monitorInfo.Monitor.Left);
                var monitorHeight = Math.Max(1, monitorInfo.Monitor.Bottom - monitorInfo.Monitor.Top);
                var intersectionWidth = Math.Max(0, Math.Min(windowRect.Right, monitorInfo.Monitor.Right) - Math.Max(windowRect.Left, monitorInfo.Monitor.Left));
                var intersectionHeight = Math.Max(0, Math.Min(windowRect.Bottom, monitorInfo.Monitor.Bottom) - Math.Max(windowRect.Top, monitorInfo.Monitor.Top));
                coverage = (double)(intersectionWidth * intersectionHeight) / (monitorWidth * monitorHeight);
                var edgeTolerance = 6;
                var coversEdges = windowRect.Left <= monitorInfo.Monitor.Left + edgeTolerance
                    && windowRect.Top <= monitorInfo.Monitor.Top + edgeTolerance
                    && windowRect.Right >= monitorInfo.Monitor.Right - edgeTolerance
                    && windowRect.Bottom >= monitorInfo.Monitor.Bottom - edgeTolerance;
                active = coversEdges && coverage >= 0.985;
            }
        }

        return "{\"active\":" + (active ? "true" : "false")
            + ",\"processName\":\"" + JsonEscape(processName) + "\""
            + ",\"windowClass\":\"" + JsonEscape(className) + "\""
            + ",\"coverage\":" + coverage.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
            + "}";
    }

    public static int Main(string[] args)
    {
        var ignoredProcessId = 0;
        if (args.Length > 0) Int32.TryParse(args[0], out ignoredProcessId);
        var runOnce = Array.Exists(args, value => String.Equals(value, "--once", StringComparison.OrdinalIgnoreCase));
        if (runOnce)
        {
            Console.WriteLine(ReadState(ignoredProcessId));
            return 0;
        }
        string last = null;
        var heartbeat = 0;

        while (true)
        {
            var current = ReadState(ignoredProcessId);
            if (!String.Equals(current, last, StringComparison.Ordinal) || heartbeat >= 6)
            {
                Console.WriteLine(current);
                Console.Out.Flush();
                last = current;
                heartbeat = 0;
            }
            heartbeat++;
            Thread.Sleep(850);
        }
    }
}
