using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using CyberFish.Art;
using CyberFish.Native;
using CyberFish.Sim;
using CyberFish.UI;

namespace CyberFish.Core
{
    internal class App : IDisposable
    {
        public Settings Settings;
        public Aquarium Aquarium = new Aquarium();
        public DisplaySet Displays;
        public bool FeedMode;
        public bool AutostartOn;

        public Fish DraggedFish
        {
            get { return _dragged; }
        }

        /// <summary>按下但还没到拖拽阈值的鱼（--drag-test 用真实输入验证按下链路）。</summary>
        internal Fish PressedForTest
        {
            get { return _pressed; }
        }

        /// <summary>真实消息到达计数（--drag-test 用来区分"消息没进来"和"逻辑没生效"）。</summary>
        internal int PressCount;
        internal int MoveCount;

        private readonly List<OverlayWindow> _overlays = new List<OverlayWindow>();
        private readonly List<Rectangle> _worldDirty = new List<Rectangle>(24);
        private readonly List<Rectangle> _decorDirty = new List<Rectangle>(12);
        private readonly HitResult _hit = new HitResult();
        private readonly HitResult _probeHit = new HitResult();
        private readonly OverlayVisual _visual = new OverlayVisual();

        private Timer _timer;
        private MessageWindow _msg;
        private QuickPanel _panel;
        private NotifyIcon _tray;
        private Icon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private TankMenu _menu;                // 自绘单鱼菜单（画在叠加层里，不是窗口）
        private bool _menuOpen;                // 单鱼菜单打开期间为 true（鼠标命中交给菜单矩形）
        private IntPtr _escapeHook;           // Esc 低层键盘钩子（只在菜单打开/投喂模式下安装）
        private Win32.LowLevelKeyboardProc _escapeProc;

        private Point _cursor;
        private Point _prevCursor;
        private float _cursorIdle;
        private float _idleTime;
        private float _time;
        private long _lastTick;
        private float _dt = 0.016f;

        private Fish _hovered;
        private Fish _pressed;
        private Fish _lastClicked;
        private float _lastClickTime;
        private Fish _dragged;
        private Vec2 _dragOffset;
        private Point _pressScreen;
        private float _pressTime;
        private bool _suppressPet;
        private bool _suppressCaptureCancel;   // 自己正在申请鼠标捕获（挡掉由此同步派发的 WM_CAPTURECHANGED）
        private Fish _petPending;
        private float _petPendingTime;
        private Vec2 _petPendingAt;
        private float _nameplateAlpha;
        private float _hoverTime;

        private float _feedTimer;
        private float _feedModeWallClock;   // 投喂模式的墙钟兜底：即使计时器被卡住也不会一直挡着桌面
        private float _hintAlpha;
        private float _hintTimer;
        private bool _hidden;
        private bool _forceRender;   // 隐身/暂停期间攒下的一次性重绘请求
        private bool _traitsSeeded;  // 记录里的亲密度是否已灌进活鱼（首次启动前不能回写）

        private bool _quitting;
        private bool _disposed;
        private float _saveTimer;
        private bool _autoStarted;
        private bool _suppressSaveForTest;   // 自动回归专用：别把测试改的设置写进用户配置

        public App(bool autoStarted)
        {
            _autoStarted = autoStarted;
        }

        // ------------------------------------------------------------------
        // 生命周期
        // ------------------------------------------------------------------

        public void Start()
        {
            // 先初始化日志：日志路径是静态的，不依赖已加载的设置；这样设置迁移失败时异常也能落盘。
            Log.Init(Settings.LogPath);
            Settings = Settings.Load();
            Log.Write("=== CyberFish v1.1.0 启动 ===");
            Log.Write("exe=" + Application.ExecutablePath);

            AutostartOn = Autostart.IsEnabled();

            Displays = DisplaySet.Query();
            Aquarium.ApplyDisplays(Displays);
            Aquarium.SyncFish(Settings.FishCount, Settings.Species, Settings);
            ApplyFishTraits();

            CreateOverlays();
            CreateMessageWindow();
            CreateTray();
            CreatePanel();

            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

            _cursor = Win32.CursorPosition();
            _prevCursor = _cursor;
            _lastTick = Stopwatch.GetTimestamp();

            _timer = new Timer();
            _timer.Interval = 15;
            _timer.Tick += OnTick;
            _timer.Start();

            if (!Settings.HasSeenHint && !_autoStarted)
            {
                ShowHint("点击鱼可以摸它 · 按住可以拎起来 · 双击喂食", 9f);
            }

            Log.Write("启动完成：显示器 " + Displays.Displays.Count + " 个，鱼 " + Aquarium.Fish.Count + " 条，水域 "
                + Aquarium.World.Water.Count + " 块（相邻屏缝隙会被桥接，任务栏缝隙算水域但不绘制）");
        }

        private void CreateOverlays()
        {
            // 叠加层要重建了，挂在旧叠加层上的自绘菜单先收掉，避免引用悬空
            CloseMenu();

            for (int i = 0; i < _overlays.Count; i++)
            {
                _overlays[i].Dispose();
            }
            _overlays.Clear();

            for (int i = 0; i < Displays.Displays.Count; i++)
            {
                OverlayWindow w = new OverlayWindow(this, Displays.Displays[i]);
                w.ShowAll();
                w.RequestFullRedraw();
                _overlays.Add(w);
                _forceRender = true;
            }
        }

        private void CreateMessageWindow()
        {
            _msg = new MessageWindow();
            _msg.ToggleRequested += delegate { ToggleHidden(); };
            _msg.FeedRequested += delegate { ToggleFeedMode(); };
            _msg.ActivateRequested += delegate { ShowPanel(); };
            _msg.RegisterHotkeys(Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_NOREPEAT, 0x46, // Ctrl+Alt+F
                                 Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_NOREPEAT, 0x44); // Ctrl+Alt+D
        }

        private void CreatePanel()
        {
            _panel = new QuickPanel(this);
            _panel.Deactivate += delegate
            {
                if (_panel != null && _panel.Visible) _panel.Hide();
            };
        }

        private void CreateTray()
        {
            _trayIcon = LoadAppIcon(32);
            _trayMenu = BuildGlobalMenu();
            _tray = new NotifyIcon();
            _tray.Icon = _trayIcon;
            _tray.Text = "CyberFish · 赛博养鱼";
            _tray.Visible = true;
            _tray.ContextMenuStrip = _trayMenu;
            _tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) TogglePanel();
            };
            _tray.DoubleClick += delegate { TogglePanel(); };
        }

        private Icon LoadAppIcon(int size)
        {
            try
            {
                System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (System.IO.Stream st = asm.GetManifestResourceStream("CyberFish.AppIcon"))
                {
                    if (st != null)
                    {
                        return new Icon(st, new Size(size, size));
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("LoadAppIcon", ex);
            }
            return IconArt.CreateIcon(size);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            // 先收菜单，避免关闭过程中再去碰已释放的叠加层
            _menuOpen = false;
            _menu = null;
            if (_escapeHook != IntPtr.Zero)
            {
                Win32.UnhookWindowsHookEx(_escapeHook);
                _escapeHook = IntPtr.Zero;
            }

            try
            {
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            }
            catch (Exception) { }

            if (_timer != null)
            {
                _timer.Stop();
                _timer.Dispose();
                _timer = null;
            }
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }
            if (_trayMenu != null)
            {
                _trayMenu.Dispose();
                _trayMenu = null;
            }
            if (_trayIcon != null)
            {
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_msg != null)
            {
                _msg.Dispose();
                _msg = null;
            }
            if (_panel != null)
            {
                _panel.Dispose();
                _panel = null;
            }
            for (int i = 0; i < _overlays.Count; i++)
            {
                _overlays[i].Dispose();
            }
            _overlays.Clear();

            FishArt.Dispose();
            Theme.DisposeFonts();
        }

        // ------------------------------------------------------------------
        // 主循环
        // ------------------------------------------------------------------

        private void OnTick(object sender, EventArgs e)
        {
            try
            {
                Frame();
            }
            catch (Exception ex)
            {
                Log.Error("Frame", ex);
            }
        }

        private void Frame()
        {
            long now = Stopwatch.GetTimestamp();
            float dt = (float)((now - _lastTick) / (double)Stopwatch.Frequency);
            _lastTick = now;
            if (dt < 0f) dt = 0f;
            if (dt > 0.12f) dt = 0.12f;
            _dt = dt;
            _time += dt;

            PollCursor(dt);
            FlushPendingPet();
            WatchInputState();

            if (FeedMode)
            {
                _feedTimer -= dt;
                _feedModeWallClock += dt;
                if (_feedTimer <= 0f || _feedModeWallClock > 120f) SetFeedMode(false);
            }

            if (!_hidden)
            {
                Aquarium.Update(dt, Settings, new Vec2(_cursor.X, _cursor.Y),
                    Displays.IsVisible(_cursor), _cursorIdle, _idleTime, Settings.Paused);
            }

            UpdateHover(dt);
            UpdateHint(dt);
            DeferredSave(dt);

            // 隐身时完全不渲染；暂停/空闲且无交互时也不必每帧提交分层窗口。
            // 面板是自绘窗口，仍由下面独立驱动，不受这里的节流影响。
            if (!_hidden)
            {
                bool needRender = !Settings.Paused
                    || _dragged != null
                    || _hovered != null
                    || FeedMode
                    || _hintTimer > 0f
                    || _forceRender;
                if (needRender)
                {
                    Render();
                    _forceRender = false;
                }
            }

            if (_panel != null && _panel.Visible)
            {
                _panel.Render(dt);
            }

            UpdateInterval();
        }
        private void PollCursor(float dt)
        {
            _cursor = Win32.CursorPosition();
            int dx = _cursor.X - _prevCursor.X;
            int dy = _cursor.Y - _prevCursor.Y;
            float moved = (float)Math.Sqrt(dx * dx + dy * dy);

            if (moved > 0.6f)
            {
                _cursorIdle = 0f;
                _idleTime = 0f;

                // 快速划过会把附近的鱼吓跑
                if (_dragged == null && !Settings.Paused && dt > 0.0001f)
                {
                    float speed = moved / dt;
                    if (speed > 1500f)
                    {
                        Vec2 c = new Vec2(_cursor.X, _cursor.Y);
                        for (int i = 0; i < Aquarium.Fish.Count; i++)
                        {
                            Fish f = Aquarium.Fish[i];
                            if (f.State == FishState.Held || f.State == FishState.Pet) continue;
                            if (f.Pos.DistanceTo(c) < 130f)
                            {
                                f.Startle(c);
                                Aquarium.Particles.Exclaim(f.Pos + new Vec2(0f, -f.Spec.BodyLength * 0.55f));
                            }
                        }
                    }
                }
            }
            else
            {
                _cursorIdle += dt;
                _idleTime += dt;
            }

            _prevCursor = _cursor;
        }

        /// <summary>短按先挂起，超过系统双击窗口后再落实为抚摸，避免双击时先弹爱心。</summary>
        private void FlushPendingPet()
        {
            if (_petPending == null) return;
            if (_time - _petPendingTime < 0.18f) return;

            Fish f = _petPending;
            _petPending = null;

            bool alive = false;
            for (int i = 0; i < Aquarium.Fish.Count; i++)
            {
                if (Aquarium.Fish[i] == f) { alive = true; break; }
            }
            if (!alive) return;

            f.Pet(_petPendingAt);
            Aquarium.Particles.Hearts(f.Pos, 5, Theme.Magenta);
            Aquarium.Particles.Ring(f.Pos, Theme.Magenta, 26f);
            Settings.TotalPets++;
            _saveTimer = 1.5f;
        }

        private void UpdateHover(float dt)
        {
            Fish newHover = null;
            if (!_hidden && !FeedMode)
            {
                Aquarium.HitTest(new Vec2(_cursor.X, _cursor.Y), _hit);
                newHover = _hit.Fish;
            }

            if (newHover != _hovered)
            {
                _hovered = newHover;
                _hoverTime = 0f;
            }
            else if (_hovered != null)
            {
                _hoverTime += dt;
            }

            float target = (Settings.ShowNames && _hovered != null && _hoverTime > 0.35f && _dragged == null)
                ? 1f : 0f;
            _nameplateAlpha = Mathf.Lerp(_nameplateAlpha, target, Mathf.Damp(target > 0f ? 9f : 14f, dt));
        }

        private void UpdateHint(float dt)
        {
            if (_hintTimer > 0f)
            {
                _hintTimer -= dt;
                _hintAlpha = Mathf.Lerp(_hintAlpha, 1f, Mathf.Damp(7f, dt));
                if (_hintTimer <= 0f) _hintAlpha = 0f;
            }
            else
            {
                _hintAlpha = Mathf.Lerp(_hintAlpha, 0f, Mathf.Damp(6f, dt));
            }
        }

        private void DeferredSave(float dt)
        {
            if (_saveTimer <= 0f) return;
            _saveTimer -= dt;
            if (_saveTimer <= 0f)
            {
                _saveTimer = 0f;
                if (_suppressSaveForTest) return;
                SyncFishRecords();
                Settings.Save();
            }
        }

        private void UpdateInterval()
        {
            if (_timer == null) return;
            // 帧间隔按"交互强度 + 用户是否离开"分三档：
            //   交互中（悬停/拖拽/投喂/菜单）  20ms  —— 跟手
            //   正常挂着                    40ms  —— 25fps，肉眼看不出卡，CPU 省 1/4
            //   用户离开（20 秒无输入）       80ms  —— 12.5fps，让挂机时几乎不占 CPU
            bool busy = !_hidden && (_hovered != null || _dragged != null || FeedMode || _menuOpen);
            int target;
            if (_hidden)
            {
                target = 200;
            }
            else if (busy)
            {
                target = 20;
            }
            else if (Native.Win32.UserIdleMilliseconds() > 20000u)
            {
                target = 80;
            }
            else
            {
                target = 40;
            }
            if (_timer.Interval != target) _timer.Interval = target;
        }

        // ------------------------------------------------------------------
        // 渲染
        // ------------------------------------------------------------------

        private void Render()
        {
            _visual.Hovered = _hovered;
            _visual.NameplateAlpha = _nameplateAlpha;
            _visual.HintText = _hintText;
            _visual.HintAlpha = _hintAlpha;
            _visual.FeedMode = FeedMode;
            _visual.Cursor = _cursor;
            _visual.Time = _time;
            _visual.WaterLight = Settings.WaterLight;
            _visual.GlobalAlpha = (float)Settings.Opacity;
            _visual.Menu = _menuOpen ? _menu : null;

            Aquarium.CollectDirty(_worldDirty, 8);
            Aquarium.CollectDecorDirty(_decorDirty, 6);


            DisplayInfo primary = Displays.Primary;
            for (int i = 0; i < _overlays.Count; i++)
            {
                OverlayWindow o = _overlays[i];
                bool isPrimary = primary != null && o.Display.Bounds == primary.Bounds;
                o.Render(Aquarium, _worldDirty, _decorDirty, _visual, isPrimary);
            }

        }

        private string _hintText = "";

        public void ShowHint(string text, float seconds)
        {
            _hintText = text;
            _hintTimer = seconds;
            _hintAlpha = 0f;
            _forceRender = true;
            InvalidateAll();
        }

        private void InvalidateAll()
        {
            _forceRender = true;
            for (int i = 0; i < _overlays.Count; i++) _overlays[i].RequestFullRedraw();
        }

        // ------------------------------------------------------------------
        // 输入
        // ------------------------------------------------------------------

        public bool NeedsMouseAt(int x, int y)
        {
            if (_hidden) return false;
            // 工作区闸门：任务栏（Work 以外的那一条）与工作区外的点永远放行。
            // 鱼可能贴着工作区底边游，但命中盒绝不允许伸进任务栏。
            if (!IsInWorkArea(x, y)) return false;
            // 菜单打开期间：只有菜单矩形接鼠标（自绘菜单靠这条命中的活着）。
            // 其它位置维持原逻辑，桌面点击照常穿透，不会挡住用户。
            if (_menuOpen && _menu != null && _menu.Bounds.Contains(x, y)) return true;
            // 投喂模式：整块工作区都接鼠标（叠加层铺了 alpha=1 的点击接收层），
            // 点鱼身 = 直接喂它，点空白水面 = 在落点撒食。退出方式：Esc / 右键 / 12 秒自动 /
            // 托盘菜单，另有 120 秒墙钟兜底，不会把桌面一直锁住。
            if (FeedMode) return true;
            if (_dragged != null)
            {
                // 拖拽时不要把整块屏幕变成点击接收区：只接鱼身附近，其它地方照常放行。
                Vec2 dp = new Vec2(x, y);
                if (dp.DistanceSqTo(_dragged.Pos) <= 140f * 140f) return true;
            }
            // 只让"真的画在鼠标所在这块叠加层里"的鱼接收鼠标：
            // 叠屏窗口只铺工作区，鱼游过任务栏缝隙时是看不见的（那里没有窗口），
            // 如果还参与命中，就会在窗口边缘留出一条"看不见却点不动"的带子。
            OverlayWindow owner = OverlayStrictAt(new Point(x, y));
            if (owner == null) return false;
            _probeHit.Kind = HitKind.None;
            Aquarium.HitTest(new Vec2(x, y), _probeHit);
            if (_probeHit.Kind != HitKind.Fish || _probeHit.Fish == null) return false;
            Rectangle ob = owner.Bounds;
            return ob.Contains((int)_probeHit.Fish.Pos.X, (int)_probeHit.Fish.Pos.Y);
        }

        /// <summary>点是否落在任一参与游动的显示器工作区内（任务栏条带不算）。</summary>
        private bool IsInWorkArea(int x, int y)
        {
            for (int i = 0; i < Displays.Displays.Count; i++)
            {
                if (Displays.Displays[i].Work.Contains(x, y)) return true;
            }
            return false;
        }

        /// <summary>
        /// 输入态看门狗：两件事。
        /// 1) 菜单打开时，用户点了菜单外（那条消息穿透给了桌面，App 收不到）→ 主动关菜单，
        ///    否则菜单会一直挂在屏幕上、并且它那块矩形一直吃点击。
        /// 2) 左键早就松开了，但拖拽/按压状态还挂着（系统抢走了鼠标捕获、WM_LBUTTONUP 没到）
        ///    → 主动复位，避免"一直有东西在接鼠标"。
        /// </summary>
        private void WatchInputState()
        {
            bool down = (Win32.GetAsyncKeyState(Win32.VK_LBUTTON) & 0x8000) != 0;

            if (_menuOpen)
            {
                if (down)
                {
                    Point c = Win32.CursorPosition();
                    if (_menu == null || !_menu.Bounds.Contains(c)) CloseMenu();
                }
                return;
            }

            if (!down && (_pressed != null || _dragged != null))
            {
                if (_dragged != null)
                {
                    RehomeOnDrop(_dragged);
                    _dragged.Release();   // Fish 自己恢复 PreferredDepth
                    Aquarium.Particles.Ring(_dragged.Pos, Theme.Accent, 30f);
                }
                _dragged = null;
                _pressed = null;
                _suppressCaptureCancel = false;
                ReleaseOwnCapture();
                InvalidateAll();
            }
        }

        public void OnMouseDown(Point screen)
        {
            PressCount++;

            // 菜单打开时左键只服务菜单：命中某项就记下按压行，等松开再执行；
            // 命中的是菜单外/分隔线则不开始任何拖拽，直接关菜单。
            if (_menuOpen)
            {
                TankMenu m = _menu;
                if (m != null)
                {
                    int idx = m.IndexAt(screen);
                    if (idx >= 0)
                    {
                        m.PressedIndex = idx;
                        return;
                    }
                }
                CloseMenu();
                return;
            }

            if (FeedMode) return;

            Vec2 wp = new Vec2(screen.X, screen.Y);
            Aquarium.HitTest(wp, _hit);
            if (_hit.Kind != HitKind.Fish) return;

            _pressed = _hit.Fish;
            _pressScreen = screen;
            _pressTime = _time;

            // 按下即捕获鼠标：鱼的可见像素很小，若等"拖动 16px"再 SetCapture，
            // 鼠标稍微一动就落到透明像素上，移动消息转给桌面窗口，拖拽永远起不来。
            // 捕获在窗口之间转移会触发 WM_CAPTURECHANGED，CancelDrag 的守卫不会清掉按压状态。
            OverlayWindow host = OverlayAt(screen);
            if (host != null)
            {
                // 捕获转移会同步回调 WM_CAPTURECHANGED（可能在 GetCapture 已变之前就进来），
                // 用一个"自己正在申请捕获"的标记把那次回调挡掉。
                _suppressCaptureCancel = true;
                try { host.CaptureMouse(true); }
                finally { _suppressCaptureCancel = false; }
            }
        }

        /// <summary>
        /// 是否真的需要把 WM_MOUSEMOVE 转给 App。悬停/名牌都由 Frame() 里的 PollCursor 采样驱动，
        /// 只有拖拽、菜单悬停、按下过程需要消息级的精度；其余时候每个鼠标移动消息都转发
        /// 会让 CPU 在"用户正常用电脑"时被消息洪泛抬到 5–10%（30ms 的帧循环本身只要 2%）。
        /// </summary>
        internal bool MouseMoveWanted
        {
            get { return _menuOpen || _dragged != null || _pressed != null || FeedMode; }
        }

        public void OnMouseMove(Point screen)
        {
            MoveCount++;

            // 菜单打开时鼠标移动只更新悬停项，绝不驱动鱼的拖拽。
            if (_menuOpen)
            {
                TankMenu m = _menu;
                if (m != null && m.SetHover(screen)) InvalidateMenuRect();
                return;
            }

            if (_pressed == null) return;

            if (_dragged == null)
            {
                int dx = screen.X - _pressScreen.X;
                int dy = screen.Y - _pressScreen.Y;
                if (dx * dx + dy * dy < 16) return;

                try
                {
                    _dragged = _pressed;
                    _dragged.Grab();   // Fish 自己管理抓取期间的深度目标
                    _dragOffset = _dragged.Pos - new Vec2(screen.X, screen.Y);

                    OverlayWindow o = OverlayAt(_pressScreen);
                    if (o != null)
                    {
                        _suppressCaptureCancel = true;
                        try { o.CaptureMouse(true); }
                        finally { _suppressCaptureCancel = false; }
                    }

                    // SetCapture 可能同步触发 WM_CAPTURECHANGED（捕获在窗口之间转移）。
                    // 万一状态被清掉了，这一帧先退出，绝不能在空引用上继续。
                    if (_dragged == null || _pressed == null) return;

                    Aquarium.Particles.Bubbles(_dragged.Pos, 4, 20f);
                }
                catch (Exception ex)
                {
                    // 真实鼠标路径里出现过的空引用（用户日志里 10 次）：不要让它变成 ThreadException 弹窗，
                    // 记下足够的状态现场，下一次就能直接定位。
                    _dragged = null;
                    Log.Error("DragBegin pressed=" + DescribePressed()
                        + " overlays=" + _overlays.Count
                        + " particles=" + (Aquarium == null || Aquarium.Particles == null ? "null" : Aquarium.Particles.Count.ToString())
                        + " menu=" + _menuOpen + " feed=" + FeedMode + " hidden=" + _hidden
                        + " capture=" + Win32.GetCapture().ToString(), ex);
                    return;
                }
            }

            // 跟随与抛掷速度、角度统一交给 Fish.DragTo 按 dt 处理，避免帧率耦合。
            Vec2 target = new Vec2(screen.X, screen.Y) + _dragOffset;
            _dragged.DragTo(target, _dt);
        }

        private string DescribePressed()
        {
            Fish f = _pressed;
            if (f == null) return "null";
            string spec = f.Spec == null ? "spec-null" : f.Spec.Id;
            string name = f.Name == null ? "name-null" : f.Name;
            return name + "/" + spec + "/" + f.State.ToString()
                 + "@" + f.Pos.X.ToString("F0") + "," + f.Pos.Y.ToString("F0");
        }

        public void OnMouseUp(Point screen)
        {
            // 菜单打开时：松开位置与按下位置是同一行才算点了这一项（经典菜单语义）。
            if (_menuOpen)
            {
                TankMenu m = _menu;
                TankMenuCommand cmd = TankMenuCommand.None;
                Fish target = null;
                if (m != null)
                {
                    int idx = m.IndexAt(screen);
                    // 经典菜单语义：按下/松开在同一项才算点击；但若没收到按下（例如鼠标在
                    // 叠加层之外按下再移进来），落在菜单项上的松开也执行，避免"看得见点不着"。
                    if (idx >= 0 && (m.PressedIndex == -1 || idx == m.PressedIndex))
                    {
                        cmd = m.CommandAt(idx);
                        target = m.Target;
                    }
                    m.PressedIndex = -1;
                }
                CloseMenu();
                if (target != null && cmd != TankMenuCommand.None) ExecuteMenuCommand(target, cmd);
                return;
            }

            if (FeedMode)
            {
                // 投喂模式整块工作区都被"点击接收层"接住：点鱼 → 直接喂它；点空白 → 落点撒食。
                Vec2 wp = new Vec2(screen.X, screen.Y);
                Aquarium.HitTest(wp, _hit);
                if (_hit.Kind == HitKind.Fish && _hit.Fish != null) FeedFish(_hit.Fish);
                else DropFood(wp);
                return;
            }

            if (_dragged != null)
            {
                RehomeOnDrop(_dragged);
                _dragged.Release();   // Fish 自己恢复 PreferredDepth 并处理 ThrowVel
                Aquarium.Particles.Ring(_dragged.Pos, Theme.Accent, 30f);
                _dragged = null;
                Win32.ReleaseCapture();
                _pressed = null;
                return;
            }

            if (_pressed != null && !_suppressPet && _time - _pressTime < 0.18f)
            {
                _lastClicked = _pressed;
                _lastClickTime = _time;
                _petPending = _pressed;
                _petPendingTime = _time;
                _petPendingAt = new Vec2(screen.X, screen.Y);
            }

            _suppressPet = false;
            _pressed = null;
            ReleaseOwnCapture();
        }

        private bool WeOwnCapture()
        {
            IntPtr cap = Win32.GetCapture();
            if (cap == IntPtr.Zero) return false;
            for (int i = 0; i < _overlays.Count; i++)
            {
                if (_overlays[i].Handle == cap) return true;
            }
            return false;
        }

        private void ReleaseOwnCapture()
        {
            if (WeOwnCapture()) Win32.ReleaseCapture();
        }

        /// <summary>
        /// 把鱼拖到别的屏幕松手后，让它的 Home 跟着落在新屏幕上。
        /// 否则"离开 Home 屏会游回去"的牵引会立刻把用户刚放下的鱼带走。
        /// </summary>
        private void RehomeOnDrop(Fish f)
        {
            if (f == null) return;
            DisplayInfo at = Aquarium.World.DisplayAt(f.Pos);
            if (at == null) return;
            f.HomeDisplay = at.Device;
            int idx = Aquarium.World.IndexOfDisplay(at);
            if (idx >= 0) f.HomeDisplayIndex = idx;
        }

        public void CancelDrag()
        {
            // 自己正在申请捕获时，系统会同步派发 WM_CAPTURECHANGED 给失去捕获的窗口；
            // 那不是"用户松手/外部抢焦点"，不能清掉按压状态（旧版本在这里空引用崩溃）。
            if (_suppressCaptureCancel) return;

            // 捕获只是在自家叠加层之间转移时同样不是取消。
            if (WeOwnCapture()) return;

            if (_dragged != null)
            {
                _dragged.Release();   // Fish 自己恢复 PreferredDepth
                _dragged = null;
            }
            _pressed = null;
        }

        public void OnDoubleClick(Point screen)
        {
            if (_menuOpen)
            {
                CloseMenu();
                return;
            }
            if (FeedMode) return;
            Vec2 wp = new Vec2(screen.X, screen.Y);
            // 第一击会让鱼撒欢游走，第二击可能已经落空；优先喂上一次点中的那条
            Fish target = null;
            double dbl = SystemInformation.DoubleClickTime / 1000.0;
            if (_lastClicked != null && _time - _lastClickTime < dbl) target = _lastClicked;
            if (target == null)
            {
                Aquarium.HitTest(wp, _hit);
                if (_hit.Kind == HitKind.Fish) target = _hit.Fish;
            }
            if (target == null) return;

            FeedFish(target);
            _petPending = null;
            _suppressPet = true;
            _pressed = null;
        }

        public void OnRightClick(Point screen)
        {
            // 菜单已开：右键先关菜单；如果这次右键落在菜单外、又正好点在别的鱼身上，
            // 就在那次点击的位置把菜单重新弹到新鱼上（很像系统菜单的换目标行为）。
            if (_menuOpen)
            {
                TankMenu old = _menu;
                bool inside = old != null && old.Bounds.Contains(screen);
                CloseMenu();
                if (inside) return;
                if (FeedMode) return;
                Vec2 op = new Vec2(screen.X, screen.Y);
                Aquarium.HitTest(op, _hit);
                if (_hit.Kind == HitKind.Fish) OpenFishMenu(_hit.Fish, screen);
                return;
            }

            if (FeedMode)
            {
                SetFeedMode(false);
                return;
            }

            Vec2 wp = new Vec2(screen.X, screen.Y);
            Aquarium.HitTest(wp, _hit);
            if (_hit.Kind == HitKind.Fish)
            {
                OpenFishMenu(_hit.Fish, screen);
            }
        }

        private OverlayWindow OverlayAt(Point p)
        {
            for (int i = 0; i < _overlays.Count; i++)
            {
                if (_overlays[i].Bounds.Contains(p)) return _overlays[i];
            }
            // 不在任何叠加层里就返回 null，绝不退回第 0 块（跨屏时会被错误窗口捕获）。
            return null;
        }

        /// <summary>严格版：点不在任何叠加层窗口里就返回 null（不退回第 0 块）。</summary>
        private OverlayWindow OverlayStrictAt(Point p)
        {
            for (int i = 0; i < _overlays.Count; i++)
            {
                if (_overlays[i].Bounds.Contains(p)) return _overlays[i];
            }
            return null;
        }

        // ------------------------------------------------------------------
        // 行为
        // ------------------------------------------------------------------

        private void DropFood(Vec2 at)
        {
            Vec2 p = new Vec2(at.X, at.Y);
            if (!Displays.IsVisible(_cursor))
            {
                p = Aquarium.World.NearestWater(p, 20f);
            }
            Food f = Aquarium.AddFood(p);
            Aquarium.Particles.Ring(p, Theme.Amber, 22f);
            Settings.TotalFeeds++;
            _saveTimer = 1.5f;
        }

        private void FeedFish(Fish f)
        {
            Vec2 at = f.HeadPoint() + Vec2.FromAngle(f.Angle) * (f.Spec.ScaledLength(f.Depth) * 0.30f);
            Food food = Aquarium.AddFood(at);
            f.FeedAt(at);
            Aquarium.Particles.Ring(at, Theme.Amber, 20f);
            Aquarium.Particles.Sparks(at, 4, Theme.Amber, 40f);
            Settings.TotalFeeds++;
            _saveTimer = 1.5f;
        }

        public void ApplySettings()
        {
            _forceRender = true;
            Settings.Normalize();
            // 每块参与游动的屏幕最多 20 条：上限随选中屏幕数变化，超了就地收紧。
            int cap = Settings.EffectiveFishCap(ActiveDisplayCount());
            if (Settings.FishCount > cap) Settings.FishCount = cap;
            Aquarium.SyncFish(Settings.FishCount, Settings.Species, Settings);
            Aquarium.SetSpecies(Settings.Species);
            ApplyFishTraits();
            _saveTimer = 1.0f;
            InvalidateAll();
            RefreshPanelIfVisible();
        }

        /// <summary>设置被菜单/托盘等外部入口改过时，让打开着的面板立刻跟上（而不是等下次脏标记）。</summary>
        private void RefreshPanelIfVisible()
        {
            if (_panel == null || !_panel.Visible) return;
            try
            {
                _panel.RefreshFromSettings();
                _panel.Render(0f);
            }
            catch (Exception ex)
            {
                Log.Error("RefreshPanel", ex);
            }
        }

        /// <summary>面板/菜单改鱼群数量（1..99），立即生效并按所选屏幕数收紧上限。</summary>
        public void SetFishCount(int count)
        {
            int cap = Settings.EffectiveFishCap(ActiveDisplayCount());
            if (count < Settings.MinFishCount) count = Settings.MinFishCount;
            if (count > Settings.MaxFishCount) count = Settings.MaxFishCount;
            if (count > cap) count = cap;
            if (Settings.FishCount == count) return;
            Settings.FishCount = count;
            ApplySettings();
        }

        /// <summary>
        /// 限定鱼参与哪些显示器（设备名列表，空列表 = 全部）。不存在/重复的设备名直接丢弃。
        /// </summary>
        public void SetDisplayRange(List<string> devices)
        {
            if (Settings == null) return;
            List<string> list = new List<string>();
            if (devices != null && Displays != null)
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    string dev = devices[i];
                    if (string.IsNullOrEmpty(dev) || list.Contains(dev)) continue;
                    for (int j = 0; j < Displays.Displays.Count; j++)
                    {
                        if (Displays.Displays[j].Device == dev) { list.Add(dev); break; }
                    }
                }
            }
            Settings.Displays = list;
            ApplySettings();
        }

        /// <summary>
        /// 把活鱼培养出的名字与亲密度回写到 Settings.Fish[i]，避免 TraitsApplier
        /// 用记录里的旧值把亲密度清零。只碰 Name / Affinity，其它个性字段保持面板编辑结果。
        /// </summary>
        private void SyncFishRecords()
        {
            if (Settings == null) return;
            for (int i = 0; i < Aquarium.Fish.Count; i++)
            {
                Fish f = Aquarium.Fish[i];
                if (f == null) continue;
                FishRecord rec = Settings.RecordAt(i);
                if (!string.IsNullOrEmpty(f.Name)) rec.Name = Settings.TrimName(f.Name);
                int v = (int)Math.Round(Mathf.Clamp01(f.Affinity) * 100f);
                rec.Affinity = Math.Max(0, Math.Min(100, v));
            }
        }

        /// <summary>
        /// 把 Settings.Fish[i] 的档案（名字/鱼种/性格/颜色/游动/深度/区域/群游）写回现存鱼。
        /// 只改属性不重建鱼：位置、亲密度、状态都保留，改完立刻可见。
        /// </summary>
        public void ApplyFishTraits()
        {
            if (Settings == null) return;
            // 首次启动时长：记录里是上次保存的亲密度，活鱼刚创建还是 0，
            // 此时回写会把培养结果抹掉；先让 TraitsApplier 把记录值灌进活鱼，之后才允许回写。
            if (_traitsSeeded) SyncFishRecords();
            TraitsApplier.Apply(Aquarium.Fish, Settings);
            _traitsSeeded = true;
            _saveTimer = 1.0f;
            InvalidateAll();
        }

        // 「随机生成鱼只」用的名字池（中文短名，TrimName 保证 ≤10 字）
        private static readonly string[] TraitNamePool =
        {
            "小圆", "阿蓝", "泡泡", "元宝", "闪电", "团子", "海盐", "赛博",
            "小满", "琉璃", "墨墨", "橙子", "星尘", "布丁", "雷达", "浪花"
        };

        /// <summary>为全部鱼随机一套名字与个性（写回 Settings.Fish 后立即生效）。</summary>
        public void RandomizeFishTraits()
        {
            if (Settings == null) return;
            Settings.Normalize();
            Random rng = new Random(unchecked(Environment.TickCount * 31 + 7));
            int count = Settings.FishCount;
            if (count > Settings.Fish.Count) count = Settings.Fish.Count;
            for (int i = 0; i < count; i++)
            {
                FishRecord rec = Settings.RecordAt(i);
                // 名字：名字池随机拼一个序号后缀，避免 60 条鱼重名难分辨
                string baseName = TraitNamePool[rng.Next(TraitNamePool.Length)];
                rec.Name = Settings.TrimName(baseName + (1 + rng.Next(9)));
                // 从 1 开始取：0 是"随鱼种"，随机化时给每条鱼一个具体个性
                rec.Personality = Settings.PersonalityIds[rng.Next(1, Settings.PersonalityIds.Length)];
                rec.Movement = Settings.MovementIds[rng.Next(1, Settings.MovementIds.Length)];
                rec.Depth = Settings.DepthIds[rng.Next(1, Settings.DepthIds.Length)];
                rec.Zone = Settings.ZoneIds[rng.Next(1, Settings.ZoneIds.Length)];
                rec.ColorShift = (float)(rng.NextDouble() * 1.6 - 0.8);
                rec.Schooling = rng.Next(4) != 0;
            }
            ApplyFishTraits();
            ShowHint("已重新随机所有鱼的名字与个性", 2.2f);
        }

        /// <summary>打开快速面板并定位到某条鱼的档案卡。</summary>
        public void OpenFishEditor(int fishIndex)
        {
            if (fishIndex < 0) fishIndex = 0;
            ShowPanel();
            if (_panel == null) return;
            _panel.FocusFish(fishIndex);
        }

        /// <summary>当前参与游动的屏幕数（Settings.Displays 为空 = 全部屏幕）。</summary>
        private int ActiveDisplayCount()
        {
            if (Displays == null || Displays.Displays.Count == 0) return 1;
            if (Settings == null || Settings.Displays == null || Settings.Displays.Count == 0)
                return Displays.Displays.Count;
            int n = 0;
            for (int i = 0; i < Displays.Displays.Count; i++)
            {
                if (Settings.Displays.Contains(Displays.Displays[i].Device)) n++;
            }
            return n < 1 ? 1 : n;
        }

        public void SetSpecies(string id)
        {
            if (Settings.Species == id) return;
            Settings.Species = id;
            ApplySettings();
        }

        /// <summary>速度倍率只要写回设置即可，鱼群每帧读取，不必重建。</summary>
        public void SetSpeedScale(double scale)
        {
            if (scale < Settings.MinSpeedScale) scale = Settings.MinSpeedScale;
            if (scale > Settings.MaxSpeedScale) scale = Settings.MaxSpeedScale;
            if (Math.Abs(Settings.SpeedScale - scale) < 0.0001) return;
            Settings.SpeedScale = scale;
            _saveTimer = 0.8f;
            RefreshPanelIfVisible();
        }

        public void SetOpacity(double opacity)
        {
            if (opacity < 0.35) opacity = 0.35;
            if (opacity > 1.0) opacity = 1.0;
            if (Math.Abs(Settings.Opacity - opacity) < 0.0001) return;
            Settings.Opacity = opacity;
            _saveTimer = 0.8f;
            InvalidateAll();
            RefreshPanelIfVisible();
        }

        /// <summary>开关类设置的统一落盘入口（面板调用后负责重绘）。</summary>
        public void TouchSettings()
        {
            _saveTimer = 0.8f;
        }

        public void TogglePause()
        {
            Settings.Paused = !Settings.Paused;
            _saveTimer = 0.2f;
            _forceRender = true;
            ShowHint(Settings.Paused ? "鱼群已暂停" : "鱼群继续游动", 2.0f);
        }

        public void ToggleFeedMode()
        {
            SetFeedMode(!FeedMode);
        }

        private void SetFeedMode(bool on)
        {
            FeedMode = on;
            _feedTimer = on ? 12f : 0f;
            _feedModeWallClock = 0f;
            _forceRender = true;
            InvalidateAll();
            if (on) ShowHint("投喂模式：点击鱼喂食，空白处不拦截", 3.0f);
            UpdateEscapeHook();
        }

        /// <summary>Esc：先关菜单，再退出投喂模式。</summary>
        internal void OnEscape()
        {
            if (_menuOpen)
            {
                CloseFishMenu();
                return;
            }
            if (FeedMode)
            {
                SetFeedMode(false);
                ShowHint("已退出投喂模式", 1.6f);
            }
        }

        /// <summary>
        /// 安装/卸载低层键盘钩子。叠加层全都 WS_EX_NOACTIVATE，普通键盘消息根本到不了本进程，
        /// 只有菜单打开或投喂模式时才需要 Esc，所以其余时间不装，尽量不干扰系统。
        /// </summary>
        private void UpdateEscapeHook()
        {
            bool want = _menuOpen || FeedMode;
            if (want)
            {
                if (_escapeHook != IntPtr.Zero) return;
                if (_escapeProc == null) _escapeProc = EscapeProc;   // 委托必须由字段持住，否则被 GC 后钩子回调会崩
                _escapeHook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _escapeProc,
                    Win32.GetModuleHandle(null), 0);
                if (_escapeHook == IntPtr.Zero)
                {
                    Log.Write("[hook] Esc 键盘钩子安装失败 err="
                        + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                }
            }
            else
            {
                if (_escapeHook == IntPtr.Zero) return;
                Win32.UnhookWindowsHookEx(_escapeHook);
                _escapeHook = IntPtr.Zero;
            }
        }

        /// <summary>钩子回调里只往自己的叠加层窗口投递一条消息，真正的关闭动作回到消息循环里做，避免重入。</summary>
        private IntPtr EscapeProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            // 低层钩子回调抛异常会被系统静默卸载，因此这里必须兜住所有异常，
            // 且无论成功失败都要把消息交给下一个钩子。
            try
            {
                if (nCode >= 0 &&
                    (wParam == new IntPtr(Win32.WM_KEYDOWN) || wParam == new IntPtr(Win32.WM_SYSKEYDOWN)))
                {
                    Win32.KBDLLHOOKSTRUCT k = (Win32.KBDLLHOOKSTRUCT)
                        System.Runtime.InteropServices.Marshal.PtrToStructure(lParam, typeof(Win32.KBDLLHOOKSTRUCT));
                    if (k.vkCode == Win32.VK_ESCAPE)
                    {
                        OverlayWindow w = OverlayAt(Win32.CursorPosition());
                        if (w != null) Win32.PostMessage(w.Handle, Win32.WM_APP_ESCAPE, IntPtr.Zero, IntPtr.Zero);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("EscapeProc", ex);
            }
            return Win32.CallNextHookEx(_escapeHook, nCode, wParam, lParam);
        }

        /// <summary>
        /// 滚轮撒食：在鱼缸（叠加层）上向上滚一格 = 撒 1~3 粒鱼食；向下滚不做事，避免误删。
        /// 说明：叠加层在空白处是整窗穿透的，所以滚轮只有在光标压到鱼身上（投喂模式下同样如此）时才会传到这里。
        /// </summary>
        public void OnWheelFeed(Point screen, int delta)
        {
            if (_hidden || _disposed) return;
            if (_menuOpen) return;   // 菜单打开时滚轮不该撒食
            if (delta <= 0) return;
            int n = delta / 120;
            if (n < 1) n = 1;
            if (n > 3) n = 3;
            for (int i = 0; i < n; i++)
            {
                float dx = (i - (n - 1) * 0.5f) * 9f;
                DropFood(new Vec2(screen.X + dx, screen.Y));
            }
            ShowHint("滚轮撒食 +" + n, 1.2f);
        }

        public void ToggleHidden()
        {
            _hidden = !_hidden;
            for (int i = 0; i < _overlays.Count; i++)
            {
                if (_hidden) _overlays[i].HideAll();
                else
                {
                    _overlays[i].ShowAll();
                    _overlays[i].RequestFullRedraw();
                    _forceRender = true;
                }
            }
            if (_tray != null)
            {
                _tray.Text = _hidden ? "CyberFish · 已隐身（Ctrl+Alt+F 唤回）" : "CyberFish · 赛博养鱼";
            }
            Log.Write("隐身切换：" + _hidden);
        }

        public void ToggleAutostart()
        {
            bool want = !AutostartOn;
            bool ok = Autostart.SetEnabled(want);
            AutostartOn = Autostart.IsEnabled();
            if (!ok)
            {
                ShowHint("开机自启设置失败（注册表写入被拒绝）", 4f);
            }
            else
            {
                ShowHint(AutostartOn ? "已设为开机自动启动" : "已取消开机自动启动", 2.4f);
            }
            Log.Write("自启切换：目标=" + want + " 实际=" + AutostartOn);
        }

        public void Quit()
        {
            if (_quitting) return;
            _quitting = true;
            Log.Write("退出");
            try
            {
                SyncFishRecords();
                Settings.Save();
            }
            catch (Exception) { }
            Dispose();
            Application.Exit();
        }

        // ------------------------------------------------------------------
        // 面板与菜单
        // ------------------------------------------------------------------

        public void TogglePanel()
        {
            if (_panel == null) return;
            if (_panel.Visible)
            {
                _panel.Hide();
                return;
            }
            ShowPanel();
        }

        public void ShowPanel()
        {
            if (_panel == null) return;
            if (_dragged != null)
            {
                ShowHint("请先放下鱼，再打开快速面板", 2.2f);
                return;
            }
            DisplayInfo d = Displays.Primary;
            Rectangle work = d != null ? d.Work : Screen.PrimaryScreen.WorkingArea;
            _panel.ShowAt(work);
            _panel.Render(0f);
        }

        private ToolStripMenuItem MenuItem(string text, EventHandler onClick)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            it.ForeColor = Theme.TextHigh;
            if (onClick != null) it.Click += onClick;
            return it;
        }

        private ToolStripMenuItem MenuHeader(string text)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            it.Enabled = false;
            it.ForeColor = Theme.TextLow;
            return it;
        }

        private ContextMenuStrip NewMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new NeonMenuRenderer();
            m.BackColor = Theme.Ink;
            m.ForeColor = Theme.TextHigh;
            m.Font = Theme.FontRegular(12.5f);
            m.ShowImageMargin = false;
            m.Padding = new Padding(4, 6, 4, 6);
            return m;
        }

        private ContextMenuStrip BuildGlobalMenu()
        {
            ContextMenuStrip m = NewMenu();
            m.Opening += delegate
            {
                m.Items.Clear();

                ToolStripMenuItem species = new ToolStripMenuItem("切换鱼种");
                species.ForeColor = Theme.TextHigh;
                for (int i = 0; i < Species.All.Length; i++)
                {
                    SpeciesDef sp = Species.All[i];
                    ToolStripMenuItem sub = new ToolStripMenuItem(sp.Name);
                    sub.Checked = Settings.Species == sp.Id;
                    string id = sp.Id;
                    sub.Click += delegate
                    {
                        Settings.Species = id;
                        ApplySettings();
                    };
                    species.DropDownItems.Add(sub);
                }
                species.DropDown.Renderer = new NeonMenuRenderer();
                m.Items.Add(species);

                ToolStripMenuItem count = new ToolStripMenuItem("鱼群数量");
                count.ForeColor = Theme.TextHigh;
                // 上限跟着参与游动的屏幕数走（每屏 20 条），超上限的预设直接不显示。
                int cap = Settings.EffectiveFishCap(ActiveDisplayCount());
                int[] options = { 1, 3, 6, 10, 20, 40, 60 };
                bool hasCurrent = false;
                for (int i = 0; i < options.Length; i++)
                {
                    int n = options[i];
                    if (n > cap) continue;
                    if (Settings.FishCount == n) hasCurrent = true;
                    ToolStripMenuItem sub = new ToolStripMenuItem(n + " 条");
                    sub.Checked = Settings.FishCount == n;
                    sub.Click += delegate { SetFishCount(n); };
                    count.DropDownItems.Add(sub);
                }
                if (!hasCurrent)
                {
                    ToolStripMenuItem now = new ToolStripMenuItem(Settings.FishCount + " 条（当前）");
                    now.Checked = true;
                    now.ForeColor = Theme.TextHigh;
                    count.DropDownItems.Add(now);
                }
                count.DropDownItems.Add(new ToolStripSeparator());
                count.DropDownItems.Add(MenuHeader("每屏最多 " + Settings.MaxFishPerDisplay
                    + " 条 · 当前上限 " + cap + " 条"));
                ToolStripMenuItem custom = new ToolStripMenuItem("自定义…（快速面板）");
                custom.ForeColor = Theme.TextHigh;
                custom.Click += delegate { ShowPanel(); };
                count.DropDownItems.Add(custom);
                count.DropDown.Renderer = new NeonMenuRenderer();
                m.Items.Add(count);

                ToolStripMenuItem mixed = new ToolStripMenuItem("混养（每条鱼不同鱼种）");
                mixed.Checked = Settings.MixedSpecies;
                mixed.ForeColor = Theme.TextHigh;
                mixed.Click += delegate
                {
                    Settings.MixedSpecies = !Settings.MixedSpecies;
                    ApplySettings();
                    ShowHint(Settings.MixedSpecies ? "已开启混养" : "已关闭混养", 2.0f);
                };
                m.Items.Add(mixed);

                m.Items.Add(MenuItem("游动范围…", delegate { ShowPanel(); }));

                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(MenuItem(FeedMode ? "退出投喂模式" : "投喂模式", delegate { ToggleFeedMode(); }));
                m.Items.Add(MenuItem(Settings.Paused ? "继续游动" : "暂停游动", delegate { TogglePause(); }));
                m.Items.Add(MenuItem("清理鱼食", delegate { Aquarium.ClearFood(); InvalidateAll(); }));
                m.Items.Add(new ToolStripSeparator());

                ToolStripMenuItem auto = new ToolStripMenuItem("开机自启");
                auto.Checked = AutostartOn;
                auto.ForeColor = Theme.TextHigh;
                auto.Click += delegate { ToggleAutostart(); };
                m.Items.Add(auto);

                m.Items.Add(MenuItem("快速面板…", delegate { ShowPanel(); }));
                m.Items.Add(MenuItem("操作提示", delegate
                {
                    ShowHint("点击鱼可以摸它 · 按住可以拎起来 · 双击喂食", 8f);
                }));
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(MenuItem(_hidden ? "显示鱼群" : "隐身", delegate { ToggleHidden(); }));
                m.Items.Add(MenuItem("退出", delegate { Quit(); }));
            };
            return m;
        }

        // ------------------------------------------------------------------
        // 鱼菜单：自绘在叠加层里（TankMenu），命中与点击全部走 App 自己的消息处理。
        // 不用 ContextMenuStrip：没有外部窗口，也就没有 z 序、前台激活、鼠标捕获的问题。
        // ------------------------------------------------------------------

        /// <summary>
        /// 在某条鱼旁边打开菜单（screen 是屏幕坐标）。
        /// 菜单只是叠加层里的一块自绘区域，谁的叠加层盖着它，就由那个叠加层画出来。
        /// </summary>
        public void OpenFishMenu(Fish f, Point screen)
        {
            if (f == null || _hidden || _disposed) return;
            if (FeedMode)
            {
                SetFeedMode(false);
                ShowHint("菜单与投喂模式不同时打开，已退出投喂模式", 2.0f);
            }

            TankMenu menu = _menu;
            if (menu == null) menu = new TankMenu();
            menu.Build(f);

            DisplayInfo display = Displays != null ? Displays.Find(screen) : null;
            if (display == null && Displays != null) display = Displays.Primary;
            Rectangle work = display != null
                ? display.Work
                : Screen.FromPoint(screen).WorkingArea;
            Point at = ClampMenuPoint(screen, menu.PreferredSize);
            menu.Place(at, work);

            _menu = menu;
            _menuOpen = true;
            ClearMenuInteraction();
            UpdateEscapeHook();
            InvalidateAll();
            RefreshHitTestAtCursor();
            Log.Write("打开自绘鱼菜单 " + f.Name + " @" + screen.X + "," + screen.Y
                + " rect=" + menu.Bounds);
        }

        /// <summary>关闭鱼菜单（没打开也安全）。</summary>
        public void CloseMenu()
        {
            if (_menu == null && !_menuOpen) return;
            _menu = null;
            _menuOpen = false;
            ClearMenuInteraction();
            UpdateEscapeHook();
            InvalidateAll();
            RefreshHitTestAtCursor();
        }

        /// <summary>旧测试入口的兼容别名。</summary>
        public void CloseFishMenu()
        {
            CloseMenu();
        }

        public bool MenuOpen
        {
            get { return _menuOpen; }
        }

        /// <summary>菜单期间的拖拽/悬停/捕获都清掉：菜单打开时鼠标只用于选菜单。</summary>
        private void ClearMenuInteraction()
        {
            _hovered = null;
            _nameplateAlpha = 0f;
            _hoverTime = 0f;
            _petPending = null;
            _suppressPet = true;
            CancelDrag();
            Win32.ReleaseCapture();
        }

        /// <summary>悬停项变了：只重画菜单那块矩形，不整屏刷新。</summary>
        private void InvalidateMenuRect()
        {
            if (_menu == null) return;
            Rectangle b = _menu.Bounds;
            for (int i = 0; i < _overlays.Count; i++)
            {
                if (_overlays[i] == null || _overlays[i].Display == null) continue;
                if (!_overlays[i].Bounds.IntersectsWith(b)) continue;
                _overlays[i].InvalidateScreen(b);
            }
        }

        /// <summary>光标原地不动时也让窗口管理器按新样式重算一次命中。</summary>
        private void RefreshHitTestAtCursor()
        {
            Point c = Win32.CursorPosition();
            for (int i = 0; i < _overlays.Count; i++)
            {
                if (_overlays[i] == null || _overlays[i].Display == null) continue;
                if (_overlays[i].Bounds.Contains(c))
                {
                    // 菜单矩形可能跨屏，命中的每一层都要重算，不能找到一块就退出。
                    _overlays[i].RefreshHitTest();
                }
            }
        }

        /// <summary>执行被点中的菜单项（调用时菜单已经关掉）。</summary>
        private void ExecuteMenuCommand(Fish f, TankMenuCommand cmd)
        {
            if (f == null) return;
            switch (cmd)
            {
                case TankMenuCommand.Pet:
                    f.Pet(new Vec2(_cursor.X, _cursor.Y));
                    Aquarium.Particles.Hearts(f.Pos, 5, Theme.Magenta);
                    Settings.TotalPets++;
                    _saveTimer = 1.5f;
                    InvalidateAll();
                    break;
                case TankMenuCommand.Feed:
                    FeedFish(f);
                    InvalidateAll();
                    break;
                case TankMenuCommand.Follow:
                    f.Follow = !f.Follow;
                    ShowHint(f.Follow ? f.Name + " 开始跟着你" : f.Name + " 自己去玩了", 2.2f);
                    _saveTimer = 0.5f;
                    InvalidateAll();
                    break;
                case TankMenuCommand.EditFish:
                    OpenFishEditor(Aquarium.Fish.IndexOf(f));
                    break;
                case TankMenuCommand.FeedMode:
                    ToggleFeedMode();
                    break;
                case TankMenuCommand.QuickPanel:
                    ShowPanel();
                    break;
            }
        }

        /// <summary>把菜单左上角夹进工作区（屏幕坐标 + 菜单尺寸）。</summary>
        private static Point ClampMenuPoint(Point at, Size size)
        {
            Rectangle work = Screen.FromPoint(at).WorkingArea;
            int margin = 6;
            int x = at.X;
            int y = at.Y;
            if (x + size.Width > work.Right - margin) x = work.Right - margin - size.Width;
            if (y + size.Height > work.Bottom - margin) y = work.Bottom - margin - size.Height;
            if (x < work.Left + margin) x = work.Left + margin;
            if (y < work.Top + margin) y = work.Top + margin;
            return new Point(x, y);
        }

        // ------------------------------------------------------------------
        // 以下内部入口只给 --tank-menu-test 自动回归使用，不参与正常交互
        // ------------------------------------------------------------------

        internal ContextMenuStrip FishMenuForTest
        {
            get { return null; }   // 自绘菜单没有 ContextMenuStrip 了
        }

        internal TankMenu MenuForTest
        {
            get { return _menu; }
        }

        /// <summary>面板访问器（面板 agent 的 FocusFish 等测试入口用）。</summary>
        internal QuickPanel PanelForTest
        {
            get { return _panel; }
        }

        /// <summary>审计用：确保面板对象已创建（正常启动时是惰性创建的）。</summary>
        internal void EnsurePanelForTest()
        {
            if (_panel == null) CreatePanel();
        }

        internal List<OverlayWindow> OverlaysForTest
        {
            get { return _overlays; }
        }

        internal void ShowFishMenuForTest(Fish f, Point at)
        {
            OpenFishMenu(f, at);
        }

        internal void CloseMenuForTest()
        {
            CloseMenu();
        }

        internal void SetFeedModeForTest(bool on)
        {
            SetFeedMode(on);
        }

        /// <summary>命中审计用：直接指定/清空拖拽态。</summary>
        internal Fish DraggedForTest
        {
            get { return _dragged; }
            set { _dragged = value; }
        }

        /// <summary>命中审计用：返回 NeedsMouseAt 用的探针（避免审计每次重新构造）。</summary>
        internal HitResult ProbeHitForTest
        {
            get { return _probeHit; }
        }

        internal void ClearFoodForTest()
        {
            Aquarium.ClearFood();
            InvalidateAll();
        }

        internal bool SuppressSettingsSaveForTest
        {
            set { _suppressSaveForTest = value; }
        }

        internal void CreateOverlaysForTest()
        {
            if (Displays == null) Displays = DisplaySet.Query();
            CreateOverlays();
        }

        internal void RenderFrameForTest()
        {
            Render();
        }

        internal bool TimerRunningForTest
        {
            get { return _timer != null && _timer.Enabled; }
        }

        internal void StartTimerForTest()
        {
            if (_timer != null) return;
            _lastTick = Stopwatch.GetTimestamp();
            _timer = new Timer();
            _timer.Interval = 26;
            _timer.Tick += OnTick;
            _timer.Start();
        }

        internal void CreateMessageWindowForTest()
        {
            if (_msg != null) return;
            CreateMessageWindow();
        }

        internal bool EscapeHookActiveForTest
        {
            get { return _escapeHook != IntPtr.Zero; }
        }

        // ------------------------------------------------------------------
        // 显示器变化
        // ------------------------------------------------------------------

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            try
            {
                _forceRender = true;
                Log.Write("显示器配置变化，重建叠加层");
                DisplaySet set = DisplaySet.Query();
                Displays = set;
                Aquarium.ApplyDisplays(set);
                CreateOverlays();
            }
            catch (Exception ex)
            {
                Log.Error("OnDisplayChanged", ex);
            }
        }
    }
}
