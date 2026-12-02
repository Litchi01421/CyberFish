using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CyberFish.Art;
using CyberFish.Core;
using CyberFish.Native;
using CyberFish.Sim;
using CyberFish.UI;

namespace CyberFish
{
    internal sealed class AppHost : ApplicationContext
    {
        private readonly App _app;

        public AppHost(bool autoStarted)
        {
            _app = new App(autoStarted);
            _app.Start();
        }

        protected override void ExitThreadCore()
        {
            try
            {
                _app.Dispose();
            }
            catch (Exception) { }
            base.ExitThreadCore();
        }
    }

    internal static class Program
    {
        private const string MutexName = "Local\\CyberFish.v3.SingleInstance";
        private const string ActivateMessage = "CyberFish.Activate.v2";

        [STAThread]
        private static void Main(string[] args)
        {
            bool autoStarted = Array.IndexOf(args, "--autostart") >= 0;

            int ib = Array.IndexOf(args, "--icon-build");
            if (ib >= 0)
            {
                string iconPath = ib + 1 < args.Length ? args[ib + 1] : "assets/app.ico";
                IconBuilder.Build(iconPath);
                return;
            }

            int pt = Array.IndexOf(args, "--panel-test");
            if (pt >= 0)
            {
                SelfTest.RenderPanel(pt + 1 < args.Length ? args[pt + 1] : "panel.png");
                return;
            }

            int rt = Array.IndexOf(args, "--render-test");
            if (rt >= 0)
            {
                string outPath = rt + 1 < args.Length ? args[rt + 1] : "render-test.png";
                SelfTest.RenderSheet(outPath);
                SelfTest.AlphaProbe(outPath + ".alpha.png");
                return;
            }

            int lt = Array.IndexOf(args, "--light-test");
            if (lt >= 0)
            {
                SelfTest.LightProbe(lt + 1 < args.Length ? args[lt + 1] : "light-test.png");
                return;
            }

            int ht = Array.IndexOf(args, "--hero-test");
            if (ht >= 0)
            {
                SelfTest.HeroProbe(ht + 1 < args.Length ? args[ht + 1] : "hero-test.png");
                return;
            }

            int bench = Array.IndexOf(args, "--bench");
            if (bench >= 0)
            {
                string benchPath = bench + 1 < args.Length ? args[bench + 1] : ".probe/bench.txt";
                int benchFrames = 120;
                int bf = Array.IndexOf(args, "--frames");
                if (bf >= 0 && bf + 1 < args.Length) int.TryParse(args[bf + 1], out benchFrames);
                SelfTest.Bench(benchPath, benchFrames);
                return;
            }

            if (Array.IndexOf(args, "--tank-menu-test") >= 0)
            {
                // 自绘鱼菜单自动回归：不注入真实输入，进程内直接驱动 App 的命中/点击方法。
                int code = TankMenuSelfTest.Run();
                Environment.Exit(code);
            }

            int simTest = Array.IndexOf(args, "--sim-test");
            if (simTest >= 0)
            {
                // 鱼群模拟自检：碰撞分离 / 跨屏 / 混养 / 每屏上限 / 群游 / 个性。纯进程内，不建窗口。
                string simReport = simTest + 1 < args.Length && !args[simTest + 1].StartsWith("--")
                    ? args[simTest + 1] : ".probe/sim/report.txt";
                Environment.Exit(SimSelfTest.Run(simReport));
            }

            int hitAudit = Array.IndexOf(args, "--hit-audit");
            if (hitAudit >= 0)
            {
                // 命中区域审计：任务栏/工作区外/空白桌面必须放行，只有鱼身/菜单/投喂接鼠标。
                string hitReport = hitAudit + 1 < args.Length && !args[hitAudit + 1].StartsWith("--")
                    ? args[hitAudit + 1] : ".probe/hit-audit.txt";
                Environment.Exit(HitAudit.Run(hitReport));
            }

            int liveSim = Array.IndexOf(args, "--live-sim");
            if (liveSim >= 0)
            {
                // 真机布局下的鱼群诊断：用真实显示器工作区跑一段无界面模拟，定位"某屏鱼出不来 / 贴接缝打转"。
                string liveReport = liveSim + 1 < args.Length && !args[liveSim + 1].StartsWith("--")
                    ? args[liveSim + 1] : ".probe/livesim.log";
                int liveSeconds = 90;
                int ls = Array.IndexOf(args, "--seconds");
                if (ls >= 0 && ls + 1 < args.Length) int.TryParse(args[ls + 1], out liveSeconds);
                int liveFish = 30;
                int lf = Array.IndexOf(args, "--fish");
                if (lf >= 0 && lf + 1 < args.Length) int.TryParse(args[lf + 1], out liveFish);
                double liveSpeed = 1.0;
                int lsp = Array.IndexOf(args, "--speed");
                if (lsp >= 0 && lsp + 1 < args.Length) double.TryParse(args[lsp + 1], out liveSpeed);
                Environment.Exit(LiveSim.Run(liveReport, liveSeconds, liveFish, liveSpeed));
            }

            bool created;
            using (Mutex mutex = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    // 已经有实例在跑：广播一条消息让它把面板弹出来，然后自己退出。
                    uint msg = Win32.RegisterWindowMessage(ActivateMessage);
                    if (msg != 0)
                    {
                        IntPtr result;
                        Win32.SendMessageTimeout(Win32.HWND_BROADCAST, (int)msg, IntPtr.Zero, IntPtr.Zero,
                            0x0002 /* SMTO_ABORTIFHUNG */, 900, out result);
                    }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += OnThreadException;

                try
                {
                    Application.Run(new AppHost(autoStarted));
                }
                catch (Exception ex)
                {
                    Log.Init(Settings.LogPath);
                    Log.Error("Application.Run", ex);
                    MessageBox.Show("CyberFish 启动失败：\n" + ex.Message + "\n\n详细信息见：\n" + Settings.LogPath,
                        "CyberFish", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    try
                    {
                        mutex.ReleaseMutex();
                    }
                    catch (Exception) { }
                }
            }
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            Log.Error("ThreadException", e.Exception);
        }
    }

    /// <summary>
    /// --tank-menu-test：自绘鱼菜单（TankMenu）的进程内自动回归。
    /// 不注入任何真实鼠标/键盘（SendInput/PostMessage 一律不用），直接调用 App 的
    /// OnMouseMove / OnMouseDown / OnMouseUp / OnRightClick / OnEscape / NeedsMouseAt，
    /// 验证的链路：
    ///   1) 右键鱼身 → 菜单打开，菜单矩形完整落在该显示器工作区内、绑定到正确的鱼；
    ///   2) 菜单矩形内 NeedsMouseAt=true、矩形外=false（点击由叠加层自己接管）；
    ///   3) 渲染一帧后菜单像素真的画进了叠加层，关闭后同一位置恢复；
    ///   4) 鼠标移动只更新悬停项；点击「让它跟着我」→ Follow 翻转且菜单关闭；
    ///   5) 菜单外点击 / Esc 关闭；右键另一条鱼菜单换目标；
    ///   6) 贴近屏幕右下角弹出时自动夹进工作区；
    ///   7) 菜单打开期间渲染计时器不停表（鱼继续游、悬停能重绘）。
    /// 证据写到 .probe/menu/report.txt。
    /// </summary>
    internal static class TankMenuSelfTest
    {
        private static readonly StringBuilder _lines = new StringBuilder();
        private static int _fail;
        private static App _app;

        /// <summary>跑整套断言，返回进程退出码（0=全 PASS）。</summary>
        public static int Run()
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                RunCore();
            }
            catch (Exception ex)
            {
                _fail++;
                Line("[FAIL] 未捕获异常: " + ex);
            }
            finally
            {
                try
                {
                    if (_app != null)
                    {
                        _app.Dispose();
                        _app = null;
                    }
                }
                catch (Exception) { }

                Line("");
                Line("RESULT " + (_fail == 0 ? "PASS" : "FAIL") + " failures=" + _fail);
                try
                {
                    string path = ReportPath();
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, _lines.ToString(), Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("写报告失败: " + ex.Message);
                }
            }
            return _fail == 0 ? 0 : 1;
        }

        private static void RunCore()
        {
            Line("CyberFish --tank-menu-test  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Line("说明: 进程内直接调用 App 命中/点击方法，不注入真实输入。");

            App app = new App(false);
            _app = app;
            app.Settings = Settings.Load();
            // 测试绝不落盘：计时器会驱动 DeferredSave，这里把它关掉，别改用户的真实设置。
            app.SuppressSettingsSaveForTest = true;
            app.Settings.Paused = true;
            app.Settings.FishCount = 3;
            app.Settings.MixedSpecies = false;
            app.AutostartOn = false;
            app.Displays = DisplaySet.Query();
            Check(app.Displays != null && app.Displays.Displays.Count > 0, "查询到显示器");
            app.Aquarium.ApplyDisplays(app.Displays);
            app.Aquarium.SyncFish(3, app.Settings.Species, app.Settings);
            app.CreateOverlaysForTest();
            app.RenderFrameForTest();
            Pump(150);

            DisplayInfo display = app.Displays.Primary;
            Check(display != null, "拿到主显示器");
            if (display == null) return;
            Rectangle work = display.Work;
            OverlayWindow overlay = FindOverlay(app, display);
            Check(overlay != null, "主显示器叠加层已创建");
            Check(app.OverlaysForTest.Count > 0, "叠加层列表非空");

            // 鱼钉在固定位置，避免游动干扰命中；其余鱼挪到世界外，保证"菜单外"点不到鱼。
            int cx = work.Left + work.Width / 2;
            int cy = work.Top + work.Height / 2;
            Fish fish = app.Aquarium.Fish[0];
            fish.Pos = new Vec2(cx, cy);
            fish.Speed = 0f;
            fish.Angle = 0f;
            fish.Follow = false;
            for (int i = 1; i < app.Aquarium.Fish.Count; i++)
            {
                Fish other = app.Aquarium.Fish[i];
                other.Pos = new Vec2(work.Left - 4000f, work.Top - 4000f);
                other.Speed = 0f;
            }
            app.RenderFrameForTest();
            Pump(60);

            // ---- 1. 右键鱼身打开菜单（走 App 的真实右键入口）----
            Point onFish = new Point(cx, cy);
            app.OnRightClick(onFish);
            Pump(20);

            Check(app.MenuOpen, "右键鱼身 → MenuOpen=true");
            TankMenu menu = app.MenuForTest;
            Check(menu != null, "MenuForTest 拿到自绘菜单对象");
            if (menu == null)
            {
                Line("菜单没有打开，后续断言全部跳过。");
                return;
            }

            Rectangle bounds = menu.Bounds;
            Line("菜单矩形: " + BoundsText(bounds) + "  目标鱼: " + menu.Target.Name
                + "  首选尺寸: " + menu.PreferredSize.Width + "x" + menu.PreferredSize.Height);
            Check(bounds.Width > 0 && bounds.Height > 0, "菜单尺寸非零", BoundsText(bounds));
            Check(bounds.Width >= 120 && bounds.Width <= 440, "菜单宽度合理", BoundsText(bounds));
            Check(bounds.Height >= 120 && bounds.Height <= 420, "菜单高度合理", BoundsText(bounds));
            Check(work.Contains(bounds), "菜单完整落在主显示器工作区内", BoundsText(bounds));
            Check(menu.Target == fish, "菜单绑定到被右键的那条鱼");
            Check(menu.ItemIndexOf("让它跟着我") >= 0, "菜单含「让它跟着我」");
            Check(menu.ItemIndexOf("关闭") >= 0, "菜单含「关闭」");
            Check(menu.RowCount >= 6, "菜单行数齐全", "rows=" + menu.RowCount);

            // ---- 2. 命中测试：矩形内 true / 矩形外 false ----
            Rectangle followRect = menu.ItemRect("让它跟着我");
            Point followCenter = Center(followRect);
            Check(menu.ItemIndexOf("让它跟着我") >= 0 && followRect.Height > 8,
                "「让它跟着我」有可点矩形", BoundsText(followRect));
            Check(app.NeedsMouseAt(followCenter.X, followCenter.Y),
                "菜单矩形内 NeedsMouseAt=true", followCenter.ToString());
            Point outsidePoint = new Point(bounds.Left - 70, bounds.Top - 70);
            bool outsideOk = !bounds.Contains(outsidePoint) && work.Contains(outsidePoint);
            Check(outsideOk, "矩形外测试点确实在菜单外、工作区内", outsidePoint.ToString());
            Check(!app.NeedsMouseAt(outsidePoint.X, outsidePoint.Y),
                "菜单矩形外 NeedsMouseAt=false", outsidePoint.ToString());

            // ---- 3. 渲染一帧：菜单像素出现在叠加层上 ----
            app.RenderFrameForTest();
            Pump(10);
            Point sampleScreen = new Point(bounds.Right - 8, bounds.Top + 12);
            Color withMenu = PixelAt(overlay, display, sampleScreen);
            Check(withMenu.A > 0, "菜单矩形内采样点不透明（画在叠加层上）", withMenu.ToString());

            // ---- 4. 悬停：移动只改悬停项 ----
            app.OnMouseMove(followCenter);
            Check(menu.HoverIndex == menu.ItemIndexOf("让它跟着我"),
                "鼠标移到菜单项 → 悬停项更新", "hover=" + menu.HoverIndex);
            app.OnMouseMove(bounds.Right + 80 > work.Right ? new Point(work.Left + 10, work.Top + 10)
                : new Point(bounds.Right + 80, bounds.Top + 80));
            Check(menu.HoverIndex == -1, "鼠标移出菜单 → 悬停清空", "hover=" + menu.HoverIndex);
            Check(fish.Follow == false, "悬停移动不会误改鱼的状态");

            // ---- 5. 点击「让它跟着我」：Follow 翻转 + 菜单关闭 ----
            bool followBefore = fish.Follow;
            app.OnMouseMove(followCenter);
            app.OnMouseDown(followCenter);
            app.OnMouseUp(followCenter);
            Pump(20);
            Check(fish.Follow != followBefore, "点击「让它跟着我」→ Follow 翻转",
                followBefore + " -> " + fish.Follow);
            Check(!app.MenuOpen, "点击菜单项后菜单关闭");
            Check(app.MenuForTest == null, "菜单对象已清空");

            app.RenderFrameForTest();
            Pump(10);
            Color withoutMenu = PixelAt(overlay, display, sampleScreen);
            Check(withMenu != withoutMenu, "菜单关闭后同一位置像素恢复（菜单确实画过）",
                withMenu + " -> " + withoutMenu);

            // ---- 6. 菜单外点击关闭 ----
            app.OnRightClick(onFish);
            Check(app.MenuOpen, "再次右键 → 菜单重新打开");
            app.OnMouseDown(outsidePoint);
            app.OnMouseUp(outsidePoint);
            Check(!app.MenuOpen, "菜单外点左键 → 菜单关闭");
            Check(app.DraggedFish == null, "菜单外点击没有把鱼拖起来");

            // ---- 7. Esc 关闭 ----
            app.OnRightClick(onFish);
            Check(app.MenuOpen, "第三次右键 → 菜单打开");
            app.OnEscape();
            Check(!app.MenuOpen, "Esc → 菜单关闭");

            // ---- 8. 右键另一条鱼：菜单换目标 ----
            Fish second = app.Aquarium.Fish.Count > 1 ? app.Aquarium.Fish[1] : null;
            if (second != null)
            {
                second.Pos = new Vec2(work.Left + 200f, work.Top + 180f);
                second.Speed = 0f;
                app.RenderFrameForTest();
                app.OnRightClick(onFish);
                Check(app.MenuOpen && app.MenuForTest.Target == fish, "菜单先开在第一条鱼上");
                app.OnRightClick(new Point((int)second.Pos.X, (int)second.Pos.Y));
                Check(app.MenuOpen, "右键另一条鱼 → 菜单保持打开");
                Check(app.MenuForTest != null && app.MenuForTest.Target == second,
                    "菜单换绑到第二条鱼");
                app.CloseMenu();
                Check(!app.MenuOpen, "CloseMenu() 关闭菜单");
            }

            // ---- 9. 右下角弹出：菜单夹进工作区 ----
            app.OpenFishMenu(fish, new Point(work.Right - 3, work.Bottom - 3));
            TankMenu br = app.MenuForTest;
            Check(br != null, "右下角打开菜单");
            if (br != null)
            {
                Line("右下角菜单矩形: " + BoundsText(br.Bounds));
                Check(work.Contains(br.Bounds), "右下角弹出：菜单完整夹进工作区", BoundsText(br.Bounds));
                Check(br.Bounds.Right <= work.Right && br.Bounds.Bottom <= work.Bottom,
                    "菜单右下边界不越界");
            }
            app.CloseMenu();

            // ---- 10. 菜单打开期间渲染计时器不停表 ----
            app.StartTimerForTest();
            Pump(80);
            Check(app.TimerRunningForTest, "渲染计时器在跑");
            app.OpenFishMenu(fish, onFish);
            Pump(150);
            Check(app.MenuOpen, "计时器跑了 150ms 后菜单仍然打开");
            Check(app.TimerRunningForTest, "菜单打开期间渲染计时器仍在跑（鱼继续游、悬停能重绘）");
            app.CloseMenu();
            Pump(30);
            Check(app.TimerRunningForTest, "关闭菜单后渲染计时器仍在跑");

            // ---- 11. 菜单打开时按在鱼身上：先关菜单，不进入拖拽 ----
            app.OpenFishMenu(fish, onFish);
            Point onFishBody = new Point(cx + 4, cy + 4);
            app.OnMouseMove(onFishBody);
            app.OnMouseDown(onFishBody);
            app.OnMouseUp(onFishBody);
            Check(!app.MenuOpen, "菜单打开时按鱼身 → 菜单先关闭");
            Check(app.DraggedFish == null, "这一下没有进入拖拽状态");

            app.CloseMenu();
            Line("全部断言执行完毕。");
        }

        private static Color PixelAt(OverlayWindow overlay, DisplayInfo display, Point screen)
        {
            try
            {
                Bitmap bmp = overlay.SurfaceForTest;
                if (bmp == null) return Color.Empty;
                int x = screen.X - overlay.Bounds.X;
                int y = screen.Y - overlay.Bounds.Y;
                if (x < 0 || y < 0 || x >= bmp.Width || y >= bmp.Height) return Color.Empty;
                return bmp.GetPixel(x, y);
            }
            catch (Exception)
            {
                return Color.Empty;
            }
        }

        private static Point Center(Rectangle r)
        {
            if (r.Width <= 0 || r.Height <= 0) return Point.Empty;
            return new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
        }

        private static void Line(string text)
        {
            Console.WriteLine(text);
            _lines.AppendLine(text);
        }

        private static void Check(bool ok, string name)
        {
            Check(ok, name, "");
        }

        private static void Check(bool ok, string name, string detail)
        {
            if (ok)
            {
                Line("[PASS] " + name + (detail.Length > 0 ? "  (" + detail + ")" : ""));
            }
            else
            {
                _fail++;
                Line("[FAIL] " + name + (detail.Length > 0 ? "  (" + detail + ")" : ""));
            }
        }

        private static void Pump(int milliseconds)
        {
            int until = Environment.TickCount + milliseconds;
            while (Environment.TickCount < until)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
        }

        private static string ReportPath()
        {
            try
            {
                string baseDir = Path.GetFullPath(Path.Combine(Application.StartupPath, ".."));
                string p = Path.Combine(baseDir, ".probe", "menu", "report.txt");
                return p;
            }
            catch (Exception)
            {
                return Path.Combine(".probe", "menu", "report.txt");
            }
        }

        private static OverlayWindow FindOverlay(App app, DisplayInfo display)
        {
            for (int i = 0; i < app.OverlaysForTest.Count; i++)
            {
                OverlayWindow w = app.OverlaysForTest[i];
                if (w != null && w.Display == display) return w;
                if (w != null && w.Display != null && w.Display.Bounds == display.Bounds) return w;
            }
            return app.OverlaysForTest.Count > 0 ? app.OverlaysForTest[0] : null;
        }

        private static string BoundsText(Rectangle r)
        {
            return r.Left + "," + r.Top + " " + r.Width + "x" + r.Height;
        }
    }
}
