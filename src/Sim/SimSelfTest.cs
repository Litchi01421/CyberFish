using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using CyberFish.Core;
using CyberFish.Native;

namespace CyberFish.Sim
{
    /// <summary>
    /// 模拟层自检。不依赖 UI / 绘制，可在无窗口环境下直接跑（Program.cs 的 --sim-test 和
    /// .probe/sim 独立驱动程序都调用 Run）。14 项检查全部通过才返回 0。
    /// </summary>
    internal static class SimSelfTest
    {
        private static StringBuilder _log;
        private static int _fail;
        private static Random _rng;

        public static int Run(string reportPath)
        {
            _log = new StringBuilder(4096);
            _fail = 0;
            _rng = new Random(20261201);

            _log.AppendLine("CyberFish 模拟自检");
            _log.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            _log.AppendLine("环境: .NET " + Environment.Version + "  CPU " + Environment.ProcessorCount + " 核");
            _log.AppendLine("阈值: 鱼体最小间距 >= 0.92*(r1+r2)，60 条鱼平均帧耗时 <= 0.6ms");
            _log.AppendLine();

            RunCheck("1. 鱼体碰撞与分离", CheckCollisionAndPerf);
            RunCheck("2. 相邻显示器跨屏游动", CheckCrossDisplay);
            RunCheck("3. 混养与每屏 20 条上限", CheckMixedAndCap);
            RunCheck("4. 群游（对齐/聚合/同种亲和）", CheckFlocking);
            RunCheck("5. 单鱼种模式", CheckSingleSpecies);
            RunCheck("6. 切换游动范围（取消/重新勾选屏幕）", CheckDisplayFilterSwitch);
            RunCheck("7. 逐鱼偏好不改变鱼种", CheckTraitsPreserveSpecies);
            RunCheck("8. 任务栏缝隙两侧可自由往返", CheckTaskbarGapCrossing);
            RunCheck("9. 单屏 / 双屏用户可用性", CheckScreensOneAndTwo);
            RunCheck("10. 漫游覆盖全屏（能游到屏幕边缘）", CheckRoamCoverage);
            RunCheck("11. 视觉俯仰受限（不倒立）", CheckRenderAngle);
            RunCheck("12. 进食不被抚摸打断", CheckEatNotInterruptedByPet);
            RunCheck("13. 离开 Seek 清空目标", CheckSeekTargetCleared);
            RunCheck("14. 拖拽抛掷与深度恢复", CheckThrowAndDepth);

            _log.AppendLine();
            _log.AppendLine(_fail == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + _fail + " 项未通过)");
            string text = _log.ToString();

            try
            {
                if (!string.IsNullOrEmpty(reportPath))
                {
                    string dir = Path.GetDirectoryName(reportPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(reportPath, text, new UTF8Encoding(true));
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("写自检报告失败: " + ex.Message);
                return 1;
            }
            return _fail == 0 ? 0 : 1;
        }

        // ==================================================================
        // 1. 碰撞与性能
        // ==================================================================

        private static void CheckCollisionAndPerf()
        {
            DisplaySet set = MakeDisplays(3);
            World world = new World();
            world.Apply(set);

            Settings settings = BaseSettings();
            settings.MixedSpecies = false;
            settings.Species = "koi";
            settings.FishCount = 60;

            List<Fish> fish = new List<Fish>();
            FishStocking.Apply(fish, 60, "koi", settings, world, new Random(11));

            FishContext ctx = MakeContext(world, fish, settings);
            float dt = 1f / 60f;
            System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
            float totalMs = 0f;
            float worstMs = 0f;
            int frames = 600;

            float startX = 0f;
            float startY = 0f;
            float travel = 0f;
            for (int i = 0; i < fish.Count; i++)
            {
                startX += fish[i].Pos.X;
                startY += fish[i].Pos.Y;
            }

            float[] prevAngle = new float[fish.Count];
            for (int i = 0; i < fish.Count; i++) prevAngle[i] = fish[i].Angle;
            float maxTurnDeg = 0f;
            float sumTurnDeg = 0f;
            int turnSamples = 0;

            for (int frame = 0; frame < frames; frame++)
            {
                watch.Reset();
                watch.Start();
                Flock.Step(fish, ctx, dt);
                watch.Stop();
                float ms = (float)watch.Elapsed.TotalMilliseconds;
                totalMs += ms;
                if (ms > worstMs) worstMs = ms;

                // 转向平滑度：记录每帧最大转角，防止瞬间甩头 / 原地抽搐
                for (int i = 0; i < fish.Count; i++)
                {
                    float diff = Mathf.WrapAngle(fish[i].Angle - prevAngle[i]);
                    prevAngle[i] = fish[i].Angle;
                    float deg = Math.Abs(diff) * 57.29578f;
                    sumTurnDeg += deg;
                    if (deg > maxTurnDeg) maxTurnDeg = deg;
                    turnSamples++;
                }
            }

            for (int i = 0; i < fish.Count; i++)
            {
                travel += Math.Abs(fish[i].Pos.X - startX / fish.Count) + Math.Abs(fish[i].Pos.Y - startY / fish.Count);
            }

            float minRatio = float.MaxValue;
            int badPairs = 0;
            for (int i = 0; i < fish.Count; i++)
            {
                for (int j = i + 1; j < fish.Count; j++)
                {
                    float d = fish[i].Pos.DistanceTo(fish[j].Pos);
                    float r = fish[i].BodyRadius + fish[j].BodyRadius;
                    float ratio = r > 0.01f ? d / r : 1f;
                    if (ratio < minRatio) minRatio = ratio;
                    if (ratio < 0.92f) badPairs++;
                }
            }

            int outside = 0;
            for (int i = 0; i < fish.Count; i++)
            {
                if (!world.Contains(fish[i].Pos)) outside++;
            }

            // 最近邻距离（相对体半径）：太小说明挤成一团，观感会像重叠
            float nearestSum = 0f;
            for (int i = 0; i < fish.Count; i++)
            {
                float best = float.MaxValue;
                for (int j = 0; j < fish.Count; j++)
                {
                    if (i == j) continue;
                    float d = fish[i].Pos.DistanceTo(fish[j].Pos);
                    if (d < best) best = d;
                }
                nearestSum += best / Mathf.Max(1f, fish[i].BodyRadius);
            }
            float nearestAvg = fish.Count > 0 ? nearestSum / fish.Count : 0f;

            // 拖拽：把一条鱼拎到鱼群正中，其余鱼必须被推开且不重叠
            Vec2 centroid = Vec2.Zero;
            for (int i = 0; i < fish.Count; i++) centroid = centroid + fish[i].Pos;
            centroid = centroid / fish.Count;
            Fish held = fish[0];
            held.Grab();
            for (int frame = 0; frame < 150; frame++)
            {
                held.Pos = centroid;
                held.DragVel = Vec2.Zero;
                Flock.Step(fish, ctx, dt);
            }
            float heldMin = float.MaxValue;
            int touchingHeld = 0;
            for (int i = 1; i < fish.Count; i++)
            {
                float d = held.Pos.DistanceTo(fish[i].Pos);
                float r = held.BodyRadius + fish[i].BodyRadius;
                float ratio = r > 0.01f ? d / r : 1f;
                if (ratio < heldMin) heldMin = ratio;
                if (ratio < 1.15f) touchingHeld++;
            }
            held.Release();

            float avgMs = totalMs / frames;
            float avgTurn = turnSamples > 0 ? sumTurnDeg / turnSamples : 0f;
            bool pass = minRatio >= 0.92f && badPairs == 0 && outside == 0 && avgMs <= 0.6f && fish.Count == 60
                && heldMin >= 0.92f && maxTurnDeg <= 40f;
            _log.AppendLine("  鱼数: " + fish.Count + "，帧数: " + frames);
            _log.AppendLine("  最小间距比 (d/(r1+r2)): " + minRatio.ToString("F3") + "（阈值 0.92）");
            _log.AppendLine("  重叠违规对数: " + badPairs);
            _log.AppendLine("  跑出水域的鱼: " + outside);
            _log.AppendLine("  最近邻平均距离: " + nearestAvg.ToString("F2") + " × 体半径");
            _log.AppendLine("  平均转角/帧: " + avgTurn.ToString("F2") + "°，最大: " + maxTurnDeg.ToString("F2") + "°（应平滑，不甩头）");
            _log.AppendLine("  拖拽推开: 与拖拽鱼最近距离比 " + heldMin.ToString("F3") + "，1.15 半径内 " + touchingHeld + " 条");
            _log.AppendLine("  平均帧耗时: " + avgMs.ToString("F3") + " ms（阈值 0.6），最慢一帧: " + worstMs.ToString("F3") + " ms");
            _log.AppendLine("  鱼群总位移: " + travel.ToString("F0") + " px（应明显 > 0）");
            if (travel < 1000f) pass = false;
            Report("碰撞/分离", pass);
        }

        // ==================================================================
        // 2. 跨屏
        // ==================================================================

        private static void CheckCrossDisplay()
        {
            DisplaySet set = MakeDisplays(2);
            World world = new World();
            world.Apply(set);

            Settings settings = BaseSettings();
            settings.MixedSpecies = false;
            settings.Species = "neon";
            settings.FishCount = 1;

            List<Fish> fish = new List<Fish>();
            FishStocking.Apply(fish, 1, "neon", settings, world, new Random(22));
            Fish f = fish[0];
            f.Pos = new Vec2(1800f, 540f);
            f.Angle = 0f;
            f.Speed = f.Spec.CruiseSpeed;
            f.Personality = "bold";
            f.ZoneCode = 0;
            f.DepthCode = 0;
            f.RecomputeTraits();

            FishContext ctx = MakeContext(world, fish, settings);
            ctx.CuriousEnabled = false;

            float dt = 1f / 60f;
            int frames = 900;
            int lastIdx = 0;
            int crossings = 0;
            bool visitedRight = false;
            bool visitedLeft = false;

            for (int frame = 0; frame < frames; frame++)
            {
                bool toRight = frame < 450;
                f.WanderTarget = new Vec2(toRight ? 2300f : 1500f, 540f);
                f.WanderTimer = 30f;
                // 压制随机事件，保证测的是“跨屏游动”而不是 AI 状态
                f.State = FishState.Cruise;
                f.StateTime = 0f;
                f.CuriousCooldown = 900f;
                f.DartCooldown = 900f;
                f.DashTime = 0f;
                f.Satiety = 1f;

                Flock.Step(fish, ctx, dt);

                int idx = f.Pos.X < 1920f ? 0 : 1;
                if (idx != lastIdx)
                {
                    crossings++;
                    lastIdx = idx;
                }
                if (idx == 1) visitedRight = true;
                if (frame >= 450 && idx == 0) visitedLeft = true;
            }

            bool inWater = world.Contains(f.Pos);
            bool pass = visitedRight && visitedLeft && crossings <= 8 && inWater;
            _log.AppendLine("  右屏到达: " + visitedRight + "，回到左屏: " + visitedLeft);
            _log.AppendLine("  穿越次数: " + crossings + "（阈值 <= 8，避免边界来回弹）");
            _log.AppendLine("  最终位置: (" + f.Pos.X.ToString("F0") + ", " + f.Pos.Y.ToString("F0") + ")  在水中: " + inWater);
            _log.AppendLine("  最终速度: " + f.Speed.ToString("F1") + " px/s");
            Report("跨屏游动", pass);
        }

        // ==================================================================
        // 3. 混养 + 每屏 20 条
        // ==================================================================

        private static void CheckMixedAndCap()
        {
            Settings settings = BaseSettings();
            settings.MixedSpecies = true;
            settings.SpeciesPool = new List<string>(new string[] { "koi", "neon", "guppy", "angel" });

            // 单屏：请求 60 -> 只能放 20
            DisplaySet one = MakeDisplays(1);
            World w1 = new World();
            w1.Apply(one);
            List<Fish> single = new List<Fish>();
            FishStocking.Apply(single, 60, "koi", settings, w1, new Random(33));

            // 三屏：请求 999 -> 60
            DisplaySet three = MakeDisplays(3);
            World w3 = new World();
            w3.Apply(three);
            List<Fish> fish = new List<Fish>();
            FishStocking.Apply(fish, 999, "koi", settings, w3, new Random(44));

            HashSet<string> names = new HashSet<string>();
            HashSet<string> species = new HashSet<string>();
            int[] perDisplay = new int[w3.Active.Count];
            bool homesValid = true;
            for (int i = 0; i < fish.Count; i++)
            {
                names.Add(fish[i].Name);
                species.Add(fish[i].Spec.Id);
                DisplayInfo d = w3.GetActive(fish[i].HomeDisplay, fish[i].HomeDisplayIndex);
                if (d == null) homesValid = false;
                else
                {
                    int idx = w3.IndexOfDisplay(d);
                    if (idx >= 0 && idx < perDisplay.Length) perDisplay[idx]++;
                }
            }
            int maxPerDisplay = 0;
            for (int i = 0; i < perDisplay.Length; i++) if (perDisplay[i] > maxPerDisplay) maxPerDisplay = perDisplay[i];

            FishContext ctx = MakeContext(w3, fish, settings);
            for (int frame = 0; frame < 120; frame++) Flock.Step(fish, ctx, 1f / 60f);

            bool pass = single.Count == 20 && Settings.EffectiveFishCap(1) == 20
                && fish.Count == 60 && species.Count == 4 && maxPerDisplay <= 20
                && names.Count == fish.Count && homesValid;

            _log.AppendLine("  单屏请求 60 -> 实际 " + single.Count + "（应为 20）");
            _log.AppendLine("  三屏请求 999 -> 实际 " + fish.Count + "（应为 60 = 3*20）");
            _log.AppendLine("  鱼种数: " + species.Count + "（应为 4） 各屏鱼数: " +
                perDisplay[0] + "/" + perDisplay[1] + "/" + perDisplay[2]);
            _log.AppendLine("  名字唯一: " + (names.Count == fish.Count) + "  主页合法: " + homesValid);
            Report("混养与每屏上限", pass);
        }

        // ==================================================================
        // 4. 群游
        // ==================================================================

        private static void CheckFlocking()
        {
            DisplaySet set = MakeDisplays(2);
            World world = new World();
            world.Apply(set);

            Settings settings = BaseSettings();
            settings.MixedSpecies = true;
            settings.SpeciesPool = new List<string>(new string[] { "neon", "guppy" });
            settings.FishCount = 40;

            List<Fish> fish = new List<Fish>();
            FishStocking.Apply(fish, 40, "neon", settings, world, new Random(55));

            FishContext ctx = MakeContext(world, fish, settings);
            int frames = 600;
            for (int frame = 0; frame < frames; frame++) Flock.Step(fish, ctx, 1f / 60f);

            Flock.Compute(fish, ctx);
            float flockSame;
            float flockAlign;
            FlockMetrics(fish, out flockSame, out flockAlign);

            // 对照组：随机位置 + 随机朝向
            List<Fish> control = new List<Fish>();
            Random rc = new Random(66);
            for (int i = 0; i < 40; i++)
            {
                Fish f = new Fish();
                f.Init(i % 2 == 0 ? Species.Neon : Species.Guppy, "对照" + i, world, rc);
                f.Pos = world.RandomPoint(rc, 70f);
                f.Angle = (float)(rc.NextDouble() * Math.PI * 2.0);
                control.Add(f);
            }
            FishContext cctx = MakeContext(world, control, settings);
            Flock.Compute(control, cctx);
            float controlSame;
            float controlAlign;
            FlockMetrics(control, out controlSame, out controlAlign);

            bool pass = flockSame >= 2.0f && flockSame > controlSame * 1.5f
                && flockAlign >= 0.42f && flockAlign > controlAlign + 0.15f;
            _log.AppendLine("  同种邻居数: 群游 " + flockSame.ToString("F2") + " vs 随机 " + controlSame.ToString("F2"));
            _log.AppendLine("  同种方向一致性: 群游 " + flockAlign.ToString("F3") + " vs 随机 " + controlAlign.ToString("F3"));
            _log.AppendLine("  鱼种: " + DistinctSpecies(fish) + " 种，鱼数 " + fish.Count);
            Report("群游", pass);
        }

        // ==================================================================
        // 5. 单鱼种模式
        // ==================================================================

        private static void CheckSingleSpecies()
        {
            DisplaySet set = MakeDisplays(2);
            World world = new World();
            world.Apply(set);

            Settings settings = BaseSettings();
            settings.MixedSpecies = false;
            settings.Species = "angel";
            settings.SpeciesPool = new List<string>(new string[] { "neon" }); // 单鱼种模式应忽略
            settings.FishCount = 12;

            List<Fish> fish = new List<Fish>();
            FishStocking.Apply(fish, 12, "angel", settings, world, new Random(77));

            bool allAngel = true;
            HashSet<string> names = new HashSet<string>();
            for (int i = 0; i < fish.Count; i++)
            {
                if (fish[i].Spec.Id != "angel") allAngel = false;
                names.Add(fish[i].Name);
            }

            FishContext ctx = MakeContext(world, fish, settings);
            for (int frame = 0; frame < 200; frame++) Flock.Step(fish, ctx, 1f / 60f);

            int outside = 0;
            for (int i = 0; i < fish.Count; i++)
            {
                if (!world.Contains(fish[i].Pos)) outside++;
            }

            bool pass = fish.Count == 12 && allAngel && names.Count == fish.Count && outside == 0;
            _log.AppendLine("  鱼数: " + fish.Count + "/12  全部 angel: " + allAngel);
            _log.AppendLine("  名字唯一: " + (names.Count == fish.Count) + "  跑出水域: " + outside);
            Report("单鱼种模式", pass);
        }

        // ==================================================================
        // 辅助
        // ==================================================================

        private static void RunCheck(string title, Action check)
        {
            _log.AppendLine("[" + title + "]");
            try
            {
                check();
            }
            catch (Exception ex)
            {
                _log.AppendLine("  异常: " + ex.GetType().Name + ": " + ex.Message);
                _log.AppendLine("  " + ex.StackTrace);
                Report(title, false);
            }
            _log.AppendLine();
        }

        /// <summary>
        /// 切换游动范围：取消某块屏后鱼必须迁出，重新勾选后该屏必须重新有鱼、其它屏的鱼必须能游回来。
        /// 直接驱动生产路径（Aquarium.SyncFish / World.Apply / FishStocking / Flock），不需要任何窗口。
        /// </summary>
        private static void CheckDisplayFilterSwitch()
        {
            DisplaySet set = MakeDisplays(3);
            Settings settings = BaseSettings();
            settings.SpeedScale = 1.8;
            settings.Species = "koi";
            settings.FishCount = 30;
            settings.Displays = new List<string>(new string[] { "TEST-0", "TEST-1", "TEST-2" });

            Aquarium aqua = new Aquarium();
            aqua.ApplyDisplays(set);
            aqua.SyncFish(settings.FishCount, "koi", settings);
            Vec2 cursor = new Vec2(-10000f, -10000f);

            int crossBefore = CountScreenChanges(aqua, settings, cursor, 1800);

            int[] all = CountPerScreen(aqua.Fish);

            // 取消第 1 块屏：鱼必须迁到其它屏，不能留在已取消的屏上
            settings.Displays = new List<string>(new string[] { "TEST-1", "TEST-2" });
            aqua.SyncFish(settings.FishCount, "koi", settings);
            RunFrames(aqua, settings, cursor, 600);
            int[] off = CountPerScreen(aqua.Fish);
            int outside = 0;
            string outsideInfo = "";
            for (int i = 0; i < aqua.Fish.Count; i++)
            {
                Fish f = aqua.Fish[i];
                if (!aqua.World.IsWater(f.Pos, f.BodyRadius))
                {
                    outside++;
                    if (outsideInfo.Length < 160)
                    {
                        outsideInfo += " #" + i + "(x=" + (int)f.Pos.X + ",y=" + (int)f.Pos.Y
                            + ",r=" + (int)f.BodyRadius + "," + f.State + ")";
                    }
                }
            }

            // 重新勾选第 1 块屏：必须重建三屏水域、该屏重新分到鱼、其它屏的鱼要能游进第 1 屏
            settings.Displays = new List<string>(new string[] { "TEST-0", "TEST-1", "TEST-2" });
            aqua.SyncFish(settings.FishCount, "koi", settings);
            // 勾回来的瞬间就必须分到鱼（这是确定性要求：不能出现"勾了却一条都没有"）。
            int[] seed = CountPerScreen(aqua.Fish);
            bool crossed = false;
            for (int frame = 0; frame < 900; frame++)
            {
                aqua.Update(1f / 60f, settings, cursor, false, 0f, 0f, false);
                for (int i = 0; i < aqua.Fish.Count; i++)
                {
                    if (aqua.Fish[i].Pos.X < 1920f) crossed = true;
                }
            }
            int[] back = CountPerScreen(aqua.Fish);

            // 变体：取消中间那块屏再勾回来，同样要能恢复满三屏
            settings.Displays = new List<string>(new string[] { "TEST-0", "TEST-2" });
            aqua.SyncFish(settings.FishCount, "koi", settings);
            RunFrames(aqua, settings, cursor, 240);
            int[] mid = CountPerScreen(aqua.Fish);
            settings.Displays = new List<string>(new string[] { "TEST-0", "TEST-1", "TEST-2" });
            aqua.SyncFish(settings.FishCount, "koi", settings);
            int[] midSeed = CountPerScreen(aqua.Fish);
            RunFrames(aqua, settings, cursor, 900);
            int[] midBack = CountPerScreen(aqua.Fish);
            int outside2 = 0;
            for (int i = 0; i < aqua.Fish.Count; i++)
            {
                if (!aqua.World.IsWater(aqua.Fish[i].Pos, aqua.Fish[i].BodyRadius)) outside2++;
            }

            _log.AppendLine("  三屏自由巡游: " + all[0] + "/" + all[1] + "/" + all[2] + "  30 秒内跨屏 " + crossBefore + " 次");
            _log.AppendLine("  取消第 1 屏后: " + off[0] + "/" + off[1] + "/" + off[2] + "（水域外 " + outside + "）" + outsideInfo);
            _log.AppendLine("  重新勾选后: 即刻 " + seed[0] + "/" + seed[1] + "/" + seed[2] + " → 10 秒后 " + back[0] + "/" + back[1] + "/" + back[2] + "（有鱼游回第 1 屏 " + crossed + "）");
            _log.AppendLine("  取消中间屏后: " + mid[0] + "/" + mid[1] + "/" + mid[2] + "  再勾回: 即刻 " + midSeed[0] + "/" + midSeed[1] + "/" + midSeed[2] + " → 15 秒后 " + midBack[0] + "/" + midBack[1] + "/" + midBack[2] + "（水域外 " + outside2 + "）");
            _log.AppendLine("  水域块数 " + aqua.World.Water.Count + "  活动屏 " + aqua.World.Active.Count + "  鱼 " + aqua.Fish.Count + " 条");

            bool pass = all[0] > 0 && all[1] > 0 && all[2] > 0
                        && crossBefore >= 2
                        && off[0] == 0 && outside == 0
                        && aqua.World.Active.Count == 3
                        && seed[0] >= 3
                        && back[0] >= 1 && back[1] > 0 && back[2] > 0
                        && crossed
                        && mid[1] == 0 && outside2 == 0
                        && midSeed[1] >= 3
                        && midBack[0] > 0 && midBack[1] > 0 && midBack[2] > 0;
            Report("切换游动范围", pass);
        }

        /// <summary>
        /// 8. 任务栏缝隙拓扑：主屏工作区底边 1032、正下方副屏顶边 1080，中间 48px 是 Windows 任务栏
        /// （那里没有叠加层窗口）。World 必须把这条缝桥接成水域，鱼才能在两屏之间往返；
        /// 否则下方副屏会变成孤岛（鱼被卡死）、上方鱼群会一直贴着接缝游。
        /// </summary>
        private static void CheckTaskbarGapCrossing()
        {
            DisplaySet set = new DisplaySet();
            DisplayInfo top = new DisplayInfo();
            top.Handle = (IntPtr)201;
            top.Device = "GAP-TOP";
            top.Bounds = new Rectangle(0, 0, 1920, 1080);
            top.Work = new Rectangle(0, 0, 1920, 1032);   // 底部 48px 是任务栏
            top.Primary = true;
            DisplayInfo below = new DisplayInfo();
            below.Handle = (IntPtr)202;
            below.Device = "GAP-BELOW";
            below.Bounds = new Rectangle(0, 1080, 1920, 515);
            below.Work = below.Bounds;
            set.Displays.Add(top);
            set.Displays.Add(below);
            set.Union = Rectangle.FromLTRB(0, 0, 1920, 1595);
            set.Signature = "GAP";

            World world = new World();
            world.Apply(set);
            bool bridgeWater = world.IsWater(new Vec2(960f, 1056f), 1f);   // 任务栏缝正中间

            Settings settings = BaseSettings();
            settings.SpeedScale = 1.8;
            settings.Species = "koi";
            settings.FishCount = 20;
            Aquarium aqua = new Aquarium();
            aqua.ApplyDisplays(set);
            aqua.SyncFish(settings.FishCount, "koi", settings);
            Vec2 cursor = new Vec2(-10000f, -10000f);

            int down = 0, up = 0;
            bool visitedBelow = false;
            int[] prev = new int[aqua.Fish.Count];
            for (int i = 0; i < prev.Length; i++) prev[i] = aqua.Fish[i].Pos.Y < 1056f ? 0 : 1;
            for (int frame = 0; frame < 3600; frame++)
            {
                aqua.Update(1f / 60f, settings, cursor, false, 0f, 0f, false);
                for (int i = 0; i < aqua.Fish.Count; i++)
                {
                    int idx = aqua.Fish[i].Pos.Y < 1056f ? 0 : 1;
                    if (idx != prev[i])
                    {
                        if (idx == 1) down++; else up++;
                        prev[i] = idx;
                    }
                    if (idx == 1) visitedBelow = true;
                }
            }
            int inBelow = 0;
            for (int i = 0; i < aqua.Fish.Count; i++) if (aqua.Fish[i].Pos.Y >= 1056f) inBelow++;
            int outside = 0;
            for (int i = 0; i < aqua.Fish.Count; i++)
            {
                if (!aqua.World.IsWater(aqua.Fish[i].Pos, aqua.Fish[i].BodyRadius)) outside++;
            }

            _log.AppendLine("  任务栏缝中点是否水域: " + bridgeWater + "  水域块 " + aqua.World.Water.Count);
            _log.AppendLine("  60 秒内 上→下 " + down + " 次、下→上 " + up + " 次；结束时副屏 " + inBelow + " 条、出界 " + outside);

            bool pass = bridgeWater && visitedBelow && down >= 2 && up >= 1 && outside == 0;
            Report("任务栏缝隙两侧可自由往返", pass);
        }

        /// <summary>9. 只有一个或两个显示器的用户：单屏不越界、不进任务栏条带；双屏两屏都有鱼且可跨屏往返；换了机器遗留的未知屏名要能回退到全部屏。</summary>
        private static void CheckScreensOneAndTwo()
        {
            Vec2 far = new Vec2(-10000f, -10000f);

            // ---- 单屏笔记本：1920x1080，底部 48px 任务栏 ----
            DisplaySet one = new DisplaySet();
            DisplayInfo laptop = new DisplayInfo();
            laptop.Handle = (IntPtr)301;
            laptop.Device = "ONE-SCREEN";
            laptop.Bounds = new Rectangle(0, 0, 1920, 1080);
            laptop.Work = new Rectangle(0, 0, 1920, 1032);
            laptop.Primary = true;
            one.Displays.Add(laptop);
            one.Union = laptop.Bounds;
            one.Signature = "ONE";

            Settings s1 = BaseSettings();
            s1.Displays = new List<string>(new string[] { "ONE-SCREEN" });
            s1.FishCount = 20;
            s1.SpeedScale = 1.2;

            Aquarium a1 = new Aquarium();
            a1.ApplyDisplays(one);
            a1.SyncFish(20, "koi", s1);
            for (int f = 0; f < 900; f++) a1.Update(1f / 60f, s1, far, false, 0f, 0f, false);

            int outside1 = 0;
            int inTaskbar = 0;
            for (int i = 0; i < a1.Fish.Count; i++)
            {
                Fish f = a1.Fish[i];
                if (!a1.World.IsWater(f.Pos, f.BodyRadius)) outside1++;
                // 任务栏条带在左屏 y>1032；鱼体不得进入（哪怕中心点在水里）
                if (f.Pos.Y + f.BodyRadius > laptop.Work.Bottom + 1f)
                {
                    inTaskbar++;
                    float dd; Vec2 nn;
                    a1.World.BoundaryInfo(f.Pos, out dd, out nn);
                    _log.AppendLine("     任务栏越界鱼 pos=(" + f.Pos.X.ToString("0") + "," + f.Pos.Y.ToString("0")
                        + ") r=" + f.BodyRadius.ToString("0") + " depth=" + dd.ToString("0")
                        + " isWater=" + a1.World.IsWater(f.Pos, f.BodyRadius) + " state=" + f.State);
                }
            }
            bool oneOK = a1.Fish.Count == 20 && a1.World.Active.Count == 1 && a1.FishLimit == 20
                && outside1 == 0 && inTaskbar == 0;

            // ---- 双屏：左主屏（work 1032）+ 右侧同尺寸 ----
            DisplaySet two = new DisplaySet();
            DisplayInfo left = new DisplayInfo();
            left.Handle = (IntPtr)302;
            left.Device = "TWO-LEFT";
            left.Bounds = new Rectangle(0, 0, 1920, 1080);
            left.Work = new Rectangle(0, 0, 1920, 1032);
            left.Primary = true;
            DisplayInfo right = new DisplayInfo();
            right.Handle = (IntPtr)303;
            right.Device = "TWO-RIGHT";
            right.Bounds = new Rectangle(1920, 0, 1920, 1080);
            right.Work = right.Bounds;
            two.Displays.Add(left);
            two.Displays.Add(right);
            two.Union = Rectangle.FromLTRB(0, 0, 3840, 1080);
            two.Signature = "TWO";

            Settings s2 = BaseSettings();
            s2.Displays = new List<string>(new string[] { "TWO-LEFT", "TWO-RIGHT" });
            s2.FishCount = 20;
            s2.SpeedScale = 1.6;

            Aquarium a2 = new Aquarium();
            a2.ApplyDisplays(two);
            a2.SyncFish(20, "koi", s2);
            int[] prev = new int[a2.Fish.Count];
            for (int i = 0; i < prev.Length; i++) prev[i] = a2.Fish[i].Pos.X < 1920f ? 0 : 1;
            int cross = 0;
            for (int f = 0; f < 3600; f++)
            {
                a2.Update(1f / 60f, s2, far, false, 0f, 0f, false);
                for (int i = 0; i < a2.Fish.Count; i++)
                {
                    int idx = a2.Fish[i].Pos.X < 1920f ? 0 : 1;
                    if (idx != prev[i]) { cross++; prev[i] = idx; }
                }
            }
            int leftN = 0;
            int outside2 = 0;
            for (int i = 0; i < a2.Fish.Count; i++)
            {
                Fish f = a2.Fish[i];
                if (f.Pos.X < 1920f) leftN++;
                if (!a2.World.IsWater(f.Pos, f.BodyRadius)) outside2++;
            }
            int rightN = a2.Fish.Count - leftN;

            // 换了机器后 settings 里遗留的屏名不存在：世界要回退成全部活动屏，而不是"没有鱼的水域"。
            World w = new World();
            w.Apply(two, new List<string>(new string[] { "GHOST-DISPLAY-9" }));
            bool ghostFallback = w.Active.Count == 2;

            bool twoOK = a2.Fish.Count == 20 && a2.FishLimit == 40 && outside2 == 0
                && leftN > 0 && rightN > 0 && cross >= 4 && ghostFallback;

            _log.AppendLine("  单屏：鱼 " + a1.Fish.Count + "/20、出界 " + outside1 + "、进任务栏条带 " + inTaskbar + " 条、上限 " + a1.FishLimit + " 条");
            _log.AppendLine("  双屏：左 " + leftN + " / 右 " + rightN + "、60 秒跨屏 " + cross + " 次、出界 " + outside2 + "、上限 " + a2.FishLimit + " 条；未知屏名回退全部屏 " + ghostFallback);

            Report("单屏 / 双屏用户可用性", oneOK && twoOK);
        }

        /// <summary>
        /// 10. 漫游覆盖全屏：鱼不能只在中部/接缝附近打转，必须能游到每块屏的左/右/上/下边缘附近。
        /// 用 4×3 网格统计"到访过"的格子（覆盖率和最左/最右列是否有人到），并记录四边最近距离。
        /// 这是 v3.7.2 针对"鱼只在屏幕中间靠近接缝处游、永远到不了边缘"的回归检查。
        /// </summary>
        private static void CheckRoamCoverage()
        {
            DisplaySet set = MakeDisplays(3);
            Settings settings = BaseSettings();
            settings.SpeedScale = 1.65;
            settings.Species = "koi";
            settings.FishCount = 30;
            settings.Displays = new List<string>(new string[] { "TEST-0", "TEST-1", "TEST-2" });

            Aquarium aqua = new Aquarium();
            aqua.ApplyDisplays(set);
            aqua.SyncFish(30, "koi", settings);
            Vec2 cursor = new Vec2(-10000f, -10000f);

            const int cols = 4;
            const int rows = 3;
            int screens = aqua.World.Active.Count;
            bool[] visited = new bool[screens * cols * rows];
            float[] minLeft = new float[screens];
            float[] minRight = new float[screens];
            float[] minTop = new float[screens];
            float[] minBottom = new float[screens];
            for (int s = 0; s < screens; s++)
            {
                minLeft[s] = float.MaxValue;
                minRight[s] = float.MaxValue;
                minTop[s] = float.MaxValue;
                minBottom[s] = float.MaxValue;
            }

            int frames = 3600; // 60 秒
            for (int frame = 0; frame < frames; frame++)
            {
                aqua.Update(1f / 60f, settings, cursor, false, 0f, 0f, false);
                for (int i = 0; i < aqua.Fish.Count; i++)
                {
                    Vec2 p = aqua.Fish[i].Pos;
                    for (int s = 0; s < screens; s++)
                    {
                        Rectangle w = aqua.World.Active[s].Work;
                        if (p.X < w.Left || p.X >= w.Right || p.Y < w.Top || p.Y >= w.Bottom) continue;
                        float fx = (p.X - w.Left) / w.Width;
                        float fy = (p.Y - w.Top) / w.Height;
                        int cx = (int)(fx * cols);
                        int cy = (int)(fy * rows);
                        if (cx < 0) cx = 0;
                        if (cx >= cols) cx = cols - 1;
                        if (cy < 0) cy = 0;
                        if (cy >= rows) cy = rows - 1;
                        visited[s * cols * rows + cy * cols + cx] = true;
                        float dl2 = p.X - w.Left;
                        float dr2 = w.Right - p.X;
                        float dt2 = p.Y - w.Top;
                        float db2 = w.Bottom - p.Y;
                        if (dl2 < minLeft[s]) minLeft[s] = dl2;
                        if (dr2 < minRight[s]) minRight[s] = dr2;
                        if (dt2 < minTop[s]) minTop[s] = dt2;
                        if (db2 < minBottom[s]) minBottom[s] = db2;
                        break;
                    }
                }
            }

            int visitedCells = 0;
            for (int i = 0; i < visited.Length; i++) if (visited[i]) visitedCells++;
            float coverage = screens > 0 ? visitedCells / (float)visited.Length : 0f;

            // 每块屏：最左列与最右列都必须有鱼到过（水平方向铺开）
            bool sidesOK = true;
            for (int s = 0; s < screens; s++)
            {
                bool leftCol = false;
                bool rightCol = false;
                for (int cy = 0; cy < rows; cy++)
                {
                    if (visited[s * cols * rows + cy * cols]) leftCol = true;
                    if (visited[s * cols * rows + cy * cols + cols - 1]) rightCol = true;
                }
                if (!leftCol || !rightCol) sidesOK = false;
            }

            // 至少 3 块屏里的鱼到达过距边界 120px 以内（左右各一条边）
            int edgesReached = 0;
            for (int s = 0; s < screens; s++)
            {
                if (minLeft[s] <= 120f && minRight[s] <= 120f) edgesReached++;
            }

            bool ok = coverage >= 0.70f && sidesOK && edgesReached >= 3;
            _log.AppendLine("  60 秒网格覆盖: " + visitedCells + "/" + visited.Length + "（" + (coverage * 100f).ToString("F1") + "%，阈值 70%）");
            _log.AppendLine("  最左/最右列均到访: " + sidesOK);
            _log.AppendLine("  左右边界 120px 内到访的屏数: " + edgesReached + "/" + screens + "（阈值 3）");
            for (int s = 0; s < screens; s++)
            {
                _log.AppendLine("  屏 " + s + " 四边最近距离: 左 " + (minLeft[s] == float.MaxValue ? -1f : minLeft[s]).ToString("F0")
                    + "、右 " + (minRight[s] == float.MaxValue ? -1f : minRight[s]).ToString("F0")
                    + "、上 " + (minTop[s] == float.MaxValue ? -1f : minTop[s]).ToString("F0")
                    + "、下 " + (minBottom[s] == float.MaxValue ? -1f : minBottom[s]).ToString("F0") + " px");
            }
            Report("漫游覆盖全屏", ok);
        }

        // ==================================================================
        // 11. 视觉俯仰受限：侧视鱼不倒立
        // ==================================================================

        private static void CheckRenderAngle()
        {
            float[] angles = new float[] { 0f, 0.6f, -1.2f, 2.5f, -2.9f, 4.7f, -6.0f };
            bool bounded = true;
            bool signOk = true;
            float max = 0f;
            for (int i = 0; i < angles.Length; i++)
            {
                float pitch = Fish.VisualPitchFor(angles[i], true, false);
                if (Math.Abs(pitch) > Fish.MaxVisualPitch + 0.00001f) bounded = false;
                if (Mathf.Sin(angles[i]) > 0.05f && pitch < -0.00001f) signOk = false;
                if (Mathf.Sin(angles[i]) < -0.05f && pitch > 0.00001f) signOk = false;
                if (Math.Abs(pitch) > max) max = Math.Abs(pitch);
            }
            bool ok = bounded && signOk;
            _log.AppendLine("  测试角度数: " + angles.Length
                + "  俯仰有界: " + bounded
                + "  方向一致: " + signOk
                + "  最大俯仰: " + max.ToString("F3") + " rad");
            Report("视觉俯仰受限（不倒立）", ok);
        }

        // ==================================================================
        // 12. 状态优先级：Eat 不被抚摸打断
        // ==================================================================

        private static void CheckEatNotInterruptedByPet()
        {
            Fish f = new Fish();
            f.State = FishState.Eat;
            f.StateTime = 0f;
            f.StateDuration = 5f;
            float before = f.Affinity;
            f.Pet(new Vec2(120f, 90f));
            bool ok = f.State == FishState.Eat && Math.Abs(f.Affinity - before) < 0.00001f;
            _log.AppendLine("  Eat + Pet 后状态: " + f.State + "  亲密度变化: " + (f.Affinity - before).ToString("F3"));
            Report("进食不被抚摸打断", ok);
        }

        // ==================================================================
        // 13. 离开 Seek 时清空 TargetFood
        // ==================================================================

        private static void CheckSeekTargetCleared()
        {
            Fish f = new Fish();
            f.State = FishState.Seek;
            f.StateTime = 0f;
            f.StateDuration = 6f;
            f.TargetFood = new Food();
            f.TargetFood.Pos = new Vec2(700f, 300f);
            bool had = f.TargetFood != null;
            f.Pet(new Vec2(700f, 300f));
            bool ok = had && f.TargetFood == null && f.State == FishState.Pet;
            _log.AppendLine("  Seek + Pet 后状态: " + f.State + "  TargetFood 已清空: " + (f.TargetFood == null));
            Report("离开 Seek 清空目标", ok);
        }

        // ==================================================================
        // 14. 拖拽释放：抛掷速度 + 深度偏好恢复
        // ==================================================================

        private static void CheckThrowAndDepth()
        {
            Fish f = new Fish();
            f.State = FishState.Held;
            f.Pos = new Vec2(500f, 400f);
            f.Angle = 0f;
            f.PreferredDepth = 0.62f;
            f.DepthTarget = 1f;
            f.ThrowVel = Vec2.Zero;
            f.DragTo(new Vec2(620f, 460f), 1f / 60f);
            f.Release();
            bool ok = f.ThrowVel.LengthSq > 0f
                      && Math.Abs(f.DepthTarget - f.PreferredDepth) < 0.00001f
                      && f.State == FishState.Cruise
                      && f.DragVel.LengthSq == 0f;
            _log.AppendLine("  释放后速度: (" + f.ThrowVel.X.ToString("F0") + ", " + f.ThrowVel.Y.ToString("F0")
                + ")  深度目标: " + f.DepthTarget.ToString("F2") + " / 偏好: " + f.PreferredDepth.ToString("F2"));
            Report("拖拽抛掷与深度恢复", ok);
        }

        /// <summary>7. 改某条鱼的偏好不能把整群鱼变成同一鱼种；单鱼种切换鱼种要全局跟随；混养尊重记录里的鱼种。</summary>
        private static void CheckTraitsPreserveSpecies()
        {
            DisplaySet set = MakeDisplays(1);
            Settings settings = BaseSettings();
            settings.Displays = new List<string>(new string[] { "TEST-0" });
            settings.MixedSpecies = false;
            settings.Species = "koi";
            settings.FishCount = 4;

            Aquarium aqua = new Aquarium();
            aqua.ApplyDisplays(set);
            aqua.SyncFish(4, "koi", settings);

            // 模拟"在面板里单独改某一条鱼的偏好"：新记录本身就是空的，容易把整群带偏
            settings.RecordAt(0).Personality = "shy";
            settings.RecordAt(0).ColorShift = -0.4f;
            settings.RecordAt(2).Movement = "cruise";
            TraitsApplier.Apply(aqua.Fish, settings);
            bool singleKept = true;
            for (int i = 0; i < aqua.Fish.Count; i++)
            {
                if (aqua.Fish[i].Spec == null || aqua.Fish[i].Spec.Id != "koi") singleKept = false;
            }

            // 单鱼种模式切换全局鱼种：所有鱼跟随
            settings.Species = "goldfish";
            TraitsApplier.Apply(aqua.Fish, settings);
            bool switched = true;
            for (int i = 0; i < aqua.Fish.Count; i++)
            {
                if (aqua.Fish[i].Spec == null || aqua.Fish[i].Spec.Id != "goldfish") switched = false;
            }

            // 混养：记录里显式鱼种才换，空记录保持当前鱼种
            settings.MixedSpecies = true;
            settings.SpeciesPool = new List<string>(new string[] { "angel", "betta" });
            string before1 = aqua.Fish[1].Spec.Id;
            settings.RecordAt(0).SpeciesId = "angel";
            settings.RecordAt(1).SpeciesId = null;
            TraitsApplier.Apply(aqua.Fish, settings);
            bool mixedOk = aqua.Fish.Count >= 3
                           && aqua.Fish[0].Spec != null && aqua.Fish[0].Spec.Id == "angel"
                           && aqua.Fish[1].Spec != null && aqua.Fish[1].Spec.Id == before1;

            _log.AppendLine("  单鱼种保持不变=" + singleKept + "  切全局鱼种=" + switched + "  混养记录尊重=" + mixedOk);
            Report("逐鱼偏好不改变鱼种", singleKept && switched && mixedOk);
        }

        private static void RunFrames(Aquarium aqua, Settings settings, Vec2 cursor, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                aqua.Update(1f / 60f, settings, cursor, false, 0f, 0f, false);
            }
        }

        private static int[] CountPerScreen(List<Fish> fish)
        {
            int[] counts = new int[3];
            for (int i = 0; i < fish.Count; i++)
            {
                counts[ScreenIndex(fish[i].Pos.X)]++;
            }
            return counts;
        }

        private static int ScreenIndex(float x)
        {
            return x < 1920f ? 0 : (x < 3840f ? 1 : 2);
        }


        /// <summary>跑若干帧，统计鱼跨屏（所在屏编号变化）次数，用于确认会主动跨屏。</summary>
        private static int CountScreenChanges(Aquarium aqua, Settings settings, Vec2 cursor, int frames)
        {
            int changes = 0;
            int[] prev = new int[aqua.Fish.Count];
            for (int i = 0; i < aqua.Fish.Count; i++) prev[i] = ScreenIndex(aqua.Fish[i].Pos.X);
            for (int frame = 0; frame < frames; frame++)
            {
                aqua.Update(1f / 60f, settings, cursor, false, 0f, 0f, false);
                for (int i = 0; i < aqua.Fish.Count; i++)
                {
                    int idx = ScreenIndex(aqua.Fish[i].Pos.X);
                    if (idx != prev[i])
                    {
                        changes++;
                        prev[i] = idx;
                    }
                }
            }
            return changes;
        }

        private static void Report(string name, bool pass)
        {
            if (!pass) _fail++;
            _log.AppendLine("  => " + (pass ? "PASS" : "FAIL") + " " + name);
        }

        private static DisplaySet MakeDisplays(int count)
        {
            DisplaySet set = new DisplaySet();
            for (int i = 0; i < count; i++)
            {
                DisplayInfo d = new DisplayInfo();
                d.Handle = (IntPtr)(100 + i);
                d.Device = "TEST-" + i;
                d.Bounds = new Rectangle(i * 1920, 0, 1920, 1080);
                d.Work = d.Bounds;
                d.Primary = i == 0;
                set.Displays.Add(d);
            }
            set.Union = Rectangle.FromLTRB(0, 0, count * 1920, 1080);
            set.Signature = "TEST";
            return set;
        }

        private static Settings BaseSettings()
        {
            Settings s = new Settings();
            s.Curious = false;
            s.SpeedScale = 1.0;
            s.Opacity = 1.0;
            s.FishCount = 6;
            s.MixedSpecies = false;
            return s;
        }

        private static FishContext MakeContext(World world, List<Fish> fish, Settings settings)
        {
            FishContext ctx = new FishContext();
            ctx.World = world;
            ctx.Fish = fish;
            ctx.Food = new List<Food>();
            ctx.Particles = new ParticleSystem();
            ctx.Cursor = new Vec2(-1000f, -1000f);
            ctx.CursorInWater = false;
            ctx.CuriousEnabled = settings != null && settings.Curious;
            ctx.SpeedScale = settings != null ? (float)settings.SpeedScale : 1f;
            ctx.Rand = _rng;
            return ctx;
        }

        private static void FlockMetrics(List<Fish> fish, out float sameAvg, out float alignAvg)
        {
            int n = fish.Count;
            float sameSum = 0f;
            for (int i = 0; i < n; i++) sameSum += fish[i].FlockSameCount;
            sameAvg = n > 0 ? sameSum / n : 0f;

            float total = 0f;
            int speciesCount = 0;
            for (int i = 0; i < n; i++)
            {
                bool seen = false;
                for (int k = 0; k < i; k++)
                {
                    if (fish[k].Spec == fish[i].Spec)
                    {
                        seen = true;
                        break;
                    }
                }
                if (seen) continue;
                float sx = 0f;
                float sy = 0f;
                int c = 0;
                for (int j = 0; j < n; j++)
                {
                    if (fish[j].Spec != fish[i].Spec) continue;
                    Vec2 h = Vec2.FromAngle(fish[j].Angle);
                    sx += h.X;
                    sy += h.Y;
                    c++;
                }
                if (c > 0)
                {
                    float mag = (float)Math.Sqrt(sx * sx + sy * sy) / c;
                    total += mag;
                    speciesCount++;
                }
            }
            alignAvg = speciesCount > 0 ? total / speciesCount : 0f;
        }

        private static int DistinctSpecies(List<Fish> fish)
        {
            int count = 0;
            for (int i = 0; i < fish.Count; i++)
            {
                bool seen = false;
                for (int k = 0; k < i; k++)
                {
                    if (fish[k].Spec == fish[i].Spec)
                    {
                        seen = true;
                        break;
                    }
                }
                if (!seen) count++;
            }
            return count;
        }
    }
}