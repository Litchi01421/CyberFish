using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using CyberFish.Art;
using CyberFish.Core;
using CyberFish.Native;
using CyberFish.Sim;

namespace CyberFish.UI
{
    /// <summary>一帧要传给叠加层的视觉状态。</summary>
    internal class OverlayVisual
    {
        public Fish Hovered;
        public float NameplateAlpha;
        public string HintText = "";
        public float HintAlpha;
        public bool FeedMode;
        public Point Cursor;
        public float Time;
        public bool WaterLight;
        public float GlobalAlpha = 1f;

        /// <summary>自绘单鱼菜单（屏幕坐标，画在本层最上面）。null = 菜单没开。</summary>
        public TankMenu Menu;
    }

    /// <summary>
    /// 铺满单个显示器的透明叠加层（交互层）。
    ///
    /// v3.6.0 起它只画"可点"的像素：鱼、自绘菜单、投喂模式下的整屏拦截层。
    /// 命中测试完全交给分层窗口的像素 alpha —— alpha 为 0 的像素系统直接放行给桌面/浏览器，
    /// 不再依赖 `WM_NCHITTEST` 返回 `HTTRANSPARENT`（跨进程时它不会把点击转交给下层窗口，
    /// 这正是"没有鱼的地方也点不动"的历史根因）。水光、鱼食、粒子、名牌、提示等装饰
    /// 全部搬到 `DecorWindow`（整窗 WS_EX_TRANSPARENT，永不接收输入）。
    /// </summary>
    internal class OverlayWindow : LayeredWindow
    {
        private readonly App _app;
        private readonly DisplayInfo _display;
        private readonly Painter _painter = new Painter();
        private readonly List<Rectangle> _rects = new List<Rectangle>(12);
        private readonly List<Rectangle> _decorRects = new List<Rectangle>(8);
        // 本帧"可能被画到"的屏幕矩形（鱼的包围盒 + 菜单 + 投喂拦截层），供 WM_NCHITTEST
        // 做 O(鱼数) 的矩形判定。鼠标正常移动时 WM_SETCURSOR → WM_NCHITTEST 的调用频率
        // 可达数百次/秒，用 Bitmap.GetPixel 逐像素判定会成为消息洪泛下的主要 CPU 热点。
        private readonly List<Rectangle> _painted = new List<Rectangle>(48);
        // 投喂模式的"点击接收层"：alpha=1 的极淡填充，肉眼看不出，但让整块工作区的像素
        // 都变成"我们画过的像素"——分层窗口按像素 alpha 参与命中，用户点哪里都能收到点击。
        // 只在投喂模式期间铺；退出时 SetFeedMode 会 RequestFullRedraw 把整窗清回透明。
        private readonly SolidBrush _feedCatcher = new SolidBrush(Color.FromArgb(1, 0, 0, 0));
        private readonly List<Rectangle> _decorWorld = new List<Rectangle>(8);
        private DecorWindow _decor;

        private RectangleF _lastNameplate = RectangleF.Empty;
        private RectangleF _lastHint = RectangleF.Empty;
        private RectangleF _lastFeed = RectangleF.Empty;
        private RectangleF _lastMenu = RectangleF.Empty;
        private readonly List<Rectangle> _pendingScreen = new List<Rectangle>(4);
        private bool _forceFull = true;

        public OverlayWindow(App app, DisplayInfo display) : base(true)
        {
            _app = app;
            _display = display;
            // v3.4.0：叠加层窗口只铺"工作区"，绝不覆盖任务栏/系统保留条带。
            // 以前铺 display.Bounds 时窗口压在任务栏上，虽然 WM_NCHITTEST 返回 HTTRANSPARENT，
            // 但鱼游到任务栏条带里时仍会画在任务栏上并吃掉点击。
            Rectangle area = display.Work;
            if (area.Width <= 0 || area.Height <= 0) area = display.Bounds;
            PlaceWindow(area);
            _decor = new DecorWindow(area);
        }

        public DisplayInfo Display
        {
            get { return _display; }
        }

        /// <summary>装饰层（水光/鱼食/粒子/名牌/提示），整窗穿透，不接收输入。</summary>
        public DecorWindow Decor
        {
            get { return _decor; }
        }

        /// <summary>显示交互层与装饰层。装饰层永远压在交互层上面：它不接收输入，只影响观感。</summary>
        public void ShowAll()
        {
            Show();
            if (_decor == null) return;
            _decor.Show();
            if (_decor.IsHandleCreated)
            {
                Win32.SetTopMost(_decor.Handle);
            }
        }

        /// <summary>隐藏交互层与装饰层（隐身模式）。</summary>
        public void HideAll()
        {
            Hide();
            if (_decor != null) _decor.Hide();
        }

        public void RequestFullRedraw()
        {
            _forceFull = true;
        }

        /// <summary>自动回归用：叠加层的像素缓冲（用来验证自绘菜单真的画上去了）。</summary>
        internal Bitmap SurfaceForTest
        {
            get { return Surface; }
        }

        /// <summary>
        /// 把一块屏幕坐标区域标记为脏：下一帧一定重画它（菜单悬停高亮这类局部变化用）。
        /// 只影响脏区计算，不立即 Present —— 由渲染循环统一处理。
        /// </summary>
        public void InvalidateScreen(Rectangle screenRect)
        {
            if (screenRect.Width <= 0 || screenRect.Height <= 0) return;
            if (_pendingScreen.Count >= 8)
            {
                _forceFull = true;
                _pendingScreen.Clear();
                return;
            }
            _pendingScreen.Add(screenRect);
        }

        /// <summary>样式刚变过时立刻让窗口管理器重算一次命中判定。</summary>
        public void RefreshHitTest()
        {
            if (!IsHandleCreated) return;
            Win32.RefreshWindowStyle(Handle);
        }

        // ------------------------------------------------------------------
        // 渲染
        // ------------------------------------------------------------------

        public void Render(Aquarium aq, List<Rectangle> worldDirty, List<Rectangle> decorWorldDirty,
            OverlayVisual vis, bool isPrimary)
        {
            if (Surface == null) return;

            Rectangle view = new Rectangle(0, 0, SurfaceWidth, SurfaceHeight);
            _rects.Clear();
            _decorRects.Clear();

            _painted.Clear();
            if (aq != null)
            {
                for (int i = 0; i < aq.Fish.Count; i++)
                {
                    _painted.Add(Rectangle.Round(aq.Fish[i].BoundsF()));
                }
            }
            if (vis.FeedMode) _painted.Add(Bounds);
            if (vis.Menu != null && vis.Menu.Bounds.Width > 0 && vis.Menu.Bounds.Height > 0)
            {
                _painted.Add(vis.Menu.Bounds);
            }

            RectangleF nameplate = RectangleF.Empty;
            if (vis.Hovered != null && vis.NameplateAlpha > 0.01f)
            {
                nameplate = EntityArt.NameplateRect(G, vis.Hovered);
            }

            RectangleF hint = RectangleF.Empty;
            if (isPrimary && vis.HintAlpha > 0.01f && vis.HintText.Length > 0)
            {
                hint = EntityArt.HintRect(G, vis.HintText, Bounds);
            }

            RectangleF feed = RectangleF.Empty;
            if (vis.FeedMode)
            {
                feed = new RectangleF(vis.Cursor.X - 160f, vis.Cursor.Y - 12f, 320f, 100f);
            }

            // 自绘菜单：屏幕坐标矩形。菜单打开期间每一帧都把它算进脏区，
            // 这样悬停高亮、鱼在菜单下继续游动都能即时反映，不依赖计时器停不停。
            RectangleF menu = RectangleF.Empty;
            if (vis.Menu != null && vis.Menu.Bounds.Width > 0 && vis.Menu.Bounds.Height > 0)
            {
                Rectangle mb = vis.Menu.Bounds;
                menu = new RectangleF(mb.X, mb.Y, mb.Width, mb.Height);
            }

            if (_forceFull)
            {
                _rects.Add(view);
                _decorRects.Add(view);
                _forceFull = false;
                _pendingScreen.Clear();
            }
            else
            {
                for (int i = 0; i < worldDirty.Count; i++)
                {
                    AddWorldRect(worldDirty[i], view);
                }
                // 交互层只画鱼和菜单，装饰层才画名牌/提示/投喂光标。
                // 两层各自维护自己的脏矩形：鱼在游动时装饰层不必重绘（水光是静态的），
                // 这是把 CPU 从"整窗每帧重画"降下来的关键。
                for (int i = 0; i < decorWorldDirty.Count; i++)
                {
                    AddDecorRect(new RectangleF(decorWorldDirty[i].X, decorWorldDirty[i].Y,
                        decorWorldDirty[i].Width, decorWorldDirty[i].Height), view);
                }
                AddWorldRect(_lastMenu, view);
                AddWorldRect(menu, view);
                AddDecorRect(_lastNameplate, view);
                AddDecorRect(nameplate, view);
                AddDecorRect(_lastHint, view);
                AddDecorRect(hint, view);
                AddDecorRect(_lastFeed, view);
                AddDecorRect(feed, view);
                for (int i = 0; i < _pendingScreen.Count; i++)
                {
                    RectangleF r = new RectangleF(_pendingScreen[i].X, _pendingScreen[i].Y,
                        _pendingScreen[i].Width, _pendingScreen[i].Height);
                    AddWorldRect(r, view);
                    AddDecorRect(r, view);
                }
                _pendingScreen.Clear();
            }

            _lastNameplate = nameplate;
            _lastHint = hint;
            _lastFeed = feed;
            _lastMenu = menu;

            if (_rects.Count > 0)
            {
                for (int i = 0; i < _rects.Count; i++)
                {
                    ClearRegion(_rects[i]);
                }

                // 只绘制脏区覆盖到的实体，避免每帧重画全部鱼
                Rectangle cull = _rects[0];
                for (int i = 1; i < _rects.Count; i++)
                {
                    cull = Rectangle.Union(cull, _rects[i]);
                }
                cull.Offset(Bounds.X, Bounds.Y);

                using (Region clip = new Region())
                {
                    clip.MakeEmpty();
                    for (int i = 0; i < _rects.Count; i++)
                    {
                        clip.Union(_rects[i]);
                    }

                    Graphics g = G;
                    GraphicsState st = g.Save();
                    g.SetClip(clip, CombineMode.Replace);
                    g.TranslateTransform(-Bounds.X, -Bounds.Y);

                    // 交互层只画鱼和菜单：它们的像素就是"可点区域"，其余保持全透明交给系统穿透。
                    // 投喂模式例外：先铺一层 alpha=1 的"点击接收层"，让整块工作区都能接住点击
                    // （空桌面点一下就是撒鱼食）；它必须在每次重绘脏区时一起补上，否则鱼游过的
                    // 脏矩形被 ClearRegion 清成透明后，那几块又会漏点击。退出投喂时整窗重画清掉。
                    if (vis.FeedMode)
                    {
                        g.FillRectangle(_feedCatcher, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height);
                    }

                    aq.DrawFish(g, _painter, cull, vis.GlobalAlpha, vis.Hovered, _app.DraggedFish);

                    // 菜单永远最后画：盖住鱼，且只画在菜单所在的这一层。
                    if (vis.Menu != null && menu.Width > 0f)
                    {
                        vis.Menu.Draw(g, _painter);
                    }

                    g.Restore(st);
                }

                PresentMerged(_rects);
            }

            // 装饰层：水光/鱼食/粒子/名牌/提示条/投喂光标。整窗 WS_EX_TRANSPARENT，永不接收输入，
            // 所以这里画得再淡也不会把桌面点击挡掉（历史 bug：水光 alpha=4 的像素也会吃点击）。
            // 只有装饰实体真的发生变化时才重绘，鱼的游动不再拖着它一起重画。
            if (_decor != null && _decor.Visible && _decorRects.Count > 0)
            {
                _decor.Render(_decorRects, aq, vis, nameplate, hint);
            }
        }

        private void AddWorldRect(RectangleF world, Rectangle view)
        {
            if (world.Width <= 0f || world.Height <= 0f) return;
            Rectangle r = Rectangle.Round(world);
            r.Offset(-Bounds.X, -Bounds.Y);
            r.Inflate(3, 3);
            r.Intersect(view);
            if (r.Width <= 0 || r.Height <= 0) return;

            for (int i = 0; i < _rects.Count; i++)
            {
                if (_rects[i].IntersectsWith(r))
                {
                    _rects[i] = Rectangle.Union(_rects[i], r);
                    return;
                }
            }
            // 上限保护：真的满了就并进面积最小的那块（最可能是某个鱼的小残影），
            // 而不是静默丢弃 —— 丢弃会在高鱼数时留下拖影。
            if (_rects.Count >= 20)
            {
                int best = 0;
                long bestArea = long.MaxValue;
                for (int i = 0; i < _rects.Count; i++)
                {
                    long area = (long)_rects[i].Width * _rects[i].Height;
                    if (area < bestArea) { bestArea = area; best = i; }
                }
                _rects[best] = Rectangle.Union(_rects[best], r);
                return;
            }
            _rects.Add(r);
        }

        /// <summary>装饰层脏矩形：与 AddWorldRect 同样的合并/收边规则，但写进装饰层自己的列表。</summary>
        private void AddDecorRect(RectangleF world, Rectangle view)
        {
            if (world.Width <= 0f || world.Height <= 0f) return;
            Rectangle r = Rectangle.Round(world);
            r.Offset(-Bounds.X, -Bounds.Y);
            r.Inflate(3, 3);
            r.Intersect(view);
            if (r.Width <= 0 || r.Height <= 0) return;

            for (int i = 0; i < _decorRects.Count; i++)
            {
                if (_decorRects[i].IntersectsWith(r))
                {
                    _decorRects[i] = Rectangle.Union(_decorRects[i], r);
                    return;
                }
            }
            if (_decorRects.Count >= 16)
            {
                int best = 0;
                long bestArea = long.MaxValue;
                for (int i = 0; i < _decorRects.Count; i++)
                {
                    long area = (long)_decorRects[i].Width * _decorRects[i].Height;
                    if (area < bestArea) { bestArea = area; best = i; }
                }
                _decorRects[best] = Rectangle.Union(_decorRects[best], r);
                return;
            }
            _decorRects.Add(r);
        }

        // ------------------------------------------------------------------
        // 输入
        // ------------------------------------------------------------------

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Win32.WM_NCHITTEST:
                {
                    // 命中判定用"本帧可能画到的矩形"（鱼包围盒/菜单/投喂拦截层）做一个
                    // 很便宜的 O(鱼数) 判定；真正的穿透仍由分层窗口逐像素 alpha 在系统
                    // 命中测试阶段完成（alpha==0 的像素点击会自动落到下面的窗口），
                    // 所以这里即使对包围盒内的空像素回答 HTCLIENT 也不会造成死区。
                    Point screen = ScreenPoint(m.LParam);
                    bool painted = IsPainted(screen.X, screen.Y);
                    m.Result = new IntPtr(painted ? Win32.HTCLIENT : Win32.HTTRANSPARENT);
                    return;
                }

                case Win32.WM_MOUSEMOVE:
                    // 悬停/名牌由 App.Frame 里的 PollCursor 采样驱动；这里只在拖拽、菜单、
                    // 按下过程、投喂模式下转发，避免"用户正常用电脑"时被鼠标消息洪泛拖慢。
                    if (_app.MouseMoveWanted)
                    {
                        _app.OnMouseMove(ScreenFromClient(m.LParam));
                    }
                    return;

                case Win32.WM_LBUTTONDOWN:
                    _app.OnMouseDown(ScreenFromClient(m.LParam));
                    return;

                case Win32.WM_LBUTTONUP:
                    _app.OnMouseUp(ScreenFromClient(m.LParam));
                    return;

                case Win32.WM_LBUTTONDBLCLK:
                    _app.OnDoubleClick(ScreenFromClient(m.LParam));
                    return;

                case Win32.WM_RBUTTONUP:
                    _app.OnRightClick(ScreenFromClient(m.LParam));
                    return;

                case Win32.WM_APP_ESCAPE:
                    // 键盘钩子没法直接回调业务（会重入消息循环），统一转成这条消息处理
                    _app.OnEscape();
                    return;

                case Win32.WM_MOUSEWHEEL:
                    {
                        // 滚轮：在鱼身上/投喂模式下滚动即撒食。wParam 高 16 位是增量，每格 120。
                        int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                        _app.OnWheelFeed(Win32.CursorPosition(), delta);
                        m.Result = IntPtr.Zero;
                        return;
                    }

                case Win32.WM_CAPTURECHANGED:
                    _app.CancelDrag();
                    return;
            }

            base.WndProc(ref m);
        }

        private static Point ScreenPoint(IntPtr lParam)
        {
            long lp = lParam.ToInt64();
            int x = (short)(lp & 0xFFFF);
            int y = (short)((lp >> 16) & 0xFFFF);
            return new Point(x, y);
        }

        private Point ScreenFromClient(IntPtr lParam)
        {
            Point client = ScreenPoint(lParam);
            return new Point(client.X + Bounds.X, client.Y + Bounds.Y);
        }

        /// <summary>点是否落在这层"画了东西"的矩形容器里（屏幕坐标，O(鱼数) 的矩形判定）。</summary>
        private bool IsPainted(int screenX, int screenY)
        {
            for (int i = 0; i < _painted.Count; i++)
            {
                if (_painted[i].Contains(screenX, screenY)) return true;
            }
            return false;
        }

        public void CaptureMouse(bool capture)
        {
            if (capture) Win32.SetCapture(Handle);
            else Win32.ReleaseCapture();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_decor != null)
                {
                    _decor.Dispose();
                    _decor = null;
                }
                if (_painter != null) _painter.Dispose();
                if (_feedCatcher != null) _feedCatcher.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
