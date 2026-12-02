// HitProbe —— 诊断"哪些屏幕坐标被 CyberFish 的叠加层挡住"。
// 用法：
//   HitProbe.exe [pid]              枚举该进程全部顶层窗口（矩形/样式/可见性）
//   HitProbe.exe [pid] grid [step]  对虚拟屏按 step 采样，输出被挡住的坐标与 ASCII 图
//   HitProbe.exe [pid] at x,y [...] 逐点报告命中窗口与 WM_NCHITTEST 结果
// 只读：不注入输入、不改窗口状态。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal static class HitProbe
{
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

    private delegate bool EnumProc(IntPtr h, IntPtr l);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private const int WM_NCHITTEST = 0x0084;
    private const int GWL_EXSTYLE = -20;

    private static IntPtr Pack(Point p)
    {
        return new IntPtr(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF));
    }

    private static string ExStyle(IntPtr h)
    {
        int ex = GetWindowLong(h, GWL_EXSTYLE);
        StringBuilder sb = new StringBuilder();
        if ((ex & 0x00000008) != 0) sb.Append("TOPMOST ");
        if ((ex & 0x00000020) != 0) sb.Append("TRANSPARENT ");
        if ((ex & 0x00000080) != 0) sb.Append("TOOLWINDOW ");
        if ((ex & 0x00080000) != 0) sb.Append("LAYERED ");
        if ((ex & 0x08000000) != 0) sb.Append("NOACTIVATE ");
        return sb.Length == 0 ? "-" : sb.ToString().Trim();
    }

    private static string HitName(int v)
    {
        if (v == 1) return "HTCLIENT";
        if (v == -1) return "HTTRANSPARENT";
        if (v == 0) return "HTNOWHERE";
        return "HT#" + v;
    }

    private static int _pidFilter;

    private static bool Collect(IntPtr h, IntPtr l)
    {
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        if ((int)pid != _pidFilter) return true;
        RECT r; GetWindowRect(h, out r);
        StringBuilder cls = new StringBuilder(256);
        GetClassName(h, cls, 256);
        Console.WriteLine("WINDOW hwnd=0x{0:X} class={1} rect=({2},{3})-({4},{5}) {6}x{7} visible={8} ex={9}",
            h.ToInt64(), cls.ToString(), r.Left, r.Top, r.Right, r.Bottom,
            r.Right - r.Left, r.Bottom - r.Top, IsWindowVisible(h), ExStyle(h));
        return true;
    }

    private static void ProbePoint(int x, int y)
    {
        Point p = new Point(x, y);
        IntPtr hit = WindowFromPoint(p);
        if (hit == IntPtr.Zero)
        {
            Console.WriteLine("({0},{1}) no-window", x, y);
            return;
        }
        uint pid;
        GetWindowThreadProcessId(hit, out pid);
        int res = (int)SendMessage(hit, WM_NCHITTEST, IntPtr.Zero, Pack(p));
        StringBuilder cls = new StringBuilder(256);
        GetClassName(hit, cls, 256);
        RECT r; GetWindowRect(hit, out r);
        string pname = "?";
        try { pname = Process.GetProcessById((int)pid).ProcessName; } catch (Exception) { }
        Console.WriteLine("({0},{1}) hwnd=0x{2:X} pid={3}({4}) class={5} ex={6} nchittest={7}",
            x, y, hit.ToInt64(), pid, pname, cls.ToString(), ExStyle(hit), HitName(res));
    }

    private static void Grid(int step)
    {
        Rectangle vs = SystemInformation.VirtualScreen;
        int cols = vs.Width / step;
        int rows = vs.Height / step;
        StringBuilder map = new StringBuilder();
        int blocked = 0;
        int total = 0;
        StringBuilder detail = new StringBuilder();
        for (int gy = 0; gy < rows; gy++)
        {
            for (int gx = 0; gx < cols; gx++)
            {
                int x = vs.Left + gx * step + step / 2;
                int y = vs.Top + gy * step + step / 2;
                total++;
                IntPtr hit = WindowFromPoint(new Point(x, y));
                int res = 0;
                if (hit != IntPtr.Zero)
                    res = (int)SendMessage(hit, WM_NCHITTEST, IntPtr.Zero, Pack(new Point(x, y)));
                bool block = res == 1;
                uint pid;
                GetWindowThreadProcessId(hit, out pid);
                if (block && (int)pid == _pidFilter) blocked++;
                // ASCII：'#' 被本进程挡住，'.' 本进程窗口放行，'o' 别的进程窗口
                char c = ' ';
                if (hit == IntPtr.Zero) c = ' ';
                else if ((int)pid == _pidFilter) c = res == 1 ? '#' : '.';
                else c = 'o';
                map.Append(c);
                if (res == 1 && (int)pid == _pidFilter)
                    detail.Append(x).Append(',').Append(y).Append(' ');
            }
            map.Append('\n');
        }
        Console.WriteLine("虚拟屏 {0} step={1} 采样 {2} 点，被本进程挡住 {3} 点（{4:P1}）",
            vs, step, total, blocked, total == 0 ? 0 : (double)blocked / total);
        Console.WriteLine(map.ToString());
        try { System.IO.File.WriteAllText("hitprobe-grid.txt", detail.ToString()); } catch (Exception) { }
    }

    private static void Main(string[] args)
    {
        // 让本进程按物理像素工作，否则在系统缩放 >100% 时坐标会被 DPI 虚拟化，采样点与真实像素错位。
        try { SetProcessDPIAware(); } catch (Exception) { }
        int pidArg = 0;
        string mode = "windows";
        List<int> nums = new List<int>();
        List<int> pts = new List<int>();
        foreach (string a in args)
        {
            if (a.IndexOf(',') > 0)
            {
                string[] xy = a.Split(',');
                int x, y;
                if (int.TryParse(xy[0], out x) && int.TryParse(xy[1], out y))
                {
                    pts.Add(x);
                    pts.Add(y);
                }
                continue;
            }
            int v;
            if (int.TryParse(a, out v)) nums.Add(v);
            else mode = a;
        }
        if (nums.Count > 0) pidArg = nums[0];
        _pidFilter = pidArg;

        if (pidArg != 0)
        {
            Console.WriteLine("== windows of pid {0} ==", pidArg);
            EnumWindows(Collect, IntPtr.Zero);
        }

        if (mode == "grid")
        {
            int step = nums.Count > 1 ? nums[1] : 24;
            Grid(step);
        }
        else if (mode == "at" || pts.Count > 0)
        {
            for (int i = 0; i + 1 < pts.Count; i += 2) ProbePoint(pts[i], pts[i + 1]);
        }
    }
}
