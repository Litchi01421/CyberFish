using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using CyberFish.Core;
using CyberFish.Sim;

namespace CyberFish.Art
{
    /// <summary>食物、粒子、名牌、引导条等「非鱼」元素的绘制。</summary>
    internal static class EntityArt
    {
        private static readonly PointF[] Tri = new PointF[3];
        private static readonly Dictionary<string, SizeF> MeasureCache = new Dictionary<string, SizeF>();

        // ------------------------------------------------------------------
        // 食物
        // ------------------------------------------------------------------

        public static void DrawFood(Graphics g, Painter p, Food f, float globalAlpha)
        {
            float a = f.Alpha * globalAlpha;
            if (a <= 0.02f) return;

            float r = f.Radius * (0.55f + 0.45f * f.SpawnT);
            Color core = Color.FromArgb(255, 255, 198, 98);

            p.Dot(g, f.Pos.X, f.Pos.Y, r * 2.9f, Theme.A(Theme.Amber, (int)(a * 22f)));
            p.Dot(g, f.Pos.X, f.Pos.Y, r * 1.7f, Theme.A(Theme.Amber, (int)(a * 48f)));
            p.Dot(g, f.Pos.X, f.Pos.Y, r, Theme.A(core, (int)(a * 252f)));
            p.Dot(g, f.Pos.X - r * 0.30f, f.Pos.Y - r * 0.34f, r * 0.36f, Theme.A(Color.White, (int)(a * 215f)));
        }

        // ------------------------------------------------------------------
        // 粒子
        // ------------------------------------------------------------------

        public static void DrawParticles(Graphics g, Painter p, List<Particle> items, float globalAlpha)
        {
            for (int i = 0; i < items.Count; i++)
            {
                Particle pt = items[i];
                float a = pt.Alpha * globalAlpha;
                if (a <= 0.02f) continue;
                int ai = (int)(a * 255f);

                switch (pt.Kind)
                {
                    case ParticleKind.Heart:
                        DrawHeart(g, p, pt, ai);
                        break;

                    case ParticleKind.Bubble:
                        p.EllipseStroke(g, pt.Pos.X, pt.Pos.Y, pt.Size, pt.Size,
                            Theme.A(Color.FromArgb(255, 196, 238, 255), (int)(ai * 0.75f)), 1.1f);
                        p.Dot(g, pt.Pos.X - pt.Size * 0.32f, pt.Pos.Y - pt.Size * 0.34f, pt.Size * 0.28f,
                            Theme.A(Color.White, (int)(ai * 0.8f)));
                        break;

                    case ParticleKind.Spark:
                        p.Dot(g, pt.Pos.X, pt.Pos.Y, pt.Size, Theme.A(pt.Color, ai));
                        break;

                    case ParticleKind.Exclaim:
                        p.TextCenter(g, "!", Theme.FontBold(pt.Size), Theme.A(pt.Color, ai), pt.Pos.X, pt.Pos.Y);
                        break;

                    case ParticleKind.Ring:
                    {
                        float t = pt.T01;
                        float r = pt.Size * (0.35f + t * 1.25f);
                        p.EllipseStroke(g, pt.Pos.X, pt.Pos.Y, r, r, Theme.A(pt.Color, (int)(ai * 0.6f)), 1.6f);
                        break;
                    }

                    case ParticleKind.Crumb:
                        p.Dot(g, pt.Pos.X, pt.Pos.Y, pt.Size, Theme.A(pt.Color, ai));
                        break;
                }
            }
        }

        private static void DrawHeart(Graphics g, Painter p, Particle pt, int alpha)
        {
            float r = pt.Size * (0.75f + pt.T01 * 0.45f);
            float cx = pt.Pos.X;
            float cy = pt.Pos.Y;
            Color c = Theme.A(pt.Color, alpha);

            p.Dot(g, cx - r * 0.40f, cy - r * 0.26f, r * 0.54f, c);
            p.Dot(g, cx + r * 0.40f, cy - r * 0.26f, r * 0.54f, c);

            Tri[0] = new PointF(cx - r * 0.92f, cy - r * 0.04f);
            Tri[1] = new PointF(cx + r * 0.92f, cy - r * 0.04f);
            Tri[2] = new PointF(cx, cy + r * 0.98f);
            p.Polygon(g, Tri, c);
        }

        // ------------------------------------------------------------------
        // 名牌
        // ------------------------------------------------------------------

        public static RectangleF NameplateRect(Graphics g, Fish f)
        {
            string title = f.Name;
            string mood = f.MoodLabel;
            SizeF s1 = Measure(g, title, Theme.FontBold(13));
            SizeF s2 = Measure(g, mood, Theme.FontRegular(11));

            float padX = 11f;
            float gap = 7f;
            float w = padX * 2f + s1.Width + gap + s2.Width;
            float h = 27f;

            float L = f.Spec.ScaledLength(f.Depth);
            float x = f.Pos.X - w * 0.5f;
            float y = f.Pos.Y - L * 0.62f - h - 8f;
            return new RectangleF(x, y, w, h);
        }

        public static void DrawNameplate(Graphics g, Painter p, Fish f, RectangleF box, float alpha)
        {
            if (alpha <= 0.02f) return;
            int ai = (int)(alpha * 255f);

            p.FillRound(g, box, box.Height * 0.5f, Theme.A(Theme.InkDeep, (int)(ai * 0.86f)));
            p.StrokeRound(g, box, box.Height * 0.5f, Theme.A(Theme.Accent, (int)(ai * 0.32f)), 1f);

            float cy = box.Top + box.Height * 0.5f;
            float x = box.Left + 11f;
            p.Text(g, f.Name, Theme.FontBold(13), Theme.A(Theme.TextHigh, ai), x, cy,
                StringAlignment.Near, StringAlignment.Center);

            SizeF s1 = Measure(g, f.Name, Theme.FontBold(13));
            p.Text(g, f.MoodLabel, Theme.FontRegular(11), Theme.A(Theme.TextMid, (int)(ai * 0.9f)),
                x + s1.Width + 7f, cy, StringAlignment.Near, StringAlignment.Center);
        }

        private static SizeF Measure(Graphics g, string text, Font font)
        {
            string key = text + "|" + font.Size.ToString("0.#");
            SizeF s;
            if (MeasureCache.TryGetValue(key, out s)) return s;
            s = g.MeasureString(text, font);
            if (MeasureCache.Count > 220) MeasureCache.Clear();
            MeasureCache[key] = s;
            return s;
        }

        // ------------------------------------------------------------------
        // 投喂模式光标
        // ------------------------------------------------------------------

        public static void DrawFeedCursor(Graphics g, Painter p, Point cursor, float pulse, float alpha)
        {
            float r = 7f + (float)Math.Sin(pulse * 3.4f) * 1.2f;
            int ai = (int)(alpha * 255f);

            p.EllipseStroke(g, cursor.X, cursor.Y + 16f, 13f + (float)Math.Sin(pulse * 2.2f) * 2f,
                13f + (float)Math.Sin(pulse * 2.2f) * 2f, Theme.A(Theme.Amber, (int)(ai * 0.30f)), 1.4f);
            p.Dot(g, cursor.X, cursor.Y + 16f, r * 2.3f, Theme.A(Theme.Amber, (int)(ai * 0.20f)));
            p.Dot(g, cursor.X, cursor.Y + 16f, r, Theme.A(Color.FromArgb(255, 255, 198, 98), (int)(ai * 0.96f)));
            p.Dot(g, cursor.X - r * 0.3f, cursor.Y + 16f - r * 0.34f, r * 0.36f,
                Theme.A(Color.White, (int)(ai * 0.8f)));

            string tip = "点击投放鱼食 · 右键或 Esc 退出";
            SizeF ts = Measure(g, tip, Theme.FontRegular(11.5f));
            RectangleF box = new RectangleF(cursor.X - ts.Width * 0.5f - 12f, cursor.Y + 40f,
                ts.Width + 24f, 24f);
            p.FillRound(g, box, 12f, Theme.A(Theme.InkDeep, (int)(ai * 0.82f)));
            p.StrokeRound(g, box, 12f, Theme.A(Theme.Amber, (int)(ai * 0.26f)), 1f);
            p.TextCenter(g, tip, Theme.FontRegular(11.5f), Theme.A(Theme.TextMid, ai),
                box.Left + box.Width * 0.5f, box.Top + box.Height * 0.5f);
        }

        // ------------------------------------------------------------------
        // 首次引导条
        // ------------------------------------------------------------------

        public static RectangleF HintRect(Graphics g, string text, Rectangle screen)
        {
            SizeF s = Measure(g, text, Theme.FontRegular(12.5f));
            float w = s.Width + 46f;
            float h = 40f;
            float x = screen.Left + (screen.Width - w) * 0.5f;
            float y = screen.Bottom - h - 92f;
            return new RectangleF(x, y, w, h);
        }

        public static void DrawHint(Graphics g, Painter p, string text, RectangleF box, float alpha)
        {
            if (alpha <= 0.02f) return;
            int ai = (int)(alpha * 255f);

            p.FillRound(g, box, 12f, Theme.A(Theme.InkDeep, (int)(ai * 0.90f)));
            p.StrokeRound(g, box, 12f, Theme.A(Theme.Accent, (int)(ai * 0.34f)), 1f);

            float cy = box.Top + box.Height * 0.5f;
            p.Dot(g, box.Left + 22f, cy, 3.4f, Theme.A(Theme.Accent, ai));
            p.Text(g, text, Theme.FontRegular(12.5f), Theme.A(Theme.TextHigh, ai),
                box.Left + 34f, cy, StringAlignment.Near, StringAlignment.Center);
        }
    }
}
