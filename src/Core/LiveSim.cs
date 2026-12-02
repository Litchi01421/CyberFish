using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using CyberFish.Native;
using CyberFish.Sim;

namespace CyberFish.Core
{
    /// <summary>
    /// 用真实显示器布局跑一段无界面的鱼群模拟，用来诊断"某块屏的鱼出不来 / 鱼贴着接缝来回游"
    /// 这类只在真机上才出现的问题（自检用的是构造出来的显示器，容易和真实布局不一致）。
    /// </summary>
    internal static class LiveSim
    {
        public static int Run(string reportPath, int seconds, int fishCount, double speedScale)
        {
            StringBuilder log = new StringBuilder(8192);
            int failures = 0;
            try
            {
                DisplaySet displays = DisplaySet.Query();
                log.AppendLine("== CyberFish live-sim ==");
                log.AppendLine("时间 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                for (int i = 0; i < displays.Displays.Count; i++)
                {
                    DisplayInfo d = displays.Displays[i];
                    log.AppendLine("屏幕[" + i + "] " + d.Device + " bounds=" + d.Bounds
                        + " work=" + d.Work + (d.Primary ? " primary" : ""));
                }

                Settings settings = Settings.Load();
                settings.Paused = false;
                settings.MixedSpecies = false;
                settings.SpeedScale = speedScale;
                settings.FishCount = fishCount;
                settings.Curious = false;

                Aquarium aqua = new Aquarium();
                aqua.ApplyDisplays(displays);
                aqua.SyncFish(fishCount, settings.Species, settings);
                World world = aqua.World;
                log.AppendLine("水域块 " + world.Water.Count + " · 连通分量 " + CountComponents(world.Water)
                    + " · 任务栏缝是水域 " + TaskbarSeamIsWater(world, displays));

                Vec2 cursor = new Vec2(-10000f, -10000f);
                Face[] faces = new Face[fishCount];
                for (int i = 0; i < fishCount; i++)
                {
                    faces[i] = new Face();
                    if (i < aqua.Fish.Count) faces[i].SecondPos = aqua.Fish[i].Pos;
                }

                int frames = seconds * 60;
                int crossings = 0;
                int window = 10 * 60;   // 每 10 秒统计一次
                float[] probeDepth = new float[1];
                Vec2[] probeNormal = new Vec2[1];

                log.AppendLine("鱼数 " + aqua.Fish.Count + " · 模拟 " + seconds + " 秒");
                log.AppendLine("秒  屏0 屏1 屏2  缝内  离home  跨屏累计");

                for (int f = 0; f < frames; f++)
                {
                    for (int i = 0; i < aqua.Fish.Count; i++)
                    {
                        Fish fish = aqua.Fish[i];
                        Face face = faces[i];
                        int screen = ScreenOf(displays, fish.Pos);
                        if (face.LastScreen >= 0 && screen >= 0 && screen != face.LastScreen) crossings++;
                        face.LastScreen = screen;
                        face.Screen = screen;
                    }

                    aqua.Update(0.0166667f, settings, cursor, false, 0f, 0f, false);

                    if (f % window == window - 1)
                    {
                        int[] perScreen = new int[displays.Displays.Count];
                        int seam = 0;
                        int away = 0;
                        int stuck = 0;
                        for (int i = 0; i < aqua.Fish.Count; i++)
                        {
                            Fish fish = aqua.Fish[i];
                            Face face = faces[i];
                            int screen = ScreenOf(displays, fish.Pos);
                            if (screen >= 0) perScreen[screen]++;
                            // 48px 任务栏缝的条带（主屏工作区底边与下方屏顶边之间）里有没有鱼
                            for (int d = 0; d < displays.Displays.Count; d++)
                            {
                                Rectangle w = displays.Displays[d].Work;
                                if (fish.Pos.X >= w.Left && fish.Pos.X <= w.Right
                                    && fish.Pos.Y > w.Bottom && fish.Pos.Y < w.Bottom + 60f)
                                {
                                    seam++;
                                    break;
                                }
                            }
                            if (fish.HomeDisplayIndex >= 0 && screen >= 0 && fish.HomeDisplayIndex != screen) away++;
                            float moved = face.SecondPos.DistanceSqTo(fish.Pos);
                            if (moved < 8f * 8f) stuck++;
                            face.SecondPos = fish.Pos;

                            // 处在接缝带里的鱼，记录一下世界判定的深度/法线，确认是不是被当成"边界"推回
                            if (fish.Pos.Y > 1020f && fish.Pos.Y < 1100f)
                            {
                                face.ProbeSeam = world.BoundaryInfo(fish.Pos, out probeDepth[0], out probeNormal[0]);
                                face.ProbeDepth = probeDepth[0];
                                face.ProbeNormal = probeNormal[0];
                            }
                        }

                        log.Append(f / 60 + 1).Append('\t');
                        for (int d = 0; d < perScreen.Length; d++) log.Append(perScreen[d]).Append('\t');
                        log.Append(seam).Append('\t').Append(away).Append('\t').Append(crossings).AppendLine();
                        if (stuck > aqua.Fish.Count / 3) failures++;
                        _stuckLast = stuck;
                        _awayLast = away;
                        _seamLast = seam;
                    }
                }

                // 明细：每条鱼最后 10 秒的位移、home、状态
                log.AppendLine("鱼明细（序号 名字 home 当前屏 距home屏 10秒位移 状态 接缝probe）：");
                for (int i = 0; i < aqua.Fish.Count; i++)
                {
                    Fish fish = aqua.Fish[i];
                    Face face = faces[i];
                    log.Append(i).Append('\t').Append(fish.Name).Append('\t');
                    log.Append(fish.HomeDisplayIndex).Append('\t').Append(face.Screen).Append('\t');
                    log.Append(face.SecondPos.DistanceTo(fish.Pos).ToString("0.0", CultureInfo.InvariantCulture)).Append('\t');
                    log.Append(fish.State).Append('\t');
                    if (face.ProbeSeam)
                    {
                        log.Append("boundary depth=").Append(face.ProbeDepth.ToString("0.0", CultureInfo.InvariantCulture))
                           .Append(" normal=").Append(face.ProbeNormal.X.ToString("0.00", CultureInfo.InvariantCulture))
                           .Append(',').Append(face.ProbeNormal.Y.ToString("0.00", CultureInfo.InvariantCulture));
                    }
                    log.AppendLine();
                }
                log.AppendLine("RESULT " + (failures == 0 ? "PASS" : "FAIL") + " 末窗口卡住鱼=" + _stuckLast
                    + " 离home=" + _awayLast + " 缝内=" + _seamLast);
            }
            catch (Exception ex)
            {
                log.AppendLine("EXCEPTION " + ex);
                failures++;
            }

            try
            {
                if (!string.IsNullOrEmpty(reportPath))
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(reportPath, log.ToString(), new UTF8Encoding(true));
                }
            }
            catch { }

            return failures == 0 ? 0 : 1;
        }

        private static int _stuckLast;
        private static int _awayLast;
        private static int _seamLast;

        private static int ScreenOf(DisplaySet displays, Vec2 p)
        {
            for (int i = 0; i < displays.Displays.Count; i++)
            {
                Rectangle w = displays.Displays[i].Work;
                if (p.X >= w.Left && p.X <= w.Right && p.Y >= w.Top && p.Y <= w.Bottom) return i;
            }
            return -1;
        }

        /// <summary>水域矩形之间的连通分量数（相交或间距 ≤ 0.01 即相邻）。</summary>
        private static int CountComponents(List<Rectangle> rects)
        {
            int n = rects.Count;
            if (n == 0) return 0;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    Rectangle a = rects[i];
                    Rectangle b = rects[j];
                    bool touch = !(a.Right + 0.01f < b.Left || b.Right + 0.01f < a.Left
                                   || a.Bottom + 0.01f < b.Top || b.Bottom + 0.01f < a.Top);
                    if (!touch) continue;
                    int ra = Find(parent, i);
                    int rb = Find(parent, j);
                    if (ra != rb) parent[ra] = rb;
                }
            }

            int count = 0;
            for (int i = 0; i < n; i++) if (Find(parent, i) == i) count++;
            return count;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        /// <summary>任一屏工作区底边与下一块屏顶边之间的 60px 条带是否被当成水域。</summary>
        private static bool TaskbarSeamIsWater(World world, DisplaySet displays)
        {
            for (int i = 0; i < displays.Displays.Count; i++)
            {
                Rectangle w = displays.Displays[i].Work;
                for (int j = 0; j < displays.Displays.Count; j++)
                {
                    if (i == j) continue;
                    Rectangle o = displays.Displays[j].Work;
                    if (o.Top <= w.Bottom) continue;
                    if (o.Top - w.Bottom > World.GapTolerance) continue;
                    for (int k = 0; k < world.Water.Count; k++)
                    {
                        Rectangle r = world.Water[k];
                        if (r.Top <= w.Bottom + 1 && r.Bottom >= o.Top - 1) return true;
                    }
                }
            }
            return false;
        }

        private sealed class Face
        {
            public int LastScreen = -1;
            public int Screen = -1;
            public Vec2 SecondPos;
            public bool ProbeSeam;
            public float ProbeDepth;
            public Vec2 ProbeNormal;
        }
    }
}
