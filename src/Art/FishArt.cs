using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using CyberFish.Core;
using CyberFish.Sim;

namespace CyberFish.Art
{
    /// <summary>
    /// 十种鱼的矢量绘制（ArtIndex 0..9 分派）。
    ///
    /// 坐标系约定：本地单位「体长 = 1.0」，鱼头朝 +X，原点在身体中心。
    /// 绘制顺序：尾鳍 → 身后鳍 → 身体 → 斑纹 → 胸鳍 → 轮廓 → 眼睛 → 嘴 → 辉光。
    /// 除需要摆动的鳍以外，所有路径都在 EnsureBuilt() 里构建一次；渐变按
    /// (鱼种, 量化色偏, alpha 量化) 缓存。Draw 里不 new 任何 Brush/Pen/Path/Matrix。
    /// 每条鱼的颜色偏差 ColorShift ∈ [-1,1]（负偏冷、正偏暖、0 与旧观感一致）由
    /// 取色时的 Tint() 叠加，渐变缓存 key 含 9 档量化色偏。
    /// </summary>
    internal static class FishArt
    {
        private const float Rad2Deg = 57.2957795f;
        private const int AlphaSteps = 23;
        private const int EelN = 9;

        // ---- 锦鲤 ----
        private static GraphicsPath _koiBody, _koiBelly, _koiDorsal, _koiPatchA, _koiPatchB;
        // ---- 霓虹灯鱼 ----
        private static GraphicsPath _neonBody, _neonBelly, _neonStripe, _neonDorsal, _neonAnal;
        // ---- 机械鱼 ----
        private static GraphicsPath _mechaBody, _mechaPanel, _mechaJaw, _mechaVent;
        // ---- 神仙鱼 ----
        private static GraphicsPath _angelBody, _angelDorsal, _angelVentral, _angelPectoral;
        private static GraphicsPath _angelStripeA, _angelStripeB, _angelStripeC, _angelStripeD;
        // ---- 金鱼 ----
        private static GraphicsPath _goBody, _goBelly, _goPatch, _goDorsal;
        // ---- 斗鱼 ----
        private static GraphicsPath _bettaBody, _bettaPectoral;
        private static readonly GraphicsPath _bettaTail = new GraphicsPath();
        private static readonly GraphicsPath _bettaDorsal = new GraphicsPath();
        private static readonly GraphicsPath _bettaAnal = new GraphicsPath();
        // ---- 河豚 ----
        private static GraphicsPath _pufferBody, _pufferBelly, _pufferSpots;
        // ---- 小鲨鱼 ----
        private static GraphicsPath _sharkBody, _sharkBelly, _sharkSeam, _sharkDorsal, _sharkPectoral, _sharkMouth;
        // ---- 孔雀鱼 ----
        private static GraphicsPath _guppyBody, _guppyBelly, _guppySpots, _guppyDorsal;
        private static readonly GraphicsPath _guppyTailIn = new GraphicsPath();
        // ---- 电鳗 ----
        private static readonly GraphicsPath _eelBody = new GraphicsPath();
        private static readonly GraphicsPath _eelArc = new GraphicsPath();
        private static readonly GraphicsPath _eelArc2 = new GraphicsPath();
        private static readonly float[] _eelX = new float[EelN];
        private static readonly float[] _eelY = new float[EelN];
        private static readonly float[] _eelT = new float[EelN];
        private static readonly PointF[] _eelTop = new PointF[EelN];
        private static readonly PointF[] _eelBot = new PointF[EelN];
        // 电纹条带的顶点缓冲：上缘正序 + 下缘反序 = 2*(EelN-1) 个点
        private static readonly PointF[] _eelBand = new PointF[(EelN - 1) * 2];

        // 共享的每帧动态路径（同一时刻只有一种鱼在用）
        private static readonly GraphicsPath TailPath = new GraphicsPath();
        private static readonly GraphicsPath FinPath = new GraphicsPath();
        private static readonly GraphicsPath DorsalPath = new GraphicsPath();
        private static readonly GraphicsPath MouthPath = new GraphicsPath();

        // 河豚刺的临时顶点（避免每帧分配数组）
        private static readonly PointF[] _spikePts = new PointF[3];

        // 浅色桌面适配：浅色鱼身（电鳗/河豚/神仙鱼）需要一道极轻的深色包边，
        // 否则在米色/白色壁纸上会和背景同明度、边缘发虚。颜色统一取「主色 → Ink」的混合。
        // 主色本身要跟着色偏走，所以在绘制时（而不是静态初始化时）才算包边色。
        private static Color Rim(Color body)
        {
            return Theme.Lerp(body, Tint(Theme.Ink), 0.62f);
        }

        private static bool _built;

        private static readonly Dictionary<int, LinearGradientBrush> GradCache =
            new Dictionary<int, LinearGradientBrush>();

        // 各鱼种身体渐变的纵向半高（本地单位），让渐变恰好铺满身体
        private static readonly float[] BodyHalfH = new float[]
        {
            0.205f, 0.105f, 0.155f, 0.372f, 0.268f,
            0.200f, 0.330f, 0.150f, 0.140f, 0.115f
        };

        // ------------------------------------------------------------------
        // 颜色偏差（个体差异）：负=偏冷（青蓝），正=偏暖（橙红），0=原观感
        // ------------------------------------------------------------------
        // 量化成 9 档（-1,-0.75,...,+1）：既是渐变缓存的 key 组成部分，也保证同一
        // 档位的颜色逐像素相同。_shiftQ 与共享的 TailPath/FinPath 一样，只在 UI
        // 线程一次 Draw 期间有效（本文件按单线程绘制约定编写）。
        private const float ShiftUnit = 0.25f;

        private static int _shiftQ;

        /// <summary>把 [-1,1] 的连续色偏量化到 9 档整数（-4..4），超出范围先夹紧。</summary>
        private static int QuantShift(float shift)
        {
            if (shift > 1f) shift = 1f;
            else if (shift < -1f) shift = -1f;
            return (int)Math.Round(shift * 4f);
        }

        private static int Clamp255(float v)
        {
            int i = (int)(v + 0.5f);
            return i < 0 ? 0 : (i > 255 ? 255 : i);
        }

        /// <summary>
        /// 物理色温式色偏，无分配（返回 struct）：
        /// 暖光抬 R、把 B 压向 0，G 只轻降 —— 青蓝鱼会变成黄绿而不是橄榄灰；
        /// 冷光压 R/G、把 B 推向 255 —— 暖色鱼落到紫/钢蓝一侧，而不是脏灰或发灰的粉。
        /// _shiftQ == 0 时原样返回，颜色与旧版逐通道一致。
        /// </summary>
        private static Color Tint(Color c)
        {
            int q = _shiftQ;
            if (q == 0) return c;

            if (q > 0)
            {
                float w = q * ShiftUnit;
                return Color.FromArgb(c.A,
                    Clamp255(c.R + (255f - c.R) * 0.40f * w),
                    Clamp255(c.G * (1f - 0.16f * w)),
                    Clamp255(c.B * (1f - 0.62f * w)));
            }

            float k = -q * ShiftUnit;
            return Color.FromArgb(c.A,
                Clamp255(c.R * (1f - 0.42f * k)),
                Clamp255(c.G * (1f - 0.18f * k)),
                Clamp255(c.B + (255f - c.B) * 0.52f * k));
        }

        // ------------------------------------------------------------------
        // 静态路径构建
        // ------------------------------------------------------------------

        public static void EnsureBuilt()
        {
            if (_built) return;

            // ================= 锦鲤：宽卵形身体，大尾鳍，白色斑块 =================
            _koiBody = new GraphicsPath();
            _koiBody.AddBezier(0.500f, 0.000f, 0.430f, -0.100f, 0.280f, -0.172f, 0.100f, -0.185f);
            _koiBody.AddBezier(0.100f, -0.185f, -0.100f, -0.196f, -0.300f, -0.132f, -0.430f, -0.046f);
            _koiBody.AddBezier(-0.430f, -0.046f, -0.462f, -0.022f, -0.462f, 0.022f, -0.430f, 0.046f);
            _koiBody.AddBezier(-0.430f, 0.046f, -0.300f, 0.132f, -0.100f, 0.196f, 0.100f, 0.185f);
            _koiBody.AddBezier(0.100f, 0.185f, 0.280f, 0.172f, 0.430f, 0.100f, 0.500f, 0.000f);
            _koiBody.CloseFigure();

            _koiBelly = new GraphicsPath();
            _koiBelly.AddBezier(-0.380f, 0.062f, -0.240f, 0.150f, -0.060f, 0.192f, 0.120f, 0.176f);
            _koiBelly.AddBezier(0.120f, 0.176f, 0.290f, 0.160f, 0.430f, 0.092f, 0.492f, 0.006f);
            _koiBelly.AddLine(0.492f, 0.006f, 0.400f, 0.030f);
            _koiBelly.AddBezier(0.400f, 0.030f, 0.240f, 0.086f, 0.060f, 0.110f, -0.120f, 0.098f);
            _koiBelly.AddBezier(-0.120f, 0.098f, -0.280f, 0.086f, -0.360f, 0.070f, -0.380f, 0.062f);
            _koiBelly.CloseFigure();

            _koiDorsal = new GraphicsPath();
            _koiDorsal.AddBezier(-0.190f, -0.168f, -0.100f, -0.300f, 0.110f, -0.280f, 0.215f, -0.150f);
            _koiDorsal.AddLine(0.215f, -0.150f, -0.190f, -0.168f);
            _koiDorsal.CloseFigure();

            _koiPatchA = new GraphicsPath();
            _koiPatchA.AddEllipse(-0.300f, -0.150f, 0.360f, 0.180f);

            _koiPatchB = new GraphicsPath();
            _koiPatchB.AddEllipse(0.080f, -0.105f, 0.250f, 0.130f);

            // ================= 霓虹灯鱼：细长纺锤，发光侧线 =================
            _neonBody = new GraphicsPath();
            _neonBody.AddBezier(0.500f, 0.000f, 0.370f, -0.072f, 0.150f, -0.100f, -0.060f, -0.098f);
            _neonBody.AddBezier(-0.060f, -0.098f, -0.260f, -0.094f, -0.400f, -0.048f, -0.462f, 0.000f);
            _neonBody.AddBezier(-0.462f, 0.000f, -0.400f, 0.048f, -0.260f, 0.094f, -0.060f, 0.098f);
            _neonBody.AddBezier(-0.060f, 0.098f, 0.150f, 0.100f, 0.370f, 0.072f, 0.500f, 0.000f);
            _neonBody.CloseFigure();

            _neonBelly = new GraphicsPath();
            _neonBelly.AddEllipse(-0.330f, 0.012f, 0.660f, 0.082f);

            _neonStripe = new GraphicsPath();
            _neonStripe.AddEllipse(-0.380f, -0.026f, 0.520f, 0.052f);

            _neonDorsal = new GraphicsPath();
            _neonDorsal.AddPolygon(new PointF[]
            {
                new PointF(-0.030f, -0.094f),
                new PointF(-0.105f, -0.176f),
                new PointF(-0.175f, -0.090f)
            });

            _neonAnal = new GraphicsPath();
            _neonAnal.AddPolygon(new PointF[]
            {
                new PointF(-0.210f, 0.088f),
                new PointF(-0.300f, 0.156f),
                new PointF(-0.355f, 0.076f)
            });

            // ================= 机械鱼：硬边多边形装甲 =================
            _mechaBody = new GraphicsPath();
            _mechaBody.AddPolygon(new PointF[]
            {
                new PointF(0.500f, 0.000f),
                new PointF(0.372f, -0.116f),
                new PointF(0.100f, -0.150f),
                new PointF(-0.240f, -0.140f),
                new PointF(-0.424f, -0.062f),
                new PointF(-0.424f, 0.062f),
                new PointF(-0.240f, 0.140f),
                new PointF(0.100f, 0.150f),
                new PointF(0.372f, 0.116f)
            });

            _mechaPanel = new GraphicsPath();
            _mechaPanel.AddPolygon(new PointF[]
            {
                new PointF(-0.240f, -0.140f),
                new PointF(-0.062f, -0.146f),
                new PointF(-0.062f, 0.146f),
                new PointF(-0.240f, 0.140f)
            });

            _mechaJaw = new GraphicsPath();
            _mechaJaw.AddPolygon(new PointF[]
            {
                new PointF(0.500f, 0.006f),
                new PointF(0.372f, 0.086f),
                new PointF(0.302f, 0.046f)
            });

            _mechaVent = new GraphicsPath();
            _mechaVent.AddPolygon(new PointF[]
            {
                new PointF(0.040f, -0.140f),
                new PointF(0.130f, -0.100f),
                new PointF(0.130f, 0.100f),
                new PointF(0.040f, 0.140f)
            });

            // ================= 神仙鱼：高身菱形 + 黑白竖带 + 长上下鳍 =================
            // 身体是接近圆的高身菱形，前端钝圆（神仙鱼的头很短）
            _angelBody = new GraphicsPath();
            _angelBody.AddBezier(0.400f, -0.030f, 0.300f, -0.250f, 0.100f, -0.370f, -0.030f, -0.372f);
            _angelBody.AddBezier(-0.030f, -0.372f, -0.200f, -0.370f, -0.360f, -0.230f, -0.420f, -0.070f);
            _angelBody.AddBezier(-0.420f, -0.070f, -0.445f, -0.025f, -0.445f, 0.025f, -0.420f, 0.070f);
            _angelBody.AddBezier(-0.420f, 0.070f, -0.360f, 0.230f, -0.200f, 0.370f, -0.030f, 0.372f);
            _angelBody.AddBezier(-0.030f, 0.372f, 0.100f, 0.370f, 0.300f, 0.250f, 0.400f, 0.030f);
            _angelBody.AddBezier(0.400f, 0.030f, 0.437f, 0.012f, 0.437f, -0.012f, 0.400f, -0.030f);
            _angelBody.CloseFigure();

            // 背鳍：高高的后掠帆（神仙鱼的招牌剪影，尖端拖向尾部）
            _angelDorsal = new GraphicsPath();
            _angelDorsal.AddBezier(0.290f, -0.250f, 0.110f, -0.500f, -0.050f, -0.600f, -0.220f, -0.625f);
            _angelDorsal.AddBezier(-0.220f, -0.625f, -0.320f, -0.450f, -0.420f, -0.235f, -0.445f, -0.100f);
            _angelDorsal.AddLine(-0.445f, -0.100f, 0.290f, -0.250f);
            _angelDorsal.CloseFigure();

            // 臀鳍：下方对称长鳍（神仙鱼的臀鳍更大更靠后）
            _angelVentral = new GraphicsPath();
            _angelVentral.AddBezier(0.260f, 0.250f, 0.100f, 0.500f, -0.070f, 0.620f, -0.250f, 0.650f);
            _angelVentral.AddBezier(-0.250f, 0.650f, -0.340f, 0.470f, -0.430f, 0.250f, -0.445f, 0.100f);
            _angelVentral.AddLine(-0.445f, 0.100f, 0.260f, 0.250f);
            _angelVentral.CloseFigure();

            // 胸鳍：细长、贴着腹侧
            _angelPectoral = new GraphicsPath();
            _angelPectoral.AddBezier(0.285f, 0.100f, 0.185f, 0.225f, 0.065f, 0.345f, -0.020f, 0.430f);
            _angelPectoral.AddBezier(-0.020f, 0.430f, 0.080f, 0.330f, 0.205f, 0.200f, 0.295f, 0.112f);
            _angelPectoral.CloseFigure();

            // 四条黑竖带（绘制时裁剪到身体内，第一条穿过眼睛）
            _angelStripeA = new GraphicsPath();
            _angelStripeA.AddPolygon(new PointF[]
            {
                new PointF(0.030f, -0.420f), new PointF(0.117f, -0.420f),
                new PointF(0.167f, 0.420f), new PointF(0.080f, 0.420f)
            });
            _angelStripeB = new GraphicsPath();
            _angelStripeB.AddPolygon(new PointF[]
            {
                new PointF(-0.170f, -0.420f), new PointF(-0.083f, -0.420f),
                new PointF(-0.035f, 0.420f), new PointF(-0.122f, 0.420f)
            });
            _angelStripeC = new GraphicsPath();
            _angelStripeC.AddPolygon(new PointF[]
            {
                new PointF(-0.360f, -0.420f), new PointF(-0.273f, -0.420f),
                new PointF(-0.225f, 0.420f), new PointF(-0.312f, 0.420f)
            });
            _angelStripeD = new GraphicsPath();
            _angelStripeD.AddPolygon(new PointF[]
            {
                new PointF(0.245f, -0.420f), new PointF(0.325f, -0.420f),
                new PointF(0.365f, 0.420f), new PointF(0.285f, 0.420f)
            });

            // ================= 金鱼：圆胖身体 + 双叉大尾 + 白肚 =================
            _goBody = new GraphicsPath();
            _goBody.AddBezier(0.500f, 0.000f, 0.470f, -0.110f, 0.340f, -0.210f, 0.160f, -0.240f);
            _goBody.AddBezier(0.160f, -0.240f, -0.020f, -0.262f, -0.200f, -0.240f, -0.310f, -0.170f);
            _goBody.AddBezier(-0.310f, -0.170f, -0.400f, -0.110f, -0.440f, -0.050f, -0.440f, 0.000f);
            _goBody.AddBezier(-0.440f, 0.000f, -0.440f, 0.050f, -0.400f, 0.110f, -0.310f, 0.170f);
            _goBody.AddBezier(-0.310f, 0.170f, -0.200f, 0.240f, -0.020f, 0.262f, 0.160f, 0.240f);
            _goBody.AddBezier(0.160f, 0.240f, 0.340f, 0.210f, 0.470f, 0.110f, 0.500f, 0.000f);
            _goBody.CloseFigure();

            _goBelly = new GraphicsPath();
            _goBelly.AddBezier(-0.330f, 0.070f, -0.240f, 0.180f, -0.060f, 0.235f, 0.100f, 0.220f);
            _goBelly.AddBezier(0.100f, 0.220f, 0.240f, 0.205f, 0.380f, 0.140f, 0.430f, 0.060f);
            _goBelly.AddLine(0.430f, 0.060f, 0.330f, 0.050f);
            _goBelly.AddBezier(0.330f, 0.050f, 0.180f, 0.120f, -0.060f, 0.130f, -0.210f, 0.090f);
            _goBelly.AddBezier(-0.210f, 0.090f, -0.280f, 0.075f, -0.320f, 0.072f, -0.330f, 0.070f);
            _goBelly.CloseFigure();

            // 头顶白斑（双瓣，裁剪到身体内）
            _goPatch = new GraphicsPath();
            _goPatch.AddEllipse(0.090f, -0.255f, 0.270f, 0.150f);
            _goPatch.AddEllipse(-0.060f, -0.232f, 0.150f, 0.110f);

            // 背鳍：圆润的短帆
            _goDorsal = new GraphicsPath();
            _goDorsal.AddBezier(0.120f, -0.235f, 0.030f, -0.360f, -0.100f, -0.350f, -0.210f, -0.230f);
            _goDorsal.AddLine(-0.210f, -0.230f, 0.120f, -0.235f);
            _goDorsal.CloseFigure();

            // ================= 斗鱼：椭圆身 + 芭蕉扇大鳍 =================
            _bettaBody = new GraphicsPath();
            _bettaBody.AddBezier(0.500f, 0.000f, 0.390f, -0.105f, 0.210f, -0.185f, 0.000f, -0.190f);
            _bettaBody.AddBezier(0.000f, -0.190f, -0.200f, -0.195f, -0.340f, -0.140f, -0.420f, -0.040f);
            _bettaBody.AddBezier(-0.420f, -0.040f, -0.455f, -0.014f, -0.455f, 0.014f, -0.420f, 0.040f);
            _bettaBody.AddBezier(-0.420f, 0.040f, -0.340f, 0.140f, -0.200f, 0.195f, 0.000f, 0.190f);
            _bettaBody.AddBezier(0.000f, 0.190f, 0.210f, 0.185f, 0.390f, 0.105f, 0.500f, 0.000f);
            _bettaBody.CloseFigure();

            _bettaPectoral = new GraphicsPath();
            _bettaPectoral.AddBezier(0.240f, 0.060f, 0.150f, 0.150f, 0.040f, 0.220f, 0.010f, 0.270f);
            _bettaPectoral.AddBezier(0.010f, 0.270f, 0.120f, 0.210f, 0.230f, 0.150f, 0.290f, 0.080f);
            _bettaPectoral.CloseFigure();

            // ================= 河豚：接近球形 + 斑点 =================
            _pufferBody = new GraphicsPath();
            _pufferBody.AddEllipse(-0.340f, -0.300f, 0.720f, 0.600f);

            _pufferBelly = new GraphicsPath();
            _pufferBelly.AddEllipse(-0.240f, 0.000f, 0.560f, 0.300f);

            _pufferSpots = new GraphicsPath();
            _pufferSpots.AddEllipse(0.120f, -0.230f, 0.100f, 0.090f);
            _pufferSpots.AddEllipse(-0.090f, -0.255f, 0.090f, 0.080f);
            _pufferSpots.AddEllipse(-0.260f, -0.140f, 0.080f, 0.070f);
            _pufferSpots.AddEllipse(0.250f, -0.130f, 0.070f, 0.060f);
            _pufferSpots.AddEllipse(-0.180f, 0.130f, 0.080f, 0.070f);
            _pufferSpots.AddEllipse(0.140f, 0.150f, 0.070f, 0.060f);
            _pufferSpots.AddEllipse(-0.320f, 0.020f, 0.070f, 0.070f);
            _pufferSpots.AddEllipse(0.020f, -0.100f, 0.060f, 0.050f);

            // ================= 小鲨鱼：流线鱼雷形 + 不对称尾鳍 =================
            _sharkBody = new GraphicsPath();
            _sharkBody.AddBezier(0.540f, -0.010f, 0.420f, -0.070f, 0.260f, -0.130f, 0.080f, -0.140f);
            _sharkBody.AddBezier(0.080f, -0.140f, -0.120f, -0.148f, -0.320f, -0.100f, -0.440f, -0.040f);
            _sharkBody.AddBezier(-0.440f, -0.040f, -0.470f, -0.018f, -0.470f, 0.018f, -0.440f, 0.040f);
            _sharkBody.AddBezier(-0.440f, 0.040f, -0.320f, 0.100f, -0.100f, 0.150f, 0.120f, 0.140f);
            _sharkBody.AddBezier(0.120f, 0.140f, 0.300f, 0.128f, 0.460f, 0.070f, 0.540f, -0.010f);
            _sharkBody.CloseFigure();

            // 白肚皮（裁剪到身体内，不覆盖头部，保留鲨鱼深色吻端）
            _sharkBelly = new GraphicsPath();
            _sharkBelly.AddEllipse(-0.340f, 0.012f, 0.700f, 0.230f);

            // 腹线与鳃裂
            _sharkSeam = new GraphicsPath();
            _sharkSeam.AddBezier(-0.400f, 0.008f, -0.200f, 0.080f, 0.080f, 0.098f, 0.380f, 0.038f);

            _sharkMouth = new GraphicsPath();
            _sharkMouth.AddBezier(0.420f, 0.062f, 0.450f, 0.054f, 0.480f, 0.038f, 0.500f, 0.016f);

            _sharkDorsal = new GraphicsPath();
            _sharkDorsal.AddPolygon(new PointF[]
            {
                new PointF(0.100f, -0.130f),
                new PointF(-0.060f, -0.300f),
                new PointF(-0.200f, -0.130f)
            });

            _sharkPectoral = new GraphicsPath();
            _sharkPectoral.AddBezier(0.180f, 0.060f, 0.060f, 0.150f, -0.040f, 0.250f, -0.110f, 0.300f);
            _sharkPectoral.AddBezier(-0.110f, 0.300f, -0.060f, 0.200f, 0.010f, 0.130f, 0.060f, 0.090f);
            _sharkPectoral.CloseFigure();

            // ================= 孔雀鱼：小身 + 超大尾 =================
            _guppyBody = new GraphicsPath();
            _guppyBody.AddBezier(0.500f, 0.000f, 0.410f, -0.075f, 0.220f, -0.125f, 0.020f, -0.128f);
            _guppyBody.AddBezier(0.020f, -0.128f, -0.150f, -0.130f, -0.290f, -0.095f, -0.360f, -0.030f);
            _guppyBody.AddBezier(-0.360f, -0.030f, -0.385f, -0.012f, -0.385f, 0.012f, -0.360f, 0.030f);
            _guppyBody.AddBezier(-0.360f, 0.030f, -0.290f, 0.095f, -0.140f, 0.135f, 0.020f, 0.128f);
            _guppyBody.AddBezier(0.020f, 0.128f, 0.230f, 0.125f, 0.420f, 0.070f, 0.500f, 0.000f);
            _guppyBody.CloseFigure();

            _guppyBelly = new GraphicsPath();
            _guppyBelly.AddEllipse(-0.280f, 0.030f, 0.620f, 0.170f);

            _guppySpots = new GraphicsPath();
            _guppySpots.AddEllipse(0.050f, -0.095f, 0.075f, 0.065f);
            _guppySpots.AddEllipse(-0.120f, 0.020f, 0.065f, 0.055f);
            _guppySpots.AddEllipse(-0.020f, -0.020f, 0.050f, 0.045f);

            _guppyDorsal = new GraphicsPath();
            _guppyDorsal.AddBezier(0.130f, -0.112f, 0.050f, -0.250f, -0.090f, -0.305f, -0.230f, -0.272f);
            _guppyDorsal.AddBezier(-0.230f, -0.272f, -0.242f, -0.215f, -0.216f, -0.155f, -0.190f, -0.118f);
            _guppyDorsal.AddLine(-0.190f, -0.118f, 0.130f, -0.112f);
            _guppyDorsal.CloseFigure();

            _built = true;
        }

        // ------------------------------------------------------------------
        // 渐变缓存
        // ------------------------------------------------------------------

        /// <summary>
        /// 渐变缓存 key = (鱼种, 量化色偏, alpha 量化)。色偏 0 档沿用旧 key，
        /// 其余档位用 4096 起始的独立区间，避免与旧条目 / 各鱼种互相踩踏。
        /// </summary>
        private static int GradKey(int speciesIndex, int alphaQ)
        {
            if (_shiftQ == 0) return speciesIndex * 128 + alphaQ;
            return 4096 + (speciesIndex * 9 + (_shiftQ + 4)) * 128 + alphaQ;
        }

        private static LinearGradientBrush BodyGradient(int speciesIndex, int alphaQ)
        {
            // key 含 9 档量化色偏：0 档沿用旧 key（与旧版共用同一批缓存条目），
            // 其余档位落在 4096 之后的独立区间（最大 15511），与旧区间不重叠。
            int key = GradKey(speciesIndex, alphaQ);
            LinearGradientBrush b;
            if (GradCache.TryGetValue(key, out b)) return b;

            float a = (float)alphaQ / AlphaSteps;
            int ai = (int)Math.Round(a * 255f);

            Color top, mid, bottom;
            switch (speciesIndex)
            {
                case 1:
                    top = Theme.A(Tint(Theme.NeonBodyDark), ai);
                    mid = Theme.A(Tint(Theme.NeonBody), ai);
                    bottom = Theme.A(Tint(Theme.NeonBelly), ai);
                    break;
                case 2:
                    top = Theme.A(Tint(Theme.MechaArmorDark), ai);
                    mid = Theme.A(Tint(Theme.MechaArmor), ai);
                    bottom = Theme.A(Tint(Theme.MechaSeam), ai);
                    break;
                case 3:
                    top = Theme.A(Tint(Theme.AngelBodyDark), ai);
                    mid = Theme.A(Tint(Theme.AngelBody), ai);
                    bottom = Theme.A(Tint(Theme.AngelBelly), ai);
                    break;
                case 4:
                    top = Theme.A(Tint(Theme.GoldBodyDark), ai);
                    mid = Theme.A(Tint(Theme.GoldBody), ai);
                    bottom = Theme.A(Tint(Theme.GoldBelly), ai);
                    break;
                case 5:
                    top = Theme.A(Tint(Theme.BettaBodyDark), ai);
                    mid = Theme.A(Tint(Theme.BettaBody), ai);
                    bottom = Theme.A(Tint(Theme.BettaBelly), ai);
                    break;
                case 6:
                    top = Theme.A(Tint(Theme.PufferBodyDark), ai);
                    mid = Theme.A(Tint(Theme.PufferBody), ai);
                    bottom = Theme.A(Tint(Theme.PufferBelly), ai);
                    break;
                case 7:
                    top = Theme.A(Tint(Theme.SharkBodyDark), ai);
                    mid = Theme.A(Tint(Theme.SharkBody), ai);
                    bottom = Theme.A(Tint(Theme.SharkBelly), ai);
                    break;
                case 8:
                    top = Theme.A(Tint(Theme.GuppyBodyDark), ai);
                    mid = Theme.A(Tint(Theme.GuppyBody), ai);
                    bottom = Theme.A(Tint(Theme.GuppyBelly), ai);
                    break;
                case 9:
                    // 电鳗整体压暗：淡黄绿细带在浅色壁纸上一眼可见
                    top = Theme.A(Theme.Lerp(Tint(Theme.EelBodyDark), Tint(Theme.Ink), 0.35f), ai);
                    mid = Theme.A(Theme.Lerp(Tint(Theme.EelBody), Tint(Theme.Ink), 0.30f), ai);
                    bottom = Theme.A(Theme.Lerp(Tint(Theme.EelBelly), Tint(Theme.Ink), 0.45f), ai);
                    break;
                default:
                    top = Theme.A(Tint(Theme.KoiBodyDark), ai);
                    mid = Theme.A(Tint(Theme.KoiBody), ai);
                    bottom = Theme.A(Tint(Theme.KoiBelly), ai);
                    break;
            }

            float hh = BodyHalfH[speciesIndex];
            b = new LinearGradientBrush(new PointF(0f, -hh), new PointF(0f, hh), top, bottom);
            ColorBlend blend = new ColorBlend(3);
            blend.Colors = new Color[] { top, mid, bottom };
            blend.Positions = new float[] { 0f, 0.46f, 1f };
            b.InterpolationColors = blend;
            b.WrapMode = WrapMode.TileFlipXY;

            GradCache[key] = b;
            return b;
        }

        // ------------------------------------------------------------------
        // 主入口
        // ------------------------------------------------------------------

        public static void Draw(Graphics g, Painter p, Fish f, float globalAlpha, bool highlight)
        {
            EnsureBuilt();
            // 本帧这条鱼的量化色偏；之后所有取色（含渐变缓存 key）都以它为准。
            _shiftQ = QuantShift(f.ColorShift);
            float L = f.Spec.ScaledLength(f.Depth);
            float alpha = f.RenderAlpha * globalAlpha;
            if (alpha <= 0.02f) return;

            GraphicsState st = g.Save();
            g.TranslateTransform(f.Pos.X, f.Pos.Y);
            // 侧视鱼不能按 Angle 全角度旋转：向左游会旋转 180° 变成倒立。
            // 用 Facing 做水平镜像表达左右，用 Tilt 做受限俯仰表达上/下游动，背侧始终朝上。
            if (f.Facing < 0f) g.ScaleTransform(-1f, 1f);
            g.RotateTransform(f.Tilt * Rad2Deg);
            g.ScaleTransform(L, L);

            float px = 1f / L;
            float tailSwing = (float)Math.Sin(f.TailPhase);
            int ai = (int)Math.Round(Mathf.Clamp01(alpha) * AlphaSteps);

            switch (f.Spec.ArtIndex)
            {
                case 1:
                    DrawNeon(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                case 2:
                    DrawMecha(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                case 3:
                    DrawAngel(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                case 4:
                    DrawGoldfish(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                case 5:
                    DrawBetta(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                case 6:
                    DrawPuffer(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                case 7:
                    DrawShark(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                case 8:
                    DrawGuppy(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                case 9:
                    DrawEel(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
                default:
                    DrawKoi(g, p, f, alpha, ai, px, tailSwing, highlight);
                    break;
            }

            g.Restore(st);
        }

        // ------------------------------------------------------------------
        // 0 锦鲤
        // ------------------------------------------------------------------

        private static void DrawKoi(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float s = tailSwing * 0.095f * f.TailAmp;

            BuildKoiTail(s);
            p.Fill(g, TailPath, Theme.A(Tint(Theme.KoiFin), (int)(alpha * 232f)));

            p.Fill(g, _koiBody, BodyGradient(0, ai));
            p.Fill(g, _koiBelly, Theme.A(Tint(Theme.KoiBelly), (int)(alpha * 96f)));
            p.Fill(g, _koiPatchA, Theme.A(Tint(Theme.KoiPatch), (int)(alpha * 226f)));
            p.Fill(g, _koiPatchB, Theme.A(Tint(Theme.KoiPatch), (int)(alpha * 196f)));
            p.Fill(g, _koiDorsal, Theme.A(Tint(Theme.KoiFin), (int)(alpha * 216f)));

            BuildKoiPectoral((float)Math.Sin(f.TailPhase + 1.15f) * 0.05f);
            p.Fill(g, FinPath, Theme.A(Tint(Theme.KoiFin), (int)(alpha * 205f)));

            p.StrokeThin(g, _koiBody, Theme.A(Tint(Theme.KoiBodyDark), (int)(alpha * 62f)), px * 1.3f);

            DrawEye(g, p, 0.330f, -0.052f, 0.033f, alpha, Tint(Theme.KoiEye), f);
            DrawMouth(g, p, 0.470f, 0.010f, f.MouthOpen, alpha, Tint(Theme.KoiEye), 0.050f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _koiBody, Tint(Theme.KoiBody), px * 2.2f, 3, (int)(alpha * 88f * h));
            }
        }

        private static void BuildKoiTail(float s)
        {
            TailPath.Reset();
            TailPath.StartFigure();
            TailPath.AddBezier(-0.430f, 0f, -0.560f, -0.020f, -0.700f, -0.130f, -0.800f, -0.268f + s);
            TailPath.AddBezier(-0.800f, -0.268f + s, -0.752f, -0.100f, -0.680f, -0.022f, -0.618f, s * 0.35f);
            TailPath.AddBezier(-0.618f, s * 0.35f, -0.680f, 0.022f, -0.752f, 0.100f, -0.800f, 0.268f + s);
            TailPath.AddBezier(-0.800f, 0.268f + s, -0.700f, 0.130f, -0.560f, 0.020f, -0.430f, 0f);
            TailPath.CloseFigure();
        }

        private static void BuildKoiPectoral(float fs)
        {
            FinPath.Reset();
            FinPath.StartFigure();
            FinPath.AddBezier(0.150f, 0.055f, 0.040f, 0.235f + fs, -0.100f, 0.215f + fs, -0.185f, 0.125f);
            FinPath.AddLine(-0.185f, 0.125f, 0.150f, 0.055f);
            FinPath.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 1 霓虹灯鱼
        // ------------------------------------------------------------------

        private static void DrawNeon(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float s = tailSwing * 0.058f * f.TailAmp;

            BuildNeonTail(s);
            p.Fill(g, TailPath, Theme.A(Tint(Theme.NeonStripe), (int)(alpha * 240f)));

            p.Fill(g, _neonBody, BodyGradient(1, ai));
            p.Fill(g, _neonBelly, Theme.A(Tint(Theme.NeonBelly), (int)(alpha * 120f)));
            p.Fill(g, _neonStripe, Theme.A(Tint(Theme.NeonStripe), (int)(alpha * 205f)));
            p.Fill(g, _neonDorsal, Theme.A(Tint(Theme.NeonBodyDark), (int)(alpha * 210f)));
            p.Fill(g, _neonAnal, Theme.A(Tint(Theme.NeonStripe), (int)(alpha * 200f)));

            // 顶部冷光高光，强化霓虹感
            p.Line(g, -0.240f, -0.052f, 0.260f, -0.048f,
                Theme.A(Color.FromArgb(255, 210, 252, 255), (int)(alpha * 150f)), px * 1.6f);

            p.StrokeThin(g, _neonBody, Theme.A(Tint(Theme.NeonBodyDark), (int)(alpha * 70f)), px * 1.1f);

            DrawEye(g, p, 0.352f, -0.018f, 0.042f, alpha, Tint(Theme.NeonEye), f);
            DrawMouth(g, p, 0.478f, 0.004f, f.MouthOpen, alpha, Tint(Theme.NeonEye), 0.036f);

            float h = Math.Max(highlight ? 1f : 0.55f, f.PetGlow);
            p.Glow(g, _neonBody, Tint(Theme.NeonBody), px * 2.6f, 3, (int)(alpha * 96f * h));
        }

        private static void BuildNeonTail(float s)
        {
            TailPath.Reset();
            TailPath.StartFigure();
            TailPath.AddLine(-0.455f, 0f, -0.742f, -0.148f + s);
            TailPath.AddLine(-0.742f, -0.148f + s, -0.658f, s * 0.3f);
            TailPath.AddLine(-0.658f, s * 0.3f, -0.742f, 0.148f + s);
            TailPath.AddLine(-0.742f, 0.148f + s, -0.455f, 0f);
            TailPath.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 2 机械鱼
        // ------------------------------------------------------------------

        private static void DrawMecha(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float flicker = 0.72f + 0.28f * (float)Math.Sin(f.ScanPhase * 3.1f);

            // 尾鳍（机械折角）
            BuildMechaTail(tailSwing * 0.05f * f.TailAmp);
            p.Fill(g, TailPath, Theme.A(Tint(Theme.MechaArmorDark), (int)(alpha * 235f)));

            // 推进器喷口（尾根）+ 脉冲橙光，画在尾鳍之上、身体之下，露出的半环就是尾焰
            p.Ellipse(g, -0.422f, 0f, 0.090f, 0.128f, Theme.A(Tint(Theme.MechaDark), (int)(alpha * 235f)));
            p.Ellipse(g, -0.424f, 0f, 0.058f, 0.086f, Theme.A(Tint(Theme.MechaThruster), (int)(alpha * 165f * flicker)));
            p.Ellipse(g, -0.426f, 0f, 0.030f, 0.048f,
                Theme.A(Color.FromArgb(255, 255, 228, 228), (int)(alpha * 210f * flicker)));

            p.Fill(g, _mechaBody, BodyGradient(2, ai));
            p.Fill(g, _mechaPanel, Theme.A(Tint(Theme.MechaArmorDark), (int)(alpha * 232f)));
            p.Fill(g, _mechaVent, Theme.A(Tint(Theme.MechaArmorDark), (int)(alpha * 170f)));
            p.Fill(g, _mechaJaw, Theme.A(Tint(Theme.MechaDark), (int)(alpha * 240f)));

            // 装甲中段能量核心（青色方芯）
            p.Rect(g, new RectangleF(-0.202f, -0.046f, 0.096f, 0.092f), Theme.A(Tint(Theme.MechaEye), (int)(alpha * 42f)));
            p.Rect(g, new RectangleF(-0.190f, -0.032f, 0.048f, 0.064f), Theme.A(Tint(Theme.MechaEye), (int)(alpha * 226f)));
            p.Rect(g, new RectangleF(-0.181f, -0.019f, 0.024f, 0.032f),
                Theme.A(Color.FromArgb(255, 255, 238, 238), (int)(alpha * 215f * flicker)));

            // 装甲接缝
            p.Line(g, -0.062f, -0.146f, -0.062f, 0.146f, Theme.A(Tint(Theme.MechaSeam), (int)(alpha * 180f)), px * 1.4f);
            p.Line(g, 0.040f, -0.140f, 0.040f, 0.140f, Theme.A(Tint(Theme.MechaSeam), (int)(alpha * 140f)), px * 1.4f);
            p.Line(g, 0.130f, -0.100f, 0.130f, 0.100f, Theme.A(Tint(Theme.MechaSeam), (int)(alpha * 120f)), px * 1.2f);

            // 背部散热鳍（金色装甲 + 亮缝描边，避免在深色背景上消失）
            BuildMechaDorsal(tailSwing * 0.03f);
            p.Fill(g, DorsalPath, Theme.A(Tint(Theme.MechaArmorDark), (int)(alpha * 245f)));
            p.StrokeThin(g, DorsalPath, Theme.A(Tint(Theme.MechaSeam), (int)(alpha * 120f)), px * 1.1f);

            p.StrokeThin(g, _mechaBody, Theme.A(Tint(Theme.MechaSeam), (int)(alpha * 130f)), px * 1.3f);

            // 方形传感器眼（青色，带光环）
            DrawMechaEye(g, p, 0.300f, -0.042f, 0.038f, alpha, f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _mechaBody, Tint(Theme.MechaArmor), px * 2.4f, 3, (int)(alpha * 82f * h));
            }
        }

        private static void BuildMechaTail(float s)
        {
            TailPath.Reset();
            TailPath.StartFigure();
            TailPath.AddPolygon(new PointF[]
            {
                new PointF(-0.424f, -0.062f),
                new PointF(-0.660f, -0.196f + s),
                new PointF(-0.596f, -0.020f + s * 0.5f),
                new PointF(-0.660f, 0.196f + s),
                new PointF(-0.424f, 0.062f)
            });
        }

        private static void BuildMechaDorsal(float s)
        {
            DorsalPath.Reset();
            DorsalPath.AddPolygon(new PointF[]
            {
                new PointF(-0.250f, -0.138f),
                new PointF(-0.096f, -0.276f + s),
                new PointF(0.040f, -0.146f)
            });
        }

        private static void DrawMechaEye(Graphics g, Painter p, float x, float y, float r, float alpha, Fish f)
        {
            float open = f.BlinkPhase < 1f ? (float)Math.Sin(f.BlinkPhase * Math.PI) : 0f;
            float ry = r * Math.Max(0.16f, 1f - open);

            p.Ellipse(g, x, y, r * 2.05f, r * 1.95f, Theme.A(Tint(Theme.MechaEye), (int)(alpha * 38f)));
            p.Rect(g, new RectangleF(x - r * 0.55f, y - ry * 0.55f, r * 1.10f, ry * 1.10f),
                Theme.A(Tint(Theme.MechaDark), (int)(alpha * 250f)));

            float ex = x + f.EyeX * r * 0.24f;
            float ey = y + f.EyeY * r * 0.20f;
            p.Rect(g, new RectangleF(ex - r * 0.26f, ey - ry * 0.24f, r * 0.52f, ry * 0.48f),
                Theme.A(Tint(Theme.MechaEye), (int)(alpha * 238f)));
            p.Dot(g, ex - r * 0.10f, ey - ry * 0.08f, r * 0.07f,
                Theme.A(Color.White, (int)(alpha * 190f * (ry / Math.Max(0.001f, r)))));
        }

        // ------------------------------------------------------------------
        // 3 神仙鱼
        // ------------------------------------------------------------------

        private static void DrawAngel(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float s = tailSwing * 0.070f * f.TailAmp;

            BuildAngelTail(s);
            p.Fill(g, TailPath, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 235f)));
            // 尾鳍包边：浅底上浅色尾巴也要有闭合轮廓
            p.StrokeThin(g, TailPath, Theme.A(Tint(Rim(Theme.AngelBody)), (int)(alpha * 76f)), px * 1.1f);

            // 大鳍先画：填充 + 描边 + 鳍条，再把身体盖上去，
            // 这样鳍根的接缝线不会横穿身体；鳍用较深的灰蓝，和银色身体拉开层次
            p.Fill(g, _angelDorsal, Theme.A(Tint(Theme.AngelBodyDark), (int)(alpha * 205f)));
            p.Fill(g, _angelVentral, Theme.A(Tint(Theme.AngelBodyDark), (int)(alpha * 205f)));
            p.StrokeThin(g, _angelDorsal, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 135f)), px * 1.1f);
            p.StrokeThin(g, _angelVentral, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 135f)), px * 1.1f);

            // 鳍面射线：让大鳍有「鳍条」质感（clip 到鳍内）
            GraphicsState fs = g.Save();
            g.SetClip(_angelDorsal);
            p.Line(g, 0.230f, -0.265f, 0.020f, -0.470f, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 150f)), px * 1.1f);
            p.Line(g, 0.110f, -0.290f, -0.080f, -0.560f, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 130f)), px * 1.1f);
            p.Line(g, -0.010f, -0.320f, -0.190f, -0.590f, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 110f)), px * 1.1f);
            p.Line(g, -0.140f, -0.330f, -0.300f, -0.500f, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 95f)), px * 1.1f);
            g.Restore(fs);
            GraphicsState vs = g.Save();
            g.SetClip(_angelVentral);
            p.Line(g, 0.200f, 0.270f, -0.020f, 0.470f, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 150f)), px * 1.1f);
            p.Line(g, 0.090f, 0.300f, -0.110f, 0.570f, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 130f)), px * 1.1f);
            p.Line(g, -0.030f, 0.330f, -0.220f, 0.610f, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 110f)), px * 1.1f);
            g.Restore(vs);

            p.Fill(g, _angelBody, BodyGradient(3, ai));

            // 四条黑竖带：裁剪到身体轮廓内（第一条穿过眼睛）
            GraphicsState cs = g.Save();
            g.SetClip(_angelBody);
            p.Fill(g, _angelStripeA, Theme.A(Tint(Theme.AngelStripe), (int)(alpha * 188f)));
            p.Fill(g, _angelStripeB, Theme.A(Tint(Theme.AngelStripe), (int)(alpha * 205f)));
            p.Fill(g, _angelStripeC, Theme.A(Tint(Theme.AngelStripe), (int)(alpha * 170f)));
            p.Fill(g, _angelStripeD, Theme.A(Tint(Theme.AngelStripe), (int)(alpha * 176f)));
            g.Restore(cs);

            BuildAngelPectoral((float)Math.Sin(f.TailPhase + 1.3f) * 0.02f);
            p.Fill(g, FinPath, Theme.A(Tint(Theme.AngelFin), (int)(alpha * 225f)));

            p.StrokeThin(g, _angelBody, Theme.A(Tint(Rim(Theme.AngelBody)), (int)(alpha * 98f)), px * 1.25f);

            DrawEye(g, p, 0.300f, -0.060f, 0.033f, alpha, Tint(Theme.AngelEye), f);
            DrawMouth(g, p, 0.418f, 0.020f, f.MouthOpen, alpha, Tint(Theme.AngelEye), 0.038f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _angelBody, Tint(Theme.AngelBody), px * 2.4f, 3, (int)(alpha * 84f * h));
            }
        }

        private static void BuildAngelTail(float s)
        {
            TailPath.Reset();
            TailPath.StartFigure();
            TailPath.AddBezier(-0.440f, -0.050f, -0.520f, -0.100f, -0.585f, -0.155f, -0.660f, -0.215f + s);
            TailPath.AddBezier(-0.660f, -0.215f + s, -0.612f, -0.090f, -0.600f, -0.030f, -0.586f, s * 0.4f);
            TailPath.AddBezier(-0.586f, s * 0.4f, -0.600f, 0.030f, -0.612f, 0.090f, -0.660f, 0.215f + s);
            TailPath.AddBezier(-0.660f, 0.215f + s, -0.585f, 0.155f, -0.520f, 0.100f, -0.440f, 0.050f);
            TailPath.CloseFigure();
        }

        private static void BuildAngelPectoral(float fs)
        {
            FinPath.Reset();
            FinPath.StartFigure();
            FinPath.AddBezier(0.300f, 0.070f, 0.190f, 0.150f + fs, 0.100f, 0.230f + fs, 0.070f, 0.280f + fs);
            FinPath.AddBezier(0.070f, 0.280f + fs, 0.160f, 0.220f + fs, 0.240f, 0.150f + fs, 0.285f, 0.082f);
            FinPath.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 4 金鱼
        // ------------------------------------------------------------------

        private static void DrawGoldfish(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float s = tailSwing * 0.105f * f.TailAmp;

            BuildGoldTail(s);
            p.Fill(g, TailPath, Theme.A(Tint(Theme.GoldFin), (int)(alpha * 228f)));

            p.Fill(g, _goDorsal, Theme.A(Tint(Theme.GoldFin), (int)(alpha * 216f)));

            p.Fill(g, _goBody, BodyGradient(4, ai));
            FillClipped(g, p, _goBody, _goBelly, Theme.A(Tint(Theme.GoldBelly), (int)(alpha * 132f)));
            FillClipped(g, p, _goBody, _goPatch, Theme.A(Tint(Theme.GoldPatch), (int)(alpha * 205f)));

            BuildGoldPectoral((float)Math.Sin(f.TailPhase + 1.2f) * 0.035f);
            p.Fill(g, FinPath, Theme.A(Tint(Theme.GoldFin), (int)(alpha * 205f)));

            p.StrokeThin(g, _goBody, Theme.A(Tint(Theme.GoldBodyDark), (int)(alpha * 66f)), px * 1.2f);

            DrawEye(g, p, 0.355f, -0.045f, 0.040f, alpha, Tint(Theme.GoldEye), f);
            DrawMouth(g, p, 0.475f, 0.020f, f.MouthOpen, alpha, Tint(Theme.GoldEye), 0.048f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _goBody, Tint(Theme.GoldBody), px * 2.4f, 3, (int)(alpha * 86f * h));
            }
        }

        private static void BuildGoldTail(float s)
        {
            TailPath.Reset();
            TailPath.StartFigure();
            TailPath.AddBezier(-0.430f, -0.040f, -0.560f, -0.110f, -0.740f, -0.270f, -0.900f, -0.420f + s);
            TailPath.AddBezier(-0.900f, -0.420f + s, -0.790f, -0.200f, -0.700f, -0.070f, -0.640f, s * 0.45f);
            TailPath.AddBezier(-0.640f, s * 0.45f, -0.700f, 0.070f, -0.790f, 0.200f, -0.900f, 0.420f + s);
            TailPath.AddBezier(-0.900f, 0.420f + s, -0.740f, 0.270f, -0.560f, 0.110f, -0.430f, 0.040f);
            TailPath.CloseFigure();
        }

        private static void BuildGoldPectoral(float fs)
        {
            FinPath.Reset();
            FinPath.StartFigure();
            FinPath.AddBezier(0.190f, 0.080f, 0.080f, 0.180f + fs, -0.020f, 0.250f + fs, -0.070f, 0.280f + fs);
            FinPath.AddBezier(-0.070f, 0.280f + fs, 0.020f, 0.230f + fs, 0.130f, 0.160f + fs, 0.190f, 0.090f);
            FinPath.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 5 斗鱼
        // ------------------------------------------------------------------

        private static void DrawBetta(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float s = tailSwing * 0.085f * f.TailAmp;
            Color fin = Theme.A(Tint(Theme.BettaFin), (int)(alpha * 232f));
            Color ray = Theme.A(Tint(Theme.BettaStripe), (int)(alpha * 96f));

            // 尾鳍：夸张的扇面 + 波折后缘
            BuildBettaTail(s);
            p.Fill(g, _bettaTail, fin);
            p.Line(g, -0.430f, -0.020f, -0.930f, -0.375f + s, ray, px * 1.2f);
            p.Line(g, -0.430f, 0.000f, -0.940f, -0.060f + s * 0.3f, ray, px * 1.2f);
            p.Line(g, -0.430f, 0.020f, -0.930f, 0.375f + s, ray, px * 1.2f);
            p.Line(g, -0.430f, -0.010f, -0.900f, 0.120f + s, ray, px * 1.1f);

            // 背鳍：高扬的帆
            BuildBettaDorsal(s);
            p.Fill(g, _bettaDorsal, fin);
            p.Line(g, -0.380f, -0.150f, -0.240f, -0.450f + s, ray, px * 1.2f);
            p.Line(g, -0.280f, -0.155f, -0.120f, -0.350f + s, ray, px * 1.2f);

            // 臀鳍：下方大扇
            BuildBettaAnal(s);
            p.Fill(g, _bettaAnal, fin);
            p.Line(g, -0.380f, 0.150f, -0.260f, 0.468f + s, ray, px * 1.2f);
            p.Line(g, -0.300f, 0.160f, -0.140f, 0.400f + s, ray, px * 1.2f);

            p.Fill(g, _bettaBody, BodyGradient(5, ai));

            // 身体上的青色条纹
            p.Line(g, -0.060f, -0.160f, -0.105f, 0.170f, Theme.A(Tint(Theme.BettaStripe), (int)(alpha * 110f)), px * 2.4f);
            p.Line(g, -0.200f, -0.125f, -0.240f, 0.130f, Theme.A(Tint(Theme.BettaStripe), (int)(alpha * 90f)), px * 2.2f);

            BuildBettaPectoral((float)Math.Sin(f.TailPhase + 1.4f) * 0.03f);
            p.Fill(g, FinPath, Theme.A(Tint(Theme.BettaFin), (int)(alpha * 212f)));

            p.StrokeThin(g, _bettaBody, Theme.A(Tint(Theme.BettaBodyDark), (int)(alpha * 72f)), px * 1.2f);

            DrawEye(g, p, 0.370f, -0.035f, 0.036f, alpha, Tint(Theme.BettaEye), f);
            DrawMouth(g, p, 0.468f, 0.020f, f.MouthOpen, alpha, Tint(Theme.BettaEye), 0.040f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _bettaBody, Tint(Theme.BettaFin), px * 2.6f, 3, (int)(alpha * 90f * h));
            }
        }

        private static void BuildBettaTail(float s)
        {
            _bettaTail.Reset();
            _bettaTail.StartFigure();
            _bettaTail.AddBezier(-0.400f, -0.040f, -0.600f, -0.120f, -0.790f, -0.310f, -0.940f, -0.430f + s);
            _bettaTail.AddBezier(-0.940f, -0.430f + s, -0.810f, -0.290f, -0.870f, -0.120f, -0.960f, -0.020f + s * 0.3f);
            _bettaTail.AddBezier(-0.960f, -0.020f + s * 0.3f, -0.870f, 0.120f, -0.810f, 0.290f, -0.940f, 0.430f + s);
            _bettaTail.AddBezier(-0.940f, 0.430f + s, -0.790f, 0.310f, -0.600f, 0.120f, -0.400f, 0.040f);
            _bettaTail.CloseFigure();
        }

        private static void BuildBettaDorsal(float s)
        {
            _bettaDorsal.Reset();
            _bettaDorsal.StartFigure();
            _bettaDorsal.AddBezier(0.060f, -0.170f, 0.010f, -0.300f, -0.120f, -0.380f, -0.240f, -0.455f + s);
            _bettaDorsal.AddBezier(-0.240f, -0.455f + s, -0.330f, -0.400f, -0.380f, -0.260f, -0.400f, -0.140f);
            _bettaDorsal.AddLine(-0.400f, -0.140f, 0.060f, -0.170f);
            _bettaDorsal.CloseFigure();
        }

        private static void BuildBettaAnal(float s)
        {
            _bettaAnal.Reset();
            _bettaAnal.StartFigure();
            _bettaAnal.AddBezier(-0.080f, 0.170f, -0.040f, 0.300f, -0.140f, 0.420f, -0.260f, 0.480f + s);
            _bettaAnal.AddBezier(-0.260f, 0.480f + s, -0.320f, 0.380f, -0.380f, 0.240f, -0.400f, 0.140f);
            _bettaAnal.AddLine(-0.400f, 0.140f, -0.080f, 0.170f);
            _bettaAnal.CloseFigure();
        }

        private static void BuildBettaPectoral(float fs)
        {
            // 小而圆、贴着腹侧，避免在小尺寸下像一根刺
            FinPath.Reset();
            FinPath.StartFigure();
            FinPath.AddBezier(0.280f, 0.030f, 0.232f, 0.128f, 0.164f, 0.196f, 0.096f, 0.212f + fs);
            FinPath.AddBezier(0.096f, 0.212f + fs, 0.152f, 0.158f, 0.228f, 0.090f, 0.296f, 0.068f);
            FinPath.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 6 河豚
        // ------------------------------------------------------------------

        private static void DrawPuffer(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float s = tailSwing * 0.060f * f.TailAmp;

            BuildPufferTail(s);
            p.Fill(g, TailPath, Theme.A(Tint(Theme.PufferFin), (int)(alpha * 225f)));
            // 尾鳍包边：米色壁纸下浅色尾巴不至于糊进背景
            p.StrokeThin(g, TailPath, Theme.A(Tint(Rim(Theme.PufferBody)), (int)(alpha * 78f)), px * 1.1f);

            // 受惊鼓胀：身体/肚子整体放大，刺外凸
            float inflate = Mathf.Clamp01(f.Inflate);
            float k = 1f + 0.30f * inflate;

            GraphicsState bs = g.Save();
            if (k > 1.002f)
            {
                g.TranslateTransform(0.020f, 0f);
                g.ScaleTransform(k, k);
                g.TranslateTransform(-0.020f, 0f);
            }

            // 小胸鳍：先建路径，在身体之后填充（见下），是一小片明显的扇形
            BuildPufferPectoral((float)Math.Sin(f.TailPhase + 1.1f) * 0.03f);

            // 刺先于身体绘制：刺根被身体盖住，只露出尖角，剪影才够「刺」
            DrawPufferSpikes(g, p, alpha, inflate);
            p.Fill(g, _pufferBody, BodyGradient(6, ai));
            p.Fill(g, _pufferBelly, Theme.A(Tint(Theme.PufferBelly), (int)(alpha * 150f)));
            p.Fill(g, _pufferSpots, Theme.A(Tint(Theme.PufferSpot), (int)(alpha * 150f)));
            p.Fill(g, FinPath, Theme.A(Tint(Theme.PufferFin), (int)(alpha * 232f)));
            p.StrokeThin(g, FinPath, Theme.A(Tint(Rim(Theme.PufferBody)), (int)(alpha * 78f)), px * 1.1f);
            p.StrokeThin(g, _pufferBody, Theme.A(Tint(Rim(Theme.PufferBody)), (int)(alpha * 92f)), px * 1.25f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _pufferBody, Tint(Theme.PufferBody), px * 2.2f, 3, (int)(alpha * 80f * h));
            }
            g.Restore(bs);

            // 眼睛和喙随鼓胀一起外移，保持贴在体表
            float ex = 0.020f + 0.240f * k;
            float mx = 0.020f + 0.336f * k;
            DrawEye(g, p, ex, -0.075f, 0.052f, alpha, Tint(Theme.PufferEye), f);
            DrawMouth(g, p, mx, 0.012f, f.MouthOpen, alpha, Tint(Theme.PufferEye), 0.045f);

            // 闭合时也画一个鹦鹉喙，河豚的脸才认得出
            if (f.MouthOpen < 0.25f)
            {
                _spikePts[0] = new PointF(mx - 0.062f, 0.006f);
                _spikePts[1] = new PointF(mx + 0.004f, 0.036f);
                _spikePts[2] = new PointF(mx - 0.062f, 0.066f);
                p.Polygon(g, _spikePts, Theme.A(Tint(Theme.PufferSpot), (int)(alpha * 235f)));
            }
        }

        private static void DrawPufferSpikes(Graphics g, Painter p, float alpha, float inflate)
        {
            Color c = Theme.A(Tint(Theme.PufferBodyDark), (int)(alpha * 235f));
            float start = 0.62f;
            float span = Mathf.TWO_PI - 1.24f;
            float ext = 1.26f + 0.10f * inflate;
            float rx = 0.340f;
            float ry = 0.295f;
            float cx = 0.020f;

            for (int i = 0; i < 9; i++)
            {
                float th = start + span * (i / 8f);
                float a1 = th - 0.13f;
                float a2 = th + 0.13f;
                float bx1 = cx + rx * 0.97f * (float)Math.Cos(a1);
                float by1 = ry * 0.97f * (float)Math.Sin(a1);
                float bx2 = cx + rx * 0.97f * (float)Math.Cos(a2);
                float by2 = ry * 0.97f * (float)Math.Sin(a2);
                float tx = cx + rx * ext * (float)Math.Cos(th);
                float ty = ry * ext * (float)Math.Sin(th);

                _spikePts[0] = new PointF(bx1, by1);
                _spikePts[1] = new PointF(tx, ty);
                _spikePts[2] = new PointF(bx2, by2);
                p.Polygon(g, _spikePts, c);
            }
        }

        private static void BuildPufferTail(float s)
        {
            TailPath.Reset();
            TailPath.StartFigure();
            TailPath.AddBezier(-0.300f, -0.070f, -0.380f, -0.120f, -0.460f, -0.190f, -0.520f, -0.240f + s);
            TailPath.AddLine(-0.520f, -0.240f + s, -0.560f, s * 0.4f);
            TailPath.AddLine(-0.560f, s * 0.4f, -0.520f, 0.240f + s);
            TailPath.AddLine(-0.520f, 0.240f + s, -0.460f, 0.190f);
            TailPath.AddLine(-0.460f, 0.190f, -0.300f, 0.070f);
            TailPath.CloseFigure();
        }

        private static void BuildPufferPectoral(float fs)
        {
            FinPath.Reset();
            FinPath.StartFigure();
            FinPath.AddBezier(-0.140f, 0.060f, -0.290f, 0.100f, -0.430f, 0.190f, -0.520f, 0.290f + fs);
            FinPath.AddBezier(-0.520f, 0.290f + fs, -0.420f, 0.300f, -0.300f, 0.240f, -0.210f, 0.140f);
            FinPath.AddLine(-0.210f, 0.140f, -0.140f, 0.060f);
            FinPath.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 7 小鲨鱼
        // ------------------------------------------------------------------

        private static void DrawShark(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float s = tailSwing * 0.070f * f.TailAmp;

            BuildSharkTail(s);
            p.Fill(g, TailPath, Theme.A(Tint(Theme.SharkFin), (int)(alpha * 232f)));

            p.Fill(g, _sharkDorsal, Theme.A(Tint(Theme.SharkFin), (int)(alpha * 226f)));

            p.Fill(g, _sharkBody, BodyGradient(7, ai));
            FillClipped(g, p, _sharkBody, _sharkBelly, Theme.A(Tint(Theme.SharkBelly), (int)(alpha * 170f)));

            // 腹线（细而深的一条，强调流线）
            p.StrokeThin(g, _sharkSeam, Theme.A(Tint(Theme.SharkSeam), (int)(alpha * 105f)), px * 1.3f);

            BuildSharkPectoral((float)Math.Sin(f.TailPhase + 1.2f) * 0.03f);
            p.Fill(g, FinPath, Theme.A(Tint(Theme.SharkFin), (int)(alpha * 220f)));

            // 鳃裂
            p.Line(g, 0.300f, -0.048f, 0.318f, 0.012f, Theme.A(Tint(Theme.SharkSeam), (int)(alpha * 90f)), px * 1.2f);
            p.Line(g, 0.335f, -0.042f, 0.352f, 0.018f, Theme.A(Tint(Theme.SharkSeam), (int)(alpha * 80f)), px * 1.2f);
            p.Line(g, 0.368f, -0.036f, 0.384f, 0.020f, Theme.A(Tint(Theme.SharkSeam), (int)(alpha * 70f)), px * 1.2f);

            p.StrokeThin(g, _sharkBody, Theme.A(Tint(Theme.SharkBodyDark), (int)(alpha * 78f)), px * 1.2f);

            // 常驻的嘴线 + 张嘴
            p.StrokeThin(g, _sharkMouth, Theme.A(Tint(Theme.SharkSeam), (int)(alpha * 235f)), px * 2.2f);
            DrawEye(g, p, 0.415f, -0.048f, 0.026f, alpha, Tint(Theme.SharkEye), f);
            DrawMouth(g, p, 0.458f, 0.058f, f.MouthOpen, alpha, Tint(Theme.SharkEye), 0.052f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _sharkBody, Tint(Theme.SharkBody), px * 2.4f, 3, (int)(alpha * 80f * h));
            }
        }

        private static void BuildSharkTail(float s)
        {
            TailPath.Reset();
            TailPath.StartFigure();
            TailPath.AddBezier(-0.440f, -0.030f, -0.540f, -0.100f, -0.640f, -0.200f, -0.740f, -0.300f + s);
            TailPath.AddLine(-0.740f, -0.300f + s, -0.600f, -0.120f + s);
            TailPath.AddLine(-0.600f, -0.120f + s, -0.700f, 0.150f + s);
            TailPath.AddLine(-0.700f, 0.150f + s, -0.560f, 0.060f);
            TailPath.AddLine(-0.560f, 0.060f, -0.440f, 0.030f);
            TailPath.CloseFigure();
        }

        private static void BuildSharkPectoral(float fs)
        {
            FinPath.Reset();
            FinPath.StartFigure();
            FinPath.AddBezier(0.180f, 0.060f, 0.060f, 0.150f + fs, -0.040f, 0.250f + fs, -0.110f, 0.300f + fs);
            FinPath.AddBezier(-0.110f, 0.300f + fs, -0.060f, 0.200f + fs, 0.010f, 0.130f + fs, 0.060f, 0.090f);
            FinPath.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 8 孔雀鱼
        // ------------------------------------------------------------------

        private static void DrawGuppy(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            float s = tailSwing * 0.115f * f.TailAmp;

            BuildGuppyTail(s);
            p.Fill(g, TailPath, Theme.A(Tint(Theme.GuppyFin), (int)(alpha * 238f)));
            BuildGuppyTailInner(s);
            p.Fill(g, _guppyTailIn, Theme.A(Tint(Theme.GuppyStripe), (int)(alpha * 158f)));

            p.Fill(g, _guppyDorsal, Theme.A(Tint(Theme.GuppyFin), (int)(alpha * 224f)));

            p.Fill(g, _guppyBody, BodyGradient(8, ai));
            FillClipped(g, p, _guppyBody, _guppyBelly, Theme.A(Tint(Theme.GuppyBelly), (int)(alpha * 145f)));
            p.Fill(g, _guppySpots, Theme.A(Tint(Theme.GuppyStripe), (int)(alpha * 190f)));

            BuildGuppyPectoral((float)Math.Sin(f.TailPhase + 1.5f) * 0.04f);
            p.Fill(g, FinPath, Theme.A(Tint(Theme.GuppyFin), (int)(alpha * 218f)));

            p.StrokeThin(g, _guppyBody, Theme.A(Tint(Theme.GuppyBodyDark), (int)(alpha * 68f)), px * 1.2f);

            DrawEye(g, p, 0.380f, -0.035f, 0.044f, alpha, Tint(Theme.GuppyEye), f);
            DrawMouth(g, p, 0.470f, 0.005f, f.MouthOpen, alpha, Tint(Theme.GuppyEye), 0.034f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _guppyBody, Tint(Theme.GuppyFin), px * 2.4f, 3, (int)(alpha * 90f * h));
            }
        }

        private static void BuildGuppyTail(float s)
        {
            TailPath.Reset();
            TailPath.StartFigure();
            TailPath.AddBezier(-0.330f, -0.038f, -0.520f, -0.120f, -0.700f, -0.250f, -0.860f, -0.350f + s);
            TailPath.AddBezier(-0.860f, -0.350f + s, -0.952f, -0.252f + s * 0.8f,
                -0.952f, 0.252f + s * 0.8f, -0.860f, 0.350f + s);
            TailPath.AddBezier(-0.860f, 0.350f + s, -0.700f, 0.250f, -0.520f, 0.120f, -0.330f, 0.038f);
            TailPath.CloseFigure();
        }

        private static void BuildGuppyTailInner(float s)
        {
            _guppyTailIn.Reset();            _guppyTailIn.StartFigure();
            _guppyTailIn.AddBezier(-0.330f, -0.022f, -0.470f, -0.070f, -0.600f, -0.160f, -0.720f, -0.238f + s * 0.6f);
            _guppyTailIn.AddBezier(-0.720f, -0.238f + s * 0.6f, -0.806f, -0.120f + s * 0.4f,
                -0.806f, 0.120f + s * 0.4f, -0.720f, 0.238f + s * 0.6f);
            _guppyTailIn.AddBezier(-0.720f, 0.238f + s * 0.6f, -0.600f, 0.160f, -0.470f, 0.070f, -0.330f, 0.022f);
            _guppyTailIn.CloseFigure();
        }

        private static void BuildGuppyPectoral(float fs)
        {
            FinPath.Reset();
            FinPath.StartFigure();
            FinPath.AddBezier(0.200f, 0.060f, 0.120f, 0.130f + fs, 0.040f, 0.190f + fs, 0.010f, 0.230f + fs);
            FinPath.AddBezier(0.010f, 0.230f + fs, 0.100f, 0.180f + fs, 0.190f, 0.130f + fs, 0.230f, 0.080f);
            FinPath.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 9 电鳗：细长带状身体 + 电黄纵向弧纹
        // ------------------------------------------------------------------

        private static void DrawEel(Graphics g, Painter p, Fish f, float alpha, int ai, float px,
            float tailSwing, bool highlight)
        {
            BuildEel(f);

            p.Fill(g, _eelBody, BodyGradient(9, ai));

            // 两条纵向电黄弧纹（身体上下各一条条带）+ 柔和电光
            p.Fill(g, _eelArc, Theme.A(Tint(Theme.EelArc), (int)(alpha * 232f)));
            p.Fill(g, _eelArc2, Theme.A(Tint(Theme.EelArc), (int)(alpha * 232f)));
            p.Glow(g, _eelArc, Tint(Theme.EelArc), px * 1.5f, 2, (int)(alpha * 50f));
            p.Glow(g, _eelArc2, Tint(Theme.EelArc), px * 1.5f, 2, (int)(alpha * 50f));

            // 包边：浅底上靠这圈 ~1px、40% 不透明的深色轮廓兜住细带剪影
            p.Stroke(g, _eelBody, Theme.A(Tint(Rim(Theme.EelBody)), (int)(alpha * 104f)), px * 1.2f);

            // 电鳗眼球小而圆，不用大白眼球，保持细长脸
            float eopen = f.BlinkPhase < 1f ? (float)Math.Sin(f.BlinkPhase * Math.PI) : 0f;
            float ery = 0.026f * Math.Max(0.16f, 1f - eopen);
            float eex = 0.430f + f.EyeX * 0.005f;
            float eey = -0.018f + f.EyeY * 0.005f;
            p.Ellipse(g, eex, eey, 0.024f, ery, Theme.A(Tint(Theme.EelEye), (int)(alpha * 250f)));
            p.Dot(g, eex - 0.005f, eey - ery * 0.36f, 0.005f, Theme.A(Color.White, (int)(alpha * 220f)));

            DrawMouth(g, p, 0.508f, 0.004f, f.MouthOpen, alpha, Tint(Theme.EelEye), 0.032f);

            float h = Math.Max(highlight ? 1f : 0f, f.PetGlow);
            if (h > 0.01f)
            {
                p.Glow(g, _eelBody, Tint(Theme.EelArc), px * 2.0f, 2, (int)(alpha * 76f * h));
            }
        }

        /// <summary>电鳗身体是动态路径：沿脊椎采样点，生成带正弦摆动的封闭带状轮廓。</summary>
        private static void BuildEel(Fish f)
        {
            float phase = f.TailPhase;
            float ampScale = 0.45f + 0.55f * f.TailAmp;

            for (int i = 0; i < EelN; i++)
            {
                float u = i / (float)(EelN - 1);
                float x = 0.500f - 1.060f * u;
                float amp = (0.018f + 0.080f * u * u) * ampScale;
                float y = (float)Math.Sin(phase - u * 4.2f) * amp;
                float t = 0.070f * (float)Math.Pow(1f - u, 1.7f) + 0.009f;
                _eelX[i] = x;
                _eelY[i] = y;
                _eelT[i] = t;
            }

            // 顶边：头部尖点到尾部
            _eelTop[0] = new PointF(0.530f, 0f);
            for (int i = 1; i < EelN; i++)
            {
                _eelTop[i] = new PointF(_eelX[i], _eelY[i] - _eelT[i]);
            }

            // 底边：反向（尾→头），便于一次 AddCurve 连回头部
            _eelBot[0] = new PointF(_eelX[EelN - 1], _eelY[EelN - 1] + _eelT[EelN - 1]);
            for (int i = 1; i < EelN; i++)
            {
                int k = EelN - 1 - i;
                if (k == 0) _eelBot[i] = new PointF(0.530f, 0f);
                else _eelBot[i] = new PointF(_eelX[k], _eelY[k] + _eelT[k]);
            }

            _eelBody.Reset();
            _eelBody.StartFigure();
            _eelBody.AddCurve(_eelTop);
            _eelBody.AddLine(_eelTop[EelN - 1].X, _eelTop[EelN - 1].Y, _eelBot[0].X, _eelBot[0].Y);
            _eelBody.AddCurve(_eelBot);
            _eelBody.CloseFigure();

            // 电纹：沿脊椎上下各一条随体厚收窄的电黄条带（用填充而非描边，
            // 极细的尾尖不会出现悬空的黄线）
            BuildEelBand(_eelArc, -1f);
            BuildEelBand(_eelArc2, 1f);
        }

        /// <summary>生成一条贴着身体上缘或下缘、随体厚收窄的电纹条带。</summary>
        private static void BuildEelBand(GraphicsPath path, float sign)
        {
            int n = 0;
            for (int i = 1; i < EelN; i++)
            {
                _eelBand[n++] = new PointF(_eelX[i], _eelY[i] + sign * _eelT[i] * 0.78f);
            }
            for (int i = EelN - 1; i >= 1; i--)
            {
                _eelBand[n++] = new PointF(_eelX[i], _eelY[i] + sign * _eelT[i] * 0.34f);
            }
            path.Reset();
            path.StartFigure();
            path.AddCurve(_eelBand);
            path.CloseFigure();
        }

        // ------------------------------------------------------------------
        // 通用部件
        // ------------------------------------------------------------------

        private static void FillClipped(Graphics g, Painter p, GraphicsPath clip, GraphicsPath fill, Color c)
        {
            GraphicsState s = g.Save();
            g.SetClip(clip);
            p.Fill(g, fill, c);
            g.Restore(s);
        }

        private static void DrawEye(Graphics g, Painter p, float x, float y, float r, float alpha,
            Color dark, Fish f)
        {
            float open = f.BlinkPhase < 1f ? (float)Math.Sin(f.BlinkPhase * Math.PI) : 0f;
            float ry = r * Math.Max(0.14f, 1f - open);

            p.Ellipse(g, x, y, r * 1.02f, ry * 1.02f, Theme.A(Color.FromArgb(255, 252, 254, 255), (int)(alpha * 205f)));
            float px = x + f.EyeX * r * 0.30f;
            float py = y + f.EyeY * r * 0.30f;
            p.Ellipse(g, px, py, r * 0.60f, ry * 0.66f, Theme.A(dark, (int)(alpha * 252f)));
            p.Dot(g, px - r * 0.20f, py - r * 0.24f, r * 0.17f,
                Theme.A(Color.White, (int)(alpha * 225f * (ry / Math.Max(0.001f, r)))));
        }

        private static void DrawMouth(Graphics g, Painter p, float x, float y, float open, float alpha,
            Color dark, float size)
        {
            if (open < 0.04f) return;
            p.Ellipse(g, x, y, size * 0.85f, size * 0.9f * open, Theme.A(dark, (int)(alpha * 190f)));
        }

        // ------------------------------------------------------------------
        // 色偏对照小样（只给自检 / --render-test 用，不参与每帧绘制）
        // ------------------------------------------------------------------

        // 小样里每个鱼种的目标体长（px，即本地长度 1.0 对应的像素），
        // 让 150x54 的单元格装得下最高的神仙鱼和最长尾的斗鱼/电鳗。
        private static readonly float[] PreviewLength = new float[]
        {
            78f, 78f, 80f, 40f, 58f, 52f, 48f, 78f, 58f, 104f
        };

        private static readonly float[] PreviewShifts = new float[] { -1f, 0f, 1f };

        /// <summary>
        /// 画 10 鱼种 × 三档色偏（-1 / 0 / +1）的对照小样：(x,y) 是整块左上角，
        /// 行 = Species.All 顺序、行高 54；列 = 冷/原/暖、列宽 150。
        /// 只在小样里 new 一个 Fish 反复复用，不进入主绘制路径。
        /// </summary>
        public static void DrawTintPreview(Graphics g, Painter p, int x, int y)
        {
            EnsureBuilt();

            Fish f = new Fish();
            // 主绘制只读 RenderAngle（即 Angle）；不再依赖 Facing 镜像或 Tilt 旋转。
            f.Angle = 0f;
            f.TailPhase = 0f;
            f.TailAmp = 0.9f;
            f.BlinkPhase = 1f;
            f.MouthOpen = 0f;
            f.Depth = 0.75f;

            for (int i = 0; i < Species.All.Length; i++)
            {
                SpeciesDef spec = Species.All[i];
                float len = PreviewLength[spec.ArtIndex];
                float s = len / spec.ScaledLength(f.Depth);   // 外层缩放到统一小样尺寸
                float cy = y + i * 54 + 27f;
                f.Spec = spec;

                for (int j = 0; j < PreviewShifts.Length; j++)
                {
                    // 鱼身在本地坐标里从 -0.96（长尾）到 +0.5（头），右移一点才视觉居中
                    float cx = x + j * 150 + 75f + len * 0.18f;
                    f.Pos = new Vec2(cx / s, cy / s);
                    f.ColorShift = PreviewShifts[j];

                    GraphicsState st = g.Save();
                    g.ScaleTransform(s, s);
                    Draw(g, p, f, 1f, false);
                    g.Restore(st);
                }
            }

            _shiftQ = 0;
        }

        public static void Dispose()
        {
            foreach (KeyValuePair<int, LinearGradientBrush> kv in GradCache)
            {
                kv.Value.Dispose();
            }
            GradCache.Clear();
        }
    }
}
