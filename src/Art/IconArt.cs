using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using CyberFish.Core;
using CyberFish.Native;

namespace CyberFish.Art
{
    /// <summary>托盘图标：一条极简的鱼。运行时矢量绘制，不依赖外部图片。</summary>
    internal static class IconArt
    {
        public static Bitmap CreateBitmap(int size, Color bodyHi, Color bodyLo, Color fin)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float s = size;
                float cy = 0.50f * s;
                float rx = 0.285f * s;
                float ry = 0.225f * s;
                float cx = 0.485f * s;

                // 尾鳍
                using (GraphicsPath tail = new GraphicsPath())
                {
                    tail.AddPolygon(new PointF[]
                    {
                        new PointF(0.245f * s, cy),
                        new PointF(0.030f * s, cy - 0.245f * s),
                        new PointF(0.085f * s, cy),
                        new PointF(0.030f * s, cy + 0.245f * s)
                    });
                    using (SolidBrush b = new SolidBrush(fin))
                    {
                        g.FillPath(b, tail);
                    }
                }

                // 身体
                using (GraphicsPath body = new GraphicsPath())
                {
                    body.AddEllipse(cx - rx, cy - ry, rx * 2f, ry * 2f);
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new PointF(0f, cy - ry), new PointF(0f, cy + ry), bodyLo, bodyHi))
                    {
                        g.FillPath(b, body);
                    }
                }

                // 眼睛
                float er = Math.Max(1.15f, 0.052f * s);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(250, 12, 20, 30)))
                {
                    g.FillEllipse(b, cx + 0.105f * s - er, cy - 0.045f * s - er, er * 2f, er * 2f);
                }
                if (size >= 24)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
                    {
                        g.FillEllipse(b, cx + 0.105f * s - er * 0.5f, cy - 0.045f * s - er * 0.85f,
                            er * 0.72f, er * 0.72f);
                    }
                }
            }
            return bmp;
        }

        /// <summary>创建托盘 Icon。调用方负责 Dispose。</summary>
        public static Icon CreateIcon(int size)
        {
            using (Bitmap bmp = CreateBitmap(size, Theme.NeonBody, Theme.NeonBodyDark, Theme.NeonStripe))
            {
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    Win32.DestroyIcon(h);
                }
            }
        }
    }
}
