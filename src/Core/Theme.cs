using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;

namespace CyberFish.Core
{
    /// <summary>全局视觉令牌。所有颜色/字体/尺寸的唯一来源。</summary>
    internal static class Theme
    {
        // ---- 基础色板 ----
        public static readonly Color Ink = Color.FromArgb(12, 22, 34);
        public static readonly Color InkDeep = Color.FromArgb(7, 13, 22);
        public static readonly Color PanelFill = Color.FromArgb(246, 12, 22, 34);
        public static readonly Color CardFill = Color.FromArgb(255, 16, 30, 46);
        public static readonly Color CardFillHover = Color.FromArgb(255, 24, 42, 62);
        public static readonly Color CardFillActive = Color.FromArgb(255, 20, 52, 66);
        public static readonly Color Track = Color.FromArgb(255, 27, 42, 60);
        public static readonly Color Divider = Color.FromArgb(255, 26, 40, 56);

        public static readonly Color TextHigh = Color.FromArgb(233, 245, 255);
        public static readonly Color TextMid = Color.FromArgb(154, 176, 198);
        public static readonly Color TextLow = Color.FromArgb(97, 121, 143);

        public static readonly Color Accent = Color.FromArgb(34, 211, 238);
        public static readonly Color AccentSoft = Color.FromArgb(103, 232, 249);
        public static readonly Color Magenta = Color.FromArgb(244, 114, 182);
        public static readonly Color Amber = Color.FromArgb(251, 191, 36);
        public static readonly Color Green = Color.FromArgb(52, 211, 153);
        public static readonly Color Red = Color.FromArgb(248, 113, 113);

        // ---- 鱼种配色 ----
        public static readonly Color KoiBody = Color.FromArgb(251, 140, 59);
        public static readonly Color KoiBodyDark = Color.FromArgb(214, 96, 26);
        public static readonly Color KoiPatch = Color.FromArgb(255, 244, 230);
        public static readonly Color KoiBelly = Color.FromArgb(255, 224, 190);
        public static readonly Color KoiFin = Color.FromArgb(255, 164, 96);
        public static readonly Color KoiEye = Color.FromArgb(26, 18, 7);

        public static readonly Color NeonBody = Color.FromArgb(47, 216, 240);
        public static readonly Color NeonBodyDark = Color.FromArgb(18, 152, 184);
        public static readonly Color NeonStripe = Color.FromArgb(255, 111, 181);
        public static readonly Color NeonBelly = Color.FromArgb(232, 254, 255);
        public static readonly Color NeonEye = Color.FromArgb(10, 26, 34);

        public static readonly Color MechaArmor = Color.FromArgb(255, 201, 60);
        public static readonly Color MechaArmorDark = Color.FromArgb(201, 144, 26);
        public static readonly Color MechaSeam = Color.FromArgb(122, 74, 12);
        public static readonly Color MechaDark = Color.FromArgb(27, 37, 54);
        public static readonly Color MechaThruster = Color.FromArgb(255, 77, 77);
        public static readonly Color MechaEye = Color.FromArgb(70, 230, 255);

        // 神仙鱼：银蓝高身，黑色竖带
        public static readonly Color AngelBody = Color.FromArgb(198, 216, 232);
        public static readonly Color AngelBodyDark = Color.FromArgb(116, 140, 164);
        public static readonly Color AngelBelly = Color.FromArgb(240, 248, 255);
        public static readonly Color AngelFin = Color.FromArgb(172, 196, 220);
        public static readonly Color AngelStripe = Color.FromArgb(32, 42, 58);
        public static readonly Color AngelEye = Color.FromArgb(18, 26, 40);

        // 金鱼：橙红圆身，白肚
        public static readonly Color GoldBody = Color.FromArgb(255, 132, 66);
        public static readonly Color GoldBodyDark = Color.FromArgb(214, 82, 30);
        public static readonly Color GoldBelly = Color.FromArgb(255, 226, 196);
        public static readonly Color GoldFin = Color.FromArgb(255, 172, 116);
        public static readonly Color GoldPatch = Color.FromArgb(255, 250, 238);
        public static readonly Color GoldEye = Color.FromArgb(30, 16, 8);

        // 斗鱼：紫红身，青蓝长鳍
        public static readonly Color BettaBody = Color.FromArgb(198, 96, 214);
        public static readonly Color BettaBodyDark = Color.FromArgb(132, 48, 164);
        public static readonly Color BettaBelly = Color.FromArgb(250, 214, 246);
        public static readonly Color BettaFin = Color.FromArgb(255, 110, 190);
        public static readonly Color BettaStripe = Color.FromArgb(126, 232, 255);
        public static readonly Color BettaEye = Color.FromArgb(24, 16, 36);

        // 河豚：米黄圆身，深色斑点
        public static readonly Color PufferBody = Color.FromArgb(234, 214, 152);
        public static readonly Color PufferBodyDark = Color.FromArgb(176, 148, 88);
        public static readonly Color PufferBelly = Color.FromArgb(255, 250, 228);
        public static readonly Color PufferFin = Color.FromArgb(214, 194, 132);
        public static readonly Color PufferSpot = Color.FromArgb(110, 92, 54);
        public static readonly Color PufferEye = Color.FromArgb(26, 22, 12);

        // 小鲨鱼：蓝灰流线
        public static readonly Color SharkBody = Color.FromArgb(142, 162, 184);
        public static readonly Color SharkBodyDark = Color.FromArgb(84, 102, 124);
        public static readonly Color SharkBelly = Color.FromArgb(234, 242, 250);
        public static readonly Color SharkFin = Color.FromArgb(110, 130, 152);
        public static readonly Color SharkSeam = Color.FromArgb(56, 72, 92);
        public static readonly Color SharkEye = Color.FromArgb(16, 22, 32);

        // 孔雀鱼：青绿身，橙红大尾
        public static readonly Color GuppyBody = Color.FromArgb(96, 214, 186);
        public static readonly Color GuppyBodyDark = Color.FromArgb(36, 148, 130);
        public static readonly Color GuppyBelly = Color.FromArgb(224, 255, 246);
        public static readonly Color GuppyFin = Color.FromArgb(255, 190, 92);
        public static readonly Color GuppyStripe = Color.FromArgb(255, 116, 148);
        public static readonly Color GuppyEye = Color.FromArgb(16, 30, 30);

        // 电鳗：橄榄绿长身，电黄条纹
        public static readonly Color EelBody = Color.FromArgb(110, 138, 86);
        public static readonly Color EelBodyDark = Color.FromArgb(64, 86, 50);
        public static readonly Color EelBelly = Color.FromArgb(198, 216, 152);
        public static readonly Color EelFin = Color.FromArgb(86, 108, 66);
        public static readonly Color EelArc = Color.FromArgb(248, 236, 104);
        public static readonly Color EelEye = Color.FromArgb(24, 28, 14);

        public static Color A(Color c, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B);
        }

        public static Color Lerp(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        // ---- 字体 ----
        private static string _uiFamily;
        private static readonly Dictionary<string, Font> _fontCache = new Dictionary<string, Font>();

        public static string UiFamily
        {
            get
            {
                if (_uiFamily == null)
                {
                    _uiFamily = PickFamily(new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "SimHei" },
                        FontFamily.GenericSansSerif.Name);
                }
                return _uiFamily;
            }
        }

        private static string PickFamily(string[] candidates, string fallback)
        {
            List<string> installed = new List<string>();
            using (InstalledFontCollection col = new InstalledFontCollection())
            {
                for (int i = 0; i < col.Families.Length; i++)
                {
                    installed.Add(col.Families[i].Name);
                }
            }
            for (int i = 0; i < candidates.Length; i++)
            {
                for (int j = 0; j < installed.Count; j++)
                {
                    if (string.Equals(installed[j], candidates[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return candidates[i];
                    }
                }
            }
            return fallback;
        }

        /// <summary>取缓存字体（不要 Dispose 返回值）。</summary>
        public static Font Font(float size, FontStyle style)
        {
            string key = size.ToString("0.##") + "|" + (int)style;
            Font f;
            if (_fontCache.TryGetValue(key, out f)) return f;
            f = new Font(UiFamily, size, style, GraphicsUnit.Pixel);
            _fontCache[key] = f;
            return f;
        }

        public static Font FontRegular(float size) { return Font(size, FontStyle.Regular); }
        public static Font FontBold(float size) { return Font(size, FontStyle.Bold); }

        public static void DisposeFonts()
        {
            foreach (KeyValuePair<string, Font> kv in _fontCache)
            {
                kv.Value.Dispose();
            }
            _fontCache.Clear();
        }
    }
}
