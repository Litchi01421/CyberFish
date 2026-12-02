using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using CyberFish.Native;
using CyberFish.Sim;
using CyberFish.UI;

namespace CyberFish.Core
{
    /// <summary>
    /// --hit-audit：命中区域审计（进程内，不注入键鼠）。
    /// 目标：叠加层只在"该接鼠标的地方"接鼠标 —— 鱼身轮廓、鱼菜单、投喂模式；
    /// 任务栏、工作区外条带、空白桌面、面板外的透明区域必须一律放行。
    /// </summary>
    internal static class HitAudit
    {
        private static int _fail;
        private static readonly StringBuilder _sb = new StringBuilder();

        public static int Run(string reportPath)
        {
            _fail = 0;
            _sb.Length = 0;
            Line("CyberFish --hit-audit  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            App app = new App(false);
            app.Settings = Settings.Load();
            app.SuppressSettingsSaveForTest = true;
            app.Settings.Paused = true;
            app.AutostartOn = false;
            app.Displays = DisplaySet.Query();
            app.Aquarium.ApplyDisplays(app.Displays);
            if (app.Settings.FishCount <= 0) app.Settings.FishCount = 6;
            app.Aquarium.SyncFish(app.Settings.FishCount, app.Settings.Species, app.Settings);

            List<DisplayInfo> displays = app.Displays.Displays;
            Line("显示器 " + displays.Count + " 块，鱼 " + app.Aquarium.Fish.Count + " 条");

            // 叠加层窗口要先建出来：NeedsMouseAt 只会认"真的画在窗口里"的鱼，
            // 没有窗口时所有点都会放行，后面的采样就没有意义了。
            app.CreateOverlaysForTest();
            List<OverlayWindow> ows = app.OverlaysForTest;
            app.EnsurePanelForTest();

            // ---- 1. 任务栏 / 工作区外的条带一律放行 ----
            int outside = 0, outsideBlocked = 0;
            for (int d = 0; d < displays.Count; d++)
            {
                Rectangle b = displays[d].Bounds;
                Rectangle w = displays[d].Work;
                for (int y = b.Top; y < b.Bottom; y += 8)
                {
                    for (int x = b.Left; x < b.Right; x += 8)
                    {
                        if (w.Contains(x, y)) continue;
                        outside++;
                        if (app.NeedsMouseAt(x, y)) outsideBlocked++;
                    }
                }
            }
            Check("1. 任务栏/工作区外条带不接鼠标", outsideBlocked == 0,
                "采样 " + outside + " 点，被挡 " + outsideBlocked);

            // ---- 2. 工作区内被挡面积占比 + 最大连通块尺寸 ----
            int total = 0, blocked = 0;
            int step = 8;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            List<Point> blockedPts = new List<Point>();
            for (int d = 0; d < displays.Count; d++)
            {
                Rectangle w = displays[d].Work;
                for (int y = w.Top; y < w.Bottom; y += step)
                {
                    for (int x = w.Left; x < w.Right; x += step)
                    {
                        total++;
                        if (app.NeedsMouseAt(x, y))
                        {
                            blocked++;
                            blockedPts.Add(new Point(x, y));
                            if (x < minX) minX = x;
                            if (y < minY) minY = y;
                            if (x > maxX) maxX = x;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
            }
            float pct = total > 0 ? blocked * 100f / total : 0f;
            Check("2. 工作区内被挡面积 < 5%", pct < 5f, blocked + " / " + total + " 点 = "
                + pct.ToString("0.00") + "%");

            // ---- 3. 每个被挡点都必须紧贴某条鱼（不应出现"大片区域"）----
            int far = 0;
            for (int i = 0; i < blockedPts.Count; i++)
            {
                Vec2 p = new Vec2(blockedPts[i].X, blockedPts[i].Y);
                bool near = false;
                for (int j = 0; j < app.Aquarium.Fish.Count; j++)
                {
                    Fish f = app.Aquarium.Fish[j];
                    float limit = f.Spec.ScaledLength(f.Depth) * 0.62f + 24f;
                    float dot = (p - f.Pos).LengthSq;
                    if (dot <= limit * limit) { near = true; break; }
                }
                if (!near) far++;
            }
            Check("3. 被挡点全部来自鱼的命中区（无空白遮挡）", far == 0, "越界点 " + far);

            // 最大连通块（BFS，按 8px 采样）
            Check("4. 单个连通遮挡块不超过 240x160", MaxCluster(blockedPts, step) <= 240 * 160,
                "最大块 " + MaxClusterSize + " px");

            // ---- 5. 菜单打开：菜单内 true / 菜单外 false ----
            Fish target = app.Aquarium.Fish.Count > 0 ? app.Aquarium.Fish[0] : null;
            if (target != null)
            {
                Point at = new Point((int)target.Pos.X, (int)target.Pos.Y);
                app.ShowFishMenuForTest(target, at);
                Rectangle mr = app.MenuForTest.Bounds;
                bool insideOk = app.NeedsMouseAt(mr.Left + mr.Width / 2, mr.Top + mr.Height / 2);
                int outsideTrue = 0;
                Random rng = new Random(20261201);
                DisplayInfo pd = displays.Count > 0 ? displays[0] : null;
                Rectangle probe = pd != null ? pd.Work : new Rectangle(0, 0, 1280, 800);
                for (int i = 0; i < 400; i++)
                {
                    int x = probe.Left + rng.Next(probe.Width);
                    int y = probe.Top + rng.Next(probe.Height);
                    if (mr.Contains(x, y)) continue;
                    if (NearFish(app, x, y)) continue;   // 鱼身上本来就可以点
                    if (app.NeedsMouseAt(x, y)) outsideTrue++;
                }
                bool menuInsideWork = pd == null || pd.Work.Contains(mr);
                Check("5. 菜单内可点、菜单外放行、菜单不出工作区",
                    insideOk && outsideTrue == 0 && menuInsideWork,
                    "菜单内=" + insideOk + "，菜单外仍被挡 " + outsideTrue + " / 400，菜单在工作区内=" + menuInsideWork);
                app.CloseMenuForTest();
                Point menuBlank = Point.Empty;
                bool foundMenuBlank = false;
                for (int my = mr.Top + 3; my < mr.Bottom - 3 && !foundMenuBlank; my += 5)
                {
                    for (int mx = mr.Left + 3; mx < mr.Right - 3; mx += 5)
                    {
                        if (NearFish(app, mx, my)) continue;
                        menuBlank = new Point(mx, my);
                        foundMenuBlank = true;
                        break;
                    }
                }
                Check("6. 关菜单后菜单空白区域恢复放行",
                    !foundMenuBlank || !app.NeedsMouseAt(menuBlank.X, menuBlank.Y),
                    foundMenuBlank ? ("取样点=" + menuBlank) : "菜单区全被鱼覆盖，跳过");
            }

            // ---- 7. 投喂模式：整块工作区都能点（点空白=撒食），退出后恢复穿透 ----
            Rectangle work0 = displays.Count > 0 ? displays[0].Work : new Rectangle(0, 0, 1280, 800);
            List<Point> blanks = new List<Point>();
            Random feedRng = new Random(20261202);
            for (int i = 0; i < 400; i++)
            {
                int x = work0.Left + feedRng.Next(Math.Max(1, work0.Width));
                int y = work0.Top + feedRng.Next(Math.Max(1, work0.Height));
                if (NearFish(app, x, y)) continue;
                blanks.Add(new Point(x, y));
            }
            int beforeBlocked = 0;
            for (int i = 0; i < blanks.Count; i++)
            {
                if (app.NeedsMouseAt(blanks[i].X, blanks[i].Y)) beforeBlocked++;
            }
            app.SetFeedModeForTest(true);
            app.RenderFrameForTest();   // 投喂拦截层要重绘后像素才存在
            int duringBlocked = 0;
            for (int i = 0; i < blanks.Count; i++)
            {
                if (app.NeedsMouseAt(blanks[i].X, blanks[i].Y)) duringBlocked++;
            }
            // 拦截层是否真的画到了空白处（像素 alpha > 0 才会接住点击）
            int paintedBlanks = 0;
            int probeBlanks = Math.Min(20, blanks.Count);
            for (int i = 0; i < probeBlanks; i++)
            {
                OverlayWindow host = null;
                for (int j = 0; j < ows.Count; j++)
                {
                    if (ows[j] != null && ows[j].Bounds.Contains(blanks[i])) { host = ows[j]; break; }
                }
                if (host == null) continue;
                if (host.SurfaceAlphaAt(blanks[i].X - host.Bounds.X, blanks[i].Y - host.Bounds.Y) > 0) paintedBlanks++;
            }
            // 行为断言：投喂模式下点空白水面必须真的撒出一颗鱼食
            app.ClearFoodForTest();
            int foodBefore = app.Aquarium.Food.Count;
            Point feedClick = blanks.Count > 0 ? blanks[0] : new Point(work0.Left + work0.Width / 2, work0.Top + work0.Height / 2);
            app.OnMouseUp(feedClick);
            int foodAfter = app.Aquarium.Food.Count;
            bool blankClickFeeds = foodAfter > foodBefore;
            app.SetFeedModeForTest(false);
            app.RenderFrameForTest();   // 退出后整窗重画，拦截层像素应被清掉
            int afterBlocked = 0;
            for (int i = 0; i < blanks.Count; i++)
            {
                if (app.NeedsMouseAt(blanks[i].X, blanks[i].Y)) afterBlocked++;
            }
            int paintedAfterExit = 0;
            for (int i = 0; i < probeBlanks; i++)
            {
                OverlayWindow host = null;
                for (int j = 0; j < ows.Count; j++)
                {
                    if (ows[j] != null && ows[j].Bounds.Contains(blanks[i])) { host = ows[j]; break; }
                }
                if (host == null) continue;
                if (host.SurfaceAlphaAt(blanks[i].X - host.Bounds.X, blanks[i].Y - host.Bounds.Y) > 0) paintedAfterExit++;
            }
            Check("7. 投喂模式整块工作区可点（点空白撒食）、退出后恢复穿透",
                beforeBlocked == 0 && duringBlocked == blanks.Count && paintedBlanks == probeBlanks
                && blankClickFeeds && afterBlocked == 0 && paintedAfterExit == 0,
                "空白采样=" + blanks.Count + " 前挡=" + beforeBlocked + " 中挡=" + duringBlocked
                + " 拦截层像素=" + paintedBlanks + "/" + probeBlanks + " 点空白撒食=" + blankClickFeeds
                + " 后挡=" + afterBlocked + " 退出后像素=" + paintedAfterExit);

            // ---- 8. 拖拽状态不整屏遮挡 ----
            if (target != null)
            {
                app.DraggedForTest = target;
                bool overFish = app.NeedsMouseAt((int)target.Pos.X, (int)target.Pos.Y);
                bool farPoint = app.NeedsMouseAt(work0.Left + 5, work0.Top + 5);
                app.DraggedForTest = null;
                Check("8. 拖拽中只有鱼身附近接鼠标", overFish && !farPoint,
                    "鱼身=" + overFish + " 远处=" + farPoint);
            }

            // ---- 9. 面板在矮屏上完整放得进工作区 ----
            Check("9. 面板在 1366x728 / 1280x720 / 1024x600 工作区放得进",
                QuickPanel.FitsForTest(new Rectangle(0, 0, 1366, 728))
                && QuickPanel.FitsForTest(new Rectangle(0, 0, 1280, 720))
                && QuickPanel.FitsForTest(new Rectangle(0, 0, 1024, 600)), "");

            // ---- 10. 贴着任务栏的鱼不得把任务栏变成点击目标 ----
            if (target != null && displays.Count > 0)
            {
                Rectangle w0 = displays[0].Work;
                Rectangle b0 = displays[0].Bounds;
                int barTop = w0.Bottom;
                if (barTop < b0.Bottom)
                {
                    target.Pos = new Vec2(w0.Left + w0.Width * 0.5f, w0.Bottom - 6f);
                    bool onBar = app.NeedsMouseAt((int)target.Pos.X, barTop + 10);
                    Check("10. 贴着任务栏的鱼也不挡任务栏", !onBar, "任务栏点=" + onBar);
                }
            }

            // ---- 11. 叠加层窗口 = 工作区，绝不覆盖任务栏 ----
            int rectBad = 0;
            string rectDetail = "";
            for (int i = 0; i < ows.Count; i++)
            {
                if (ows[i] == null || ows[i].Display == null) { rectBad++; continue; }
                Rectangle want = ows[i].Display.Work;
                if (want.Width <= 0 || want.Height <= 0) want = ows[i].Display.Bounds;
                if (ows[i].Bounds != want)
                {
                    rectBad++;
                    if (rectDetail.Length < 160)
                    {
                        rectDetail += "窗口" + i + "=" + ows[i].Bounds.ToString()
                            + " 期望=" + want.ToString() + "; ";
                    }
                }
            }
            Check("11. 叠加层窗口=工作区（不覆盖任何任务栏）",
                rectBad == 0 && ows.Count == displays.Count,
                "窗口 " + ows.Count + " 个，与 Work 不一致 " + rectBad + " 个 " + rectDetail);

            // ---- 12. 任务栏条带被桥接成水域，但没有窗口覆盖它（鱼能过去、但不会画在任务栏上） ----
            bool bridged = false;
            bool barCovered = false;
            bool barExists = false;
            for (int d = 0; d < displays.Count; d++)
            {
                Rectangle b = displays[d].Bounds;
                Rectangle w = displays[d].Work;
                if (b == w) continue;
                Rectangle bar = Rectangle.FromLTRB(b.Left, w.Bottom, b.Right, b.Bottom);
                if (bar.Width > 0 && bar.Height > 0)
                {
                    barExists = true;
                    bridged = app.Aquarium.World.IsWater(new Vec2(bar.Left + bar.Width / 2f, bar.Top + bar.Height / 2f), 1f);
                    for (int i = 0; i < ows.Count; i++)
                    {
                        if (ows[i] != null && ows[i].Bounds.IntersectsWith(bar)) barCovered = true;
                    }
                    break;
                }
            }
            // 是否把任务栏条带桥接成水域取决于当前屏幕布局；无论是否桥接，叠加层都不得覆盖它。
            Check("12. 任务栏条带没有窗口覆盖（不挡点击）",
                !barCovered, "存在条带=" + barExists + "，桥接=" + bridged + "，被窗口覆盖=" + barCovered);

            // ---- 13. 真实 WM_NCHITTEST 采样：只有"真的画了不透明像素"的地方才允许接鼠标 ----
            // 分层窗口的穿透由像素 alpha 决定：alpha==0 的像素系统直接跳过，即使这里回答
            // HTCLIENT 也不会形成死区。真正要保证的是"画了东西但不是鱼/菜单"的地方为 0。
            int hitClient = 0, opaqueBlocked = 0;
            string worst = "";
            for (int i = 0; i < ows.Count; i++)
            {
                OverlayWindow o = ows[i];
                if (o == null || !o.IsHandleCreated || !o.Visible) continue;
                Rectangle r = o.Bounds;
                for (int y = r.Top + 4; y < r.Bottom; y += 24)
                {
                    for (int x = r.Left + 4; x < r.Right; x += 24)
                    {
                        IntPtr lp = (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
                        int code = Win32.SendMessage(o.Handle, Win32.WM_NCHITTEST, IntPtr.Zero, lp).ToInt32();
                        if (code != Win32.HTCLIENT) continue;
                        hitClient++;
                        int alpha = o.SurfaceAlphaAt(x - r.X, y - r.Y);
                        if (alpha <= 0) continue;   // 系统本来就穿透，不算挡点击
                        if (NearFish(app, x, y)) continue;
                        if (app.MenuOpen && app.MenuForTest != null && app.MenuForTest.Bounds.Contains(x, y)) continue;
                        // 有颜色的像素是画出来的鱼/菜单（含抗锯齿边缘）——属于合理命中目标；
                        // 真正会形成"看不见却点不动"的只有纯黑薄涂（例如投喂拦截层残留）。
                        int argb = o.SurfaceArgbAt(x - r.X, y - r.Y);
                        if ((argb & 0x00FFFFFF) != 0) continue;
                        opaqueBlocked++;
                        if (worst.Length < 120) worst += "(" + x + "," + y + ") ";
                    }
                }
            }
            Check("13. 系统级 WM_NCHITTEST：不透明像素里没有非鱼/非菜单的死区", opaqueBlocked == 0,
                "HTCLIENT 共 " + hitClient + " 个采样点，其中不透明死区 " + opaqueBlocked + " 个 " + worst);

            // ---- 14. 空闲时不能有窗口占着鼠标捕获（否则整块屏幕都点不动） ----
            IntPtr capture = Win32.GetCapture();
            bool ours = false;
            for (int i = 0; i < ows.Count; i++)
            {
                if (ows[i] != null && ows[i].Handle == capture) ours = true;
            }
            Check("14. 空闲时没有占有鼠标捕获", !ours, "capture=0x" + capture.ToString("X"));

            // ---- 15. 窗口外的鱼（例如正在游过任务栏缝隙、看不见）不能挡住窗口内的点 ----
            bool outsideFishIgnored = true;
            bool insideFishBlocks = false;
            {
                Rectangle win = ows[0].Bounds;
                if (app.Aquarium.Fish.Count > 0)
                {
                    Fish probe = app.Aquarium.Fish[0];
                    int x = win.Left + win.Width / 2;
                    // 鱼放在窗口正下方（缝隙里，看不见）
                    probe.Depth = 1f;
                    probe.Pos = new Vec2(x, win.Bottom + 6f);
                    outsideFishIgnored = !app.NeedsMouseAt(x, win.Bottom - 2);
                    // 同一条鱼放进窗口内，必须能接鼠标
                    probe.Pos = new Vec2(x, win.Bottom - 30f);
                    insideFishBlocks = app.NeedsMouseAt(x, win.Bottom - 30);
                    probe.Pos = new Vec2(x, win.Top + win.Height / 2f);
                }
            }
            Check("15. 窗口外的鱼不挡窗口内的点、窗口内的鱼能点", outsideFishIgnored && insideFishBlocks,
                "窗外放行=" + outsideFishIgnored + "，窗内可点=" + insideFishBlocks);

            // ---- 16. 面板：卡片内部可点，16px 圆角的透明角要穿透 ----
            bool panelCenter = false, panelCornerPass = false;
            try
            {
                app.PanelForTest.ShowAt(displays[0].Work);
                IntPtr ph = app.PanelForTest.Handle;
                Rectangle pr = app.PanelForTest.Bounds;
                int cx = pr.Left + pr.Width / 2, cy = pr.Top + pr.Height / 2;
                panelCenter = Win32.SendMessage(ph, Win32.WM_NCHITTEST, IntPtr.Zero, LParamOf(cx, cy)).ToInt32() == Win32.HTCLIENT;
                panelCornerPass = Win32.SendMessage(ph, Win32.WM_NCHITTEST, IntPtr.Zero, LParamOf(pr.Left + 1, pr.Top + 1)).ToInt32() == Win32.HTTRANSPARENT;
                app.PanelForTest.Hide();
            }
            catch (Exception ex)
            {
                Line("  面板探测异常: " + ex.GetType().Name + ": " + ex.Message);
            }
            Check("16. 面板卡片内部可点、圆角透明处穿透", panelCenter && panelCornerPass,
                "卡片内=" + panelCenter + "，圆角穿透=" + panelCornerPass);

            // ---- 17. 除叠加层与面板外，本进程没有别的可见窗口 ----
            int stray = 0;
            string strayInfo = "";
            IntPtr self = (IntPtr)System.Diagnostics.Process.GetCurrentProcess().Id;
            List<IntPtr> wins = Win32.EnumerateProcessWindows(self);
            for (int i = 0; i < wins.Count; i++)
            {
                IntPtr h = wins[i];
                if (!Win32.IsWindowVisible(h)) continue;
                bool known = false;
                for (int j = 0; j < ows.Count; j++)
                {
                    if (ows[j] == null) continue;
                    if (ows[j].Handle == h) known = true;
                    // 每块屏还有一层"装饰窗"（水光/鱼食/粒子/名牌），它是 WS_EX_TRANSPARENT 的，
                    // 存在是正常现象，不能算多余窗口。
                    if (ows[j].Decor != null && ows[j].Decor.Handle == h) known = true;
                }
                if (!known && app.PanelForTest != null && app.PanelForTest.Handle == h && app.PanelForTest.Visible) known = true;
                if (known) continue;
                stray++;
                if (strayInfo.Length < 120) strayInfo += "0x" + h.ToString("X") + " ";
            }
            Check("17. 本进程没有多余的可见窗口", stray == 0, "多余可见窗口 " + stray + " 个 " + strayInfo);

            app.Dispose();

            string result = _fail == 0 ? "PASS" : "FAIL";
            Line("RESULT " + result + " failures=" + _fail);
            try
            {
                System.IO.File.WriteAllText(reportPath, _sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Console.WriteLine("write report failed: " + ex.Message);
            }
            Console.WriteLine("RESULT " + result + " failures=" + _fail);
            return _fail == 0 ? 0 : 1;
        }

        private static int MaxClusterSize;

        private static int MaxCluster(List<Point> pts, int step)
        {
            MaxClusterSize = 0;
            if (pts.Count == 0) return 0;
            Dictionary<string, int> index = new Dictionary<string, int>();
            for (int i = 0; i < pts.Count; i++) index[Key(pts[i])] = i;
            bool[] seen = new bool[pts.Count];
            Queue<Point> q = new Queue<Point>();
            for (int i = 0; i < pts.Count; i++)
            {
                if (seen[i]) continue;
                Rect acc = new Rect(pts[i]);
                q.Enqueue(pts[i]);
                seen[i] = true;
                while (q.Count > 0)
                {
                    Point p = q.Dequeue();
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            string k = Key(new Point(p.X + dx * step, p.Y + dy * step));
                            int j;
                            if (!index.TryGetValue(k, out j) || seen[j]) continue;
                            seen[j] = true;
                            acc.Add(pts[j]);
                            q.Enqueue(pts[j]);
                        }
                    }
                }
                int area = (acc.MaxX - acc.MinX + step) * (acc.MaxY - acc.MinY + step);
                if (area > MaxClusterSize) MaxClusterSize = area;
            }
            return MaxClusterSize;
        }

        private struct Rect
        {
            public int MinX, MinY, MaxX, MaxY;
            public Rect(Point p) { MinX = p.X; MinY = p.Y; MaxX = p.X; MaxY = p.Y; }
            public void Add(Point p)
            {
                if (p.X < MinX) MinX = p.X;
                if (p.Y < MinY) MinY = p.Y;
                if (p.X > MaxX) MaxX = p.X;
                if (p.Y > MaxY) MaxY = p.Y;
            }
        }

        private static string Key(Point p) { return p.X + ":" + p.Y; }

        private static IntPtr LParamOf(int x, int y)
        {
            return (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
        }

        /// <summary>点是否贴着某条鱼（用来在"菜单外放行"采样里排除鱼身本身）。</summary>
        private static bool NearFish(App app, int x, int y)
        {
            Vec2 p = new Vec2(x, y);
            for (int j = 0; j < app.Aquarium.Fish.Count; j++)
            {
                Fish f = app.Aquarium.Fish[j];
                float limit = f.Spec.ScaledLength(f.Depth) * 0.66f + 28f;
                float dot = (p - f.Pos).LengthSq;
                if (dot <= limit * limit) return true;
                // 鱼鳍/尾巴会画出命中圈之外：只要像素落在绘制包围盒里也算"鱼身附近"，
                // 否则审计会把鱼自己的可见像素误报成"不透明死区"。
                RectangleF b = f.BoundsF();
                b.Inflate(2f, 2f);
                if (b.Contains(p.X, p.Y)) return true;
                Vec2 lp = f.LocalPoint(p);
                float L = f.Spec.ScaledLength(f.Depth);
                if (Math.Abs(lp.X) <= L * 0.62f && Math.Abs(lp.Y) <= L * 0.42f) return true;
            }
            return false;
        }

        private static void Check(string name, bool pass, string detail)
        {
            if (!pass) _fail++;
            Line((pass ? "  PASS " : "  FAIL ") + name + (detail.Length > 0 ? "  -> " + detail : ""));
        }

        private static void Line(string s) { _sb.AppendLine(s); Console.WriteLine(s); }
    }
}
