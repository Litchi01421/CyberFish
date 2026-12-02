using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using CyberFish.Core;

namespace CyberFish.Art
{
    /// <summary>
    /// GDI+ 绘制助手。刻意只保留少量复用的 Brush/Pen 实例并就地改颜色，
    /// 避免每帧 new 出大量 GDI+ 对象（这是桌宠类应用最主要的 GC 与句柄压力来源）。
    /// </summary>
    internal sealed class Painter : IDisposable
    {
        private readonly SolidBrush _brush = new SolidBrush(Color.White);
        private readonly Pen _pen = new Pen(Color.White, 1f);
        private readonly Pen _penThin = new Pen(Color.White, 1f);
        private readonly GraphicsPath _scratch = new GraphicsPath();
        private readonly StringFormat _sf = new StringFormat(StringFormatFlags.NoWrap);

        public SolidBrush Brush
        {
            get { return _brush; }
        }

        public Pen Pen
        {
            get { return _pen; }
        }

        public void Fill(Graphics g, GraphicsPath path, Color c)
        {
            _brush.Color = c;
            g.FillPath(_brush, path);
        }

        public void Fill(Graphics g, GraphicsPath path, Brush brush)
        {
            g.FillPath(brush, path);
        }

        public void Stroke(Graphics g, GraphicsPath path, Color c, float width)
        {
            _pen.Color = c;
            _pen.Width = width;
            _pen.LineJoin = LineJoin.Round;
            g.DrawPath(_pen, path);
        }

        public void StrokeThin(Graphics g, GraphicsPath path, Color c, float width)
        {
            _penThin.Color = c;
            _penThin.Width = width;
            _penThin.LineJoin = LineJoin.Round;
            g.DrawPath(_penThin, path);
        }

        public void Ellipse(Graphics g, float cx, float cy, float rx, float ry, Color c)
        {
            _brush.Color = c;
            g.FillEllipse(_brush, cx - rx, cy - ry, rx * 2f, ry * 2f);
        }

        public void EllipseStroke(Graphics g, float cx, float cy, float rx, float ry, Color c, float w)
        {
            _pen.Color = c;
            _pen.Width = w;
            g.DrawEllipse(_pen, cx - rx, cy - ry, rx * 2f, ry * 2f);
        }

        public void Dot(Graphics g, float cx, float cy, float r, Color c)
        {
            _brush.Color = c;
            g.FillEllipse(_brush, cx - r, cy - r, r * 2f, r * 2f);
        }

        public void Rect(Graphics g, RectangleF r, Color c)
        {
            _brush.Color = c;
            g.FillRectangle(_brush, r);
        }

        public void Line(Graphics g, float x1, float y1, float x2, float y2, Color c, float w)
        {
            _pen.Color = c;
            _pen.Width = w;
            _pen.StartCap = LineCap.Round;
            _pen.EndCap = LineCap.Round;
            g.DrawLine(_pen, x1, y1, x2, y2);
            _pen.StartCap = LineCap.Flat;
            _pen.EndCap = LineCap.Flat;
        }

        public void Polygon(Graphics g, PointF[] pts, Color c)
        {
            _brush.Color = c;
            g.FillPolygon(_brush, pts);
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.Left, r.Top, d, d, 180f, 90f);
            p.AddArc(r.Right - d, r.Top, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }

        public void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            _scratch.Reset();
            using (GraphicsPath p = RoundRect(r, radius))
            {
                _brush.Color = c;
                g.FillPath(_brush, p);
            }
        }

        public void StrokeRound(Graphics g, RectangleF r, float radius, Color c, float w)
        {
            using (GraphicsPath p = RoundRect(r, radius))
            {
                _pen.Color = c;
                _pen.Width = w;
                g.DrawPath(_pen, p);
            }
        }

        public void Text(Graphics g, string text, Font font, Color c, float x, float y, StringAlignment h,
            StringAlignment v)
        {
            _brush.Color = c;
            _sf.Alignment = h;
            _sf.LineAlignment = v;
            g.DrawString(text, font, _brush, x, y, _sf);
        }

        /// <summary>带宽度约束的居中排版（用于面板里需要省略号的长文本）。</summary>
        public void TextIn(Graphics g, string text, Font font, Color c, RectangleF box, StringAlignment h,
            StringAlignment v)
        {
            _brush.Color = c;
            _sf.Alignment = h;
            _sf.LineAlignment = v;
            _sf.Trimming = StringTrimming.EllipsisCharacter;
            g.DrawString(text, font, _brush, box, _sf);
            _sf.Trimming = StringTrimming.None;
        }

        public void TextLeft(Graphics g, string text, Font font, Color c, float x, float y)
        {
            Text(g, text, font, c, x, y, StringAlignment.Near, StringAlignment.Center);
        }

        public void TextRight(Graphics g, string text, Font font, Color c, float x, float y)
        {
            Text(g, text, font, c, x, y, StringAlignment.Far, StringAlignment.Center);
        }

        public void TextCenter(Graphics g, string text, Font font, Color c, float x, float y)
        {
            Text(g, text, font, c, x, y, StringAlignment.Center, StringAlignment.Center);
        }

        /// <summary>用几条同心描边模拟柔和辉光，比 PathGradientBrush 快得多。</summary>
        public void Glow(Graphics g, GraphicsPath path, Color color, float baseWidth, int layers, float baseAlpha)
        {
            for (int i = layers; i >= 1; i--)
            {
                float t = (float)i / layers;
                float w = baseWidth * (0.6f + t * 1.9f);
                int a = (int)(baseAlpha * (1f - t * 0.72f));
                if (a <= 1) continue;
                _pen.Color = Color.FromArgb(a, color.R, color.G, color.B);
                _pen.Width = w;
                _pen.LineJoin = LineJoin.Round;
                g.DrawPath(_pen, path);
            }
        }

        public void Dispose()
        {
            _brush.Dispose();
            _pen.Dispose();
            _penThin.Dispose();
            _scratch.Dispose();
            _sf.Dispose();
        }
    }
}
