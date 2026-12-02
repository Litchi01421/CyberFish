using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using CyberFish.Art;
using CyberFish.Core;
using CyberFish.Native;
using CyberFish.Sim;

namespace CyberFish.UI
{
    /// <summary>
    /// 托盘左键唤出的快速面板。全部自绘（分层窗口 + 逐像素 alpha），
    /// 所以圆角、阴影、滑杆都是抗锯齿的，跟系统原生控件完全不同的观感。
    ///
    /// 三个页面（顶部 Tab，等宽）：
    ///  - 鱼群：混养开关 + 鱼种多选（混养关闭时退回单选）、鱼群数量 / 速度 / 不透明度、
    ///          游动范围（逐屏勾选，每屏最多 20 条）、行为开关、开机自启、投喂/暂停/隐身；
    ///  - 鱼只：可滚动的鱼列表（最多 60 行、行高 34），点行展开编辑区
    ///          （名字 / 性格 / 游动 / 深度 / 区域 / 群游 / 颜色偏差 / 重置），顶部可随机生成；
    ///  - 整体：统一设置所有鱼（性格 / 游动 / 深度 / 区域 / 群游 / 颜色偏差），
    ///          点击循环取值，底部「应用到所有鱼 / 全部随机 / 恢复随种」一次写回全部记录。
    ///
    /// 矮屏自适应：逻辑尺寸恒为 440×898，展示时按工作区高度等比缩小（s&lt;1），
    /// 绘制前对画布做 ScaleTransform，鼠标坐标再除以 s 映射回逻辑坐标，避免底部被裁切。
    /// </summary>
    internal class QuickPanel : LayeredWindow
    {
        public const int PanelWidth = 440;
        public const int PanelHeight = 898;

        private const float Pad = 20f;
        private const float ContentW = PanelWidth - Pad * 2f;      // 400
        private const float CardGapX = 10f;
        private const float DividerHeaderY = 60f;
        private const float TabTop = 64f;
        private const float TabH = 30f;
        private const float TabW = 112f;
        private const float ButtonH = 36f;
        private const float ButtonTop = PanelHeight - 70f;         // 828
        private const float ChipGap = 8f;

        private const int ThumbW = 70;
        private const int ThumbH = 29;

        private const int FishRowsVisible = 8;                     // 列表一次可见 8 行
        private const float FishRowH = 34f;
        private const int FishRowLimit = 60;                       // 列表最多 60 行

        private class Item
        {
            public string Id;
            public RectangleF Rect;
            /// <summary>滑块专用：轨道实际可拖动范围（与绘制保持一致）。</summary>
            public RectangleF Track;
        }

        private static readonly string[] ToggleIds = { "showNames", "curious", "bubbles", "waterLight" };
        private static readonly string[] ToggleTitles = { "显示鱼名", "好奇", "气泡", "水光" };
        private static readonly string[] ToggleDescs =
        {
            "光标停在鱼身上时浮出名牌",
            "光标静止时鱼会游过来围观",
            "鱼偶尔吐泡泡",
            "极淡的水面光斑（会略增 CPU）"
        };

        private readonly App _app;
        private readonly List<Item> _items = new List<Item>(80);
        private readonly List<string> _focusOrder = new List<string>(24);
        private readonly Painter _painter = new Painter();
        private readonly Bitmap[] _thumbs;
        private readonly string[] _cardIds = new string[10];
        private readonly Random _rnd = new Random();
        private readonly List<DisplayInfo> _displays = new List<DisplayInfo>(4);
        private readonly List<string> _dispLabels = new List<string>(4);

        // ---- 布局：鱼群页 ----
        private float _cardH = 42f;
        private float _cardGapY = 4f;
        private float _rowH = 30f;
        private float _toggleH = 33f;
        private float _chipH = 24f;
        private bool _compact;
        private float _cardsTop;
        private float _speciesLabelY;
        private float _divider1;
        private float _fishLabelY;
        private float _divider2;
        private float _rangeLabelY;
        private float _chipsTop;
        private float _capNoteY;
        private float _divider3;
        private float _behaviorLabelY;
        private float _toggleTop;
        private float _divider4;
        private RectangleF _countRow;
        private RectangleF _speedRow;
        private RectangleF _opacityRow;
        private RectangleF _systemRow;
        private RectangleF _buttonRow;
        private RectangleF _mixedRow;
        private readonly List<Item> _chips = new List<Item>(8);

        // ---- 布局：鱼只页 ----
        private RectangleF _toolbarRow;
        private RectangleF _randomRect;
        private RectangleF _listRect;
        private RectangleF _listInner;
        private RectangleF _scrollTrack;
        private float _editorTop;
        private RectangleF _editorCard;
        private RectangleF _edHead;
        private RectangleF _edCollapse;
        private RectangleF _edNameRow;
        private RectangleF _edNameField;
        private RectangleF _edNameDice;
        private RectangleF _edPers;
        private RectangleF _edMove;
        private RectangleF _edDepth;
        private RectangleF _edZone;
        private RectangleF _edSchool;
        private RectangleF _edColor;
        private RectangleF _edColorTrack;
        private RectangleF _edReset;
        private RectangleF _statusCard;
        private bool _statusVisible;

        // ---- 布局：整体页 ----
        private RectangleF _allCard;
        private RectangleF _allTipCard;
        private readonly RectangleF[] _allRows = new RectangleF[6];
        private RectangleF _allColorMinus;
        private RectangleF _allColorPlus;

        // ---- 整体页状态：只记「待应用」的选择，点按钮才写全部鱼 ----
        private int _allPers;
        private int _allMove;
        private int _allDepth;
        private int _allZone;
        private bool _allSchool = true;
        private float _allColorShift;
        private readonly bool[] _allMixed = new bool[6];
        private readonly bool[] _allTouched = new bool[6];

        // ---- 页面与交互状态 ----
        private int _tab;                       // 0 = 鱼群, 1 = 鱼只, 2 = 整体
        private string _hover = "";
        private string _focusId = "";
        private string _activeSlider = "";
        private string _pressedId = "";
        private float _holdTime;
        private float _repeatAcc;
        private float _anim;
        private int _speciesFocus;
        private int _dispFocus;

        private bool _countEdit;
        private bool _editSelectAll;
        private string _countText = "";
        private float _countErrTimer;
        private int _caretPhase = -1;

        // ---- 鱼只页状态 ----
        private int _fishScroll;
        private int _fishSelect = -1;
        private bool _fishEdit;
        private bool _fishEditSelectAll;
        private string _fishEditText = "";
        private int _fishCaretPhase = -1;
        private bool _fishRowsDirty = true;
        private readonly string[] _rowName = new string[FishRowsVisible];
        private readonly string[] _rowMeta = new string[FishRowsVisible];
        private readonly Color[] _rowAccent = new Color[FishRowsVisible];

        private string _hintText = "";
        private float _hintTimer;

        // ---- 矮屏自适应 ----
        /// <summary>窗口整体缩放比。1.0 = 原始尺寸；矮屏时小于 1，鼠标坐标需除以该值映射回逻辑坐标。</summary>
        private float _scale = 1f;

        private bool _dirty = true;

        // ---- 焦点：打开面板前的前台窗口，关闭后交还给它 ----
        private IntPtr _prevForeground;

        // ---- 文本缓存（避免每帧 ToString） ----
        private int _shownCount = -1;
        private string _shownCountText = "";
        private int _shownCap = -1;
        private int _shownDisp = -1;
        private bool _shownMixed;
        private int _shownPool = -1;
        private string _capNoteText = "";
        private string _capLine = "";
        private string _mixedLine = "";
        private int _speedTicks = -1;
        private string _speedText = "";
        private int _opacityPct = -1;
        private string _opacityText = "";
        private int _statsPets = -1;
        private int _statsFeeds = -1;
        private string _statsText = "";

        public QuickPanel(App app) : base(false)
        {
            _app = app;
            Text = "CyberFish";
            _thumbs = new Bitmap[Species.All.Length];
            BuildThumbs();
            EnsureDisplays();
            if (_app.Settings != null) _speciesFocus = Species.IndexOf(_app.Settings.Species);
            BuildLayout();
            WriteFishPreviewIfRequested();
        }

        // ------------------------------------------------------------------
        // 缩略图：每个鱼种只画一次，之后 DrawContent 只做 DrawImage
        // ------------------------------------------------------------------

        private void BuildThumbs()
        {
            for (int i = 0; i < Species.All.Length; i++)
            {
                SpeciesDef sp = Species.All[i];
                Bitmap bmp = new Bitmap(ThumbW, ThumbH, PixelFormat.Format32bppPArgb);
                try
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.TextRenderingHint = TextRenderingHint.AntiAlias;
                        g.Clear(Color.Transparent);

                        Fish f = new Fish();
                        f.Spec = sp;
                        f.Depth = 0.9f;
                        f.Pos = new Vec2(0f, 0f);
                        f.Angle = 0f;
                        f.Tilt = 0f;
                        f.Facing = 1f;
                        f.TailPhase = 0.85f + i * 0.55f;
                        f.TailAmp = 1f;
                        f.MouthOpen = 0f;
                        f.BlinkPhase = 1f;
                        f.EyeX = 0.25f;
                        f.EyeY = 0f;

                        float length = sp.ScaledLength(f.Depth);
                        // 水平方向留 64px，垂直方向留 25.5px，取较小缩放；矮胖鱼（河豚）按体高比例收缩
                        float s = Math.Min(64f / Math.Max(1f, length * 1.35f),
                            25.5f / Math.Max(1f, sp.BodyHeightRatio * length * 1.32f));
                        float cx = ThumbW * 0.5f + 0.17f * length * s;
                        float cy = ThumbH * 0.5f + 1f;

                        GraphicsState st = g.Save();
                        g.TranslateTransform(cx, cy);
                        g.ScaleTransform(s, s);
                        FishArt.Draw(g, _painter, f, 1f, false);
                        g.Restore(st);
                    }
                }
                catch (Exception)
                {
                    // 某个鱼种的美术异常不应拖垮整个面板：该卡片退化为纯文字。
                    bmp.Dispose();
                    bmp = null;
                }
                _thumbs[i] = bmp;
            }
        }

        // ------------------------------------------------------------------
        // 显示器列表（App 尚未注入时自行查询一次，离屏自检也能拿到真实屏数）
        // ------------------------------------------------------------------

        private void EnsureDisplays()
        {
            _displays.Clear();
            _dispLabels.Clear();
            DisplaySet ds = _app != null ? _app.Displays : null;
            if (ds == null || ds.Displays == null || ds.Displays.Count == 0)
            {
                try
                {
                    ds = DisplaySet.Query();
                    if (_app != null) _app.Displays = ds;
                }
                catch (Exception)
                {
                    ds = null;
                }
            }
            if (ds != null && ds.Displays != null)
            {
                for (int i = 0; i < ds.Displays.Count; i++) _displays.Add(ds.Displays[i]);
            }
            if (_displays.Count == 0)
            {
                DisplayInfo d = new DisplayInfo();
                d.Device = "PRIMARY";
                d.Primary = true;
                d.Bounds = new Rectangle(0, 0, 1920, 1080);
                d.Work = d.Bounds;
                _displays.Add(d);
            }
            for (int i = 0; i < _displays.Count; i++)
            {
                DisplayInfo d = _displays[i];
                // 标签要短：chip 只有半行宽，且「显示器」这种笔画密的词在 10px 下会糊成一团
                string label = d.Primary
                    ? "主屏"
                    : "副屏 " + (i + 1).ToString(CultureInfo.InvariantCulture);
                label += " · " + d.Bounds.Width.ToString(CultureInfo.InvariantCulture) + "×"
                         + d.Bounds.Height.ToString(CultureInfo.InvariantCulture);
                _dispLabels.Add(label);
            }
        }

        private bool IsDisplaySelected(string device)
        {
            List<string> sel = _app.Settings.Displays;
            if (sel == null || sel.Count == 0) return true;   // 空 = 全部屏幕
            for (int i = 0; i < sel.Count; i++)
            {
                if (sel[i] == device) return true;
            }
            return false;
        }

        private int ActiveDisplayCount()
        {
            int n = 0;
            for (int i = 0; i < _displays.Count; i++)
            {
                if (IsDisplaySelected(_displays[i].Device)) n++;
            }
            return n < 1 ? 1 : n;
        }

        /// <summary>当前屏数对应的鱼群上限（每屏 20 条，不分鱼种）。</summary>
        private int ActiveCap()
        {
            return Settings.EffectiveFishCap(ActiveDisplayCount());
        }

        private int FishTotal()
        {
            if (_app == null || _app.Settings == null) return 0;
            int n = _app.Settings.FishCount;
            if (n < 0) n = 0;
            if (n > FishRowLimit) n = FishRowLimit;
            return n;
        }

        // ------------------------------------------------------------------
        // 布局：所有 y 依次推导，改行高时不用满文件找数字
        // ------------------------------------------------------------------

        private void BuildLayout()
        {
            _items.Clear();
            _focusOrder.Clear();
            _chips.Clear();
            if (_app == null || _app.Settings == null) return;

            // 先按舒展行高排一遍；屏数太多导致内容压到底部按钮时，再退回紧凑行高。
            // 这样单屏/双屏（最常见）永远拿到大字号大卡片，只有极端多屏才压缩。
            BuildLayoutCore(false);
            if (_systemRow.Bottom > ButtonTop - 8f) BuildLayoutCore(true);
        }

        private void BuildLayoutCore(bool compact)
        {
            _items.Clear();
            _focusOrder.Clear();
            _chips.Clear();
            _compact = compact;

            int dispCount = _displays.Count;
            int dispCols = dispCount <= 2 ? 1 : (dispCount <= 8 ? 2 : 3);
            int dispRows = (dispCount + dispCols - 1) / dispCols;
            if (dispRows < 1) dispRows = 1;
            if (dispRows > 4) dispRows = 4;

            _cardH = _compact ? 36f : 42f;
            _cardGapY = 4f;
            _rowH = _compact ? 28f : 30f;
            _toggleH = _compact ? 30f : 33f;
            _chipH = _compact ? 22f : 24f;

            int cardRows = (Species.All.Length + 1) / 2;
            _cardsTop = 120f;
            _speciesLabelY = _cardsTop - 12f;
            float cardsBottom = _cardsTop + cardRows * _cardH + (cardRows - 1) * _cardGapY;
            _divider1 = cardsBottom + 8f;
            _fishLabelY = _divider1 + 18f;

            float y = _fishLabelY + 10f;
            _countRow = new RectangleF(Pad, y, ContentW, _rowH);
            y += _rowH + 3f;
            _speedRow = new RectangleF(Pad, y, ContentW, _rowH);
            y += _rowH + 3f;
            _opacityRow = new RectangleF(Pad, y, ContentW, _rowH);
            _divider2 = _opacityRow.Bottom + 8f;

            _rangeLabelY = _divider2 + 18f;
            _chipsTop = _rangeLabelY + 10f;
            float chipW = (ContentW - (dispCols - 1) * ChipGap) / dispCols;
            int shown = dispCount < dispCols * dispRows ? dispCount : dispCols * dispRows;
            for (int i = 0; i < shown; i++)
            {
                int col = i % dispCols;
                int row = i / dispCols;
                RectangleF r = new RectangleF(Pad + col * (chipW + ChipGap),
                    _chipsTop + row * (_chipH + 4f), chipW, _chipH);
                Item it = AddItem("disp:" + i.ToString(CultureInfo.InvariantCulture), r);
                _chips.Add(it);
            }
            float chipsBottom = _chipsTop + dispRows * _chipH + Math.Max(0, dispRows - 1) * 4f;
            _capNoteY = chipsBottom + 13f;
            _divider3 = _capNoteY + 11f;
            _behaviorLabelY = _divider3 + 18f;
            _toggleTop = _behaviorLabelY + 10f;
            float toggleBottom = _toggleTop + 4f * _toggleH + 3f * 4f;
            _divider4 = toggleBottom + 8f;
            _systemRow = new RectangleF(Pad, _divider4 + 10f, ContentW, 34f);
            _buttonRow = new RectangleF(Pad, ButtonTop, ContentW, ButtonH);

            // ---- 顶部 Tab（三页等宽） ----
            AddItem("tab:group", TabRect(0));
            AddItem("tab:fish", TabRect(1));
            AddItem("tab:all", TabRect(2));

            // ---- 鱼种卡片 ----
            float cardW = (ContentW - CardGapX) / 2f;
            for (int i = 0; i < Species.All.Length; i++)
            {
                int col = i % 2;
                int row = i / 2;
                RectangleF r = new RectangleF(Pad + col * (cardW + CardGapX),
                    _cardsTop + row * (_cardH + _cardGapY), cardW, _cardH);
                _cardIds[i] = "species:" + Species.All[i].Id;
                AddItem(_cardIds[i], r);
            }
            _mixedRow = new RectangleF(PanelWidth - Pad - 104f, _speciesLabelY - 12f, 104f, 24f);
            AddItem("mixed", _mixedRow);

            // ---- 数量：− / 输入框 / ＋ ----
            float stepTop = _countRow.Top + (_rowH - 30f) * 0.5f;
            float stepperX = _countRow.Right - 150f;
            AddItem("count:-", new RectangleF(stepperX, stepTop, 30f, 30f));
            AddItem("count:field", new RectangleF(stepperX + 36f, stepTop, 78f, 30f));
            AddItem("count:+", new RectangleF(stepperX + 120f, stepTop, 30f, 30f));

            AddSlider("speed", _speedRow);
            AddSlider("opacity", _opacityRow);

            for (int i = 0; i < ToggleIds.Length; i++)
            {
                AddItem("toggle:" + ToggleIds[i],
                    new RectangleF(Pad, _toggleTop + i * (_toggleH + 4f), ContentW, _toggleH));
            }
            AddItem("toggle:autostart", _systemRow);

            float bw = (ContentW - 16f) / 3f;
            if (_tab != 2)
            {
                AddItem("btn:feed", new RectangleF(_buttonRow.Left, _buttonRow.Top, bw, ButtonH));
                AddItem("btn:pause", new RectangleF(_buttonRow.Left + bw + 8f, _buttonRow.Top, bw, ButtonH));
                AddItem("btn:hide", new RectangleF(_buttonRow.Left + (bw + 8f) * 2f, _buttonRow.Top, bw, ButtonH));
            }

            AddItem("close", CloseRect());
            AddItem("btn:quit", QuitRect());

            // ---- 鱼只页（固定版式，与当前页无关，切页只换命中项） ----
            _toolbarRow = new RectangleF(Pad, 104f, ContentW, 30f);
            _randomRect = new RectangleF(Pad, 104f, 128f, 30f);
            _listRect = new RectangleF(Pad, 142f, ContentW, FishRowsVisible * FishRowH + 8f);
            _listInner = new RectangleF(_listRect.Left + 6f, _listRect.Top + 4f,
                _listRect.Width - 12f - 10f, FishRowsVisible * FishRowH);
            _scrollTrack = new RectangleF(_listRect.Right - 16f, _listRect.Top + 8f, 6f,
                _listRect.Height - 16f);
            _editorTop = _listRect.Bottom + 10f;

            float ex = Pad + 12f;
            float ew = ContentW - 24f;
            float ey = _editorTop + 12f;
            _edHead = new RectangleF(ex, ey, ew, 24f);
            _edCollapse = new RectangleF(ex + ew - 46f, ey, 46f, 22f);
            ey += 24f;
            _edNameRow = new RectangleF(ex, ey, ew, 34f);
            _edNameField = new RectangleF(ex + 52f, ey, ew - 52f - 62f, 34f);
            _edNameDice = new RectangleF(ex + ew - 58f, ey, 58f, 34f);
            ey += 34f + 6f;
            float half = (ew - 8f) * 0.5f;
            _edPers = new RectangleF(ex, ey, half, 32f);
            _edMove = new RectangleF(ex + half + 8f, ey, half, 32f);
            ey += 32f + 6f;
            _edDepth = new RectangleF(ex, ey, half, 32f);
            _edZone = new RectangleF(ex + half + 8f, ey, half, 32f);
            ey += 32f + 6f;
            _edSchool = new RectangleF(ex, ey, ew, 34f);
            ey += 34f + 6f;
            _edColor = new RectangleF(ex, ey, ew, 34f);
            _edColorTrack = new RectangleF(ex + 96f, ey + 17f - 9f, ew - 96f - 62f, 18f);
            ey += 34f + 8f;
            _edReset = new RectangleF(ex + ew - 104f, ey, 104f, 30f);
            ey += 30f + 10f;
            _editorCard = new RectangleF(Pad, _editorTop, ContentW, ey - _editorTop);

            float statusTop = _editorCard.Bottom + 10f;
            float statusH = ButtonTop - 8f - statusTop;
            _statusVisible = statusH >= 48f;
            _statusCard = new RectangleF(Pad, statusTop, ContentW, statusH > 0f ? statusH : 0f);

            // ---- 整体页（固定版式，与当前页无关，切页只换命中项） ----
            float allTop = 100f;
            float allHeadH = 64f;
            float allRowH = 34f;
            float allPitch = _compact ? 44f : 52f;
            float allRowsBottom = allTop + allHeadH + 5f * allPitch + allRowH;
            _allCard = new RectangleF(Pad, allTop, ContentW, allRowsBottom - allTop + 14f);
            for (int i = 0; i < 6; i++)
            {
                _allRows[i] = new RectangleF(Pad + 8f, allTop + allHeadH + i * allPitch,
                    ContentW - 16f, allRowH);
            }
            _allColorMinus = new RectangleF(_allRows[5].Right - 62f,
                _allRows[5].Top + (allRowH - 24f) * 0.5f, 24f, 24f);
            _allColorPlus = new RectangleF(_allRows[5].Right - 34f,
                _allRows[5].Top + (allRowH - 24f) * 0.5f, 24f, 24f);
            _allTipCard = new RectangleF(Pad, _allCard.Bottom + 12f, ContentW, _compact ? 84f : 92f);

            // ---- 当前页的命中项 ----
            if (_tab == 1)
            {
                AddItem("fish:random", _randomRect);
                ClampScroll();
                int total = FishTotal();
                for (int slot = 0; slot < FishRowsVisible; slot++)
                {
                    int idx = _fishScroll + slot;
                    if (idx >= total) break;
                    AddItem("fish:row:" + idx.ToString(CultureInfo.InvariantCulture), RowRect(slot));
                }
                AddItem("fish:scroll", _scrollTrack);
                int sel = _fishSelect;
                if (sel >= 0 && sel < total)
                {
                    AddItem("fish:collapse", _edCollapse);
                    AddItem("fish:name", _edNameField);
                    AddItem("fish:nameDice", _edNameDice);
                    AddItem("fish:pers", _edPers);
                    AddItem("fish:move", _edMove);
                    AddItem("fish:depth", _edDepth);
                    AddItem("fish:zone", _edZone);
                    AddItem("fish:school", _edSchool);
                    Item color = AddItem("fish:color", _edColor);
                    color.Track = _edColorTrack;
                    AddItem("fish:reset", _edReset);
                }
                else
                {
                    AddItem("fish:empty", _editorCard);
                }
            }

            if (_tab == 2)
            {
                for (int i = 0; i < 5; i++) AddItem(AllRowId(i), _allRows[i]);
                AddItem("all:colorMinus", _allColorMinus);
                AddItem("all:colorPlus", _allColorPlus);
                AddItem("all:color", _allRows[5]);
                AddItem("btn:all:apply", new RectangleF(_buttonRow.Left, _buttonRow.Top, bw, ButtonH));
                AddItem("btn:all:random", new RectangleF(_buttonRow.Left + bw + 8f, _buttonRow.Top, bw, ButtonH));
                AddItem("btn:all:reset", new RectangleF(_buttonRow.Left + (bw + 8f) * 2f, _buttonRow.Top, bw, ButtonH));
            }

            // Tab 顺序 = 视觉顺序
            _focusOrder.Add("tab:group");
            _focusOrder.Add("tab:fish");
            _focusOrder.Add("tab:all");
            if (_tab == 1)
            {
                _focusOrder.Add("fish:random");
                _focusOrder.Add("fish:list");
                if (_fishSelect >= 0 && _fishSelect < FishTotal())
                {
                    _focusOrder.Add("fish:name");
                    _focusOrder.Add("fish:nameDice");
                    _focusOrder.Add("fish:pers");
                    _focusOrder.Add("fish:move");
                    _focusOrder.Add("fish:depth");
                    _focusOrder.Add("fish:zone");
                    _focusOrder.Add("fish:school");
                    _focusOrder.Add("fish:color");
                    _focusOrder.Add("fish:reset");
                    _focusOrder.Add("fish:collapse");
                }
            }
            else if (_tab == 2)
            {
                for (int i = 0; i < 6; i++) _focusOrder.Add(AllRowId(i));
                _focusOrder.Add("all:colorMinus");
                _focusOrder.Add("all:colorPlus");
            }
            else
            {
                _focusOrder.Add("count");
                _focusOrder.Add("speed");
                _focusOrder.Add("opacity");
                _focusOrder.Add("species");
                _focusOrder.Add("mixed");
                _focusOrder.Add("displays");
                for (int i = 0; i < ToggleIds.Length; i++) _focusOrder.Add("toggle:" + ToggleIds[i]);
                _focusOrder.Add("toggle:autostart");
            }
            if (_tab == 2)
            {
                _focusOrder.Add("btn:all:apply");
                _focusOrder.Add("btn:all:random");
                _focusOrder.Add("btn:all:reset");
            }
            else
            {
                _focusOrder.Add("btn:feed");
                _focusOrder.Add("btn:pause");
                _focusOrder.Add("btn:hide");
            }
            _focusOrder.Add("btn:quit");
            _focusOrder.Add("close");

            PrioritizePageHits();
        }

        private RectangleF RowRect(int slot)
        {
            return new RectangleF(_listInner.Left, _listInner.Top + slot * FishRowH,
                _listInner.Width, FishRowH - 1f);
        }

        private static RectangleF CloseRect()
        {
            return new RectangleF(PanelWidth - 46f, 14f, 32f, 32f);
        }

        private static RectangleF QuitRect()
        {
            return new RectangleF(PanelWidth - Pad - 64f, PanelHeight - 32f, 64f, 24f);
        }

        /// <summary>三个页签等宽均分（400 - 2×8 间距）/3 = 128。</summary>
        private static RectangleF TabRect(int index)
        {
            float tw = (ContentW - 16f) / 3f;
            return new RectangleF(Pad + index * (tw + 8f), TabTop, tw, TabH);
        }

        /// <summary>整体页每行的命中 id（0 性格 … 5 颜色偏差）。</summary>
        private static string AllRowId(int row)
        {
            switch (row)
            {
                case 0: return "all:pers";
                case 1: return "all:move";
                case 2: return "all:depth";
                case 3: return "all:zone";
                case 4: return "all:school";
                default: return "all:color";
            }
        }

        /// <summary>该命中项是否属于「当前页」的覆盖层（鱼只页 / 整体页）。</summary>
        private static bool IsPageHit(string id)
        {
            return id.StartsWith("fish:", StringComparison.Ordinal)
                || id.StartsWith("all:", StringComparison.Ordinal)
                || id.StartsWith("btn:all:", StringComparison.Ordinal);
        }

        /// <summary>
        /// 鱼群页的命中区（鱼种卡片、数量、滑块、开关）在切页后仍留在 _items 里，
        /// 且它们和鱼只页/整体页的内容在同一片区域。HitTest 是正序命中，
        /// 所以这里把当前页的命中项前移，保证切页后不会被旧页的命中区抢走点击。
        /// </summary>
        private void PrioritizePageHits()
        {
            if (_tab == 0) return;
            int write = 0;
            for (int read = 0; read < _items.Count; read++)
            {
                if (!IsPageHit(_items[read].Id)) continue;
                if (read != write)
                {
                    Item tmp = _items[write];
                    _items[write] = _items[read];
                    _items[read] = tmp;
                }
                write++;
            }
        }

        private Item AddItem(string id, RectangleF r)
        {
            Item it = new Item();
            it.Id = id;
            it.Rect = r;
            it.Track = RectangleF.Empty;
            _items.Add(it);
            return it;
        }

        /// <summary>滑块命中区与绘制轨道共用同一套坐标，避免拖动错位。</summary>
        private void AddSlider(string id, RectangleF row)
        {
            float left = row.Left + 92f;
            float right = row.Right - 58f;
            Item it = new Item();
            it.Id = id;
            it.Track = new RectangleF(left, row.Top + row.Height * 0.5f - 9f, right - left, 18f);
            it.Rect = new RectangleF(left - 12f, row.Top, right - left + 24f, row.Height);
            _items.Add(it);
        }

        // ------------------------------------------------------------------
        // 渲染循环
        // ------------------------------------------------------------------

        public void Render(float dt)
        {
            if (dt < 0f) dt = 0f;
            _anim += dt;
            UpdateHold(dt);

            if (_hintTimer > 0f)
            {
                _hintTimer -= dt;
                if (_hintTimer <= 0f) { _hintTimer = 0f; _dirty = true; }
            }
            if (_countErrTimer > 0f)
            {
                _countErrTimer -= dt;
                if (_countErrTimer <= 0f) { _countErrTimer = 0f; _dirty = true; }
            }
            if (_countEdit)
            {
                int phase = (int)(_anim * 2.2f);
                if (phase != _caretPhase) { _caretPhase = phase; _dirty = true; }
            }
            if (_fishEdit)
            {
                int phase = (int)(_anim * 2.2f);
                if (phase != _fishCaretPhase) { _fishCaretPhase = phase; _dirty = true; }
            }
            if (!_dirty) return;
            Graphics g = G;
            if (g == null) return;
            // 整屏清理只针对缩放后的表面尺寸（ClearAll 不受变换影响，清的就是整个 surface）
            ClearAll();
            if (_scale != 1f)
            {
                GraphicsState state = g.Save();
                g.ScaleTransform(_scale, _scale);
                DrawContent(g);
                g.Restore(state);
            }
            else
            {
                DrawContent(g);
            }
            PresentAll();
            _dirty = false;
        }

        /// <summary>按住 −/＋ 约 0.45s 后开始连发，每 60ms 一步。</summary>
        private void UpdateHold(float dt)
        {
            if (_pressedId.Length == 0) return;
            _holdTime += dt;
            if (_holdTime < 0.45f) return;
            _repeatAcc += dt;
            int guard = 0;
            while (_repeatAcc >= 0.06f && guard < 6)
            {
                _repeatAcc -= 0.06f;
                guard++;
                StepCount(_pressedId == "count:-" ? -1 : 1, false);
            }
        }

        /// <summary>只绘制不提交，便于离屏预览与自检。</summary>
        /// <summary>
        /// 面板是整块 16px 圆角卡片：四角透明区域不应吃点击，让它们穿透到桌面。
        /// （窗口本身仍是 440×898 的分层窗口，这里是唯一会把矩形边界暴露给桌面的地方。）
        /// </summary>
        internal override bool HitTestContent(int screenX, int screenY)
        {
            float s = _scale <= 0f ? 1f : _scale;
            float px = (screenX - Bounds.X) / s;
            float py = (screenY - Bounds.Y) / s;
            if (px < 0f || py < 0f || px > PanelWidth || py > PanelHeight) return false;
            const float r = 16f;
            float cx = px < r ? r : (px > PanelWidth - r ? PanelWidth - r : px);
            float cy = py < r ? r : (py > PanelHeight - r ? PanelHeight - r : py);
            float dx = px - cx;
            float dy = py - cy;
            return dx * dx + dy * dy <= r * r;
        }

        public void DrawContent(Graphics g)
        {
            if (g == null) return;
            SyncTexts();

            RectangleF body = new RectangleF(0, 0, PanelWidth, PanelHeight);

            // 柔和外阴影（分层窗口边界内只露出很小一圈，聊作收边）
            for (int i = 6; i >= 1; i--)
            {
                RectangleF r = body;
                r.Inflate(i * 1.6f, i * 1.6f);
                r.Offset(0, 1.5f);
                _painter.FillRound(g, r, 16f + i * 1.2f, Color.FromArgb(9 + i, 0, 0, 0));
            }

            _painter.FillRound(g, body, 16f, Theme.PanelFill);
            _painter.StrokeRound(g, new RectangleF(0.5f, 0.5f, PanelWidth - 1f, PanelHeight - 1f), 16f,
                Color.FromArgb(46, 34, 211, 238), 1f);

            DrawHeader(g);
            DrawTabs(g);

            if (_tab == 1)
            {
                DrawFishToolbar(g);
                DrawFishList(g);
                DrawFishEditor(g);
                DrawStatusCard(g);
            }
            else if (_tab == 2)
            {
                DrawAllPage(g);
            }
            else
            {
                DrawSpecies(g);
                DrawFishSection(g);
                DrawRange(g);
                DrawBehavior(g);
                DrawSystem(g);
            }

            DrawButtons(g);
            DrawFooter(g);
            DrawToast(g);
        }

        /// <summary>
        /// 按给定比例离屏绘制（自检矮屏用），不提交到窗口。
        /// 逻辑坐标仍按 440×898，只有画布被等比缩小。
        /// </summary>
        public void DrawContentScaled(Graphics g, float scale)
        {
            if (g == null) return;
            if (scale <= 0f) scale = 1f;
            if (Math.Abs(scale - 1f) < 0.0001f)
            {
                DrawContent(g);
                return;
            }
            GraphicsState state = g.Save();
            g.ScaleTransform(scale, scale);
            DrawContent(g);
            g.Restore(state);
        }

        /// <summary>
        /// 按屏幕工作区计算面板缩放比：工作区够大返回 1.0，否则等比缩小以完整放下整块面板。
        /// 预留 28px 边距（贴右下角时上下各留一点），并做 0.55 的极端小屏下限保护。
        /// </summary>
        public static float FitScale(Rectangle work)
        {
            int maxH = work.Height - 28;
            int maxW = work.Width - 28;
            if (maxH < 1) maxH = 1;
            if (maxW < 1) maxW = 1;
            if (maxH >= PanelHeight && maxW >= PanelWidth) return 1f;

            float s = Math.Min(maxH / (float)PanelHeight, maxW / (float)PanelWidth);
            if (s > 1f) s = 1f;
            // 低于 0.55 会小到看不清，宁可贴边也不继续缩
            if (s < 0.55f) s = 0.55f;
            return s;
        }

        /// <summary>--hit-audit 用：按缩放比算出的面板窗口是否完整落在工作区内。</summary>
        internal static bool FitsForTest(Rectangle work)
        {
            float s = FitScale(work);
            int h = (int)Math.Round(PanelHeight * s);
            int w = (int)Math.Round(PanelWidth * s);
            return h <= work.Height && w <= work.Width;
        }

        /// <summary>把窗口物理坐标映射回 440×898 的逻辑坐标（缩放比 1 时原样返回）。</summary>
        private Point ToLogical(Point p)

        {
            if (_scale == 1f) return p;
            return new Point((int)Math.Round(p.X / _scale), (int)Math.Round(p.Y / _scale));
        }

        /// <summary>把设置值同步到缓存的文本，避免每帧 ToString。</summary>
        private void SyncTexts()
        {
            if (_app == null || _app.Settings == null) return;
            Settings st = _app.Settings;

            int count = st.FishCount;
            int cap = ActiveCap();
            // 硬约束：每用一块屏最多 20 条（不分鱼种）。外部写入的旧设置可能超限，这里静默收拢，
            // 保证「数量」「上限」「实际鱼群」三者永远一致，不会出现 99 条却写着上限 60 条。
            if (count > cap)
            {
                _app.SetFishCount(cap);
                count = st.FishCount;
            }
            int disp = ActiveDisplayCount();
            if (count != _shownCount || cap != _shownCap || disp != _shownDisp)
            {
                bool countChanged = count != _shownCount;
                _shownCount = count;
                _shownCap = cap;
                _shownDisp = disp;
                _shownCountText = count.ToString(CultureInfo.InvariantCulture);
                if (!_countEdit) _countText = _shownCountText;
                _capNoteText = "每屏最多 " + Settings.MaxFishPerDisplay.ToString(CultureInfo.InvariantCulture)
                               + " 条 · 当前 " + disp.ToString(CultureInfo.InvariantCulture)
                               + " 屏 → 上限 " + cap.ToString(CultureInfo.InvariantCulture) + " 条（不分鱼种）";
                _capLine = "活跃 " + disp.ToString(CultureInfo.InvariantCulture) + " 屏 × "
                           + Settings.MaxFishPerDisplay.ToString(CultureInfo.InvariantCulture)
                           + " → 上限 " + cap.ToString(CultureInfo.InvariantCulture) + " 条 · 当前 "
                           + count.ToString(CultureInfo.InvariantCulture) + " 条";
                _fishRowsDirty = true;
                if (countChanged)
                {
                    ClampScroll();
                    ClampFishSelection();
                    BuildLayout();
                }
            }

            bool mixed = st.MixedSpecies;
            int poolCount = (st.SpeciesPool == null || st.SpeciesPool.Count == 0)
                ? Species.All.Length : st.SpeciesPool.Count;
            if (mixed != _shownMixed || poolCount != _shownPool)
            {
                _shownMixed = mixed;
                _shownPool = poolCount;
                _mixedLine = mixed
                    ? "混养：开 · 鱼种池 " + poolCount.ToString(CultureInfo.InvariantCulture) + " 种"
                    : "混养：关 · 单一鱼种";
            }

            int speedTicks = (int)Math.Round(st.SpeedScale * 100.0);
            if (speedTicks != _speedTicks)
            {
                _speedTicks = speedTicks;
                _speedText = (speedTicks / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "×";
            }

            int opacityPct = (int)Math.Round(st.Opacity * 100.0);
            if (opacityPct != _opacityPct)
            {
                _opacityPct = opacityPct;
                _opacityText = opacityPct.ToString(CultureInfo.InvariantCulture) + "%";
            }

            if (st.TotalPets != _statsPets || st.TotalFeeds != _statsFeeds)
            {
                _statsPets = st.TotalPets;
                _statsFeeds = st.TotalFeeds;
                _statsText = "抚摸 " + _statsPets + " 次 · 投喂 " + _statsFeeds + " 次";
            }
        }

        // ------------------------------------------------------------------
        // 绘制：头部 / Tab / 分组标题 / 分隔线
        // ------------------------------------------------------------------

        private void DrawHeader(Graphics g)
        {
            _painter.FillRound(g, new RectangleF(Pad, 24f, 3f, 14f), 1.5f, Theme.Accent);
            _painter.Text(g, "CyberFish", Theme.FontBold(17.5f), Theme.TextHigh, Pad + 13f, 31f,
                StringAlignment.Near, StringAlignment.Center);
            _painter.Text(g, "赛博养鱼 · v1.1.1 · 混养 + 多屏 + 鱼只档案", Theme.FontRegular(10.5f), Theme.TextLow,
                Pad + 13f, 50f, StringAlignment.Near, StringAlignment.Center);

            RectangleF close = CloseRect();
            bool hot = _hover == "close";
            bool foc = _focusId == "close";
            float cx = close.Left + close.Width * 0.5f;
            float cy = close.Top + close.Height * 0.5f;
            if (hot) _painter.Dot(g, cx, cy, 15f, Color.FromArgb(30, 248, 113, 113));
            else if (foc) _painter.Dot(g, cx, cy, 15f, Color.FromArgb(18, 34, 211, 238));
            if (foc) _painter.EllipseStroke(g, cx, cy, 15f, 15f, Color.FromArgb(140, Theme.Accent), 1.2f);
            Color xc = hot ? Theme.Red : Theme.TextLow;
            _painter.Line(g, cx - 5f, cy - 5f, cx + 5f, cy + 5f, xc, 1.6f);
            _painter.Line(g, cx + 5f, cy - 5f, cx - 5f, cy + 5f, xc, 1.6f);

            Divider(g, DividerHeaderY);
        }

        private void DrawTabs(Graphics g)
        {
            DrawTab(g, 0, "鱼群", TabRect(0));
            DrawTab(g, 1, "鱼只", TabRect(1));
            DrawTab(g, 2, "整体", TabRect(2));
        }

        private void DrawTab(Graphics g, int index, string title, RectangleF r)
        {
            string id = index == 0 ? "tab:group" : (index == 1 ? "tab:fish" : "tab:all");
            bool active = _tab == index;
            bool hot = _hover == id;
            bool foc = _focusId == id;
            Color fill = active ? Color.FromArgb(54, Theme.Accent)
                : (hot || foc ? Theme.CardFillHover : Theme.CardFill);
            _painter.FillRound(g, r, 9f, fill);
            _painter.StrokeRound(g, r, 9f,
                active ? Color.FromArgb(170, Theme.Accent)
                       : (foc ? Color.FromArgb(120, Theme.Accent) : Color.FromArgb(24, 255, 255, 255)),
                active ? 1.3f : 1f);

            if (active)
            {
                _painter.FillRound(g, new RectangleF(r.Left + 10f, r.Top + 9f, 2.5f, 12f), 1.2f, Theme.Accent);
            }

            string text = title;
            if (index == 1)
            {
                int total = FishTotal();
                if (total > 0) text = title + " · " + total.ToString(CultureInfo.InvariantCulture);
            }
            float tx = active ? r.Left + r.Width * 0.5f + 4f : r.Left + r.Width * 0.5f;
            _painter.Text(g, text, active ? Theme.FontBold(12f) : Theme.FontRegular(11.5f),
                active ? Theme.TextHigh : (hot ? Theme.TextMid : Theme.TextLow),
                tx, r.Top + r.Height * 0.5f, StringAlignment.Center, StringAlignment.Center);
        }

        private void Divider(Graphics g, float y)
        {
            _painter.Line(g, Pad, y, PanelWidth - Pad, y, Theme.Divider, 1f);
        }

        private void SectionLabel(Graphics g, string text, float y, string hint)
        {
            RectangleF bar = new RectangleF(Pad, y - 6f, 3f, 12f);
            _painter.FillRound(g, bar, 1.5f, Color.FromArgb(200, Theme.Accent));
            _painter.Text(g, text, Theme.FontBold(11f), Theme.TextLow, Pad + 11f, y,
                StringAlignment.Near, StringAlignment.Center);
            if (hint != null && hint.Length > 0)
            {
                _painter.TextRight(g, hint, Theme.FontRegular(9.5f), Theme.TextLow,
                    PanelWidth - Pad, y);
            }
        }

        private void DrawToast(Graphics g)
        {
            if (_hintTimer <= 0f || _hintText.Length == 0) return;
            float w = g.MeasureString(_hintText, Theme.FontRegular(10.5f)).Width + 26f;
            if (w > ContentW + 40f) w = ContentW + 40f;
            RectangleF box = new RectangleF((PanelWidth - w) * 0.5f, PanelHeight - 40f, w, 22f);
            _painter.FillRound(g, box, 11f, Color.FromArgb(236, 43, 30, 18));
            _painter.StrokeRound(g, box, 11f, Color.FromArgb(110, Theme.Amber), 1f);
            _painter.TextCenter(g, _hintText, Theme.FontRegular(10.5f), Theme.Amber,
                box.Left + box.Width * 0.5f, box.Top + box.Height * 0.5f);
        }

        // ------------------------------------------------------------------
        // 鱼群页：鱼种卡片（混养时多选）
        // ------------------------------------------------------------------

        private bool MixedOn()
        {
            return _app.Settings != null && _app.Settings.MixedSpecies;
        }

        private List<string> CurrentSpeciesSelection()
        {
            List<string> sel = new List<string>(Species.All.Length);
            List<string> pool = _app.Settings.SpeciesPool;
            if (pool == null || pool.Count == 0)
            {
                for (int i = 0; i < Species.All.Length; i++) sel.Add(Species.All[i].Id);
                return sel;
            }
            for (int i = 0; i < Species.All.Length; i++)
            {
                if (pool.Contains(Species.All[i].Id)) sel.Add(Species.All[i].Id);
            }
            return sel;
        }

        private bool IsSpeciesSelected(string id)
        {
            if (!MixedOn()) return _app.Settings.Species == id;
            return CurrentSpeciesSelection().Contains(id);
        }

        private void DrawSpecies(Graphics g)
        {
            // 标题行：鱼种 + 状态提示 + 混养开关
            RectangleF bar = new RectangleF(Pad, _speciesLabelY - 6f, 3f, 12f);
            _painter.FillRound(g, bar, 1.5f, Color.FromArgb(200, Theme.Accent));
            _painter.Text(g, "鱼种", Theme.FontBold(11f), Theme.TextLow, Pad + 11f, _speciesLabelY,
                StringAlignment.Near, StringAlignment.Center);

            bool mixed = MixedOn();
            bool hotM = _hover == "mixed";
            bool focM = _focusId == "mixed";
            string hint = mixed
                ? "已选 " + CurrentSpeciesSelection().Count.ToString(CultureInfo.InvariantCulture) + " 种 · 可多选"
                : "共 10 种 · 方向键切换";
            _painter.TextIn(g, hint, Theme.FontRegular(9.5f), Theme.TextLow,
                new RectangleF(Pad + 44f, _speciesLabelY - 8f, _mixedRow.Left - 6f - (Pad + 44f), 16f),
                StringAlignment.Near, StringAlignment.Center);

            // 混养开关做成一颗小胶囊，避免开关悬空、和下面卡片视觉脱节
            RectangleF mr = _mixedRow;
            float mcy = mr.Top + mr.Height * 0.5f;
            _painter.FillRound(g, mr, 8f,
                mixed ? Theme.CardFillActive : (hotM || focM ? Theme.CardFillHover : Theme.CardFill));
            _painter.StrokeRound(g, mr, 8f,
                mixed ? Color.FromArgb(150, Theme.Accent)
                      : (focM ? Color.FromArgb(120, Theme.Accent) : Color.FromArgb(28, 255, 255, 255)),
                1f);
            _painter.Text(g, "混养", Theme.FontRegular(10f),
                mixed ? Theme.AccentSoft : (hotM ? Theme.TextHigh : Theme.TextMid),
                mr.Left + 9f, mcy, StringAlignment.Near, StringAlignment.Center);
            DrawSwitch(g, mr.Right - 4f - 42f, mcy, mixed, hotM, focM);

            float cardW = (ContentW - CardGapX) / 2f;
            for (int i = 0; i < Species.All.Length; i++)
            {
                SpeciesDef sp = Species.All[i];
                int col = i % 2;
                int row = i / 2;
                RectangleF r = new RectangleF(Pad + col * (cardW + CardGapX),
                    _cardsTop + row * (_cardH + _cardGapY), cardW, _cardH);
                string id = _cardIds[i];
                bool sel = IsSpeciesSelected(sp.Id);
                bool hot = _hover == id;
                bool foc = _focusId == id;

                Color fill = sel ? Theme.CardFillActive : (hot || foc ? Theme.CardFillHover : Theme.CardFill);
                _painter.FillRound(g, r, 10f, fill);
                Color stroke = sel
                    ? Color.FromArgb(185, Theme.Accent)
                    : (foc ? Color.FromArgb(130, Theme.Accent) : Color.FromArgb(30, 255, 255, 255));
                _painter.StrokeRound(g, r, 10f, stroke, sel ? 1.5f : 1f);

                // 缩略图已在构造时缓存，这里只 DrawImage
                RectangleF thumbBox = new RectangleF(r.Left + 6f, r.Top + 6f, 74f, 30f);
                _painter.FillRound(g, thumbBox, 8f, Color.FromArgb(130, 7, 13, 22));
                if (_thumbs[i] != null)
                {
                    g.DrawImage(_thumbs[i], r.Left + 8f, r.Top + 7f, (float)ThumbW, (float)ThumbH);
                }

                float textX = r.Left + 88f;
                // 勾选图标画在卡片右上角、只吃掉第一行的高度，所以拉丁名可以铺满剩余宽度
                float textW = r.Right - 8f - textX;

                _painter.Dot(g, textX + 3f, r.Top + 15f, sel ? 2.7f : 2.3f,
                    sel ? sp.Accent : Color.FromArgb(150, sp.Accent));
                _painter.TextIn(g, sp.Name, Theme.FontBold(11.5f),
                    sel ? Theme.TextHigh : Theme.TextMid,
                    new RectangleF(textX + 12f, r.Top + 6f, textW - 12f, 18f),
                    StringAlignment.Near, StringAlignment.Center);
                _painter.TextIn(g, sp.Latin, Theme.FontRegular(7.8f),
                    sel ? Theme.TextMid : Theme.TextLow,
                    new RectangleF(textX, r.Top + 23f, textW, 14f),
                    StringAlignment.Near, StringAlignment.Center);

                if (mixed)
                {
                    // 多选：右上角方形勾选框
                    float bx = r.Right - 20f;
                    float by = r.Top + 12f;
                    RectangleF box = new RectangleF(bx, by, 12f, 12f);
                    if (sel)
                    {
                        _painter.FillRound(g, box, 3f, Theme.Accent);
                        _painter.Line(g, bx + 2.6f, by + 6.2f, bx + 5f, by + 9f, Theme.InkDeep, 1.6f);
                        _painter.Line(g, bx + 5f, by + 9f, bx + 9.4f, by + 3.4f, Theme.InkDeep, 1.6f);
                    }
                    else
                    {
                        _painter.StrokeRound(g, box, 3f, Color.FromArgb(90, 255, 255, 255), 1f);
                    }
                }
                else if (sel)
                {
                    float cx = r.Right - 14f;
                    float cy = r.Top + 15f;
                    _painter.Dot(g, cx, cy, 7f, Color.FromArgb(45, Theme.Accent));
                    _painter.EllipseStroke(g, cx, cy, 7f, 7f, Color.FromArgb(200, Theme.Accent), 1.2f);
                    _painter.Line(g, cx - 3.4f, cy + 0.2f, cx - 0.9f, cy + 2.9f, Theme.AccentSoft, 1.5f);
                    _painter.Line(g, cx - 0.9f, cy + 2.9f, cx + 4.1f, cy - 3.1f, Theme.AccentSoft, 1.5f);
                }
            }
        }

        // ------------------------------------------------------------------
        // 鱼群页：数量输入 + 两个滑块
        // ------------------------------------------------------------------

        private void DrawFishSection(Graphics g)
        {
            SectionLabel(g, "鱼群", _fishLabelY, "0.2–4.0× · 改动实时生效");

            DrawCountRow(g);
            DrawSpeedRow(g);
            DrawOpacityRow(g);
            Divider(g, _divider2);
        }

        private void DrawCountRow(Graphics g)
        {
            float cy = _countRow.Top + _countRow.Height * 0.5f;
            int shown = _app.Settings.FishCount;
            int cap = ActiveCap();

            _painter.Text(g, "鱼群数量", Theme.FontRegular(12f), Theme.TextMid, Pad, cy,
                StringAlignment.Near, StringAlignment.Center);

            Item field = FindItem("count:field");
            RectangleF fr = field.Rect;
            bool editing = _countEdit;
            bool hot = _hover == "count:field";
            bool foc = _focusId == "count";

            _painter.FillRound(g, fr, 8f,
                editing ? Theme.CardFillActive : (hot || foc ? Theme.CardFillHover : Theme.CardFill));
            Color border;
            if (_countErrTimer > 0f) border = Color.FromArgb(200, Theme.Red);
            else if (editing) border = Color.FromArgb(210, Theme.Accent);
            else if (foc) border = Color.FromArgb(150, Theme.Accent);
            else border = Color.FromArgb(38, 255, 255, 255);
            _painter.StrokeRound(g, fr, 8f, border, editing || foc ? 1.3f : 1f);

            string text = editing ? _countText : _shownCountText;
            Font font = Theme.FontBold(14f);
            float textX = fr.Left + 12f;
            if (editing && _editSelectAll && text.Length > 0)
            {
                float w = g.MeasureString(text, font).Width;
                _painter.FillRound(g, new RectangleF(textX - 1f, fr.Top + 7f, w + 2f, 16f), 3f,
                    Color.FromArgb(65, Theme.Accent));
            }
            _painter.Text(g, text, font, Theme.TextHigh, textX, fr.Top + fr.Height * 0.5f,
                StringAlignment.Near, StringAlignment.Center);

            if (editing)
            {
                bool blink = ((int)(_anim * 2.2f) & 1) == 0;
                if (blink)
                {
                    float w = text.Length > 0 ? g.MeasureString(text, font).Width : 0f;
                    float caretX = textX + w + 1f;
                    _painter.Line(g, caretX, fr.Top + 8f, caretX, fr.Bottom - 8f, Theme.Accent, 1.4f);
                }
            }

            // 范围提示 / 越界反馈（右对齐到 − 按钮左边，避免被按钮盖住）
            string hint;
            Color hintColor;
            if (_hintTimer > 0f && _hintText.Length > 0 && _countErrTimer > 0f)
            {
                hint = _hintText;
                hintColor = Theme.Amber;
            }
            else
            {
                hint = "1–" + cap.ToString(CultureInfo.InvariantCulture);
                hintColor = Theme.TextLow;
            }
            _painter.TextRight(g, hint, Theme.FontRegular(9.5f), hintColor,
                FindItem("count:-").Rect.Left - 8f, cy);

            DrawStepper(g, FindItem("count:-").Rect, true, shown > Settings.MinFishCount);
            DrawStepper(g, FindItem("count:+").Rect, false, shown < cap);
        }

        /// <summary>−/＋ 小按钮：用线条绘制，缩放时比字形更锐利。</summary>
        private void DrawStepper(Graphics g, RectangleF r, bool minus, bool enabled)
        {
            string id = minus ? "count:-" : "count:+";
            bool hot = enabled && _hover == id;
            _painter.FillRound(g, r, 9f,
                enabled ? (hot ? Theme.CardFillHover : Theme.CardFill) : Color.FromArgb(170, 13, 24, 38));
            _painter.StrokeRound(g, r, 9f,
                enabled ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(12, 255, 255, 255), 1f);

            Color glyph = enabled ? (hot ? Theme.Accent : Theme.TextMid) : Color.FromArgb(110, Theme.TextLow);
            float cx = r.Left + r.Width * 0.5f;
            float cy = r.Top + r.Height * 0.5f;
            _painter.Line(g, cx - 5f, cy, cx + 5f, cy, glyph, 1.7f);
            if (!minus) _painter.Line(g, cx, cy - 5f, cx, cy + 5f, glyph, 1.7f);
        }

        private void DrawSpeedRow(Graphics g)
        {
            float cy = _speedRow.Top + _speedRow.Height * 0.5f;
            bool hot = _hover == "speed" || _activeSlider == "speed" || _focusId == "speed";
            _painter.Text(g, "游动速度", Theme.FontRegular(12f), hot ? Theme.TextHigh : Theme.TextMid,
                Pad, cy, StringAlignment.Near, StringAlignment.Center);

            double t = (_app.Settings.SpeedScale - Settings.MinSpeedScale)
                / (Settings.MaxSpeedScale - Settings.MinSpeedScale);
            DrawSlider(g, "speed", (float)t, _speedText, hot);
        }

        private void DrawOpacityRow(Graphics g)
        {
            float cy = _opacityRow.Top + _opacityRow.Height * 0.5f;
            bool hot = _hover == "opacity" || _activeSlider == "opacity" || _focusId == "opacity";
            _painter.Text(g, "整体不透明度", Theme.FontRegular(12f), hot ? Theme.TextHigh : Theme.TextMid,
                Pad, cy, StringAlignment.Near, StringAlignment.Center);

            double t = (_app.Settings.Opacity - 0.35) / 0.65;
            DrawSlider(g, "opacity", (float)t, _opacityText, hot);
        }

        private void DrawSlider(Graphics g, string id, float t01, string value, bool hot)
        {
            Item it = FindItem(id);
            if (it == null) return;
            t01 = Mathf.Clamp01(t01);
            float left = it.Track.Left;
            float right = it.Track.Right;
            float cy = it.Track.Top + it.Track.Height * 0.5f;

            _painter.FillRound(g, new RectangleF(left, cy - 2f, right - left, 4f), 2f, Theme.Track);
            float knobX = left + (right - left) * t01;
            if (knobX > left + 1f)
            {
                _painter.FillRound(g, new RectangleF(left, cy - 2f, knobX - left, 4f), 2f,
                    Color.FromArgb(210, Theme.Accent));
            }

            bool active = _activeSlider == id;
            if (hot || active)
            {
                _painter.Dot(g, knobX, cy, 10f, Color.FromArgb(38, Theme.Accent));
            }
            _painter.Dot(g, knobX, cy, active ? 8f : 6.5f, hot ? Theme.AccentSoft : Theme.Accent);
            _painter.Dot(g, knobX, cy, 3.2f, Theme.InkDeep);

            _painter.TextRight(g, value, Theme.FontRegular(11.5f), Theme.TextMid,
                PanelWidth - Pad, cy);
        }

        // ------------------------------------------------------------------
        // 鱼群页：游动范围（逐屏开关 + 每屏上限说明）
        // ------------------------------------------------------------------

        private void DrawRange(Graphics g)
        {
            SectionLabel(g, "游动范围", _rangeLabelY, "勾选需要出现鱼的屏幕");
            for (int i = 0; i < _chips.Count && i < _displays.Count; i++)
            {
                DrawDisplayChip(g, i, _chips[i].Rect);
            }
            _painter.TextCenter(g, _capNoteText, Theme.FontRegular(9.5f), Theme.TextLow,
                PanelWidth * 0.5f, _capNoteY);
            Divider(g, _divider3);
        }

        private void DrawDisplayChip(Graphics g, int index, RectangleF r)
        {
            string device = _displays[index].Device;
            bool sel = IsDisplaySelected(device);
            bool hot = _hover == ("disp:" + index.ToString(CultureInfo.InvariantCulture))
                       || (_focusId.StartsWith("disp:", StringComparison.Ordinal) && _dispFocus == index);

            Color fill = sel ? Theme.CardFillActive : (hot ? Theme.CardFillHover : Theme.CardFill);
            _painter.FillRound(g, r, 8f, fill);
            _painter.StrokeRound(g, r, 8f,
                sel ? Color.FromArgb(165, Theme.Accent)
                    : (hot ? Color.FromArgb(110, Theme.Accent) : Color.FromArgb(26, 255, 255, 255)),
                sel ? 1.2f : 1f);

            float cy = r.Top + r.Height * 0.5f;
            Color glyph = sel ? Theme.Accent : Theme.TextLow;
            RectangleF scr = new RectangleF(r.Left + 7f, cy - 6.5f, 14f, 9.5f);
            _painter.StrokeRound(g, scr, 1.8f, glyph, 1f);
            _painter.Line(g, scr.Left + 7f, scr.Bottom, scr.Left + 7f, scr.Bottom + 2.2f, glyph, 1f);
            _painter.Line(g, scr.Left + 3f, scr.Bottom + 2.2f, scr.Right - 3f, scr.Bottom + 2.2f, glyph, 1f);

            bool wide = r.Width >= 240f;
            _painter.TextIn(g, _dispLabels[index], Theme.FontRegular(wide ? 11f : 10f),
                sel ? Theme.TextHigh : Theme.TextMid,
                new RectangleF(r.Left + 26f, r.Top, r.Width - 26f - 22f, r.Height),
                StringAlignment.Near, StringAlignment.Center);

            float cx = r.Right - 13f;
            if (sel)
            {
                _painter.Dot(g, cx, cy, 6.5f, Color.FromArgb(235, Theme.Accent));
                _painter.Line(g, cx - 2.6f, cy + 0.1f, cx - 0.8f, cy + 2.2f, Theme.InkDeep, 1.4f);
                _painter.Line(g, cx - 0.8f, cy + 2.2f, cx + 2.8f, cy - 2.4f, Theme.InkDeep, 1.4f);
            }
            else
            {
                _painter.EllipseStroke(g, cx, cy, 6.5f, 6.5f, Color.FromArgb(80, 255, 255, 255), 1f);
            }
        }

        // ------------------------------------------------------------------
        // 鱼群页：行为开关
        // ------------------------------------------------------------------

        private void DrawBehavior(Graphics g)
        {
            SectionLabel(g, "行为", _behaviorLabelY, null);

            for (int i = 0; i < ToggleIds.Length; i++)
            {
                string id = "toggle:" + ToggleIds[i];
                float y = _toggleTop + i * (_toggleH + 4f);
                bool on = ToggleValue(ToggleIds[i]);
                DrawToggleRow(g, id, ToggleTitles[i], ToggleDescs[i], y, _toggleH, on);
            }
            Divider(g, _divider4);
        }

        private bool ToggleValue(string key)
        {
            if (key == "showNames") return _app.Settings.ShowNames;
            if (key == "curious") return _app.Settings.Curious;
            if (key == "bubbles") return _app.Settings.Bubbles;
            return _app.Settings.WaterLight;
        }

        private void DrawToggleRow(Graphics g, string id, string title, string desc, float y,
            float height, bool on)
        {
            bool hot = _hover == id;
            bool foc = _focusId == id;
            RectangleF row = new RectangleF(Pad, y, ContentW, height);
            if (hot || foc)
            {
                _painter.FillRound(g, row, 9f,
                    foc ? Color.FromArgb(190, 22, 38, 56) : Color.FromArgb(150, 20, 34, 50));
            }

            float cy = y + height * 0.5f;
            _painter.TextIn(g, title, Theme.FontRegular(12f), Theme.TextHigh,
                new RectangleF(Pad + 10f, cy - 15f, 220f, 15f), StringAlignment.Near, StringAlignment.Center);
            _painter.TextIn(g, desc, Theme.FontRegular(9.5f), Theme.TextLow,
                new RectangleF(Pad + 10f, cy - 1f, 260f, 13f), StringAlignment.Near, StringAlignment.Center);
            DrawSwitch(g, PanelWidth - Pad - 42f, cy, on, hot || foc, foc);
        }

        private void DrawSwitch(Graphics g, float x, float cy, bool on, bool hot, bool focus)
        {
            RectangleF track = new RectangleF(x, cy - 11f, 42f, 22f);
            Color trackColor = on ? Color.FromArgb(190, Theme.Accent) : Theme.Track;
            if (hot) trackColor = on ? Theme.AccentSoft : Color.FromArgb(255, 38, 56, 76);
            _painter.FillRound(g, track, 11f, trackColor);
            if (focus)
            {
                _painter.StrokeRound(g, new RectangleF(track.Left - 2f, track.Top - 2f,
                    track.Width + 4f, track.Height + 4f), 13f, Color.FromArgb(120, Theme.Accent), 1.2f);
            }

            float knobX = on ? track.Right - 11f : track.Left + 11f;
            _painter.Dot(g, knobX, cy, 7.5f, on ? Theme.InkDeep : Theme.TextLow);
        }

        // ------------------------------------------------------------------
        // 系统 / 按钮 / 页脚
        // ------------------------------------------------------------------

        private void DrawSystem(Graphics g)
        {
            bool hot = _hover == "toggle:autostart";
            bool foc = _focusId == "toggle:autostart";
            if (hot || foc)
            {
                _painter.FillRound(g, _systemRow, 9f,
                    foc ? Color.FromArgb(190, 22, 38, 56) : Color.FromArgb(150, 20, 34, 50));
            }

            float cy = _systemRow.Top + _systemRow.Height * 0.5f;
            _painter.Text(g, "开机自启", Theme.FontRegular(12.5f), Theme.TextHigh, Pad + 10f, cy - 7f,
                StringAlignment.Near, StringAlignment.Center);
            _painter.Text(g, "写入当前用户注册表，无需管理员权限", Theme.FontRegular(9.5f), Theme.TextLow,
                Pad + 10f, cy + 8f, StringAlignment.Near, StringAlignment.Center);
            DrawSwitch(g, PanelWidth - Pad - 42f, cy, _app.AutostartOn, hot || foc, foc);
        }

        private void DrawButtons(Graphics g)
        {
            if (_tab == 2)
            {
                DrawAllButtons(g);
                return;
            }
            float bw = (_buttonRow.Width - 16f) / 3f;
            DrawActionButton(g, "btn:feed", _app.FeedMode ? "投喂中…" : "投喂", _app.FeedMode,
                new RectangleF(_buttonRow.Left, _buttonRow.Top, bw, ButtonH));
            DrawActionButton(g, "btn:pause", _app.Settings.Paused ? "继续" : "暂停", _app.Settings.Paused,
                new RectangleF(_buttonRow.Left + bw + 8f, _buttonRow.Top, bw, ButtonH));
            DrawActionButton(g, "btn:hide", "隐身", false,
                new RectangleF(_buttonRow.Left + (bw + 8f) * 2f, _buttonRow.Top, bw, ButtonH));
        }

        private void DrawActionButton(Graphics g, string id, string text, bool active, RectangleF r)
        {
            bool hot = _hover == id;
            bool foc = _focusId == id;
            Color fill = active ? Color.FromArgb(46, Theme.Accent)
                : (hot || foc ? Theme.CardFillHover : Theme.CardFill);
            _painter.FillRound(g, r, 9f, fill);
            Color stroke = active ? Color.FromArgb(140, Theme.Accent)
                : (foc ? Color.FromArgb(140, Theme.Accent) : Color.FromArgb(24, 255, 255, 255));
            _painter.StrokeRound(g, r, 9f, stroke, foc ? 1.3f : 1f);
            _painter.TextCenter(g, text, Theme.FontRegular(12.5f),
                active ? Theme.Accent : (hot || foc ? Theme.TextHigh : Theme.TextMid),
                r.Left + r.Width * 0.5f, r.Top + r.Height * 0.5f);
        }

        private void DrawFooter(Graphics g)
        {
            // 页脚提示条（toast）出现时，先让出这一行：两者都画会互相盖住文字。
            if (_hintTimer > 0f && _hintText.Length > 0) return;

            float cy = PanelHeight - 18f;
            _painter.TextLeft(g, _statsText, Theme.FontRegular(10f), Theme.TextLow, Pad, cy);
            string tip = _tab == 1 ? "滚轮滚动 · Enter 编辑"
                : (_tab == 2 ? "点行循环取值 · 方向键可调" : "Tab 切换 · 方向键调节");
            _painter.TextRight(g, tip, Theme.FontRegular(9.5f), Theme.TextLow, PanelWidth - Pad - 78f, cy);

            bool hot = _hover == "btn:quit";
            bool foc = _focusId == "btn:quit";
            _painter.TextRight(g, "退出程序", Theme.FontRegular(11.5f),
                hot ? Theme.Red : (foc ? Theme.Accent : Theme.TextMid),
                PanelWidth - Pad, cy);
        }

        // ------------------------------------------------------------------
        // 鱼只页：工具行 / 列表 / 滚动条
        // ------------------------------------------------------------------

        private void DrawFishToolbar(Graphics g)
        {
            bool hot = _hover == "fish:random" || _focusId == "fish:random";
            _painter.FillRound(g, _randomRect, 9f, hot ? Theme.CardFillHover : Theme.CardFill);
            _painter.StrokeRound(g, _randomRect, 9f,
                hot ? Color.FromArgb(140, Theme.Accent) : Color.FromArgb(24, 255, 255, 255), 1f);
            _painter.TextCenter(g, "随机生成鱼只", Theme.FontRegular(11.5f),
                hot ? Theme.TextHigh : Theme.TextMid,
                _randomRect.Left + _randomRect.Width * 0.5f, _randomRect.Top + _randomRect.Height * 0.5f);

            string hint = "共 " + FishTotal().ToString(CultureInfo.InvariantCulture) + " 条 · 点行展开编辑";
            _painter.TextRight(g, hint, Theme.FontRegular(9.5f), Theme.TextLow,
                PanelWidth - Pad, _randomRect.Top + _randomRect.Height * 0.5f);
        }

        private void DrawFishList(Graphics g)
        {
            _painter.FillRound(g, _listRect, 12f, Color.FromArgb(255, 13, 23, 36));
            _painter.StrokeRound(g, _listRect, 12f, Color.FromArgb(30, 255, 255, 255), 1f);

            int total = FishTotal();
            SyncFishRows();
            if (total <= 0)
            {
                _painter.TextCenter(g, "还没有鱼 · 到「鱼群」页把数量调大",
                    Theme.FontRegular(11f), Theme.TextLow,
                    _listRect.Left + _listRect.Width * 0.5f, _listRect.Top + _listRect.Height * 0.5f);
                DrawFishScrollbar(g);
                return;
            }

            for (int slot = 0; slot < FishRowsVisible; slot++)
            {
                int idx = _fishScroll + slot;
                if (idx >= total) break;
                RectangleF r = RowRect(slot);
                bool sel = _fishSelect == idx;
                bool hot = _hover == ("fish:row:" + idx.ToString(CultureInfo.InvariantCulture));
                bool focusList = _focusId == "fish:list" && sel;

                if (sel) _painter.FillRound(g, r, 8f, Theme.CardFillActive);
                else if (hot) _painter.FillRound(g, r, 8f, Theme.CardFillHover);
                if (sel)
                {
                    _painter.FillRound(g, new RectangleF(r.Left + 2f, r.Top + 8f, 2.5f, r.Height - 16f),
                        1.2f, Theme.Accent);
                }
                if (focusList)
                {
                    _painter.StrokeRound(g, r, 8f, Color.FromArgb(150, Theme.Accent), 1.2f);
                }

                _painter.Dot(g, r.Left + 14f, r.Top + 12f, 3.2f, _rowAccent[slot]);
                _painter.TextIn(g, _rowName[slot], Theme.FontBold(12f),
                    sel ? Theme.TextHigh : Theme.TextMid,
                    new RectangleF(r.Left + 24f, r.Top + 3f, r.Width - 24f - 52f, 16f),
                    StringAlignment.Near, StringAlignment.Center);
                _painter.TextIn(g, _rowMeta[slot], Theme.FontRegular(8.8f), Theme.TextLow,
                    new RectangleF(r.Left + 24f, r.Top + 18f, r.Width - 24f - 52f, 13f),
                    StringAlignment.Near, StringAlignment.Center);

                FishRecord rowRec = _app.Settings.RecordAt(idx);
                if (rowRec != null && !rowRec.Schooling)
                {
                    _painter.TextRight(g, "独行", Theme.FontRegular(8.5f), Color.FromArgb(150, Theme.TextLow),
                        r.Right - 12f, r.Top + 12f);
                }
                else
                {
                    _painter.TextRight(g, "群游", Theme.FontRegular(8.5f), Color.FromArgb(150, Theme.Accent),
                        r.Right - 12f, r.Top + 12f);
                }

                if (slot < FishRowsVisible - 1 && idx + 1 < total)
                {
                    _painter.Line(g, r.Left + 8f, r.Bottom, r.Right - 8f, r.Bottom, Theme.Divider, 1f);
                }
            }

            // 空位提示（鱼少于可见行数时，别让列表下面空得像坏掉）
            int freeTopSlot = total;
            if (freeTopSlot < FishRowsVisible)
            {
                float freeTop = _listInner.Top + freeTopSlot * FishRowH;
                float freeH = _listInner.Bottom - freeTop;
                if (freeH >= 26f)
                {
                    _painter.TextCenter(g, "还有空位 · 可在「鱼群」页增加数量",
                        Theme.FontRegular(9.5f), Color.FromArgb(150, Theme.TextLow),
                        _listInner.Left + _listInner.Width * 0.5f, freeTop + freeH * 0.5f);
                }
            }

            DrawFishScrollbar(g);
        }

        private void DrawFishScrollbar(Graphics g)
        {
            int total = FishTotal();
            if (total <= FishRowsVisible) return;
            _painter.FillRound(g, _scrollTrack, 3f, Color.FromArgb(120, Theme.Track));
            float thumbH = _scrollTrack.Height * FishRowsVisible / (float)total;
            if (thumbH < 18f) thumbH = 18f;
            int maxScroll = total - FishRowsVisible;
            if (maxScroll < 1) maxScroll = 1;
            float t = _fishScroll / (float)maxScroll;
            float thumbY = _scrollTrack.Top + (_scrollTrack.Height - thumbH) * t;
            bool hot = _hover == "fish:scroll" || _activeSlider == "fish:scroll";
            _painter.FillRound(g, new RectangleF(_scrollTrack.Left, thumbY, _scrollTrack.Width, thumbH),
                3f, hot ? Theme.AccentSoft : Color.FromArgb(200, Theme.Accent));
        }

        private void SyncFishRows()
        {
            if (!_fishRowsDirty) return;
            _fishRowsDirty = false;
            int total = FishTotal();
            string defaultSpecies = _app.Settings.Species;
            for (int slot = 0; slot < FishRowsVisible; slot++)
            {
                int idx = _fishScroll + slot;
                if (idx >= total)
                {
                    _rowName[slot] = "";
                    _rowMeta[slot] = "";
                    _rowAccent[slot] = Theme.TextLow;
                    continue;
                }
                FishRecord r = _app.Settings.RecordAt(idx);
                if (r == null)
                {
                    _rowName[slot] = "";
                    _rowMeta[slot] = "";
                    _rowAccent[slot] = Theme.TextLow;
                    continue;
                }
                SpeciesDef sp = Species.ById(string.IsNullOrEmpty(r.SpeciesId) ? defaultSpecies : r.SpeciesId);
                _rowAccent[slot] = sp.Accent;
                string name = r.Name;
                if (string.IsNullOrEmpty(name)) name = Species.DefaultName(sp, idx);
                _rowName[slot] = name;

                string pers = Settings.OptionName(Settings.PersonalityIds, Settings.PersonalityNames,
                    r.Personality);
                string mv = Settings.OptionName(Settings.MovementIds, Settings.MovementNames, r.Movement);
                string meta = sp.Name + " · " + pers + " · " + mv;
                // 深度 / 区域只在用户设过（非"自由"）时才占位置，行内标签不至于一直很长
                if (!string.IsNullOrEmpty(r.Depth))
                {
                    meta += " · " + Settings.OptionName(Settings.DepthIds, Settings.DepthNames, r.Depth);
                }
                if (!string.IsNullOrEmpty(r.Zone))
                {
                    meta += " · " + Settings.OptionName(Settings.ZoneIds, Settings.ZoneNames, r.Zone);
                }
                _rowMeta[slot] = meta;
            }
        }

        // ------------------------------------------------------------------
        // 鱼只页：编辑区
        // ------------------------------------------------------------------

        private void DrawFishEditor(Graphics g)
        {
            int total = FishTotal();
            bool has = _fishSelect >= 0 && _fishSelect < total;
            if (!has)
            {
                _painter.FillRound(g, _editorCard, 12f, Color.FromArgb(200, 14, 26, 40));
                _painter.StrokeRound(g, _editorCard, 12f, Color.FromArgb(26, 255, 255, 255), 1f);
                float cx = _editorCard.Left + _editorCard.Width * 0.5f;
                float cy = _editorCard.Top + _editorCard.Height * 0.5f;
                _painter.TextCenter(g, "点选上方任意一条鱼开始编辑", Theme.FontRegular(12f),
                    Theme.TextMid, cx, cy - 12f);
                _painter.TextCenter(g, "名字 · 性格 · 颜色偏差 · 游动 / 深度 / 区域偏好 · 群游",
                    Theme.FontRegular(9.5f), Theme.TextLow, cx, cy + 12f);
                return;
            }

            _painter.FillRound(g, _editorCard, 12f, Color.FromArgb(255, 15, 27, 42));
            _painter.StrokeRound(g, _editorCard, 12f, Color.FromArgb(40, Theme.Accent), 1f);

            FishRecord r = _app.Settings.RecordAt(_fishSelect);
            if (r == null) return;
            SpeciesDef sp = Species.ById(string.IsNullOrEmpty(r.SpeciesId)
                ? _app.Settings.Species : r.SpeciesId);

            // ---- 标题行 ----
            string title = "第 " + (_fishSelect + 1).ToString(CultureInfo.InvariantCulture) + " 条 · "
                           + RowDisplayName(_fishSelect);
            _painter.TextIn(g, title, Theme.FontBold(12f), Theme.TextHigh,
                new RectangleF(_edHead.Left, _edHead.Top, _edHead.Width - 96f, _edHead.Height),
                StringAlignment.Near, StringAlignment.Center);
            _painter.TextIn(g, sp.Name, Theme.FontRegular(9.5f), sp.Accent,
                new RectangleF(_edHead.Left + _edHead.Width - 150f, _edHead.Top, 96f, _edHead.Height),
                StringAlignment.Far, StringAlignment.Center);

            bool hotCol = _hover == "fish:collapse" || _focusId == "fish:collapse";
            RectangleF col = _edCollapse;
            _painter.FillRound(g, col, 7f, hotCol ? Theme.CardFillHover : Theme.CardFill);
            _painter.StrokeRound(g, col, 7f, Color.FromArgb(24, 255, 255, 255), 1f);
            _painter.TextCenter(g, "收起", Theme.FontRegular(10f),
                hotCol ? Theme.TextHigh : Theme.TextLow,
                col.Left + col.Width * 0.5f, col.Top + col.Height * 0.5f);

            // ---- 名字 ----
            DrawNameField(g, r);

            // ---- 性格 / 游动 / 深度 / 区域 ----
            DrawCyclePill(g, _edPers, "fish:pers", "性格",
                Settings.OptionName(Settings.PersonalityIds, Settings.PersonalityNames, r.Personality));
            DrawCyclePill(g, _edMove, "fish:move", "游动",
                Settings.OptionName(Settings.MovementIds, Settings.MovementNames, r.Movement));
            DrawCyclePill(g, _edDepth, "fish:depth", "深度",
                Settings.OptionName(Settings.DepthIds, Settings.DepthNames, r.Depth));
            DrawCyclePill(g, _edZone, "fish:zone", "区域",
                Settings.OptionName(Settings.ZoneIds, Settings.ZoneNames, r.Zone));

            // ---- 群游 ----
            bool hotS = _hover == "fish:school";
            bool focS = _focusId == "fish:school";
            if (hotS || focS)
            {
                _painter.FillRound(g, _edSchool, 8f,
                    focS ? Color.FromArgb(190, 22, 38, 56) : Color.FromArgb(150, 20, 34, 50));
            }
            float scy = _edSchool.Top + _edSchool.Height * 0.5f;
            _painter.Text(g, "喜欢群游", Theme.FontRegular(11.5f), Theme.TextHigh,
                _edSchool.Left + 2f, scy - 6f, StringAlignment.Near, StringAlignment.Center);
            _painter.Text(g, r.Schooling ? "会主动跟随附近的鱼" : "更爱独来独往",
                Theme.FontRegular(9f), Theme.TextLow,
                _edSchool.Left + 2f, scy + 8f, StringAlignment.Near, StringAlignment.Center);
            DrawSwitch(g, _edSchool.Right - 42f, scy, r.Schooling, hotS || focS, focS);

            // ---- 颜色偏差 ----
            DrawColorRow(g, r);

            // ---- 重置 ----
            bool hotR = _hover == "fish:reset";
            _painter.FillRound(g, _edReset, 8f, hotR ? Theme.CardFillHover : Theme.CardFill);
            _painter.StrokeRound(g, _edReset, 8f,
                hotR ? Color.FromArgb(120, Theme.Red) : Color.FromArgb(24, 255, 255, 255), 1f);
            _painter.TextCenter(g, "重置此鱼", Theme.FontRegular(10.5f),
                hotR ? Theme.TextHigh : Theme.TextMid,
                _edReset.Left + _edReset.Width * 0.5f, _edReset.Top + _edReset.Height * 0.5f);
        }

        private string RowDisplayName(int index)
        {
            FishRecord r = _app.Settings.RecordAt(index);
            if (r == null) return "";
            if (!string.IsNullOrEmpty(r.Name)) return r.Name;
            SpeciesDef sp = Species.ById(string.IsNullOrEmpty(r.SpeciesId)
                ? _app.Settings.Species : r.SpeciesId);
            return Species.DefaultName(sp, index);
        }

        private void DrawNameField(Graphics g, FishRecord r)
        {
            float cy = _edNameRow.Top + _edNameRow.Height * 0.5f;
            _painter.Text(g, "名字", Theme.FontRegular(10f), Theme.TextMid, _edNameRow.Left, cy,
                StringAlignment.Near, StringAlignment.Center);

            RectangleF fr = _edNameField;
            bool editing = _fishEdit;
            bool hot = _hover == "fish:name";
            bool foc = _focusId == "fish:name";
            _painter.FillRound(g, fr, 8f,
                editing ? Theme.CardFillActive : (hot || foc ? Theme.CardFillHover : Theme.CardFill));
            Color border = editing ? Color.FromArgb(210, Theme.Accent)
                : (foc ? Color.FromArgb(150, Theme.Accent) : Color.FromArgb(38, 255, 255, 255));
            _painter.StrokeRound(g, fr, 8f, border, editing || foc ? 1.3f : 1f);

            Font font = Theme.FontBold(12.5f);
            float textX = fr.Left + 10f;
            string text;
            Color color;
            if (editing)
            {
                text = _fishEditText;
                color = Theme.TextHigh;
                if (text.Length == 0)
                {
                    _painter.Text(g, "输入名字（最多 10 字）", Theme.FontRegular(10f), Theme.TextLow,
                        textX, cy, StringAlignment.Near, StringAlignment.Center);
                }
                else
                {
                    if (_fishEditSelectAll)
                    {
                        float w = g.MeasureString(text, font).Width;
                        _painter.FillRound(g, new RectangleF(textX - 1f, fr.Top + 9f, w + 2f, 16f), 3f,
                            Color.FromArgb(65, Theme.Accent));
                    }
                    _painter.Text(g, text, font, color, textX, cy, StringAlignment.Near,
                        StringAlignment.Center);
                }
                if (((int)(_anim * 2.2f) & 1) == 0)
                {
                    float w = text.Length > 0 ? g.MeasureString(text, font).Width : 0f;
                    float caretX = textX + w + 1f;
                    _painter.Line(g, caretX, fr.Top + 9f, caretX, fr.Bottom - 9f, Theme.Accent, 1.4f);
                }
            }
            else
            {
                bool custom = !string.IsNullOrEmpty(r.Name);
                text = custom ? r.Name : RowDisplayName(_fishSelect);
                color = custom ? Theme.TextHigh : Theme.TextLow;
                _painter.TextIn(g, text, font, color,
                    new RectangleF(textX, fr.Top, fr.Width - 20f, fr.Height),
                    StringAlignment.Near, StringAlignment.Center);
            }

            bool hotD = _hover == "fish:nameDice" || _focusId == "fish:nameDice";
            RectangleF dr = _edNameDice;
            _painter.FillRound(g, dr, 8f, hotD ? Theme.CardFillHover : Theme.CardFill);
            _painter.StrokeRound(g, dr, 8f,
                hotD ? Color.FromArgb(130, Theme.Accent) : Color.FromArgb(24, 255, 255, 255), 1f);
            _painter.TextCenter(g, "随机名", Theme.FontRegular(10f),
                hotD ? Theme.TextHigh : Theme.TextMid,
                dr.Left + dr.Width * 0.5f, dr.Top + dr.Height * 0.5f);
        }

        private void DrawCyclePill(Graphics g, RectangleF r, string id, string label, string value)
        {
            bool hot = _hover == id;
            bool foc = _focusId == id;
            _painter.FillRound(g, r, 8f, hot || foc ? Theme.CardFillHover : Theme.CardFill);
            _painter.StrokeRound(g, r, 8f,
                foc ? Color.FromArgb(150, Theme.Accent) : Color.FromArgb(26, 255, 255, 255), 1f);

            float cy = r.Top + r.Height * 0.5f;
            _painter.Text(g, label, Theme.FontRegular(9.5f), Theme.TextLow, r.Left + 9f, cy,
                StringAlignment.Near, StringAlignment.Center);
            _painter.TextIn(g, value, Theme.FontRegular(11.5f), Theme.TextHigh,
                new RectangleF(r.Left + 40f, r.Top, r.Width - 40f - 18f, r.Height),
                StringAlignment.Far, StringAlignment.Center);

            float ax = r.Right - 13f;
            Color ch = hot ? Theme.Accent : Color.FromArgb(180, Theme.TextLow);
            _painter.Line(g, ax, cy - 3.2f, ax + 3.4f, cy, ch, 1.3f);
            _painter.Line(g, ax + 3.4f, cy, ax, cy + 3.2f, ch, 1.3f);
        }

        private void DrawColorRow(Graphics g, FishRecord r)
        {
            float cy = _edColor.Top + _edColor.Height * 0.5f;
            bool hot = _hover == "fish:color" || _activeSlider == "fish:color" || _focusId == "fish:color";
            _painter.Text(g, "颜色偏差", Theme.FontRegular(10f), hot ? Theme.TextHigh : Theme.TextMid,
                _edColor.Left, cy, StringAlignment.Near, StringAlignment.Center);

            float v = r.ColorShift;
            if (v < -1f) v = -1f;
            if (v > 1f) v = 1f;
            float t01 = Mathf.Clamp01((v + 1f) * 0.5f);

            RectangleF track = _edColorTrack;
            float left = track.Left;
            float right = track.Right;
            _painter.FillRound(g, new RectangleF(left, cy - 2f, right - left, 4f), 2f, Theme.Track);
            // 中点（原色）刻度
            float midX = left + (right - left) * 0.5f;
            _painter.Line(g, midX, cy - 4f, midX, cy + 4f, Color.FromArgb(110, Theme.TextLow), 1f);
            float knobX = left + (right - left) * t01;
            if (knobX > left + 0.5f)
            {
                _painter.FillRound(g, new RectangleF(left, cy - 2f, knobX - left, 4f), 2f,
                    Color.FromArgb(210, v < 0f ? Theme.Accent : Theme.Magenta));
            }
            if (hot) _painter.Dot(g, knobX, cy, 10f, Color.FromArgb(38, Theme.Accent));
            _painter.Dot(g, knobX, cy, 6.5f, hot ? Theme.AccentSoft : Theme.Accent);
            _painter.Dot(g, knobX, cy, 3f, Theme.InkDeep);

            string val = "原色";
            if (v < -0.0001f) val = "偏冷 " + v.ToString("0.0", CultureInfo.InvariantCulture);
            else if (v > 0.0001f) val = "偏暖 +" + v.ToString("0.0", CultureInfo.InvariantCulture);
            _painter.TextRight(g, val, Theme.FontRegular(9.5f), Theme.TextMid,
                _edColor.Right, cy);
        }

        // ------------------------------------------------------------------
        // 鱼只页：底部概况卡
        // ------------------------------------------------------------------

        private void DrawStatusCard(Graphics g)
        {
            if (!_statusVisible)
            {
                _painter.TextCenter(g, "档案改动即时生效并自动保存",
                    Theme.FontRegular(9.5f), Theme.TextLow,
                    PanelWidth * 0.5f, ButtonTop - 22f);
                return;
            }
            _painter.FillRound(g, _statusCard, 10f, Color.FromArgb(190, 13, 24, 38));
            _painter.StrokeRound(g, _statusCard, 10f, Color.FromArgb(26, 255, 255, 255), 1f);

            float x = _statusCard.Left + 12f;
            float y = _statusCard.Top + 14f;
            _painter.Dot(g, x + 2f, y + 2f, 2.6f, Theme.Accent);
            _painter.Text(g, _capLine, Theme.FontRegular(9.5f), Theme.TextMid, x + 12f, y,
                StringAlignment.Near, StringAlignment.Center);
            y += 20f;
            _painter.Dot(g, x + 2f, y + 2f, 2.6f, Theme.Magenta);
            _painter.Text(g, _mixedLine, Theme.FontRegular(9.5f), Theme.TextMid, x + 12f, y,
                StringAlignment.Near, StringAlignment.Center);
            y += 20f;
            _painter.Dot(g, x + 2f, y + 2f, 2.6f, Theme.Amber);
            _painter.Text(g, "档案改动即时生效并自动保存 · 名字可用 Ctrl+V 粘贴",
                Theme.FontRegular(9.5f), Theme.TextLow, x + 12f, y,
                StringAlignment.Near, StringAlignment.Center);
        }

        // ------------------------------------------------------------------
        // 整体页：统一设置所有鱼
        // ------------------------------------------------------------------

        private void DrawAllPage(Graphics g)
        {
            _painter.FillRound(g, _allCard, 12f, Color.FromArgb(255, 15, 27, 42));
            _painter.StrokeRound(g, _allCard, 12f, Color.FromArgb(40, Theme.Accent), 1f);

            float headY = _allCard.Top + 24f;
            _painter.Text(g, "统一设置所有鱼", Theme.FontBold(13f), Theme.TextHigh,
                _allCard.Left + 14f, headY, StringAlignment.Near, StringAlignment.Center);
            _painter.Text(g, "点行循环取值 · 6 项一起写入全部鱼", Theme.FontRegular(9.5f),
                Theme.TextLow, _allCard.Left + 14f, headY + 19f,
                StringAlignment.Near, StringAlignment.Center);
            _painter.TextRight(g, "当前 " + AllFishCount().ToString(CultureInfo.InvariantCulture) + " 条",
                Theme.FontRegular(9.5f), Theme.TextLow, _allCard.Right - 14f, headY);
            _painter.Line(g, _allCard.Left + 14f, _allCard.Top + 56f, _allCard.Right - 14f,
                _allCard.Top + 56f, Color.FromArgb(28, 255, 255, 255), 1f);

            for (int i = 0; i < 6; i++) DrawAllRow(g, i);

            DrawAllTip(g);
        }

        private void DrawAllRow(Graphics g, int row)
        {
            RectangleF r = _allRows[row];
            string id = AllRowId(row);
            bool hot = _hover == id;
            bool foc = _focusId == id;
            _painter.FillRound(g, r, 8f, hot ? Theme.CardFillHover : Theme.CardFill);
            _painter.StrokeRound(g, r, 8f,
                foc ? Color.FromArgb(150, Theme.Accent) : Color.FromArgb(24, 255, 255, 255), 1f);

            float cy = r.Top + r.Height * 0.5f;
            _painter.Text(g, AllRowTitle(row), Theme.FontRegular(10.5f), Theme.TextMid,
                r.Left + 12f, cy, StringAlignment.Near, StringAlignment.Center);

            if (row == 4)
            {
                bool mixed = _allMixed[4] && !_allTouched[4];
                string txt = mixed ? "多种" : (_allSchool ? "开" : "关");
                _painter.TextRight(g, txt, Theme.FontRegular(11.5f),
                    mixed ? Theme.Amber : Theme.TextHigh, r.Right - 58f, cy);
                DrawSwitch(g, r.Right - 52f, cy, _allSchool, hot, foc);
            }
            else if (row == 5)
            {
                bool mixed = _allMixed[5] && !_allTouched[5];
                string txt = mixed ? "多种" : FormatAllColor(_allColorShift);
                _painter.TextRight(g, txt, Theme.FontRegular(11.5f),
                    mixed ? Theme.Amber : Theme.TextHigh, _allColorMinus.Left - 10f, cy);
                DrawAllMiniButton(g, "all:colorMinus", "−", _allColorMinus);
                DrawAllMiniButton(g, "all:colorPlus", "＋", _allColorPlus);
            }
            else
            {
                bool mixed = _allMixed[row] && !_allTouched[row];
                _painter.TextIn(g, AllChoiceText(row), Theme.FontRegular(11.5f),
                    mixed ? Theme.Amber : Theme.TextHigh,
                    new RectangleF(r.Left + 96f, r.Top, r.Width - 96f - 24f, r.Height),
                    StringAlignment.Far, StringAlignment.Center);
                float ax = r.Right - 16f;
                Color ch = (hot || foc) ? Theme.Accent : Color.FromArgb(150, Theme.TextLow);
                _painter.Line(g, ax, cy - 3.2f, ax + 3.4f, cy, ch, 1.3f);
                _painter.Line(g, ax + 3.4f, cy, ax, cy + 3.2f, ch, 1.3f);
            }
        }

        private void DrawAllMiniButton(Graphics g, string id, string glyph, RectangleF r)
        {
            bool hot = _hover == id;
            bool foc = _focusId == id;
            _painter.FillRound(g, r, 6f, (hot || foc) ? Theme.CardFillHover : Theme.CardFillActive);
            _painter.StrokeRound(g, r, 6f,
                foc ? Color.FromArgb(150, Theme.Accent) : Color.FromArgb(24, 255, 255, 255), 1f);
            _painter.TextCenter(g, glyph, Theme.FontBold(13f),
                (hot || foc) ? Theme.Accent : Theme.TextHigh,
                r.Left + r.Width * 0.5f, r.Top + r.Height * 0.5f);
        }

        private void DrawAllTip(Graphics g)
        {
            _painter.FillRound(g, _allTipCard, 10f, Color.FromArgb(190, 13, 24, 38));
            _painter.StrokeRound(g, _allTipCard, 10f, Color.FromArgb(26, 255, 255, 255), 1f);

            float x = _allTipCard.Left + 12f;
            float y = _allTipCard.Top + 16f;
            int n = AllFishCount();
            string[] lines = new string[3];
            lines[0] = n > 0
                ? "应用到所有鱼：写回全部 " + n.ToString(CultureInfo.InvariantCulture) + " 条并自动保存"
                : "还没有鱼：先到「鱼群」页把数量调大";
            lines[1] = "全部随机：只随机这 6 项，不改名字与鱼种";
            lines[2] = "恢复随种：6 项归零，由鱼种默认决定";
            Color[] dots = new Color[] { Theme.Accent, Theme.Magenta, Theme.Amber };
            for (int i = 0; i < 3; i++)
            {
                _painter.Dot(g, x + 2f, y + 2f, 2.6f, dots[i]);
                _painter.Text(g, lines[i], Theme.FontRegular(9.5f), Theme.TextMid, x + 12f, y,
                    StringAlignment.Near, StringAlignment.Center);
                y += 22f;
            }
        }

        private void DrawAllButtons(Graphics g)
        {
            float bw = (_buttonRow.Width - 16f) / 3f;
            bool on = AllFishCount() > 0;
            DrawAllButton(g, "btn:all:apply", "应用到所有鱼", on, true,
                new RectangleF(_buttonRow.Left, _buttonRow.Top, bw, ButtonH));
            DrawAllButton(g, "btn:all:random", "全部随机", on, false,
                new RectangleF(_buttonRow.Left + bw + 8f, _buttonRow.Top, bw, ButtonH));
            DrawAllButton(g, "btn:all:reset", "恢复随种", on, false,
                new RectangleF(_buttonRow.Left + (bw + 8f) * 2f, _buttonRow.Top, bw, ButtonH));
        }

        private void DrawAllButton(Graphics g, string id, string text, bool enabled, bool primary, RectangleF r)
        {
            bool hot = enabled && _hover == id;
            bool foc = enabled && _focusId == id;
            Color fill;
            if (!enabled) fill = Color.FromArgb(12, 255, 255, 255);
            else if (primary) fill = Color.FromArgb(46, Theme.Accent);
            else fill = (hot || foc) ? Theme.CardFillHover : Theme.CardFill;
            _painter.FillRound(g, r, 9f, fill);
            Color stroke;
            if (!enabled) stroke = Color.FromArgb(14, 255, 255, 255);
            else if (primary) stroke = Color.FromArgb(140, Theme.Accent);
            else stroke = foc ? Color.FromArgb(140, Theme.Accent) : Color.FromArgb(24, 255, 255, 255);
            _painter.StrokeRound(g, r, 9f, stroke, foc ? 1.3f : 1f);
            Color tc;
            if (!enabled) tc = Theme.TextLow;
            else if (primary) tc = Theme.Accent;
            else tc = (hot || foc) ? Theme.TextHigh : Theme.TextMid;
            _painter.TextCenter(g, text, Theme.FontRegular(11.5f), tc,
                r.Left + r.Width * 0.5f, r.Top + r.Height * 0.5f);
        }

        private static string AllRowTitle(int row)
        {
            switch (row)
            {
                case 0: return "性格";
                case 1: return "游动";
                case 2: return "深度";
                case 3: return "区域";
                case 4: return "群游";
                default: return "颜色偏差";
            }
        }

        private string AllChoiceText(int row)
        {
            if (_allMixed[row] && !_allTouched[row]) return "多种";
            switch (row)
            {
                case 0: return Settings.PersonalityNames[_allPers];
                case 1: return Settings.MovementNames[_allMove];
                case 2: return Settings.DepthNames[_allDepth];
                case 3: return Settings.ZoneNames[_allZone];
                default: return "";
            }
        }

        // ------------------------------------------------------------------
        // 命中与鼠标
        // ------------------------------------------------------------------

        private Item FindItem(string id)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Id == id) return _items[i];
            }
            return null;
        }

        private string HitTest(Point p)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Rect.Contains(p)) return _items[i].Id;
            }
            return "";
        }

        private bool IsStepperEnabled(string id)
        {
            if (id == "count:-") return _app.Settings.FishCount > Settings.MinFishCount;
            if (id == "count:+") return _app.Settings.FishCount < ActiveCap();
            return true;
        }

        private void SetCursorFor(string hit)
        {
            if (hit == "count:field" || hit == "fish:name") { Cursor = Cursors.IBeam; return; }
            if (hit == "speed" || hit == "opacity" || hit == "fish:color") { Cursor = Cursors.SizeWE; return; }
            if (hit == "fish:scroll") { Cursor = Cursors.SizeNS; return; }
            if (hit == "count:-" || hit == "count:+")
            {
                Cursor = IsStepperEnabled(hit) ? Cursors.Hand : Cursors.Default;
                return;
            }
            if (hit.Length > 0) { Cursor = Cursors.Hand; return; }
            Cursor = Cursors.Default;
        }

        private void UpdateHover(Point p)
        {
            string hit = HitTest(p);
            if (hit != _hover)
            {
                _hover = hit;
                SetCursorFor(hit);
                _dirty = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point p = ToLogical(e.Location);
            UpdateHover(p);
            if (_activeSlider == "speed" || _activeSlider == "opacity")
            {
                ApplySliderFromX(_activeSlider, p.X);
            }
            else if (_activeSlider == "fish:color")
            {
                ApplyFishColorFromX(p.X);
            }
            else if (_activeSlider == "fish:scroll")
            {
                ScrollFromY(p.Y);
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_activeSlider.Length == 0 && _pressedId.Length == 0)
            {
                if (_hover.Length > 0) { _hover = ""; _dirty = true; }
                Cursor = Cursors.Default;
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                base.OnMouseDown(e);
                return;
            }

            Point p = ToLogical(e.Location);
            string hit = HitTest(p);

            if (_countEdit && hit != "count:field") CommitCountEdit(false);
            if (_fishEdit && hit != "fish:name") CommitFishEdit();
            if (_tab == 1 && _fishSelect >= 0 && hit.Length == 0) { /* 点空白不收起，避免误触 */ }

            if (hit == "count:field")
            {
                _focusId = "count";
                BeginCountEdit();
                base.OnMouseDown(e);
                return;
            }
            if (hit == "fish:name")
            {
                _focusId = "fish:name";
                BeginFishEdit();
                base.OnMouseDown(e);
                return;
            }
            if (hit == "speed" || hit == "opacity")
            {
                _focusId = hit;
                _activeSlider = hit;
                Capture = true;
                ApplySliderFromX(hit, p.X);
                base.OnMouseDown(e);
                return;
            }
            if (hit == "fish:color")
            {
                _focusId = "fish:color";
                _activeSlider = hit;
                Capture = true;
                ApplyFishColorFromX(p.X);
                base.OnMouseDown(e);
                return;
            }
            if (hit == "fish:scroll")
            {
                _focusId = "fish:list";
                _activeSlider = hit;
                Capture = true;
                ScrollFromY(p.Y);
                base.OnMouseDown(e);
                return;
            }
            if (hit == "count:-" || hit == "count:+")
            {
                _focusId = "count";
                _pressedId = hit;
                _holdTime = 0f;
                _repeatAcc = 0f;
                Capture = true;
                StepCount(hit == "count:-" ? -1 : 1, true);
                base.OnMouseDown(e);
                return;
            }
            if (hit.Length > 0)
            {
                _focusId = FocusIdFor(hit);
                if (_focusId == "species" && hit.StartsWith("species:", StringComparison.Ordinal))
                {
                    _speciesFocus = Species.IndexOf(hit.Substring(8));
                }
                if (_focusId == "displays")
                {
                    int at = hit.IndexOf(':');
                    if (at >= 0) int.TryParse(hit.Substring(at + 1), out _dispFocus);
                }
                _dirty = true;
                ActivateHit(hit);
            }
            else
            {
                if (_focusId.Length > 0) { _focusId = ""; _dirty = true; }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_activeSlider.Length > 0)
            {
                bool needTouch = _activeSlider != "fish:color";
                _activeSlider = "";
                if (needTouch) _app.TouchSettings();
                _dirty = true;
            }
            if (_pressedId.Length > 0)
            {
                _pressedId = "";
                _dirty = true;
            }
            Capture = false;
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Point p = ToLogical(e.Location);
            string hit = HitTest(p);
            if (hit == "speed")
            {
                NudgeSpeed(e.Delta > 0 ? 0.05 : -0.05);
                return;
            }
            if (hit == "opacity")
            {
                NudgeOpacity(e.Delta > 0 ? 0.01 : -0.01);
                return;
            }
            if (hit == "count:field" || hit == "count:-" || hit == "count:+")
            {
                StepCount(e.Delta > 0 ? 1 : -1, true);
                return;
            }
            if (_tab == 1 && _listRect.Contains(p))
            {
                ScrollFish(e.Delta > 0 ? -1 : 1);
                return;
            }
            if (_tab == 1 && _editorCard.Contains(p) && _fishSelect >= 0)
            {
                CycleTraitAt(p);
                return;
            }
            base.OnMouseWheel(e);
        }

        /// <summary>在编辑区滚轮时，按指针所在行切换该条鱼的性格 / 游动等选项（快速试玩）。</summary>
        private void CycleTraitAt(Point p)
        {
            if (_edPers.Contains(p)) { CycleTrait("pers", 1); return; }
            if (_edMove.Contains(p)) { CycleTrait("move", 1); return; }
            if (_edDepth.Contains(p)) { CycleTrait("depth", 1); return; }
            if (_edZone.Contains(p)) { CycleTrait("zone", 1); return; }
        }

        private void ApplySliderFromX(string id, int mouseX)
        {
            Item it = FindItem(id);
            if (it == null) return;
            float width = Math.Max(1f, it.Track.Width);
            float t = Mathf.Clamp01((mouseX - it.Track.Left) / width);

            if (id == "speed")
            {
                // 0.05 一格，共 76 格
                int steps = (int)Math.Round(t * 76.0);
                double v = Settings.MinSpeedScale + steps * 0.05;
                ApplySpeed(v);
            }
            else
            {
                int pct = (int)Math.Round((0.35 + t * 0.65) * 100.0);
                ApplyOpacity(pct / 100.0);
            }
        }

        private void ApplySpeed(double v)
        {
            if (v < Settings.MinSpeedScale) v = Settings.MinSpeedScale;
            if (v > Settings.MaxSpeedScale) v = Settings.MaxSpeedScale;
            v = Math.Round(v, 2);
            if (Math.Abs(_app.Settings.SpeedScale - v) < 0.0001) return;
            _app.SetSpeedScale(v);
            _dirty = true;
        }

        private void NudgeSpeed(double delta)
        {
            ApplySpeed(_app.Settings.SpeedScale + delta);
        }

        private void ApplyOpacity(double v)
        {
            if (v < 0.35) v = 0.35;
            if (v > 1.0) v = 1.0;
            v = Math.Round(v, 2);
            if (Math.Abs(_app.Settings.Opacity - v) < 0.0001) return;
            _app.SetOpacity(v);
            _dirty = true;
        }

        private void NudgeOpacity(double delta)
        {
            ApplyOpacity(_app.Settings.Opacity + delta);
        }

        private void ApplyFishColorFromX(int mouseX)
        {
            if (_fishSelect < 0) return;
            FishRecord r = _app.Settings.RecordAt(_fishSelect);
            if (r == null) return;
            float left = _edColorTrack.Left;
            float width = Math.Max(1f, _edColorTrack.Width);
            float t = Mathf.Clamp01((mouseX - left) / width);
            float v = (float)Math.Round(t * 20f - 10f) / 10f;
            if (v < -1f) v = -1f;
            if (v > 1f) v = 1f;
            if (Math.Abs(r.ColorShift - v) < 0.0001f) return;
            r.ColorShift = v;
            _app.ApplyFishTraits();
            _dirty = true;
        }

        private void ScrollFromY(int mouseY)
        {
            int total = FishTotal();
            int maxScroll = total - FishRowsVisible;
            if (maxScroll < 1) return;
            float thumbH = _scrollTrack.Height * FishRowsVisible / (float)total;
            if (thumbH < 18f) thumbH = 18f;
            float space = _scrollTrack.Height - thumbH;
            if (space < 1f) space = 1f;
            float t = Mathf.Clamp01((mouseY - _scrollTrack.Top - thumbH * 0.5f) / space);
            int target = (int)Math.Round(t * maxScroll);
            if (target < 0) target = 0;
            if (target > maxScroll) target = maxScroll;
            if (target != _fishScroll) SetFishScroll(target);
        }

        private void SetFishScroll(int value)
        {
            int total = FishTotal();
            int maxScroll = total - FishRowsVisible;
            if (maxScroll < 0) maxScroll = 0;
            if (value < 0) value = 0;
            if (value > maxScroll) value = maxScroll;
            if (value == _fishScroll) return;
            _fishScroll = value;
            _fishRowsDirty = true;
            BuildLayout();
            _dirty = true;
        }

        private void ScrollFish(int deltaRows)
        {
            SetFishScroll(_fishScroll + deltaRows);
        }

        private void ClampScroll()
        {
            int total = FishTotal();
            int maxScroll = total - FishRowsVisible;
            if (maxScroll < 0) maxScroll = 0;
            if (_fishScroll < 0) _fishScroll = 0;
            if (_fishScroll > maxScroll)
            {
                _fishScroll = maxScroll;
                _fishRowsDirty = true;
            }
        }

        private void ClampFishSelection()
        {
            int total = FishTotal();
            if (_fishSelect >= total) _fishSelect = total - 1;
            if (_fishSelect < -1) _fishSelect = -1;
        }

        private void EnsureFishVisible(int index)
        {
            int total = FishTotal();
            if (total <= 0) return;
            if (index < _fishScroll) _fishScroll = index;
            else if (index >= _fishScroll + FishRowsVisible) _fishScroll = index - FishRowsVisible + 1;
            ClampScroll();
            _fishRowsDirty = true;
        }

        // ------------------------------------------------------------------
        // 数量
        // ------------------------------------------------------------------

        private void BeginCountEdit()
        {
            if (!_countEdit)
            {
                _countEdit = true;
                _countText = _shownCountText;
                _countErrTimer = 0f;
            }
            _editSelectAll = true;
            _dirty = true;
        }

        private void BeginCountEditWithDigit(int digit)
        {
            if (!_countEdit)
            {
                _countEdit = true;
                _countText = "";
                _countErrTimer = 0f;
            }
            _editSelectAll = false;
            _countText = digit.ToString(CultureInfo.InvariantCulture);
            _dirty = true;
        }

        private void TypeDigit(int digit)
        {
            if (!_countEdit) BeginCountEdit();
            if (_editSelectAll)
            {
                _countText = digit.ToString(CultureInfo.InvariantCulture);
                _editSelectAll = false;
            }
            else
            {
                if (_countText.Length >= 2) return;    // 最多两位，上限封顶
                _countText += digit.ToString(CultureInfo.InvariantCulture);
            }
            _dirty = true;
        }

        private void BackspaceCount()
        {
            if (!_countEdit) return;
            if (_editSelectAll) { _countText = ""; _editSelectAll = false; }
            else if (_countText.Length > 0) _countText = _countText.Substring(0, _countText.Length - 1);
            _dirty = true;
        }

        /// <summary>编辑中按 ↑/↓：只改文本，回车才生效。</summary>
        private void StepEditCount(int delta)
        {
            int n;
            if (!int.TryParse(_countText, out n)) n = _app.Settings.FishCount;
            n += delta;
            if (n < Settings.MinFishCount) n = Settings.MinFishCount;
            int cap = ActiveCap();
            if (n > cap) n = cap;
            _countText = n.ToString(CultureInfo.InvariantCulture);
            _editSelectAll = false;
            _dirty = true;
        }

        private void CommitCountEdit(bool forceHint)
        {
            if (!_countEdit) return;
            _countEdit = false;
            _editSelectAll = false;

            int cap = ActiveCap();
            int n;
            if (!int.TryParse(_countText, out n))
            {
                FlashHint("请输入 " + Settings.MinFishCount + "–" + cap + " 的整数", 2.0f);
                _countErrTimer = 1.6f;
                n = _app.Settings.FishCount;
            }
            else
            {
                int c = n;
                if (c < Settings.MinFishCount) c = Settings.MinFishCount;
                if (c > cap) c = cap;
                if (c != n)
                {
                    FlashHint("每屏最多 " + Settings.MaxFishPerDisplay + " 条，" + ActiveDisplayCount()
                              + " 屏上限 " + cap + " 条，已修正为 " + c, 2.6f);
                    _countErrTimer = 1.6f;
                }
                else if (forceHint && n == _app.Settings.FishCount)
                {
                    // 输入没变化：不打扰，只做一次静默收拢
                }
                n = c;
            }

            _countText = n.ToString(CultureInfo.InvariantCulture);
            _app.SetFishCount(n);
            _shownCount = -1;          // 下一帧重新同步缓存文本
            _fishRowsDirty = true;
            _dirty = true;
            SetCursorFor(_hover);
        }

        private void CancelCountEdit()
        {
            if (!_countEdit) return;
            _countEdit = false;
            _editSelectAll = false;
            _countErrTimer = 0f;
            _countText = _shownCountText;
            _dirty = true;
        }

        private void StepCount(int delta, bool flash)
        {
            int old = _app.Settings.FishCount;
            int cap = ActiveCap();
            int n = old + delta;
            if (n < Settings.MinFishCount) n = Settings.MinFishCount;
            if (n > cap) n = cap;

            _app.SetFishCount(n);
            if (flash && n == old)
            {
                if (n <= Settings.MinFishCount) FlashHint("数量最少 1 条", 1.4f);
                else if (n >= cap) FlashHint("当前 " + ActiveDisplayCount() + " 屏，上限 " + cap + " 条", 1.8f);
            }
            _fishRowsDirty = true;
            _dirty = true;
            SetCursorFor(_hover);
        }

        private void FlashHint(string text, float seconds)
        {
            _hintText = text;
            _hintTimer = seconds;
            _dirty = true;
        }

        // ------------------------------------------------------------------
        // 鱼只：名字编辑 / 特质
        // ------------------------------------------------------------------

        private FishRecord SelectedRecord()
        {
            if (_fishSelect < 0 || _fishSelect >= FishTotal()) return null;
            return _app.Settings.RecordAt(_fishSelect);
        }

        private void BeginFishEdit()
        {
            FishRecord r = SelectedRecord();
            if (r == null) return;
            if (_countEdit) CommitCountEdit(false);
            _fishEdit = true;
            _fishEditText = r.Name;
            if (_fishEditText == null) _fishEditText = "";
            _fishEditSelectAll = true;
            _focusId = "fish:name";
            _dirty = true;
        }

        private void AppendFishName(char c)
        {
            if (!_fishEdit) return;
            if (_fishEditSelectAll) { _fishEditText = ""; _fishEditSelectAll = false; }
            if (_fishEditText.Length >= 10) return;
            _fishEditText += c;
            _dirty = true;
        }

        private void BackspaceFishName()
        {
            if (!_fishEdit) return;
            if (_fishEditSelectAll) { _fishEditText = ""; _fishEditSelectAll = false; }
            else if (_fishEditText.Length > 0)
            {
                _fishEditText = _fishEditText.Substring(0, _fishEditText.Length - 1);
            }
            _dirty = true;
        }

        private void PasteFishName()
        {
            if (!_fishEdit) return;
            try
            {
                string s = Clipboard.GetText();
                if (string.IsNullOrEmpty(s)) return;
                s = s.Replace("\r", " ").Replace("\n", " ").Trim();
                if (s.Length == 0) return;
                if (_fishEditSelectAll) { _fishEditText = ""; _fishEditSelectAll = false; }
                _fishEditText = Settings.TrimName(_fishEditText + s);
                _dirty = true;
            }
            catch (Exception ex)
            {
                Log.Write("[panel] 粘贴名字失败 " + ex.Message);
            }
        }

        private void CommitFishEdit()
        {
            if (!_fishEdit) return;
            _fishEdit = false;
            _fishEditSelectAll = false;
            FishRecord r = SelectedRecord();
            if (r != null)
            {
                string name = Settings.TrimName(_fishEditText);
                if (r.Name != name)
                {
                    r.Name = name;
                    _app.ApplyFishTraits();
                    _fishRowsDirty = true;
                    FlashHint(name.Length > 0
                        ? "第 " + (_fishSelect + 1) + " 条鱼改名为 " + name
                        : "已恢复第 " + (_fishSelect + 1) + " 条鱼的默认名", 2.2f);
                }
            }
            _dirty = true;
        }

        private void CancelFishEdit()
        {
            if (!_fishEdit) return;
            _fishEdit = false;
            _fishEditSelectAll = false;
            _dirty = true;
        }

        private void RandomFishName()
        {
            FishRecord r = SelectedRecord();
            if (r == null) return;
            string sp = string.IsNullOrEmpty(r.SpeciesId) ? _app.Settings.Species : r.SpeciesId;
            r.Name = Settings.TrimName(Species.DefaultName(sp, _rnd.Next(0, 12)));
            if (r.Name.Length == 0) r.Name = "小鱼";
            _app.ApplyFishTraits();
            _fishRowsDirty = true;
            _dirty = true;
            FlashHint("已换名为 " + r.Name, 1.8f);
        }

        private static string StepOption(string[] ids, string current, int dir)
        {
            if (dir >= 0) return Settings.NextOption(ids, current);
            int at = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == current) { at = i; break; }
            }
            at--;
            if (at < 0) at = ids.Length - 1;
            return ids[at];
        }

        private void CycleTrait(string which, int dir)
        {
            FishRecord r = SelectedRecord();
            if (r == null) return;
            if (which == "pers") r.Personality = StepOption(Settings.PersonalityIds, r.Personality, dir);
            else if (which == "move") r.Movement = StepOption(Settings.MovementIds, r.Movement, dir);
            else if (which == "depth") r.Depth = StepOption(Settings.DepthIds, r.Depth, dir);
            else if (which == "zone") r.Zone = StepOption(Settings.ZoneIds, r.Zone, dir);
            else return;
            _app.ApplyFishTraits();
            _fishRowsDirty = true;
            _dirty = true;
        }

        private void ToggleSchooling()
        {
            FishRecord r = SelectedRecord();
            if (r == null) return;
            r.Schooling = !r.Schooling;
            _app.ApplyFishTraits();
            _fishRowsDirty = true;
            _dirty = true;
        }

        private void ResetFish()
        {
            FishRecord r = SelectedRecord();
            if (r == null) return;
            if (_fishEdit) CancelFishEdit();
            r.Name = "";
            r.Personality = "";
            r.Movement = "";
            r.Depth = "";
            r.Zone = "";
            r.Schooling = true;
            r.ColorShift = 0f;
            _app.ApplyFishTraits();
            _fishRowsDirty = true;
            _dirty = true;
            FlashHint("已重置第 " + (_fishSelect + 1) + " 条鱼", 2.0f);
        }

        private void SelectFish(int index)
        {
            int total = FishTotal();
            if (total <= 0) return;
            if (index < 0) index = 0;
            if (index >= total) index = total - 1;
            if (_fishEdit) CommitFishEdit();
            if (_fishSelect != index)
            {
                _fishSelect = index;
            }
            EnsureFishVisible(index);
            _focusId = "fish:list";
            BuildLayout();
            _dirty = true;
        }

        private void RandomizeFishTraits()
        {
            try
            {
                _app.RandomizeFishTraits();
            }
            catch (Exception ex)
            {
                Log.Write("[panel] 随机鱼只失败 " + ex.Message);
                FlashHint("随机生成失败，请看日志", 2.0f);
                return;
            }
            _fishRowsDirty = true;
            ClampFishSelection();
            BuildLayout();
            _dirty = true;
            FlashHint("已随机生成 " + FishTotal() + " 条鱼只档案", 2.2f);
        }

        // ------------------------------------------------------------------
        // 显示器 / 混养 / 页面切换
        // ------------------------------------------------------------------

        private void ToggleDisplay(int index)
        {
            if (index < 0 || index >= _displays.Count) return;
            List<string> sel = new List<string>(_displays.Count);
            for (int i = 0; i < _displays.Count; i++)
            {
                if (IsDisplaySelected(_displays[i].Device)) sel.Add(_displays[i].Device);
            }
            string dev = _displays[index].Device;
            if (sel.Contains(dev))
            {
                if (sel.Count <= 1)
                {
                    FlashHint("至少保留一块屏幕", 2.0f);
                    return;
                }
                sel.Remove(dev);
            }
            else
            {
                sel.Add(dev);
            }
            List<string> ordered = new List<string>(sel.Count);
            for (int i = 0; i < _displays.Count; i++)
            {
                if (sel.Contains(_displays[i].Device)) ordered.Add(_displays[i].Device);
            }
            try
            {
                _app.SetDisplayRange(ordered);
            }
            catch (Exception ex)
            {
                Log.Write("[panel] SetDisplayRange 失败 " + ex.Message);
                FlashHint("设置游动范围失败，请看日志", 2.2f);
                return;
            }
            ClampFishCountToCap();
            _dispFocus = index;
            BuildLayout();
            _dirty = true;
        }

        private void ClampFishCountToCap()
        {
            int cap = ActiveCap();
            if (_app.Settings.FishCount > cap)
            {
                _app.SetFishCount(cap);
                FlashHint("屏幕减少，鱼群上限 " + cap + " 条", 2.6f);
            }
        }

        private void ToggleMixed()
        {
            Settings st = _app.Settings;
            st.MixedSpecies = !st.MixedSpecies;
            if (st.MixedSpecies)
            {
                // 开混养时默认铺满鱼种池（Settings 约定：空列表 = 全部鱼种），
                // 用户再点卡片做减法；只留 1 种的话开关看着像没生效。
                if (st.SpeciesPool == null || st.SpeciesPool.Count < 2) st.SpeciesPool = new List<string>();
            }
            _app.ApplySettings();
            _fishRowsDirty = true;
            _dirty = true;
            FlashHint(st.MixedSpecies
                ? "混养已开启：已选 " + CurrentSpeciesSelection().Count.ToString(CultureInfo.InvariantCulture)
                  + " 种，点卡片可增减"
                : "已关闭混养：回到单一鱼种",
                2.4f);
        }

        private void TogglePoolSpecies(string id)
        {
            Settings st = _app.Settings;
            List<string> cur = CurrentSpeciesSelection();
            bool had = cur.Contains(id);
            if (had)
            {
                if (cur.Count <= 1)
                {
                    FlashHint("混养至少保留一种鱼", 2.0f);
                    return;
                }
                cur.Remove(id);
            }
            else
            {
                cur.Add(id);
            }
            List<string> ordered = new List<string>(cur.Count);
            for (int i = 0; i < Species.All.Length; i++)
            {
                if (cur.Contains(Species.All[i].Id)) ordered.Add(Species.All[i].Id);
            }
            // Settings 约定：空列表 = 全部鱼种，全选时归一化回空列表，别存冗余 id
            st.SpeciesPool = ordered.Count >= Species.All.Length ? new List<string>() : ordered;
            st.MixedSpecies = true;
            _app.ApplySettings();
            _fishRowsDirty = true;
            _dirty = true;
        }

        private void SetTab(int tab)
        {
            if (_tab == tab) return;
            if (_countEdit) CommitCountEdit(false);
            if (_fishEdit) CommitFishEdit();
            _tab = tab;
            _hover = "";
            _focusId = "";
            _activeSlider = "";
            _pressedId = "";
            Capture = false;
            ClampFishSelection();
            ClampScroll();
            // 切到整体页：按当前全部鱼重新汇总「待应用」的值（外部改过设置也能读回）
            if (tab == 2) SyncAllTraits();
            BuildLayout();
            _dirty = true;
        }

        /// <summary>供 App 的右键菜单「编辑鱼只」调用：打开鱼只页并选中指定鱼。</summary>
        public void FocusFish(int index)
        {
            if (_app == null || _app.Settings == null) return;
            int total = FishTotal();
            if (total <= 0) return;
            if (index < 0) index = 0;
            if (index >= total) index = total - 1;
            _tab = 1;
            _fishSelect = index;
            EnsureFishVisible(index);
            _focusId = "fish:list";
            BuildLayout();
            _dirty = true;
        }

        /// <summary>设置被外部改动（显示器热插拔、菜单改鱼种/鱼只）后刷新版面与缓存。</summary>
        public void RefreshFromSettings()
        {
            if (_app == null || _app.Settings == null) return;
            EnsureDisplays();
            ClampFishCountToCap();
            ClampFishSelection();
            ClampScroll();
            _shownCount = -1;
            _fishRowsDirty = true;
            if (_tab == 2) SyncAllTraits();
            BuildLayout();
            _dirty = true;
        }

        // ------------------------------------------------------------------
        // 整体页：待应用选择 / 写回全部鱼
        // ------------------------------------------------------------------

        /// <summary>实际参与「全部鱼」的数量：设置里的数量，夹到合法区间。</summary>
        private int AllFishCount()
        {
            if (_app == null || _app.Settings == null) return 0;
            int n = _app.Settings.FishCount;
            if (n < 0) n = 0;
            if (n > FishRowLimit) n = FishRowLimit;
            return n;
        }

        /// <summary>已有档案记录的数量（RecordAt 会补空档案，统计只需读已有的）。</summary>
        private int AllRecordCount()
        {
            if (_app == null || _app.Settings == null) return 0;
            int n = AllFishCount();
            List<FishRecord> recs = _app.Settings.Fish;
            int have = recs == null ? 0 : recs.Count;
            return n < have ? n : have;
        }

        private static int OptionIndexOf(string[] ids, string value)
        {
            if (value != null)
            {
                for (int i = 0; i < ids.Length; i++)
                {
                    if (ids[i] == value) return i;
                }
            }
            return 0;
        }

        private static float ClampAllColor(float v)
        {
            if (v < -0.5f) v = -0.5f;
            if (v > 0.5f) v = 0.5f;
            return (float)Math.Round(v * 10f) / 10f;
        }

        private static string FormatAllColor(float v)
        {
            if (Math.Abs(v) < 0.0001f) return "原色";
            if (v < 0f) return "−" + (-v).ToString("0.00", CultureInfo.InvariantCulture);
            return "+" + v.ToString("0.00", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 从全部鱼的档案汇总 6 项：都一致就用该值作待应用值；有分歧记 _allMixed，
        /// 界面显示「多种」。_allTouched 用来区分「用户刚刚点过」和「刚读进来的多种」。
        /// </summary>
        private void SyncAllTraits()
        {
            if (_app == null || _app.Settings == null) return;
            for (int i = 0; i < 6; i++)
            {
                _allMixed[i] = false;
                _allTouched[i] = false;
            }
            int n = AllRecordCount();
            if (n <= 0)
            {
                _allPers = 0;
                _allMove = 0;
                _allDepth = 0;
                _allZone = 0;
                _allSchool = true;
                _allColorShift = 0f;
                _dirty = true;
                return;
            }
            FishRecord first = _app.Settings.RecordAt(0);
            if (first != null)
            {
                _allPers = OptionIndexOf(Settings.PersonalityIds, first.Personality);
                _allMove = OptionIndexOf(Settings.MovementIds, first.Movement);
                _allDepth = OptionIndexOf(Settings.DepthIds, first.Depth);
                _allZone = OptionIndexOf(Settings.ZoneIds, first.Zone);
                _allSchool = first.Schooling;
                _allColorShift = ClampAllColor(first.ColorShift);
            }
            for (int i = 1; i < n; i++)
            {
                FishRecord r = _app.Settings.RecordAt(i);
                if (r == null) continue;
                if (_allPers != OptionIndexOf(Settings.PersonalityIds, r.Personality)) _allMixed[0] = true;
                if (_allMove != OptionIndexOf(Settings.MovementIds, r.Movement)) _allMixed[1] = true;
                if (_allDepth != OptionIndexOf(Settings.DepthIds, r.Depth)) _allMixed[2] = true;
                if (_allZone != OptionIndexOf(Settings.ZoneIds, r.Zone)) _allMixed[3] = true;
                if (_allSchool != r.Schooling) _allMixed[4] = true;
                if (Math.Abs(_allColorShift - ClampAllColor(r.ColorShift)) > 0.0001f) _allMixed[5] = true;
            }
            _dirty = true;
        }

        private static int StepIndex(int count, int current, int dir)
        {
            if (count <= 0) return 0;
            int at = current + (dir >= 0 ? 1 : -1);
            if (at < 0) at = count - 1;
            if (at >= count) at = 0;
            return at;
        }

        private void SetAllColor(float v)
        {
            v = ClampAllColor(v);
            if (Math.Abs(_allColorShift - v) < 0.0001f) return;
            _allColorShift = v;
            _allTouched[5] = true;
            _dirty = true;
        }

        /// <summary>点行 / 方向键循环：1-4 行下一个取值，5 行切换开关，6 行 ±0.1。</summary>
        private void CycleAllChoice(int row, int dir)
        {
            switch (row)
            {
                case 0: _allPers = StepIndex(Settings.PersonalityIds.Length, _allPers, dir); break;
                case 1: _allMove = StepIndex(Settings.MovementIds.Length, _allMove, dir); break;
                case 2: _allDepth = StepIndex(Settings.DepthIds.Length, _allDepth, dir); break;
                case 3: _allZone = StepIndex(Settings.ZoneIds.Length, _allZone, dir); break;
                case 4:
                    if (dir != 0) _allSchool = !_allSchool;
                    break;
                default:
                    SetAllColor(_allColorShift + (dir >= 0 ? 0.1f : -0.1f));
                    return;
            }
            _allTouched[row] = true;
            _dirty = true;
        }

        /// <summary>键盘焦点在整体页时，按焦点 id 循环对应取值。</summary>
        private void CycleAllFocus(int dir)
        {
            string f = _focusId;
            if (f == "all:pers") { CycleAllChoice(0, dir); return; }
            if (f == "all:move") { CycleAllChoice(1, dir); return; }
            if (f == "all:depth") { CycleAllChoice(2, dir); return; }
            if (f == "all:zone") { CycleAllChoice(3, dir); return; }
            if (f == "all:school") { CycleAllChoice(4, dir); return; }
            if (f == "all:color" || f == "all:colorMinus" || f == "all:colorPlus")
            {
                SetAllColor(_allColorShift + (dir >= 0 ? 0.1f : -0.1f));
            }
        }

        private void ApplyAllTraits(int n)
        {
            Settings st = _app.Settings;
            for (int i = 0; i < n; i++)
            {
                FishRecord r = st.RecordAt(i);
                if (r == null) continue;
                r.Personality = Settings.PersonalityIds[_allPers];
                r.Movement = Settings.MovementIds[_allMove];
                r.Depth = Settings.DepthIds[_allDepth];
                r.Zone = Settings.ZoneIds[_allZone];
                r.Schooling = _allSchool;
                r.ColorShift = ClampAllColor(_allColorShift);
            }
            _app.ApplyFishTraits();
            _app.TouchSettings();
            _fishRowsDirty = true;
            SyncAllTraits();
            _dirty = true;
            FlashHint("已统一设置 " + n.ToString(CultureInfo.InvariantCulture) + " 条鱼", 2.4f);
        }

        private int NextRandomOption(int length)
        {
            if (length <= 1) return 0;
            return 1 + _rnd.Next(length - 1);
        }

        private void RandomAllTraits(int n)
        {
            Settings st = _app.Settings;
            for (int i = 0; i < n; i++)
            {
                FishRecord r = st.RecordAt(i);
                if (r == null) continue;
                r.Personality = Settings.PersonalityIds[NextRandomOption(Settings.PersonalityIds.Length)];
                r.Movement = Settings.MovementIds[NextRandomOption(Settings.MovementIds.Length)];
                r.Depth = Settings.DepthIds[NextRandomOption(Settings.DepthIds.Length)];
                r.Zone = Settings.ZoneIds[NextRandomOption(Settings.ZoneIds.Length)];
                r.Schooling = _rnd.Next(100) < 75;
                float c = (float)(_rnd.NextDouble() - 0.5);
                r.ColorShift = (float)Math.Round(c * 10f) / 10f;
            }
            _app.ApplyFishTraits();
            _app.TouchSettings();
            _fishRowsDirty = true;
            SyncAllTraits();
            _dirty = true;
            FlashHint("已随机化 " + n.ToString(CultureInfo.InvariantCulture) + " 条鱼", 2.4f);
        }

        private void ResetAllTraits(int n)
        {
            Settings st = _app.Settings;
            for (int i = 0; i < n; i++)
            {
                FishRecord r = st.RecordAt(i);
                if (r == null) continue;
                r.Personality = "";
                r.Movement = "";
                r.Depth = "";
                r.Zone = "";
                r.Schooling = true;   // 随种默认 = 喜欢群游（与新建 FishRecord 的默认值一致）
                r.ColorShift = 0f;
            }
            _app.ApplyFishTraits();
            _app.TouchSettings();
            _fishRowsDirty = true;
            SyncAllTraits();
            _dirty = true;
            FlashHint("已恢复随种默认", 2.4f);
        }

        private void ActivateAllButton(string id)
        {
            int n = AllFishCount();
            if (n <= 0)
            {
                FlashHint("还没有鱼 · 先到「鱼群」页把数量调大", 2.4f);
                return;
            }
            if (_app == null || _app.Settings == null) return;
            if (id == "btn:all:apply") ApplyAllTraits(n);
            else if (id == "btn:all:random") RandomAllTraits(n);
            else if (id == "btn:all:reset") ResetAllTraits(n);
        }

        // ------------------------------------------------------------------
        // 统一激活 / 键盘
        // ------------------------------------------------------------------

        private string FocusIdFor(string hit)
        {
            if (hit == "count:-" || hit == "count:+" || hit == "count:field") return "count";
            if (hit.StartsWith("species:", StringComparison.Ordinal)) return "species";
            if (hit.StartsWith("disp:", StringComparison.Ordinal)) return "displays";
            if (hit.StartsWith("fish:row:", StringComparison.Ordinal)) return "fish:list";
            return hit;
        }

        private string FocusKey()
        {
            if (_focusId.StartsWith("species:", StringComparison.Ordinal)) return "species";
            if (_focusId.StartsWith("disp:", StringComparison.Ordinal)) return "displays";
            if (_focusId.StartsWith("fish:row:", StringComparison.Ordinal)) return "fish:list";
            return _focusId;
        }

        private void ActivateHit(string id)
        {
            if (id.Length == 0) return;

            if (id == "close") { Hide(); return; }
            if (id == "tab:group") { SetTab(0); return; }
            if (id == "tab:fish") { SetTab(1); return; }
            if (id == "tab:all") { SetTab(2); return; }
            if (id == "count:field") { BeginCountEdit(); return; }
            if (id == "count:-") { StepCount(-1, true); return; }
            if (id == "count:+") { StepCount(1, true); return; }
            if (id == "mixed") { ToggleMixed(); return; }

            // ---- 整体页 ----
            if (id == "all:pers") { CycleAllChoice(0, 1); return; }
            if (id == "all:move") { CycleAllChoice(1, 1); return; }
            if (id == "all:depth") { CycleAllChoice(2, 1); return; }
            if (id == "all:zone") { CycleAllChoice(3, 1); return; }
            if (id == "all:school") { CycleAllChoice(4, 1); return; }
            if (id == "all:color") { CycleAllChoice(5, 1); return; }
            if (id == "all:colorMinus") { SetAllColor(_allColorShift - 0.1f); return; }
            if (id == "all:colorPlus") { SetAllColor(_allColorShift + 0.1f); return; }
            if (id.StartsWith("btn:all:", StringComparison.Ordinal)) { ActivateAllButton(id); return; }

            if (id.StartsWith("disp:", StringComparison.Ordinal))
            {
                int at = id.IndexOf(':');
                int idx;
                if (at >= 0 && int.TryParse(id.Substring(at + 1), out idx)) ToggleDisplay(idx);
                return;
            }
            if (id.StartsWith("species:", StringComparison.Ordinal))
            {
                string sp = id.Substring(8);
                _speciesFocus = Species.IndexOf(sp);
                if (MixedOn()) TogglePoolSpecies(sp);
                else _app.SetSpecies(sp);
                _dirty = true;
                return;
            }
            if (id.StartsWith("toggle:", StringComparison.Ordinal))
            {
                ActivateToggle(id.Substring(7));
                return;
            }

            // ---- 鱼只页 ----
            if (id == "fish:random") { RandomizeFishTraits(); return; }
            if (id == "fish:empty") return;
            if (id == "fish:scroll") return;
            if (id == "fish:collapse") { _fishSelect = -1; _fishEdit = false; BuildLayout(); _dirty = true; return; }
            if (id == "fish:name") { BeginFishEdit(); return; }
            if (id == "fish:nameDice") { RandomFishName(); return; }
            if (id == "fish:pers") { CycleTrait("pers", 1); return; }
            if (id == "fish:move") { CycleTrait("move", 1); return; }
            if (id == "fish:depth") { CycleTrait("depth", 1); return; }
            if (id == "fish:zone") { CycleTrait("zone", 1); return; }
            if (id == "fish:school") { ToggleSchooling(); return; }
            if (id == "fish:reset") { ResetFish(); return; }
            if (id.StartsWith("fish:row:", StringComparison.Ordinal))
            {
                int idx;
                if (int.TryParse(id.Substring(9), out idx)) SelectFish(idx);
                return;
            }

            if (id == "btn:feed") { _app.ToggleFeedMode(); Hide(); return; }
            if (id == "btn:pause") { _app.TogglePause(); _dirty = true; return; }
            if (id == "btn:hide") { Hide(); _app.ToggleHidden(); return; }
            if (id == "btn:quit") { _app.Quit(); return; }
        }

        private void ActivateToggle(string key)
        {
            if (key == "autostart")
            {
                _app.ToggleAutostart();
            }
            else if (key == "showNames")
            {
                _app.Settings.ShowNames = !_app.Settings.ShowNames;
                _app.ApplySettings();
            }
            else if (key == "curious")
            {
                _app.Settings.Curious = !_app.Settings.Curious;
                _app.ApplySettings();
            }
            else if (key == "bubbles")
            {
                _app.Settings.Bubbles = !_app.Settings.Bubbles;
                _app.ApplySettings();
            }
            else if (key == "waterLight")
            {
                _app.Settings.WaterLight = !_app.Settings.WaterLight;
                _app.ApplySettings();
            }
            _dirty = true;
        }

        private void MoveFocus(int dir)
        {
            if (_countEdit) CommitCountEdit(false);
            if (_fishEdit) CommitFishEdit();
            int n = _focusOrder.Count;
            if (n == 0) return;
            int idx = _focusOrder.IndexOf(FocusKey());
            if (idx < 0) idx = dir > 0 ? -1 : 0;
            idx = (idx + dir) % n;
            if (idx < 0) idx += n;
            _focusId = _focusOrder[idx];
            if (_focusId == "species") _focusId = "species:" + Species.All[_speciesFocus].Id;
            if (_focusId == "displays") _focusId = "disp:" + _dispFocus;
            _dirty = true;
        }

        private void MoveSpeciesFocus(int delta)
        {
            int idx = _speciesFocus + delta;
            if (idx < 0) idx = 0;
            if (idx >= Species.All.Length) idx = Species.All.Length - 1;
            _speciesFocus = idx;
            SpeciesDef sp = Species.All[idx];
            _focusId = "species:" + sp.Id;
            if (!MixedOn()) _app.SetSpecies(sp.Id);
            _dirty = true;
        }

        private static bool TryDigit(Keys key, out int digit)
        {
            digit = -1;
            if (key >= Keys.D0 && key <= Keys.D9) { digit = key - Keys.D0; return true; }
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9) { digit = key - Keys.NumPad0; return true; }
            return false;
        }

        /// <summary>返回 true 表示按键已消费（Tab/方向键/回车/Esc/数字等）。</summary>
        private bool HandleKey(Keys key, bool shift)
        {
            if (_fishEdit)
            {
                if (key == Keys.Enter) { CommitFishEdit(); return true; }
                if (key == Keys.Escape) { CancelFishEdit(); return true; }
                if (key == Keys.Tab) { CommitFishEdit(); MoveFocus(shift ? -1 : 1); return true; }
                return false;
            }

            int digit;
            if (_countEdit)
            {
                if (TryDigit(key, out digit)) { TypeDigit(digit); return true; }
                if (key == Keys.Back) { BackspaceCount(); return true; }
                if (key == Keys.Enter) { CommitCountEdit(true); return true; }
                if (key == Keys.Escape) { CancelCountEdit(); return true; }
                if (key == Keys.Up) { StepEditCount(1); return true; }
                if (key == Keys.Down) { StepEditCount(-1); return true; }
                if (key == Keys.Tab) { CommitCountEdit(true); MoveFocus(shift ? -1 : 1); return true; }
                // 编辑态吞掉其它字符，避免系统响铃
                return true;
            }

            if (key == Keys.Tab) { MoveFocus(shift ? -1 : 1); return true; }
            if (key == Keys.Escape) { Hide(); return true; }

            if (key == Keys.Enter)
            {
                ActivateFocus();
                return true;
            }
            if (key == Keys.Space)
            {
                ActivateFocus();
                return true;
            }
            if (_tab == 0 && TryDigit(key, out digit)) { BeginCountEditWithDigit(digit); return true; }

            if (key == Keys.PageUp || key == Keys.PageDown)
            {
                if (_tab == 1)
                {
                    ScrollFish(key == Keys.PageUp ? -FishRowsVisible : FishRowsVisible);
                    return true;
                }
                return false;
            }

            if (key == Keys.Up || key == Keys.Down)
            {
                int d = key == Keys.Up ? 1 : -1;
                if (_focusId == "count") { StepCount(d, true); return true; }
                if (_focusId == "species") { MoveSpeciesFocus(d * 2); return true; }
                if (_focusId == "displays") { MoveDispFocus(-d); return true; }
                if (_focusId == "fish:list")
                {
                    SelectFish((_fishSelect < 0 ? _fishScroll : _fishSelect) + (key == Keys.Up ? -1 : 1));
                    return true;
                }
                if (_focusId == "speed") { NudgeSpeed(d * 0.05); return true; }
                if (_focusId == "opacity") { NudgeOpacity(d * 0.01); return true; }
                if (_focusId == "fish:pers") { CycleTrait("pers", d); return true; }
                if (_focusId == "fish:move") { CycleTrait("move", d); return true; }
                if (_focusId == "fish:depth") { CycleTrait("depth", d); return true; }
                if (_focusId == "fish:zone") { CycleTrait("zone", d); return true; }
                if (_tab == 2 && _focusId.StartsWith("all:", StringComparison.Ordinal))
                {
                    CycleAllFocus(d);
                    return true;
                }
                return true;
            }
            if (key == Keys.Left || key == Keys.Right)
            {
                int d = key == Keys.Right ? 1 : -1;
                if (_focusId == "tab:group" || _focusId == "tab:fish" || _focusId == "tab:all")
                {
                    int t = _tab + d;
                    if (t < 0) t = 2;
                    if (t > 2) t = 0;
                    SetTab(t);
                    _focusId = t == 0 ? "tab:group" : (t == 1 ? "tab:fish" : "tab:all");
                    return true;
                }
                if (_tab == 2 && _focusId.StartsWith("all:", StringComparison.Ordinal))
                {
                    CycleAllFocus(d);
                    return true;
                }
                if (_focusId == "species") { MoveSpeciesFocus(d); return true; }
                if (_focusId == "displays") { MoveDispFocus(d); return true; }
                if (_focusId == "speed") { NudgeSpeed(d * 0.05); return true; }
                if (_focusId == "opacity") { NudgeOpacity(d * 0.01); return true; }
                if (_focusId == "fish:color") { NudgeFishColor(d * 0.1f); return true; }
                if (_focusId == "fish:pers") { CycleTrait("pers", d); return true; }
                if (_focusId == "fish:move") { CycleTrait("move", d); return true; }
                if (_focusId == "fish:depth") { CycleTrait("depth", d); return true; }
                if (_focusId == "fish:zone") { CycleTrait("zone", d); return true; }
                return true;
            }
            if (key == Keys.Home || key == Keys.End)
            {
                if (_focusId == "speed")
                {
                    ApplySpeed(key == Keys.Home ? Settings.MinSpeedScale : Settings.MaxSpeedScale);
                    return true;
                }
                if (_focusId == "opacity") { ApplyOpacity(key == Keys.Home ? 0.35 : 1.0); return true; }
                if (_focusId == "fish:color")
                {
                    SetFishColor(key == Keys.Home ? -1f : 1f);
                    return true;
                }
                if (_focusId == "all:color" || _focusId == "all:colorMinus" || _focusId == "all:colorPlus")
                {
                    SetAllColor(key == Keys.Home ? -0.5f : 0.5f);
                    return true;
                }
                if (_focusId == "fish:list")
                {
                    SelectFish(key == Keys.Home ? 0 : FishTotal() - 1);
                    return true;
                }
                return true;
            }
            return false;
        }

        private void ActivateFocus()
        {
            string f = _focusId;
            if (f == "count") { BeginCountEdit(); return; }
            if (f == "species")
            {
                string id = Species.All[_speciesFocus].Id;
                if (MixedOn()) TogglePoolSpecies(id);
                else _app.SetSpecies(id);
                return;
            }
            if (f == "displays")
            {
                ToggleDisplay(_dispFocus);
                _focusId = "disp:" + _dispFocus;
                return;
            }
            if (f == "fish:list")
            {
                if (_fishSelect < 0) SelectFish(_fishScroll);
                else BeginFishEdit();
                return;
            }
            ActivateHit(f);
        }

        private void MoveDispFocus(int delta)
        {
            int n = _displays.Count;
            if (n <= 0) return;
            int idx = _dispFocus + delta;
            if (idx < 0) idx = 0;
            if (idx >= n) idx = n - 1;
            _dispFocus = idx;
            _focusId = "disp:" + idx;
            _dirty = true;
        }

        private void NudgeFishColor(float delta)
        {
            FishRecord r = SelectedRecord();
            if (r == null) return;
            SetFishColor(r.ColorShift + delta);
        }

        private void SetFishColor(float v)
        {
            FishRecord r = SelectedRecord();
            if (r == null) return;
            if (v < -1f) v = -1f;
            if (v > 1f) v = 1f;
            v = (float)Math.Round(v * 10f) / 10f;
            if (Math.Abs(r.ColorShift - v) < 0.0001f) return;
            r.ColorShift = v;
            _app.ApplyFishTraits();
            _dirty = true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_fishEdit && (keyData & Keys.Control) == Keys.Control
                && (keyData & Keys.KeyCode) == Keys.V)
            {
                PasteFishName();
                return true;
            }
            if (_fishEdit && (keyData & Keys.Control) == Keys.Control
                && (keyData & Keys.KeyCode) == Keys.A)
            {
                _fishEditSelectAll = true;
                _dirty = true;
                return true;
            }
            if (HandleKey(keyData & Keys.KeyCode, (keyData & Keys.Shift) == Keys.Shift)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (HandleKey(keyData & Keys.KeyCode, (keyData & Keys.Shift) == Keys.Shift)) return true;
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (HandleKey(e.KeyCode, e.Shift))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (_countEdit) { e.Handled = true; return; }
            if (_fishEdit)
            {
                char c = e.KeyChar;
                if (c == '\b') { BackspaceFishName(); e.Handled = true; return; }
                if (c == '\r' || c == '\n') { e.Handled = true; return; }
                if (!char.IsControl(c)) { AppendFishName(c); e.Handled = true; return; }
                e.Handled = true;
                return;
            }
            base.OnKeyPress(e);
        }

        // ------------------------------------------------------------------
        // 面板生命周期
        // ------------------------------------------------------------------

        public void ShowAt(Rectangle work)
        {
            // 矮屏（例如 1366×768，工作区 728）等比缩小整块面板，绝不裁掉底部按钮
            _scale = FitScale(work);
            int winW = (int)Math.Round(PanelWidth * _scale);
            int winH = (int)Math.Round(PanelHeight * _scale);
            int maxW = work.Width - 28;
            int maxH = work.Height - 28;
            if (winW > maxW) winW = maxW;
            if (winH > maxH) winH = maxH;
            if (winW < 1) winW = 1;
            if (winH < 1) winH = 1;

            int x = work.Right - winW - 14;
            int y = work.Bottom - winH - 14;
            if (y < work.Top + 8) y = work.Top + 8;
            if (x < work.Left + 8) x = work.Left + 8;
            PlaceWindow(new Rectangle(x, y, winW, winH));
            if (!Visible)
            {
                // Activate 会抢前台，先记下用户原来的窗口，关闭时还给他。
                _prevForeground = Win32.GetForegroundWindow();
                Show();
            }
            BringToFront();
            Activate();
            _hover = "";
            _focusId = "";
            _activeSlider = "";
            _pressedId = "";
            _hintTimer = 0f;
            _countErrTimer = 0f;
            Cursor = Cursors.Default;
            ClampFishSelection();
            ClampScroll();
            _shownCount = -1;
            _fishRowsDirty = true;
            EnsureDisplays();
            if (_tab == 2) SyncAllTraits();
            BuildLayout();
            _dirty = true;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible)
            {
                if (_countEdit) CommitCountEdit(false);
                CommitFishEdit();
                _activeSlider = "";
                _pressedId = "";
                _hover = "";
                Capture = false;

                IntPtr prev = _prevForeground;
                _prevForeground = IntPtr.Zero;
                if (prev != IntPtr.Zero && (!IsHandleCreated || prev != Handle))
                {
                    // 不用 NOACTIVATE（否则面板里的键盘编辑会失效），改为关窗后主动归还焦点。
                    try { Win32.SetForegroundWindow(prev); }
                    catch (Exception) { }
                }
            }
            else
            {
                _dirty = true;
            }
            base.OnVisibleChanged(e);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            // 点走焦点时把未提交的输入落定，避免丢改动
            CommitCountEdit(false);
            CommitFishEdit();
            base.OnDeactivate(e);
        }

        // ------------------------------------------------------------------
        // 离屏自检：额外输出鱼只页截图（--panel-test 时才会执行）
        // ------------------------------------------------------------------

        private static string PanelTestPath()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--panel-test", StringComparison.OrdinalIgnoreCase))
                    {
                        return args[i + 1];
                    }
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>
        /// --panel-test 自检时补一张鱼只页截图：展开第 3 条鱼、列表滚动到中间并已选中。
        /// 只在诊断模式下跑；正常启动完全不触发。
        /// </summary>
        private void WriteFishPreviewIfRequested()
        {
            string path = PanelTestPath();
            if (path == null || path.Length == 0 || _app == null || _app.Settings == null) return;

            Settings st = _app.Settings;
            int oldCount = st.FishCount;
            int oldTab = _tab;
            int oldSel = _fishSelect;
            int oldScroll = _fishScroll;
            float oldAnim = _anim;
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (dir == null || dir.Length == 0) dir = ".";

                // 造一份有代表性的演示档案：12 条、多鱼种、不同性格/群游/颜色偏差
                st.FishCount = 12;
                for (int i = 0; i < 12; i++)
                {
                    FishRecord r = st.RecordAt(i);
                    if (r == null) continue;
                    SpeciesDef sp = Species.All[i % Species.All.Length];
                    r.SpeciesId = sp.Id;
                    r.Name = Species.DefaultName(sp, i);
                    if (Settings.PersonalityIds.Length > 1)
                    {
                        r.Personality = Settings.PersonalityIds[1 + (i % (Settings.PersonalityIds.Length - 1))];
                    }
                    if (Settings.MovementIds.Length > 1)
                    {
                        r.Movement = Settings.MovementIds[1 + (i % (Settings.MovementIds.Length - 1))];
                    }
                    r.Depth = Settings.DepthIds[i % Settings.DepthIds.Length];
                    r.Zone = Settings.ZoneIds[i % Settings.ZoneIds.Length];
                    r.Schooling = (i % 3) != 1;
                    r.ColorShift = (i % 5 - 2) * 0.2f;
                }

                _tab = 1;
                _fishSelect = 2;
                _anim = 0.9f;
                ClampScroll();
                _fishScroll = 2;
                ClampScroll();
                BuildLayout();
                _fishRowsDirty = true;

                using (Bitmap bmp = new Bitmap(PanelWidth, PanelHeight, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.TextRenderingHint = TextRenderingHint.AntiAlias;
                        g.Clear(Color.FromArgb(255, 26, 34, 46));
                        DrawContent(g);
                    }
                    bmp.Save(Path.Combine(dir, "panel_fish.png"), ImageFormat.Png);
                }
                Log.Write("[panel] 已输出 panel_fish.png（鱼只页 / 展开 / 已滚动）");

                // 整体页：待应用值故意留成「部分多种 / 部分已改」，一次目检能同时看到两种状态
                _tab = 2;
                _fishSelect = -1;
                SyncAllTraits();
                _allTouched[3] = true;
                _allZone = 2;
                _allTouched[5] = true;
                _allColorShift = -0.2f;
                _focusId = "";
                _hover = "";
                _shownCount = -1;
                BuildLayout();

                using (Bitmap bmpAll = new Bitmap(PanelWidth, PanelHeight, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics gAll = Graphics.FromImage(bmpAll))
                    {
                        gAll.SmoothingMode = SmoothingMode.AntiAlias;
                        gAll.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        gAll.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        gAll.TextRenderingHint = TextRenderingHint.AntiAlias;
                        gAll.Clear(Color.FromArgb(255, 26, 34, 46));
                        DrawContent(gAll);
                    }
                    bmpAll.Save(Path.Combine(dir, "panel_all.png"), ImageFormat.Png);
                }

                // 矮屏（343×700）等比缩放版
                Rectangle smallWork = new Rectangle(0, 0, 1366, 728);
                float ss = FitScale(smallWork);
                int sw = (int)Math.Round(PanelWidth * ss);
                int sh = (int)Math.Round(PanelHeight * ss);
                using (Bitmap bmpSmall = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics gSmall = Graphics.FromImage(bmpSmall))
                    {
                        gSmall.SmoothingMode = SmoothingMode.AntiAlias;
                        gSmall.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        gSmall.TextRenderingHint = TextRenderingHint.AntiAlias;
                        gSmall.Clear(Color.FromArgb(255, 26, 34, 46));
                        DrawContentScaled(gSmall, ss);
                    }
                    bmpSmall.Save(Path.Combine(dir, "panel_all_small.png"), ImageFormat.Png);
                }
                Log.Write("[panel] 已输出 panel_all.png / panel_all_small.png（整体页）");
            }
            catch (Exception ex)
            {
                Log.Error("QuickPanel.WriteFishPreview", ex);
            }
            finally
            {
                _tab = oldTab;
                _fishSelect = oldSel;
                _fishScroll = oldScroll;
                _anim = oldAnim;
                st.FishCount = oldCount;
                for (int i = 0; i < 6; i++) _allTouched[i] = false;
                _fishRowsDirty = true;
                BuildLayout();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_thumbs != null)
                {
                    for (int i = 0; i < _thumbs.Length; i++)
                    {
                        if (_thumbs[i] != null) _thumbs[i].Dispose();
                    }
                }
                if (_painter != null) _painter.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
