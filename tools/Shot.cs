using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>开发期截图工具：抓取整个虚拟桌面（含负坐标副屏）到 PNG。</summary>
internal static class Shot
{
    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);

    [STAThread]
    private static void Main(string[] args)
    {
        SetProcessDPIAware();

        string outPath = "shot.png";
        int probeX = -1;
        int probeY = -1;
        Rectangle area = SystemInformation.VirtualScreen;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "-o" && i + 1 < args.Length) outPath = args[i + 1];
            else if (args[i] == "-px" && i + 1 < args.Length)
            {
                string[] pp = args[i + 1].Split(',');
                probeX = int.Parse(pp[0]);
                probeY = int.Parse(pp[1]);
            }
            else if (args[i] == "-r" && i + 1 < args.Length)
            {
                string[] parts = args[i + 1].Split(',');
                if (parts.Length == 4)
                {
                    area = new Rectangle(int.Parse(parts[0]), int.Parse(parts[1]),
                        int.Parse(parts[2]), int.Parse(parts[3]));
                }
            }
        }

        using (Bitmap bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(area.Left, area.Top, 0, 0, area.Size, CopyPixelOperation.SourceCopy);
            }
            if (probeX >= 0)
            {
                IntPtr dc = GetDC(IntPtr.Zero);
                uint gp = GetPixel(dc, probeX, probeY);
                Console.WriteLine("GetPixel(screen," + probeX + "," + probeY + ") = #" + gp.ToString("X6"));
                Console.WriteLine("bitmap  (" + probeX + "," + probeY + ") = " +
                                  bmp.GetPixel(probeX - area.Left, probeY - area.Top));
            }
            bmp.Save(outPath, ImageFormat.Png);
        }

        Console.WriteLine("saved " + outPath + "  " + area.Width + "x" + area.Height +
                          " @ " + area.Left + "," + area.Top);
    }
}
