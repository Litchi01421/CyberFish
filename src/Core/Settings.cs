using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CyberFish.Core
{
    /// <summary>单条鱼的持久化档案：名字、亲密度与"AI 个性化"参数。</summary>
    internal class FishRecord
    {
        public string SpeciesId = "koi";
        public string Name = "";
        public int Affinity;
        /// <summary>性格：空=随鱼种，bold/shy/curious/lazy/aggressive/gentle。</summary>
        public string Personality = "";
        /// <summary>颜色偏差：-1 偏冷 .. +1 偏暖，0 为原色。</summary>
        public float ColorShift;
        /// <summary>游动偏好：空=随鱼种，calm/lively/darty/edge。</summary>
        public string Movement = "";
        /// <summary>深度偏好：空=自由，surface/mid/bottom。</summary>
        public string Depth = "";
        /// <summary>区域偏好：空=自由，left/center/right（相对它所处的屏幕）。</summary>
        public string Zone = "";
        /// <summary>是否喜欢群游（参与鱼群聚合的权重来源之一）。</summary>
        public bool Schooling = true;
    }

    /// <summary>用户设置。字段即真相，读写走 MiniJson。</summary>
    internal class Settings
    {
        public string Species = "koi";
        public int FishCount = 6;
        public double SpeedScale = 1.0;
        public double Opacity = 1.0;
        public bool ShowNames = true;
        public bool Curious = true;
        public bool Bubbles = true;
        public bool WaterLight = false;
        public bool Paused = false;
        public bool HasSeenHint = false;
        public int TotalPets;
        public int TotalFeeds;
        public List<FishRecord> Fish = new List<FishRecord>();

        /// <summary>混养：为 true 时按 SpeciesPool 混合放养，否则只用 Species。</summary>
        public bool MixedSpecies = false;
        /// <summary>混养鱼种 id 列表；空列表表示"全部十种"。</summary>
        public List<string> SpeciesPool = new List<string>();
        /// <summary>允许鱼出现的显示器 Device 名（空列表表示"全部显示器"）。</summary>
        public List<string> Displays = new List<string>();

        public static readonly string Dir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CyberFish");

        /// <summary>旧版（Desk Fish）设置目录：只在首次启动时用于一次性迁移，旧文件保留不删以便回退。</summary>
        public static readonly string LegacyDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskFish");

        public static readonly string FilePath = Path.Combine(Dir, "settings.json");
        public static readonly string LegacyFilePath = Path.Combine(LegacyDir, "settings.json");
        public static readonly string LogPath = Path.Combine(Dir, "cyberfish.log");

        /// <summary>鱼群数量上限。控制面板可手工输入 1..99（再按"每屏 20 条"收紧）。</summary>
        public const int MinFishCount = 1;
        public const int MaxFishCount = 99;

        /// <summary>每块参与游动的屏幕最多养 20 条鱼（不分鱼种）。</summary>
        public const int MaxFishPerDisplay = 20;

        /// <summary>游动速度倍率上下限（面板滑块与托盘菜单共用）。</summary>
        public const double MinSpeedScale = 0.2;
        public const double MaxSpeedScale = 4.0;

        // ---- 个性化参数的可选项（id 与中文名一一对应，面板用 Next 循环切换） ----

        /// <summary>性格选项。首项为空字符串，表示"随鱼种默认"。</summary>
        public static readonly string[] PersonalityIds = { "", "bold", "shy", "curious", "lazy", "aggressive", "gentle" };
        public static readonly string[] PersonalityNames = { "随种", "胆大", "害羞", "好奇", "慵懒", "好斗", "温顺" };

        /// <summary>游动偏好选项。</summary>
        public static readonly string[] MovementIds = { "", "calm", "lively", "darty", "edge" };
        public static readonly string[] MovementNames = { "随种", "悠闲", "活跃", "爱冲刺", "贴边巡游" };

        /// <summary>深度偏好选项。</summary>
        public static readonly string[] DepthIds = { "", "surface", "mid", "bottom" };
        public static readonly string[] DepthNames = { "自由", "水面", "中层", "底层" };

        /// <summary>区域偏好选项（相对鱼所在的屏幕）。</summary>
        public static readonly string[] ZoneIds = { "", "left", "center", "right" };
        public static readonly string[] ZoneNames = { "自由", "左侧", "中间", "右侧" };

        /// <summary>在当前参与游动的屏幕数下，鱼群总数允许的上限。</summary>
        public static int EffectiveFishCap(int activeDisplays)
        {
            int screens = activeDisplays < 1 ? 1 : activeDisplays;
            int cap = screens * MaxFishPerDisplay;
            return cap < MinFishCount ? MinFishCount : (cap > MaxFishCount ? MaxFishCount : cap);
        }

        public void Normalize()
        {
            bool known = false;
            for (int i = 0; i < Sim.Species.All.Length; i++)
            {
                if (Sim.Species.All[i].Id == Species) { known = true; break; }
            }
            if (!known) Species = "koi";
            FishCount = Math.Max(MinFishCount, Math.Min(MaxFishCount, FishCount));
            SpeedScale = Math.Max(MinSpeedScale, Math.Min(MaxSpeedScale, SpeedScale));
            Opacity = Math.Max(0.35, Math.Min(1.0, Opacity));
            if (TotalPets < 0) TotalPets = 0;
            if (TotalFeeds < 0) TotalFeeds = 0;
            if (Fish == null) Fish = new List<FishRecord>();
            if (SpeciesPool == null) SpeciesPool = new List<string>();
            if (Displays == null) Displays = new List<string>();

            // 混养鱼种池：只保留合法 id，去重；空列表保持为空（= 全部鱼种）。
            List<string> clean = new List<string>();
            for (int i = 0; i < SpeciesPool.Count; i++)
            {
                string id = SpeciesPool[i];
                if (string.IsNullOrEmpty(id)) continue;
                bool ok = false;
                for (int j = 0; j < Sim.Species.All.Length; j++)
                {
                    if (Sim.Species.All[j].Id == id) { ok = true; break; }
                }
                if (ok && !clean.Contains(id)) clean.Add(id);
            }
            SpeciesPool = clean;

            // 显示器范围：去空去重（设备名是否仍然存在由 App 层过滤）。
            List<string> devs = new List<string>();
            for (int i = 0; i < Displays.Count; i++)
            {
                string d = Displays[i];
                if (string.IsNullOrEmpty(d)) continue;
                if (!devs.Contains(d)) devs.Add(d);
            }
            Displays = devs;

            // 鱼只档案：补齐/规范化个性化字段。
            for (int i = 0; i < Fish.Count; i++)
            {
                FishRecord r = Fish[i];
                if (r == null) { Fish[i] = new FishRecord(); continue; }
                if (string.IsNullOrEmpty(r.SpeciesId)) r.SpeciesId = Species;
                bool sp = false;
                for (int j = 0; j < Sim.Species.All.Length; j++)
                {
                    if (Sim.Species.All[j].Id == r.SpeciesId) { sp = true; break; }
                }
                if (!sp) r.SpeciesId = Species;
                r.Name = TrimName(r.Name);
                r.Personality = ValidateOption(PersonalityIds, r.Personality);
                r.Movement = ValidateOption(MovementIds, r.Movement);
                r.Depth = ValidateOption(DepthIds, r.Depth);
                r.Zone = ValidateOption(ZoneIds, r.Zone);
                r.ColorShift = Math.Max(-1f, Math.Min(1f, r.ColorShift));
            }
        }

        /// <summary>去掉首尾空白并截断到 10 个字，空名返回空串（由上层填默认名）。</summary>
        public static string TrimName(string name)
        {
            if (name == null) return "";
            string s = name.Trim();
            if (s.Length <= 0) return "";
            if (s.Length <= 10) return s;
            return s.Substring(0, 10);
        }

        private static string ValidateOption(string[] ids, string value)
        {
            if (value == null) return "";
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == value) return value;
            }
            return "";
        }

        /// <summary>在选项表里取中文名（找不到回退首项）。</summary>
        public static string OptionName(string[] ids, string[] names, string id)
        {
            if (id != null)
            {
                for (int i = 0; i < ids.Length; i++)
                {
                    if (ids[i] == id) return names[i];
                }
            }
            return names[0];
        }

        /// <summary>循环切换选项表：返回当前值在表中的下一个 id。</summary>
        public static string NextOption(string[] ids, string current)
        {
            int at = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == current) { at = i; break; }
            }
            at++;
            if (at >= ids.Length) at = 0;
            return ids[at];
        }

        /// <summary>
        /// 旧版设置平滑迁移：新路径不存在、旧路径存在时，把旧 settings.json 复制到新目录后再读新文件。
        /// 旧文件保留不删（回退仍可用）；复制失败由 Load 的 catch 记日志并回退默认设置。
        /// </summary>
        private static void MigrateLegacyFile()
        {
            if (File.Exists(FilePath)) return;
            if (!File.Exists(LegacyFilePath)) return;
            Directory.CreateDirectory(Dir);
            File.Copy(LegacyFilePath, FilePath, false);
            Log.Write("设置迁移：" + LegacyFilePath + " -> " + FilePath);
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                MigrateLegacyFile();
                if (File.Exists(FilePath))
                {
                    string text = File.ReadAllText(FilePath, Encoding.UTF8);
                    Dictionary<string, object> d = MiniJson.Parse(text);
                    if (d != null)
                    {
                        s.Species = MiniJson.GetString(d, "species", s.Species);
                        s.FishCount = MiniJson.GetInt(d, "fishCount", s.FishCount);
                        s.SpeedScale = MiniJson.GetDouble(d, "speedScale", s.SpeedScale);
                        s.Opacity = MiniJson.GetDouble(d, "opacity", s.Opacity);
                        s.ShowNames = MiniJson.GetBool(d, "showNames", s.ShowNames);
                        s.Curious = MiniJson.GetBool(d, "curious", s.Curious);
                        s.Bubbles = MiniJson.GetBool(d, "bubbles", s.Bubbles);
                        s.WaterLight = MiniJson.GetBool(d, "waterLight", s.WaterLight);
                        s.Paused = MiniJson.GetBool(d, "paused", s.Paused);
                        s.HasSeenHint = MiniJson.GetBool(d, "hasSeenHint", s.HasSeenHint);
                        s.TotalPets = MiniJson.GetInt(d, "totalPets", 0);
                        s.TotalFeeds = MiniJson.GetInt(d, "totalFeeds", 0);
                        s.MixedSpecies = MiniJson.GetBool(d, "mixedSpecies", s.MixedSpecies);

                        List<object> pool = MiniJson.GetList(d, "speciesPool");
                        if (pool != null)
                        {
                            for (int i = 0; i < pool.Count; i++)
                            {
                                string id = pool[i] as string;
                                if (id != null) s.SpeciesPool.Add(id);
                            }
                        }

                        List<object> devs = MiniJson.GetList(d, "displays");
                        if (devs != null)
                        {
                            for (int i = 0; i < devs.Count; i++)
                            {
                                string id = devs[i] as string;
                                if (id != null) s.Displays.Add(id);
                            }
                        }

                        List<object> arr = MiniJson.GetList(d, "fish");
                        if (arr != null)
                        {
                            for (int i = 0; i < arr.Count; i++)
                            {
                                Dictionary<string, object> item = arr[i] as Dictionary<string, object>;
                                if (item == null) continue;
                                FishRecord r = new FishRecord();
                                r.SpeciesId = MiniJson.GetString(item, "species", "koi");
                                r.Name = MiniJson.GetString(item, "name", "");
                                r.Affinity = MiniJson.GetInt(item, "affinity", 0);
                                r.Personality = MiniJson.GetString(item, "personality", "");
                                r.ColorShift = (float)MiniJson.GetDouble(item, "colorShift", 0.0);
                                r.Movement = MiniJson.GetString(item, "movement", "");
                                r.Depth = MiniJson.GetString(item, "depth", "");
                                r.Zone = MiniJson.GetString(item, "zone", "");
                                r.Schooling = MiniJson.GetBool(item, "schooling", true);
                                s.Fish.Add(r);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Settings.Load", ex);
            }
            s.Normalize();
            return s;
        }

        public void Save()
        {
            try
            {
                Normalize();
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["species"] = Species;
                d["fishCount"] = FishCount;
                d["speedScale"] = SpeedScale;
                d["opacity"] = Opacity;
                d["showNames"] = ShowNames;
                d["curious"] = Curious;
                d["bubbles"] = Bubbles;
                d["waterLight"] = WaterLight;
                d["paused"] = Paused;
                d["hasSeenHint"] = HasSeenHint;
                d["totalPets"] = TotalPets;
                d["totalFeeds"] = TotalFeeds;
                d["mixedSpecies"] = MixedSpecies;
                d["speciesPool"] = new List<string>(SpeciesPool);
                d["displays"] = new List<string>(Displays);

                List<object> arr = new List<object>();
                for (int i = 0; i < Fish.Count; i++)
                {
                    FishRecord r = Fish[i];
                    if (r == null) continue;
                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["species"] = r.SpeciesId;
                    item["name"] = r.Name;
                    item["affinity"] = r.Affinity;
                    item["personality"] = r.Personality;
                    item["colorShift"] = r.ColorShift;
                    item["movement"] = r.Movement;
                    item["depth"] = r.Depth;
                    item["zone"] = r.Zone;
                    item["schooling"] = r.Schooling;
                    arr.Add(item);
                }
                d["fish"] = arr;

                Directory.CreateDirectory(Dir);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, MiniJson.Write(d), new UTF8Encoding(false));

                // 优先原子替换：目标存在时用 File.Replace 连同 .bak 备份一次成型，
                // 避免"删掉旧文件、还没移入新文件"这段窗口里断电导致配置丢失。
                bool replaced = false;
                if (File.Exists(FilePath))
                {
                    try
                    {
                        File.Replace(tmp, FilePath, FilePath + ".bak", true);
                        replaced = true;
                    }
                    catch (Exception)
                    {
                        // 某些卷/权限下 File.Replace 不可用，回退到删除 + 移动。
                    }
                }
                if (!replaced)
                {
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    File.Move(tmp, FilePath);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Settings.Save", ex);
            }
        }

        public FishRecord RecordAt(int index)
        {
            while (Fish.Count <= index)
            {
                Fish.Add(new FishRecord());
            }
            return Fish[index];
        }
    }
}
