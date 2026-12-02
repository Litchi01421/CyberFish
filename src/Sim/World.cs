using System;
using System.Collections.Generic;
using System.Drawing;
using CyberFish.Core;
using CyberFish.Native;

namespace CyberFish.Sim
{
    /// <summary>
    /// 鱼可以活动的水域。由参与模拟的显示器工作区组成；相邻显示器之间的小缝隙
    /// （&lt;= GapTolerance 像素）会被“桥接”成水域，鱼就能自由跨屏游动。
    /// 桥接区域可能正好压着任务栏（例如主屏工作区底边 1032 与副屏顶边 1080 之间的 48px）：
    /// 那里**没有叠加层窗口**，所以鱼经过时只是暂时不可见，不会被画到任务栏上、也不会吃点击。
    /// </summary>
    internal class World
    {
        public const float GapTolerance = 60f;
        private const float Probe = 2f;

        public DisplaySet Displays = new DisplaySet();
        public List<DisplayInfo> Active = new List<DisplayInfo>(4);
        public List<Rectangle> WorkAreas = new List<Rectangle>(4);
        public List<Rectangle> Water = new List<Rectangle>(8);
        public Rectangle Union = Rectangle.Empty;

        public void Apply(DisplaySet set)
        {
            Apply(set, null);
        }

        public void Apply(DisplaySet set, List<string> deviceFilter)
        {
            if (set != null && set.Displays.Count > 0) Displays = set;
            Active.Clear();
            WorkAreas.Clear();
            Water.Clear();

            int n = Displays.Displays.Count;
            if (deviceFilter != null && deviceFilter.Count > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    DisplayInfo d = Displays.Displays[i];
                    if (d == null) continue;
                    for (int k = 0; k < deviceFilter.Count; k++)
                    {
                        if (MatchesFilter(d, deviceFilter[k], i))
                        {
                            Active.Add(d);
                            break;
                        }
                    }
                }
            }
            if (Active.Count == 0)
            {
                for (int i = 0; i < n; i++)
                {
                    if (Displays.Displays[i] != null) Active.Add(Displays.Displays[i]);
                }
            }
            if (Active.Count == 0)
            {
                Union = Rectangle.Empty;
                return;
            }

            for (int i = 0; i < Active.Count; i++)
            {
                WorkAreas.Add(Active[i].Work);
                Water.Add(Active[i].Work);
            }
            BuildBridges();

            int left = int.MaxValue;
            int top = int.MaxValue;
            int right = int.MinValue;
            int bottom = int.MinValue;
            for (int i = 0; i < WorkAreas.Count; i++)
            {
                Rectangle r = WorkAreas[i];
                if (r.Left < left) left = r.Left;
                if (r.Top < top) top = r.Top;
                if (r.Right > right) right = r.Right;
                if (r.Bottom > bottom) bottom = r.Bottom;
            }
            Union = Rectangle.FromLTRB(left, top, right, bottom);
        }

        private static bool MatchesFilter(DisplayInfo d, string filter, int index)
        {
            if (string.IsNullOrEmpty(filter)) return false;
            if (filter == d.Device) return true;
            int parsed;
            if (int.TryParse(filter, out parsed) && parsed == index) return true;
            return false;
        }

        private void BuildBridges()
        {
            int n = WorkAreas.Count;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    Rectangle a = WorkAreas[i];
                    Rectangle b = WorkAreas[j];
                    if (a.Right <= b.Left || b.Right <= a.Left)
                    {
                        // 左右分离：在水平缝隙上搭一条桥
                        int x1;
                        int x2;
                        if (a.Right <= b.Left) { x1 = a.Right; x2 = b.Left; }
                        else { x1 = b.Right; x2 = a.Left; }
                        int gap = x2 - x1;
                        int top = Math.Max(a.Top, b.Top);
                        int bottom = Math.Min(a.Bottom, b.Bottom);
                        if (gap > 0 && gap <= (int)GapTolerance && bottom - top > 0)
                        {
                            Water.Add(Rectangle.FromLTRB(x1, top, x2, bottom));
                        }
                    }
                    else if (a.Bottom <= b.Top || b.Bottom <= a.Top)
                    {
                        // 上下分离
                        int y1;
                        int y2;
                        if (a.Bottom <= b.Top) { y1 = a.Bottom; y2 = b.Top; }
                        else { y1 = b.Bottom; y2 = a.Top; }
                        int gap = y2 - y1;
                        int left = Math.Max(a.Left, b.Left);
                        int right = Math.Min(a.Right, b.Right);
                        if (gap > 0 && gap <= (int)GapTolerance && right - left > 0)
                        {
                            Water.Add(Rectangle.FromLTRB(left, y1, right, y2));
                        }
                    }
                }
            }
        }

        // ================= 查询 =================

        public bool Contains(Vec2 p)
        {
            return Contains(p.X, p.Y);
        }

        public bool Contains(float x, float y)
        {
            int ix = (int)Math.Floor(x);
            int iy = (int)Math.Floor(y);
            for (int i = 0; i < Water.Count; i++)
            {
                Rectangle r = Water[i];
                if (ix >= r.Left && ix < r.Right && iy >= r.Top && iy < r.Bottom) return true;
            }
            return false;
        }

        /// <summary>
        /// 返回点所在水域的“真实边界”深度（像素）与朝内法线。经桥接出来的内缝不算边界，
        /// 所以鱼可以越过显示器接缝；而窗口边缘、屏外区域仍然是边界。
        /// </summary>
        public bool BoundaryInfo(Vec2 p, out float depth, out Vec2 inwardNormal)
        {
            depth = 0f;
            inwardNormal = Vec2.Zero;
            int count = Water.Count;
            if (count == 0) return false;

            int ix = (int)Math.Floor(p.X);
            int iy = (int)Math.Floor(p.Y);
            float best = float.MaxValue;
            bool inside = false;

            for (int i = 0; i < count; i++)
            {
                Rectangle r = Water[i];
                if (ix < r.Left || ix >= r.Right || iy < r.Top || iy >= r.Bottom) continue;
                inside = true;

                float d = p.X - r.Left;
                if (!Contains(p.X - Probe, p.Y) && d < best)
                {
                    best = d;
                    depth = d;
                    inwardNormal = new Vec2(1f, 0f);
                }
                d = r.Right - p.X;
                if (!Contains(p.X + Probe, p.Y) && d < best)
                {
                    best = d;
                    depth = d;
                    inwardNormal = new Vec2(-1f, 0f);
                }
                d = p.Y - r.Top;
                if (!Contains(p.X, p.Y - Probe) && d < best)
                {
                    best = d;
                    depth = d;
                    inwardNormal = new Vec2(0f, 1f);
                }
                d = r.Bottom - p.Y;
                if (!Contains(p.X, p.Y + Probe) && d < best)
                {
                    best = d;
                    depth = d;
                    inwardNormal = new Vec2(0f, -1f);
                }
            }

            if (!inside) return false;
            if (best == float.MaxValue)
            {
                depth = 400f;
                inwardNormal = Vec2.Zero;
            }
            return true;
        }

        public bool IsWater(Vec2 p, float radius)
        {
            float depth;
            Vec2 normal;
            if (!BoundaryInfo(p, out depth, out normal)) return false;
            return depth >= radius;
        }

        public bool IsWater(Vec2 p)
        {
            return Contains(p);
        }

        /// <summary>返回离 p 最近的水域内的点（按 radius 内缩，保证鱼完整留在水里）。</summary>
        public Vec2 NearestWater(Vec2 p, float radius)
        {
            if (Water.Count == 0) return p;
            // 已经在"连通水域"内部**且离真实边界至少 radius** 就不要吸附：否则贴着屏幕接缝的鱼
            // 会被按单块屏内缩（x = 接缝 - 半径）一直顶回来，看起来就是鱼永远游不过接缝。
            // 注意这里必须用 radius 判定：只看"中心点在水里"会把半个身子压在边界外的鱼当成合法位置，
            // 碰撞互推之后就会停在桌面上（曾出现鱼中心距底边 2px、半径 47px 的"半出水"）。
            if (IsWater(p, radius)) return p;
            Vec2 best = p;
            float bestSq = float.MaxValue;
            for (int i = 0; i < Water.Count; i++)
            {
                RectangleF r = InsetF(Water[i], radius);
                float x = Mathf.Clamp(p.X, r.Left, r.Right);
                float y = Mathf.Clamp(p.Y, r.Top, r.Bottom);
                float dx = p.X - x;
                float dy = p.Y - y;
                float dsq = dx * dx + dy * dy;
                if (dsq < bestSq)
                {
                    bestSq = dsq;
                    best = new Vec2(x, y);
                }
            }
            return best;
        }

        public float FloorAt(Vec2 p, float radius)
        {
            int ix = (int)Math.Floor(p.X);
            int iy = (int)Math.Floor(p.Y);
            for (int i = 0; i < Water.Count; i++)
            {
                Rectangle r = Water[i];
                if (ix >= r.Left && ix < r.Right && iy >= r.Top && iy < r.Bottom)
                {
                    return r.Bottom - radius;
                }
            }
            if (Union.IsEmpty) return p.Y;
            return Union.Bottom - radius;
        }

        public Vec2 RandomPoint(Random rng, float margin)
        {
            if (Active.Count == 0) return new Vec2(400f, 300f);
            DisplayInfo d = Active[rng.Next(Active.Count)];
            return RandomPointInDisplay(d, rng, margin);
        }

        public Vec2 RandomPointInDisplay(DisplayInfo d, Random rng, float margin)
        {
            if (d == null) return new Vec2(400f, 300f);
            RectangleF r = InsetF(d.Work, margin);
            return new Vec2(r.Left + (float)rng.NextDouble() * r.Width,
                r.Top + (float)rng.NextDouble() * r.Height);
        }

        /// <summary>按区域偏好（左/中/右）与深度偏好（水面/中层/底层）取一个目标点。</summary>
        public Vec2 ZonePoint(DisplayInfo d, Random rng, float margin, int zoneCode, int depthCode)
        {
            if (d == null) return new Vec2(400f, 300f);
            RectangleF r = InsetF(d.Work, margin);
            float zx = 0f;
            if (zoneCode == 1) zx = -1f;
            else if (zoneCode == 3) zx = 1f;
            float px = 0.5f + zx * 0.27f + ((float)rng.NextDouble() - 0.5f) * 0.30f;
            float py;
            if (depthCode == 1) py = 0.10f + (float)rng.NextDouble() * 0.22f;
            else if (depthCode == 2) py = 0.40f + (float)rng.NextDouble() * 0.24f;
            else if (depthCode == 3) py = 0.72f + (float)rng.NextDouble() * 0.20f;
            else py = 0.24f + (float)rng.NextDouble() * 0.52f;
            px = Mathf.Clamp01(px);
            py = Mathf.Clamp01(py);
            return new Vec2(r.Left + r.Width * px, r.Top + r.Height * py);
        }

        /// <summary>
        /// 沿某块屏的任意一条边取点（贴边巡游用）。
        /// 只挑"真正的边界"：如果往边外 4px 还是水，说明那边连着别的屏（或者隔着任务栏缝隙被桥接），
        /// 就不能当贴边目标，否则一屏的鱼会成排挤在接缝上（用户反馈的"全都在接缝处游"）。
        /// </summary>
        public Vec2 EdgePoint(DisplayInfo d, Random rng, float margin)
        {
            return EdgePoint(d, rng, margin, -1);
        }

        /// <summary>
        /// 沿某块屏的任意一条边取点；<paramref name="preferredSide"/> 指定优先尝试的边
        /// （0 左 / 1 右 / 2 上 / 3 下，-1 随机）。优先边不是真边界时自动退回随机边，
        /// 用于保证最左/最右那块屏的外缘一定会有鱼光顾。
        /// </summary>
        public Vec2 EdgePoint(DisplayInfo d, Random rng, float margin, int preferredSide)
        {
            if (d == null) return new Vec2(400f, 300f);
            RectangleF r = InsetF(d.Work, margin);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                int side = attempt == 0 && preferredSide >= 0 ? preferredSide : rng.Next(4);
                float t = 0.08f + (float)rng.NextDouble() * 0.84f;
                Vec2 p;
                Vec2 outward;
                if (side == 0) { p = new Vec2(r.Left, r.Top + r.Height * t); outward = new Vec2(-4f, 0f); }
                else if (side == 1) { p = new Vec2(r.Right, r.Top + r.Height * t); outward = new Vec2(4f, 0f); }
                else if (side == 2) { p = new Vec2(r.Left + r.Width * t, r.Top); outward = new Vec2(0f, -4f); }
                else { p = new Vec2(r.Left + r.Width * t, r.Bottom); outward = new Vec2(0f, 4f); }
                Vec2 outside = p + outward;
                if (!Contains(outside.X, outside.Y)) return p;
            }
            // 这条屏每个方向都被桥接（理论上极罕见）：退回水域中心附近
            return new Vec2(r.Left + r.Width * 0.5f, r.Top + r.Height * 0.5f);
        }

        /// <summary>返回某块屏在该屏活动列表中最靠左/最靠右时推荐优先去的那条"外缘"（-1 无偏好/随机）。</summary>
        public int OuterSidePreference(DisplayInfo d)
        {
            if (d == null || Active.Count < 2) return -1;
            bool leftmost = true;
            bool rightmost = true;
            for (int i = 0; i < Active.Count; i++)
            {
                DisplayInfo o = Active[i];
                if (o == null || o == d) continue;
                if (o.Bounds.Left < d.Bounds.Left) leftmost = false;
                if (o.Bounds.Right > d.Bounds.Right) rightmost = false;
            }
            if (leftmost && !rightmost) return 0;
            if (rightmost && !leftmost) return 1;
            return -1;
        }

        public DisplayInfo DisplayAt(Vec2 p)
        {
            int ix = (int)Math.Floor(p.X);
            int iy = (int)Math.Floor(p.Y);
            for (int i = 0; i < Active.Count; i++)
            {
                Rectangle b = Active[i].Bounds;
                if (ix >= b.Left && ix < b.Right && iy >= b.Top && iy < b.Bottom) return Active[i];
            }
            DisplayInfo best = null;
            float bestSq = float.MaxValue;
            for (int i = 0; i < Active.Count; i++)
            {
                Rectangle b = Active[i].Bounds;
                float cx = Mathf.Clamp(p.X, b.Left, b.Right);
                float cy = Mathf.Clamp(p.Y, b.Top, b.Bottom);
                float dx = p.X - cx;
                float dy = p.Y - cy;
                float dsq = dx * dx + dy * dy;
                if (dsq < bestSq)
                {
                    bestSq = dsq;
                    best = Active[i];
                }
            }
            return best;
        }

        public int IndexOfDisplay(DisplayInfo d)
        {
            if (d == null) return -1;
            for (int i = 0; i < Active.Count; i++)
            {
                if (Active[i] == d) return i;
            }
            return -1;
        }

        public DisplayInfo GetActive(string device, int index)
        {
            if (Active.Count == 0) return null;
            if (!string.IsNullOrEmpty(device))
            {
                for (int i = 0; i < Active.Count; i++)
                {
                    if (Active[i].Device == device) return Active[i];
                }
            }
            if (index < 0) index = 0;
            if (index >= Active.Count) index = (index % Active.Count + Active.Count) % Active.Count;
            return Active[index];
        }

        // ================= 工具 =================

        public static RectangleF InsetF(Rectangle r, float amount)
        {
            float x = r.X + amount;
            float y = r.Y + amount;
            float w = r.Width - amount * 2f;
            float h = r.Height - amount * 2f;
            if (w < 8f)
            {
                x = r.X + (r.Width - 8f) * 0.5f;
                w = 8f;
            }
            if (h < 8f)
            {
                y = r.Y + (r.Height - 8f) * 0.5f;
                h = 8f;
            }
            return new RectangleF(x, y, w, h);
        }

        public static Rectangle Inset(Rectangle r, float amount)
        {
            int a = (int)Math.Round(amount);
            int w = r.Width - a * 2;
            int h = r.Height - a * 2;
            if (w < 8)
            {
                w = 8;
                a = r.Width / 2 - 4;
            }
            if (h < 8)
            {
                h = 8;
                int ay = r.Height / 2 - 4;
                return new Rectangle(r.X + a, r.Y + ay, w, h);
            }
            return new Rectangle(r.X + a, r.Y + a, w, h);
        }
    }
}
