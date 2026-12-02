using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using CyberFish.Art;
using CyberFish.Native;
using CyberFish.Sim;

namespace CyberFish.Core
{
    /// <summary>
    /// 离屏渲染自检：把三种鱼画到一张图里保存成 PNG。
    /// 完全不创建任何窗口，纯开发期使用（--render-test）。
    /// </summary>
    internal static class SelfTest
    {
        public static void RenderSheet(string path)
        {
            int w = 1180;
            int h = 1740;

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;

                    using (LinearGradientBrush bg = new LinearGradientBrush(
                        new Point(0, 0), new Point(0, h),
                        Color.FromArgb(255, 20, 30, 44), Color.FromArgb(255, 7, 11, 19)))
                    {
                        g.FillRectangle(bg, 0, 0, w, h);
                    }

                    using (Painter p = new Painter())
                    {
                        // 全部鱼种：每种三姿态（正向/深度/镜像）
                        for (int i = 0; i < Species.All.Length; i++)
                        {
                            float y = 96f + i * 64f;
                            g.DrawString(Species.All[i].Name, Theme.FontBold(15f),
                                new SolidBrush(Theme.TextHigh), 24f, y - 12f);
                            g.DrawString(Species.All[i].Latin, Theme.FontRegular(10.5f),
                                new SolidBrush(Theme.TextLow), 24f, y + 8f);

                            DrawPose(g, p, Species.All[i], 330f, y, 0.10f, 0.55f, 0f);
                            DrawPose(g, p, Species.All[i], 620f, y, -0.06f, 1.0f, 1.6f);
                            DrawPose(g, p, Species.All[i], 930f, y, 0.05f, 0.15f, 3.1f);
                        }

                        // 食物 + 粒子 + 名牌 + 高亮
                        Food f = new Food();
                        f.Pos = new Vec2(120f, 790f);
                        f.SpawnT = 1f;
                        f.Life = 20f;
                        EntityArt.DrawFood(g, p, f, 1f);

                        Fish named = Make(Species.Koi, 560f, 790f, 0f, 0.8f);
                        named.TailPhase = 1.4f;
                        RectangleF np = EntityArt.NameplateRect(g, named);
                        EntityArt.DrawNameplate(g, p, named, np, 1f);

                        Fish hovered = Make(Species.Betta, 780f, 790f, 0.12f, 0.9f);
                        hovered.TailPhase = 2.2f;
                        FishArt.Draw(g, p, hovered, 1f, true);

                        Fish puffed = Make(Species.Puffer, 960f, 790f, 0f, 0.9f);
                        puffed.Inflate = 1f;
                        FishArt.Draw(g, p, puffed, 1f, false);

                        g.DrawString("CyberFish · render self-test · " + Species.All.Length + " species",
                            Theme.FontRegular(13f), SystemBrushes.ControlLight, 16, 14);

                        // 颜色偏差预览：十鱼种 × {偏冷 -1 / 原色 0 / 偏暖 +1}
                        g.DrawString("颜色偏差 ColorShift · 左偏冷 -1 / 中 原色 0 / 右偏暖 +1",
                            Theme.FontRegular(13f), SystemBrushes.ControlLight, 24, 902);
                        FishArt.DrawTintPreview(g, p, 24, 918);

                        // 朝向自检：8 个航向，验证侧视鱼用镜像+受限俯仰，不再全角度旋转倒立。
                        g.DrawString("朝向俯仰 · 左游镜像 + 受限抬头/低头（背侧始终朝上）",
                            Theme.FontRegular(13f), SystemBrushes.ControlLight, 24, 1510);
                        float[] headings = new float[]
                        {
                            0f, 0.785398f, 1.570796f, 2.356194f,
                            3.141593f, -2.356194f, -1.570796f, -0.785398f
                        };
                        for (int i = 0; i < headings.Length; i++)
                        {
                            float x = 105f + i * 135f;
                            Fish poseFish = Make(Species.Koi, x, 1620f, headings[i], 0.72f);
                            poseFish.Facing = Mathf.Cos(headings[i]) < 0f ? -1f : 1f;
                            poseFish.Tilt = Fish.VisualPitchFor(headings[i], false, false);
                            poseFish.TailPhase = 0.6f + i * 0.35f;
                            FishArt.Draw(g, p, poseFish, 1f, false);
                            string label = (headings[i] * 57.2957795f).ToString("F0") + "°";
                            g.DrawString(label, Theme.FontRegular(11f), SystemBrushes.ControlLight,
                                x - 18f, 1690f);
                        }
                    }
                }

                bmp.Save(path, ImageFormat.Png);
            }

            Console.WriteLine("saved " + path);
        }

        private static void DrawPose(Graphics g, Painter p, SpeciesDef spec, float x, float y,
            float angle, float depth, float phase)
        {
            Fish f = Make(spec, x, y, angle, depth);
            f.TailPhase = 0.7f + phase;
            if (phase > 3f)
            {
                f.Facing = -1f;
                f.Tilt = 0f;
                f.Angle = 0f;
            }
            FishArt.Draw(g, p, f, 1f, false);
        }

        /// <summary>离屏渲染快速面板，检查版式（不创建任何窗口）。</summary>
        public static void RenderPanel(string path)
        {
            App app = new App(false);
            app.Settings = Settings.Load();
            app.AutostartOn = false;

            string dir = System.IO.Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir)) dir = ".";

            using (UI.QuickPanel panel = new UI.QuickPanel(app))
            using (Bitmap bmp = new Bitmap(UI.QuickPanel.PanelWidth, UI.QuickPanel.PanelHeight,
                       PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    g.Clear(Color.FromArgb(255, 26, 34, 46));
                    panel.DrawContent(g);
                }
                bmp.Save(path, ImageFormat.Png);

                // 矮屏自适应：1366x768（工作区 1366x728）下的缩放版式
                Rectangle smallWork = new Rectangle(0, 0, 1366, 728);
                float ss = UI.QuickPanel.FitScale(smallWork);
                int sw = (int)Math.Round(UI.QuickPanel.PanelWidth * ss);
                int sh = (int)Math.Round(UI.QuickPanel.PanelHeight * ss);
                using (Bitmap sb = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics sg = Graphics.FromImage(sb))
                    {
                        sg.SmoothingMode = SmoothingMode.AntiAlias;
                        sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        sg.TextRenderingHint = TextRenderingHint.AntiAlias;
                        sg.Clear(Color.FromArgb(255, 26, 34, 46));
                        panel.DrawContentScaled(sg, ss);
                    }
                    sb.Save(System.IO.Path.Combine(dir, "panel_small.png"), ImageFormat.Png);
                }
                Log.Write("面板自检：scale=" + ss.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                          + " small=" + sw + "x" + sh);
            }
        }

        /// <summary>在完全透明的画布上画一条鱼，检查 alpha 是否正确写入。</summary>
        public static void AlphaProbe(string path)
        {
            int w = 240;
            int h = 160;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.Clear(Color.FromArgb(0, 0, 0, 0));

                    using (Painter p = new Painter())
                    {
                        Fish f = Make(Species.Koi, 120f, 80f, 0f, 0.9f);
                        FishArt.Draw(g, p, f, 1f, false);
                    }
                }

                sb.AppendLine("center(120,80) = " + bmp.GetPixel(120, 80));
                sb.AppendLine("body(100,78)  = " + bmp.GetPixel(100, 78));
                sb.AppendLine("corner(5,5)   = " + bmp.GetPixel(5, 5));

                // 读原始预乘字节
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppPArgb);
                byte[] raw = new byte[w * h * 4];
                System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, raw, 0, raw.Length);
                bmp.UnlockBits(bd);
                int i = (80 * w + 120) * 4;
                sb.AppendLine("raw(120,80) BGRA = " + raw[i] + "," + raw[i + 1] + "," + raw[i + 2] + "," + raw[i + 3]);

                bmp.Save(path, ImageFormat.Png);
            }

            System.IO.File.WriteAllText(path + ".txt", sb.ToString());
        }

        private static void DrawRow(Graphics g, Painter p, SpeciesDef spec, float alpha, float y, float scale)
        {
            float[] angles = new float[] { 0f, 0.18f, -0.16f };
            float[] phases = new float[] { 0f, 1.4f, 2.9f };
            float[] depths = new float[] { 0.25f, 0.62f, 1.0f };

            for (int i = 0; i < 3; i++)
            {
                Fish f = Make(spec, 150f + i * 250f, y, angles[i], depths[i]);
                f.TailPhase = phases[i];
                FishArt.Draw(g, p, f, alpha, i == 2);
            }
        }

        /// <summary>
        /// 性能台架：模拟 6/24/48/99 条鱼的负载，测 Update、脏矩形收集、局部重绘、整屏重绘的单帧耗时，
        /// 并顺带断言所有鱼都在水域内、99 条鱼的名字唯一。结果同时写日志与 path 文本文件（--bench）。
        /// </summary>
        public static void Bench(string path, int frames)
        {
            if (frames < 20) frames = 20;
            const int warmup = 20;

            DisplaySet displays = DisplaySet.Query();
            int width = displays.Union.Width > 0 ? displays.Union.Width : 1920;
            int height = displays.Union.Height > 0 ? displays.Union.Height : 1080;
            Rectangle view = new Rectangle(0, 0, width, height);

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine("CyberFish bench " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("union=" + width + "x" + height + " displays=" + displays.Displays.Count +
                          " frames=" + frames);
            sb.AppendLine("load  update  dirty   partial full    rects dirtyArea inWater names");

            int[] loads = new int[] { 6, 24, 48, 99 };

            using (Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (Painter p = new Painter())
                    {
                        for (int li = 0; li < loads.Length; li++)
                        {
                            BenchLoad(g, p, displays, view, loads[li], frames, warmup, sb);
                        }
                    }
                }
            }

            string text = sb.ToString();
            Log.Write(text);
            try { System.IO.File.WriteAllText(path, text, System.Text.Encoding.UTF8); }
            catch (Exception) { }
            Console.WriteLine(text);
        }

        private static void BenchLoad(Graphics g, Painter painter, DisplaySet displays, Rectangle view,
            int count, int frames, int warmup, System.Text.StringBuilder sb)
        {
            Aquarium aq = new Aquarium();
            aq.ApplyDisplays(displays);

            Settings settings = new Settings();
            settings.SpeedScale = 1.0;
            settings.Curious = true;
            settings.FishCount = count;
            settings.Normalize();

            aq.SyncFish(count, "koi", settings);

            List<Rectangle> dirty = new List<Rectangle>();
            Vec2 cursor = new Vec2(view.Width * 0.5f, view.Height * 0.5f);
            double perMs = 1000.0 / Stopwatch.Frequency;

            double updateTotal = 0, dirtyTotal = 0, partialTotal = 0, fullTotal = 0;
            long areaTotal = 0;
            int rectTotal = 0;
            int measured = 0;

            for (int i = 0; i < warmup + frames; i++)
            {
                float t = i * 0.05f;
                cursor.X = view.Width * 0.5f + (float)Math.Cos(t) * view.Width * 0.3f;
                cursor.Y = view.Height * 0.5f + (float)Math.Sin(t * 0.8f) * view.Height * 0.25f;

                long t0 = Stopwatch.GetTimestamp();
                aq.Update(1f / 60f, settings, cursor, true, 0.5f, 1.5f, false);
                long t1 = Stopwatch.GetTimestamp();
                aq.CollectDirty(dirty, 8);
                long t2 = Stopwatch.GetTimestamp();

                // 模拟真实整帧：逐个脏矩形裁剪清空，再按脏区并集绘制
                int area = 0;
                Rectangle cull = Rectangle.Empty;
                g.ResetClip();
                for (int d = 0; d < dirty.Count; d++)
                {
                    Rectangle r = Rectangle.Intersect(dirty[d], view);
                    if (r.Width <= 0 || r.Height <= 0) continue;
                    g.SetClip(r);
                    g.Clear(Color.Transparent);
                    area += r.Width * r.Height;
                    cull = cull.IsEmpty ? r : Rectangle.Union(cull, r);
                }
                if (!cull.IsEmpty)
                {
                    g.ResetClip();
                    g.SetClip(cull);
                    aq.DrawFish(g, painter, cull, 1f, null, null);
                    aq.DrawDecor(g, painter, 1f);
                }
                long t3 = Stopwatch.GetTimestamp();

                g.ResetClip();
                g.Clear(Color.Transparent);
                aq.DrawFish(g, painter, view, 1f, null, null);
                aq.DrawDecor(g, painter, 1f);
                long t4 = Stopwatch.GetTimestamp();

                if (i >= warmup)
                {
                    updateTotal += (t1 - t0) * perMs;
                    dirtyTotal += (t2 - t1) * perMs;
                    partialTotal += (t3 - t2) * perMs;
                    fullTotal += (t4 - t3) * perMs;
                    areaTotal += area;
                    rectTotal += dirty.Count;
                    measured++;
                }
            }

            int inWater = 0;
            HashSet<string> names = new HashSet<string>();
            for (int i = 0; i < aq.Fish.Count; i++)
            {
                Fish f = aq.Fish[i];
                if (aq.World.IsWater(f.Pos, f.Radius)) inWater++;
                names.Add(f.Name);
            }

            double areaPct = 100.0 * areaTotal / (double)measured / (view.Width * (double)view.Height);
            sb.AppendLine(string.Format(
                "{0,-5} {1,6:0.000} {2,6:0.000} {3,7:0.000} {4,6:0.000} {5,5:0.0} {6,8:0.0}% {7,6} {8,5}",
                count,
                updateTotal / measured,
                dirtyTotal / measured,
                partialTotal / measured,
                fullTotal / measured,
                rectTotal / (double)measured,
                areaPct,
                inWater,
                names.Count));
        }

        /// <summary>
        /// 亮色桌面适配检查：同一批鱼分别画在冷白与暖米色壁纸上，
        /// 检查浅色/白色桌面下鱼身轮廓、眼睛、名牌对比度是否仍然清晰（--light-test）。
        /// </summary>
        public static void LightProbe(string path)
        {
            int w = 980;
            int h = 764;
            int rowH = 66;

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    g.Clear(Color.FromArgb(255, 26, 34, 46));

                    // 左半：冷白壁纸；右半：暖米色壁纸（两种最常见的亮色桌面）
                    using (LinearGradientBrush lb = new LinearGradientBrush(
                        new Point(0, 0), new Point(0, h),
                        Color.FromArgb(255, 246, 247, 250), Color.FromArgb(255, 221, 228, 237)))
                    {
                        g.FillRectangle(lb, 0, 0, w / 2, h);
                    }
                    using (LinearGradientBrush rb = new LinearGradientBrush(
                        new Point(w / 2, 0), new Point(w / 2, h),
                        Color.FromArgb(255, 245, 237, 224), Color.FromArgb(255, 227, 211, 188)))
                    {
                        g.FillRectangle(rb, w / 2, 0, w / 2, h);
                    }

                    using (SolidBrush label = new SolidBrush(Color.FromArgb(255, 66, 78, 92)))
                    using (Painter p = new Painter())
                    {
                        for (int i = 0; i < Species.All.Length; i++)
                        {
                            float y = 52f + i * rowH;
                            DrawPose(g, p, Species.All[i], 250f, y, 0.04f, 0.62f, i * 0.7f);
                            DrawPose(g, p, Species.All[i], 730f, y, -0.04f, 0.62f, i * 0.7f + 1.1f);
                            g.DrawString(Species.All[i].Name, Theme.FontBold(12f), label, 12f, y - 8f);
                        }

                        // 名牌在浅色桌面上的对比度
                        Fish named = Make(Species.Koi, 250f, 52f + 10 * rowH + 10f, 0f, 0.8f);
                        RectangleF np = EntityArt.NameplateRect(g, named);
                        EntityArt.DrawNameplate(g, p, named, np, 1f);

                        g.DrawString("浅色桌面适配：鱼身轮廓 / 眼睛 / 名牌是否清晰？",
                            Theme.FontRegular(12.5f), label, 12f, h - 28f);
                    }
                }

                bmp.Save(path, ImageFormat.Png);
            }
            Console.WriteLine("saved " + path);
        }

        /// <summary>
        /// README 横幅：1200x400 深色水族箱，几条鱼以大尺寸画出（--hero-test）。
        /// </summary>
        public static void HeroProbe(string path)
        {
            int w = 1200;
            int h = 400;

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                    using (LinearGradientBrush bg = new LinearGradientBrush(
                        new Point(0, 0), new Point(0, h),
                        Color.FromArgb(255, 17, 27, 41), Color.FromArgb(255, 7, 11, 19)))
                    {
                        g.FillRectangle(bg, 0, 0, w, h);
                    }

                    // 水光：整幅纵向青色薄雾 + 底部暗角（渐变轴覆盖整个画面，不会出现交界线）
                    using (LinearGradientBrush sheen = new LinearGradientBrush(
                        new Point(0, 0), new Point(0, h),
                        Color.FromArgb(13, Theme.Accent), Color.FromArgb(0, Theme.Accent)))
                    {
                        g.FillRectangle(sheen, 0, 0, w, h);
                    }
                    using (LinearGradientBrush vignette = new LinearGradientBrush(
                        new Point(0, h), new Point(0, 0),
                        Color.FromArgb(58, 2, 5, 9), Color.FromArgb(0, 2, 5, 9)))
                    {
                        g.FillRectangle(vignette, 0, 0, w, h);
                    }
                    using (SolidBrush wave = new SolidBrush(Color.FromArgb(9, Theme.AccentSoft)))
                    {
                        g.FillRectangle(wave, 0, h * 0.80f, w, 1f);
                        g.FillRectangle(wave, 0, h * 0.92f, w, 1f);
                    }

                    using (Painter p = new Painter())
                    {
                        DrawFishScaled(g, p, Species.Koi, 250f, 168f, 0.05f, 1.0f, 2.05f, 0.4f);
                        DrawFishScaled(g, p, Species.Neon, 640f, 104f, -0.04f, 0.9f, 1.75f, 1.3f);
                        DrawFishScaled(g, p, Species.Mecha, 430f, 292f, 0.02f, 0.95f, 1.7f, 2.2f);
                        DrawFishScaled(g, p, Species.Betta, 930f, 132f, -0.08f, 1.0f, 2.35f, 0.9f);
                        DrawFishScaled(g, p, Species.Eel, 880f, 330f, 0.03f, 1.0f, 1.55f, 2.8f);
                        DrawFishScaled(g, p, Species.Guppy, 1112f, 258f, -0.02f, 0.8f, 1.6f, 1.7f);

                        // 气泡与爱心点缀
                        using (SolidBrush bub = new SolidBrush(Color.FromArgb(60, Theme.AccentSoft)))
                        {
                            g.FillEllipse(bub, 520f, 250f, 7f, 7f);
                            g.FillEllipse(bub, 548f, 222f, 4f, 4f);
                            g.FillEllipse(bub, 760f, 300f, 5f, 5f);
                        }
                    }
                }

                bmp.Save(path, ImageFormat.Png);
            }
            Console.WriteLine("saved " + path);
        }

        /// <summary>以 (x,y) 为中心、按 scale 放大画出任意鱼种（用于 README 横幅）。</summary>
        private static void DrawFishScaled(Graphics g, Painter p, SpeciesDef spec, float x, float y,
            float angle, float depth, float scale, float tailPhase)
        {
            Fish f = Make(spec, x, y, angle, depth);
            f.TailPhase = tailPhase;

            GraphicsState st = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(-x, -y);
            FishArt.Draw(g, p, f, 1f, false);
            g.Restore(st);
        }

        private static Fish Make(SpeciesDef spec, float x, float y, float angle, float depth)
        {
            Fish f = new Fish();
            f.Spec = spec;
            f.Pos = new Vec2(x, y);
            f.Angle = angle;
            f.Tilt = angle;
            f.Facing = 1f;
            f.Depth = depth;
            f.DepthTarget = depth;
            f.TailPhase = 0.7f;
            f.TailAmp = 1f;
            f.BlinkPhase = 1f;
            f.EyeX = 0.5f;
            f.EyeY = -0.2f;
            f.Name = "赤鳞";
            return f;
        }
    }
}
