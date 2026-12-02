using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace CyberFish.Native
{
    internal class DisplayInfo
    {
        public IntPtr Handle;
        public string Device;
        public Rectangle Bounds;
        public Rectangle Work;
        public bool Primary;

        public string Signature
        {
            get { return Device + ":" + Bounds.X + "," + Bounds.Y + "," + Bounds.Width + "x" + Bounds.Height; }
        }
    }

    /// <summary>显示器集合：枚举、并集、可见性判断。</summary>
    internal class DisplaySet
    {
        public List<DisplayInfo> Displays = new List<DisplayInfo>();
        public Rectangle Union = Rectangle.Empty;
        public string Signature = "";

        public static DisplaySet Query()
        {
            DisplaySet set = new DisplaySet();
            List<DisplayInfo> list = set.Displays;

            Win32.MonitorEnumProc proc = delegate(IntPtr hMon, IntPtr hdc, ref Win32.RECT rect, IntPtr data)
            {
                Win32.MONITORINFOEX mi = new Win32.MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(Win32.MONITORINFOEX));
                if (Win32.GetMonitorInfo(hMon, ref mi))
                {
                    DisplayInfo d = new DisplayInfo();
                    d.Handle = hMon;
                    d.Device = mi.szDevice;
                    d.Bounds = new Rectangle(mi.rcMonitor.Left, mi.rcMonitor.Top,
                        mi.rcMonitor.Right - mi.rcMonitor.Left, mi.rcMonitor.Bottom - mi.rcMonitor.Top);
                    d.Work = new Rectangle(mi.rcWork.Left, mi.rcWork.Top,
                        mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top);
                    d.Primary = (mi.dwFlags & Win32.MONITORINFOF_PRIMARY) != 0;
                    list.Add(d);
                }
                return true;
            };

            Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);

            if (list.Count == 0)
            {
                // 兜底：极端情况下退回主屏
                DisplayInfo d = new DisplayInfo();
                d.Device = "PRIMARY";
                d.Primary = true;
                d.Bounds = new Rectangle(0, 0,
                    Math.Max(800, Win32.GetSystemMetrics(Win32.SM_CXSCREEN)),
                    Math.Max(600, Win32.GetSystemMetrics(Win32.SM_CYSCREEN)));
                d.Work = d.Bounds;
                list.Add(d);
            }

            int l = int.MaxValue, t = int.MaxValue, r = int.MinValue, b = int.MinValue;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                DisplayInfo d = list[i];
                if (d.Bounds.Left < l) l = d.Bounds.Left;
                if (d.Bounds.Top < t) t = d.Bounds.Top;
                if (d.Bounds.Right > r) r = d.Bounds.Right;
                if (d.Bounds.Bottom > b) b = d.Bounds.Bottom;
                sb.Append(d.Signature).Append('|');
            }
            set.Union = Rectangle.FromLTRB(l, t, r, b);
            set.Signature = sb.ToString();
            return set;
        }

        /// <summary>点是否落在任一显示器上（并集矩形里有显示器覆盖不到的缝隙）。</summary>
        public bool IsVisible(Point p)
        {
            for (int i = 0; i < Displays.Count; i++)
            {
                if (Displays[i].Bounds.Contains(p)) return true;
            }
            return false;
        }

        public bool IsVisible(float x, float y)
        {
            return IsVisible(new Point((int)Math.Round(x), (int)Math.Round(y)));
        }

        public DisplayInfo Find(Point p)
        {
            for (int i = 0; i < Displays.Count; i++)
            {
                if (Displays[i].Bounds.Contains(p)) return Displays[i];
            }
            return Displays.Count > 0 ? Displays[0] : null;
        }

        public DisplayInfo Primary
        {
            get
            {
                for (int i = 0; i < Displays.Count; i++)
                {
                    if (Displays[i].Primary) return Displays[i];
                }
                return Displays.Count > 0 ? Displays[0] : null;
            }
        }

        /// <summary>把点夹回并集矩形内部，留出边距。</summary>
        public Point Clamp(Point p, int margin)
        {
            Rectangle u = Union;
            int x = Math.Max(u.Left + margin, Math.Min(u.Right - margin, p.X));
            int y = Math.Max(u.Top + margin, Math.Min(u.Bottom - margin, p.Y));
            return new Point(x, y);
        }
    }
}
