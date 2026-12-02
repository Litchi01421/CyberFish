using System;
using System.Drawing;
using CyberFish.Core;

namespace CyberFish.Sim
{
    internal enum FishBehavior
    {
        Cruise,   // 缓慢巡游，转向惯性大
        School,   // 灵活，喜欢和同类聚群
        Dash      // 直线冲刺 + 悬停扫描
    }

    internal class SpeciesDef
    {
        public string Id;
        public string Name;
        public string Latin;
        public float BodyLength;
        public float CruiseSpeed;
        public float MaxTurnRate;      // 弧度/秒
        public float TailSpeed;        // 摆尾频率 rad/s
        public float TailAmplitude;    // 摆幅系数
        public FishBehavior Behavior;
        public float EatRadiusBonus;
        public float BodyHeightRatio;  // 体高 / 体长
        public Color Accent;

        /// <summary>绘制调色板序号（0..9），FishArt 用它查调色板与缓存渐变。</summary>
        public int ArtIndex;

        /// <summary>这个鱼种的默认性格（FishRecord.Personality 为空时作为"随种"的取值）。</summary>
        public string DefaultPersonality = "gentle";

        public float BodyHeight
        {
            get { return BodyLength * BodyHeightRatio; }
        }

        /// <summary>深度缩放后的体长。</summary>
        public float ScaledLength(float depth)
        {
            return BodyLength * (0.82f + depth * 0.33f);
        }
    }

    /// <summary>
    /// 鱼种登记表。新增鱼种只需在 All 里加一项，并在 FishArt 里实现对应画法。
    /// </summary>
    internal static class Species
    {
        private static int _nextArt;

        public static readonly SpeciesDef Koi = Make("koi", "锦鲤", "Cyprinus rubrofuscus",
            96f, 40f, 0.85f, 3.0f, 1.00f, FishBehavior.Cruise, 12f, 0.34f, Theme.KoiBody, "gentle");

        public static readonly SpeciesDef Neon = Make("neon", "霓虹灯鱼", "Paracheirodon innesi",
            58f, 86f, 3.40f, 7.4f, 0.72f, FishBehavior.School, 8f, 0.26f, Theme.NeonBody, "shy");

        public static readonly SpeciesDef Mecha = Make("mecha", "机械鱼", "Cyberneticus aureus",
            108f, 62f, 1.45f, 2.1f, 0.34f, FishBehavior.Dash, 14f, 0.30f, Theme.MechaArmor, "bold");

        public static readonly SpeciesDef Angel = Make("angel", "神仙鱼", "Pterophyllum scalare",
            80f, 46f, 1.30f, 2.6f, 0.55f, FishBehavior.Cruise, 10f, 0.52f, Theme.AngelBody, "gentle");

        public static readonly SpeciesDef Goldfish = Make("goldfish", "金鱼", "Carassius auratus",
            84f, 36f, 1.00f, 2.7f, 0.80f, FishBehavior.Cruise, 12f, 0.46f, Theme.GoldBody, "lazy");

        public static readonly SpeciesDef Betta = Make("betta", "斗鱼", "Betta splendens",
            74f, 42f, 1.15f, 2.3f, 0.75f, FishBehavior.Cruise, 10f, 0.40f, Theme.BettaBody, "aggressive");

        public static readonly SpeciesDef Puffer = Make("puffer", "河豚", "Takifugu rubripes",
            62f, 30f, 1.90f, 4.2f, 0.90f, FishBehavior.Cruise, 14f, 0.62f, Theme.PufferBody, "curious");

        public static readonly SpeciesDef Shark = Make("shark", "小鲨鱼", "Scyliorhinus torazame",
            118f, 68f, 0.95f, 2.5f, 0.55f, FishBehavior.Dash, 14f, 0.24f, Theme.SharkBody, "bold");

        public static readonly SpeciesDef Guppy = Make("guppy", "孔雀鱼", "Poecilia reticulata",
            46f, 94f, 4.20f, 8.6f, 0.85f, FishBehavior.School, 6f, 0.30f, Theme.GuppyBody, "curious");

        public static readonly SpeciesDef Eel = Make("eel", "电鳗", "Electrophorus electricus",
            132f, 52f, 1.60f, 3.4f, 0.50f, FishBehavior.Dash, 12f, 0.18f, Theme.EelBody, "aggressive");

        public static readonly SpeciesDef[] All = new SpeciesDef[] { Koi, Neon, Mecha, Angel, Goldfish,
            Betta, Puffer, Shark, Guppy, Eel };

        private static SpeciesDef Make(string id, string name, string latin, float bodyLength,
            float cruiseSpeed, float maxTurn, float tailSpeed, float tailAmp, FishBehavior behavior,
            float eatBonus, float heightRatio, Color accent, string personality)
        {
            SpeciesDef s = new SpeciesDef();
            s.Id = id;
            s.Name = name;
            s.Latin = latin;
            s.BodyLength = bodyLength;
            s.CruiseSpeed = cruiseSpeed;
            s.MaxTurnRate = maxTurn;
            s.TailSpeed = tailSpeed;
            s.TailAmplitude = tailAmp;
            s.Behavior = behavior;
            s.EatRadiusBonus = eatBonus;
            s.BodyHeightRatio = heightRatio;
            s.Accent = accent;
            s.DefaultPersonality = personality;
            s.ArtIndex = _nextArt++;
            return s;
        }

        public static SpeciesDef ById(string id)
        {
            if (id != null)
            {
                for (int i = 0; i < All.Length; i++)
                {
                    if (All[i].Id == id) return All[i];
                }
            }
            return Koi;
        }

        /// <summary>找不到时返回 true 并回退到锦鲤。</summary>
        public static bool TryById(string id, out SpeciesDef spec)
        {
            if (id != null)
            {
                for (int i = 0; i < All.Length; i++)
                {
                    if (All[i].Id == id)
                    {
                        spec = All[i];
                        return true;
                    }
                }
            }
            spec = Koi;
            return false;
        }

        public static int IndexOf(string id)
        {
            if (id != null)
            {
                for (int i = 0; i < All.Length; i++)
                {
                    if (All[i].Id == id) return i;
                }
            }
            return 0;
        }

        private static readonly string[] KoiNames = { "赤鳞", "白鹭", "丹枫", "琥珀", "流金", "墨玉", "珊瑚", "秋柿" };
        private static readonly string[] NeonNames = { "青霜", "蓝铃", "萤火", "霜刃", "粼粼", "夜航", "薄荷", "电弧" };
        private static readonly string[] MechaNames = { "代号甲", "齿轮", "黄铜", "脉冲", "伺服", "铆钉", "哨兵", "游隼" };
        private static readonly string[] AngelNames = { "云帆", "白露", "霜翎", "青崖", "银须", "月影", "澄溪", "玉带" };
        private static readonly string[] GoldNames = { "丹珠", "团玉", "金丸", "绣球", "朝露", "霞光", "小满", "锦团" };
        private static readonly string[] BettaNames = { "焰尾", "紫澜", "战歌", "霓裳", "绯羽", "秋水", "傲霜", "长绸" };
        private static readonly string[] PufferNames = { "圆宝", "鼓鼓", "阿球", "团团", "铜锤", "气泡", "慢吞", "栗子" };
        private static readonly string[] SharkNames = { "疾风", "灰鳍", "裂空", "银梭", "追浪", "深蓝", "猎影", "短鳍" };
        private static readonly string[] GuppyNames = { "彩翎", "星屑", "微光", "虹尾", "灵豆", "跳跳", "花扇", "露珠" };
        private static readonly string[] EelNames = { "雷鸣", "长夜", "电弧", "暗流", "缠丝", "蓝火", "游龙", "幽光" };

        private static readonly string[][] NamePools = new string[][]
        {
            KoiNames, NeonNames, MechaNames, AngelNames, GoldNames,
            BettaNames, PufferNames, SharkNames, GuppyNames, EelNames
        };

        public static string DefaultName(string speciesId, int index)
        {
            SpeciesDef s = ById(speciesId);
            return DefaultName(s, index);
        }

        public static string DefaultName(SpeciesDef spec, int index)
        {
            if (spec == null) spec = Koi;
            int i = spec.ArtIndex;
            if (i < 0 || i >= NamePools.Length) i = 0;
            string[] pool = NamePools[i];
            return pool[index % pool.Length];
        }
    }
}
