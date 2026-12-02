using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using CyberFish.Art;
using CyberFish.Native;
using CyberFish.Sim;

namespace CyberFish.UI
{
    /// <summary>
    /// 装饰层：水光、鱼食、粒子、名牌、提示条、投喂光标。
    ///
    /// 为什么要有这一层：`WS_EX_LAYERED` + `UpdateLayeredWindow` 的窗口是按**像素 alpha**
    /// 参与命中测试的 —— alpha 为 0 的像素系统直接跳过（点击落到下面的桌面/浏览器），
    /// alpha 不为 0 的像素就算"点到我们窗口"，此时返回 `HTTRANSPARENT` 只会继续找**同一线程**
    /// 里被覆盖的窗口，跨进程（浏览器/资源管理器）根本收不到点击。
    /// 所以"画了但不想吃点击"的东西必须放进这个 `WS_EX_TRANSPARENT` 的装饰层，
    /// 而交互层（OverlayWindow）只保留真正可点的像素（鱼、菜单、投喂拦截层）。
    /// </summary>
    internal class DecorWindow : LayeredWindow
    {
        private readonly Painter _painter = new Painter();

        public DecorWindow(Rectangle area) : base(true, true)
        {
            PlaceWindow(area);
        }

        public void Render(List<Rectangle> rects, Aquarium aq, OverlayVisual vis,
            RectangleF nameplate, RectangleF hint)
        {
            if (Surface == null) return;
            if (rects == null || rects.Count == 0) return;

            for (int i = 0; i < rects.Count; i++)
            {
                ClearRegion(rects[i]);
            }

            using (Region clip = new Region())
            {
                clip.MakeEmpty();
                for (int i = 0; i < rects.Count; i++)
                {
                    clip.Union(rects[i]);
                }

                Graphics g = G;
                GraphicsState st = g.Save();
                g.SetClip(clip, CombineMode.Replace);
                g.TranslateTransform(-Bounds.X, -Bounds.Y);

                if (vis.WaterLight)
                {
                    DrawWaterLight(g);
                }

                aq.DrawDecor(g, _painter, vis.GlobalAlpha);

                if (nameplate.Width > 0f && vis.Hovered != null)
                {
                    EntityArt.DrawNameplate(g, _painter, vis.Hovered, nameplate, vis.NameplateAlpha);
                }

                if (hint.Width > 0f)
                {
                    EntityArt.DrawHint(g, _painter, vis.HintText, hint, vis.HintAlpha);
                }

                if (vis.FeedMode)
                {
                    EntityArt.DrawFeedCursor(g, _painter, vis.Cursor, vis.Time, 1f);
                }

                g.Restore(st);
            }

            for (int i = 0; i < rects.Count; i++)
            {
                Present(rects[i]);
            }
        }

        private void DrawWaterLight(Graphics g)
        {
            int seed = Bounds.X * 31 + Bounds.Y * 17;
            Random rng = new Random(seed);
            for (int i = 0; i < 7; i++)
            {
                float cx = Bounds.Left + (float)rng.NextDouble() * Bounds.Width;
                float cy = Bounds.Top + (float)rng.NextDouble() * Bounds.Height;
                float rx = 180f + (float)rng.NextDouble() * 320f;
                float ry = 90f + (float)rng.NextDouble() * 150f;
                _painter.Ellipse(g, cx, cy, rx, ry, Color.FromArgb(4, 190, 235, 255));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _painter != null)
            {
                _painter.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
