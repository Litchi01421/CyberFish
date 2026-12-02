using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CyberFish.Art;
using CyberFish.Core;
using CyberFish.Sim;

namespace CyberFish.UI
{
    /// <summary>自绘单鱼菜单的命令。值直接对应 App 里的执行分支。</summary>
    internal enum TankMenuCommand
    {
        None = -1,
        Pet = 0,
        Feed = 1,
        Follow = 2,
        EditFish = 3,
        FeedMode = 4,
        QuickPanel = 5,
        Close = 6
    }

    /// <summary>菜单行。Kind 区分动作行与分隔线。</summary>
    internal sealed class TankMenuRow
    {
        public const int KindAction = 0;
        public const int KindSeparator = 1;

        public int Kind = KindAction;
        public TankMenuCommand Command = TankMenuCommand.None;
        public string Text = "";
        public string Hint = "";
        public bool Checked;
        public Rectangle Bounds;
    }

    /// <summary>
    /// 自绘在叠加层里的单鱼右键菜单。
    /// 它不是一个窗口：没有 HWND、没有 z 序、没有鼠标捕获，
    /// 显示由 OverlayWindow 在最后一层画出来，点击由 App 的命中测试自己处理。
    /// 所有坐标都是屏幕坐标（与 OverlayWindow / NeedsMouseAt 一致）。
    /// </summary>
    internal sealed class TankMenu
    {
        // ---- 布局常量（单位：像素） ----
        private const float Radius = 11f;
        private const float PadX = 14f;
        private const float PadTop = 11f;
        private const float PadBottom = 11f;
        private const float RowH = 30f;
        private const float SepH = 9f;
        private const float CheckW = 20f;
        private const float HintGap = 14f;
        private const float TitleGap = 2f;
        private const float SubGap = 7f;

        // ---- 字体：全部走 Theme 缓存，不在这里 new（避免每帧句柄泄漏） ----
        private static readonly Font TitleFont = Theme.FontBold(13);
        private static readonly Font SubFont = Theme.FontRegular(11);
        private static readonly Font ItemFont = Theme.FontRegular(12.5f);
        private static readonly Font HintFont = Theme.FontRegular(10.5f);

        private readonly List<TankMenuRow> _rows = new List<TankMenuRow>(10);

        private string _title = "";
        private string _subtitle = "";
        private float _titleH;
        private float _subH;
        private Size _size;

        /// <summary>菜单对应的鱼（执行命令时用）。</summary>
        public Fish Target;

        /// <summary>菜单矩形，屏幕坐标。布局后有效。</summary>
        public Rectangle Bounds;

        /// <summary>当前鼠标悬停行索引，-1 表示没有。</summary>
        public int HoverIndex = -1;

        /// <summary>按下（尚未松开）的行索引，-1 表示没有。</summary>
        public int PressedIndex = -1;

        public Size PreferredSize
        {
            get { return _size; }
        }

        public string Title
        {
            get { return _title; }
        }

        public string Subtitle
        {
            get { return _subtitle; }
        }

        public int RowCount
        {
            get { return _rows.Count; }
        }

        // ------------------------------------------------------------------
        // 构建
        // ------------------------------------------------------------------

        /// <summary>按一条鱼重建菜单内容与尺寸（尺寸先算好，Place 再定位）。</summary>
        public void Build(Fish f)
        {
            Target = f;
            HoverIndex = -1;
            PressedIndex = -1;
            _rows.Clear();

            string name = (f == null || string.IsNullOrEmpty(f.Name)) ? "这条鱼" : f.Name;
            string species = (f == null || f.Spec == null) ? "" : f.Spec.Name;
            _title = species.Length > 0 ? (name + " · " + species) : name;
            _subtitle = f == null ? ""
                : ("心情 " + f.MoodLabel + " · 亲密度 " + f.Affinity);
            bool follow = f != null && f.Follow;

            AddAction(TankMenuCommand.Pet, "摸摸它", "", false);
            AddAction(TankMenuCommand.Feed, "喂它", "", false);
            AddAction(TankMenuCommand.Follow, "让它跟着我", follow ? "跟随中" : "待命", follow);
            AddAction(TankMenuCommand.EditFish, "编辑这只鱼…", "", false);
            AddSeparator();
            AddAction(TankMenuCommand.FeedMode, "投喂模式", "", false);
            AddAction(TankMenuCommand.QuickPanel, "快速面板…", "", false);
            AddSeparator();
            AddAction(TankMenuCommand.Close, "关闭", "Esc", false);

            MeasureRows();
        }

        private void AddAction(TankMenuCommand command, string text, string hint, bool check)
        {
            TankMenuRow r = new TankMenuRow();
            r.Kind = TankMenuRow.KindAction;
            r.Command = command;
            r.Text = text == null ? "" : text;
            r.Hint = hint == null ? "" : hint;
            r.Checked = check;
            _rows.Add(r);
        }

        private void AddSeparator()
        {
            TankMenuRow r = new TankMenuRow();
            r.Kind = TankMenuRow.KindSeparator;
            _rows.Add(r);
        }

        private void MeasureRows()
        {
            Size ts = TextRenderer.MeasureText(_title, TitleFont);
            Size ss = TextRenderer.MeasureText(_subtitle, SubFont);
            _titleH = ts.Height;
            _subH = ss.Height;

            float content = Math.Max((float)ts.Width, (float)ss.Width);
            float height = PadTop + _titleH + TitleGap + _subH + SubGap + PadBottom;

            for (int i = 0; i < _rows.Count; i++)
            {
                TankMenuRow r = _rows[i];
                if (r.Kind == TankMenuRow.KindSeparator)
                {
                    height += SepH;
                    continue;
                }
                height += RowH;
                Size ws = TextRenderer.MeasureText(r.Text, ItemFont);
                float w = CheckW + ws.Width;
                if (r.Hint.Length > 0)
                {
                    Size hs = TextRenderer.MeasureText(r.Hint, HintFont);
                    w += HintGap + hs.Width;
                }
                if (w > content) content = w;
            }

            int width = (int)Math.Ceiling(content) + (int)(PadX * 2f) + 6;
            int h = (int)Math.Ceiling(height);
            if (width < 120) width = 120;
            _size = new Size(width, h);
            Bounds = new Rectangle(0, 0, width, h);
        }

        // ------------------------------------------------------------------
        // 定位
        // ------------------------------------------------------------------

        /// <summary>
        /// 以鼠标点 at 为锚点展开，并整体收进 work（所在显示器工作区）。
        /// 右下角空间不够时向左/向上翻，任何情况下都不允许越出工作区 ——
        /// 越界一像素，用户看到的就是"菜单在，但点不着"。
        /// </summary>
        public void Place(Point at, Rectangle work)
        {
            int w = _size.Width;
            int h = _size.Height;
            if (w <= 0 || h <= 0) return;

            int x = at.X + 12;
            int y = at.Y + 16;
            if (x + w > work.Right) x = at.X - w - 12;
            if (y + h > work.Bottom) y = at.Y - h - 16;

            if (x + w > work.Right) x = work.Right - w;
            if (y + h > work.Bottom) y = work.Bottom - h;
            if (x < work.Left) x = work.Left;
            if (y < work.Top) y = work.Top;

            // 菜单比工作区还大（极端分辨率）：贴左上，至少保证左上角能点。
            if (w > work.Width) { w = work.Width; x = work.Left; }
            if (h > work.Height) { h = work.Height; y = work.Top; }

            Bounds = new Rectangle(x, y, w, h);
            LayoutRows();
        }

        private void LayoutRows()
        {
            float y = Bounds.Top + PadTop + _titleH + TitleGap + _subH + SubGap;
            int innerX = Bounds.Left + 8;
            int innerW = Bounds.Width - 16;
            if (innerW < 1) innerW = 1;
            for (int i = 0; i < _rows.Count; i++)
            {
                TankMenuRow r = _rows[i];
                if (r.Kind == TankMenuRow.KindSeparator)
                {
                    r.Bounds = new Rectangle(innerX, (int)Math.Round(y), innerW, (int)SepH);
                    y += SepH;
                }
                else
                {
                    r.Bounds = new Rectangle(innerX, (int)Math.Round(y), innerW, (int)RowH);
                    y += RowH;
                }
            }
        }

        // ------------------------------------------------------------------
        // 命中与状态
        // ------------------------------------------------------------------

        /// <summary>屏幕坐标 p 落在哪个动作行上；-1 = 空白/分隔线/菜单外。</summary>
        public int IndexAt(Point p)
        {
            if (!Bounds.Contains(p)) return -1;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Kind != TankMenuRow.KindAction) continue;
                if (_rows[i].Bounds.Contains(p)) return i;
            }
            return -1;
        }

        public TankMenuCommand CommandAt(int index)
        {
            if (index < 0 || index >= _rows.Count) return TankMenuCommand.None;
            return _rows[index].Command;
        }

        /// <summary>更新悬停行，返回是否发生可见变化（调用方据此只重画菜单矩形）。</summary>
        public bool SetHover(Point p)
        {
            int idx = IndexAt(p);
            if (idx == HoverIndex) return false;
            HoverIndex = idx;
            return true;
        }

        /// <summary>测试用：按文本片段找一行矩形（屏幕坐标）。</summary>
        public Rectangle ItemRect(string textContains)
        {
            if (string.IsNullOrEmpty(textContains)) return Rectangle.Empty;
            for (int i = 0; i < _rows.Count; i++)
            {
                TankMenuRow r = _rows[i];
                if (r.Kind != TankMenuRow.KindAction) continue;
                if (r.Text.IndexOf(textContains, StringComparison.Ordinal) >= 0) return r.Bounds;
            }
            return Rectangle.Empty;
        }

        /// <summary>测试用：按文本片段找行索引。</summary>
        public int ItemIndexOf(string textContains)
        {
            if (string.IsNullOrEmpty(textContains)) return -1;
            for (int i = 0; i < _rows.Count; i++)
            {
                TankMenuRow r = _rows[i];
                if (r.Kind != TankMenuRow.KindAction) continue;
                if (r.Text.IndexOf(textContains, StringComparison.Ordinal) >= 0) return i;
            }
            return -1;
        }

        // ------------------------------------------------------------------
        // 绘制（屏幕坐标，叠在 OverlayWindow 的平移坐标系里）
        // ------------------------------------------------------------------

        public void Draw(Graphics g, Painter p)
        {
            if (Bounds.Width <= 0 || Bounds.Height <= 0) return;

            RectangleF box = new RectangleF(Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height);

            // 先画一圈很淡的投影，再画卡片本体和描边。
            p.FillRound(g, new RectangleF(box.X - 2f, box.Y + 2f, box.Width + 4f, box.Height + 4f),
                Radius + 2f, Color.FromArgb(34, 0, 0, 0));
            p.FillRound(g, box, Radius, Theme.A(Theme.InkDeep, 246));
            p.StrokeRound(g, box, Radius, Theme.A(Theme.Accent, 66), 1f);

            // 标题两行
            float tx = Bounds.Left + PadX;
            float ty = Bounds.Top + PadTop;
            p.Text(g, _title, TitleFont, Theme.A(Theme.TextHigh, 255), tx, ty,
                StringAlignment.Near, StringAlignment.Near);
            if (_subtitle.Length > 0)
            {
                p.Text(g, _subtitle, SubFont, Theme.A(Theme.TextMid, 235), tx, ty + _titleH + TitleGap,
                    StringAlignment.Near, StringAlignment.Near);
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                TankMenuRow r = _rows[i];
                if (r.Kind == TankMenuRow.KindSeparator)
                {
                    float ly = r.Bounds.Top + r.Bounds.Height * 0.5f;
                    p.Line(g, r.Bounds.Left + PadX - 6f, ly, r.Bounds.Right - PadX + 6f, ly,
                        Theme.A(Theme.Divider, 230), 1f);
                    continue;
                }

                bool hot = i == HoverIndex;
                bool pressed = i == PressedIndex && hot;
                if (hot)
                {
                    p.FillRound(g, new RectangleF(r.Bounds.X, r.Bounds.Y, r.Bounds.Width, r.Bounds.Height),
                        8f, pressed ? Theme.CardFillActive : Theme.CardFillHover);
                }

                float cy = r.Bounds.Top + r.Bounds.Height * 0.5f;
                float rowTextX = Bounds.Left + PadX + CheckW;

                if (r.Checked)
                {
                    float cx = Bounds.Left + PadX + 7f;
                    Color check = Theme.A(Theme.Accent, 255);
                    p.Line(g, cx - 4.5f, cy, cx - 1f, cy + 3.5f, check, 2f);
                    p.Line(g, cx - 1f, cy + 3.5f, cx + 5f, cy - 4f, check, 2f);
                }

                Color textColor = r.Command == TankMenuCommand.Close
                    ? Theme.A(Theme.TextMid, 255)
                    : Theme.A(Theme.TextHigh, 255);
                p.Text(g, r.Text, ItemFont, textColor, rowTextX, cy,
                    StringAlignment.Near, StringAlignment.Center);

                if (r.Hint.Length > 0)
                {
                    p.Text(g, r.Hint, HintFont, Theme.A(Theme.TextLow, 255),
                        Bounds.Right - PadX, cy, StringAlignment.Far, StringAlignment.Center);
                }
            }
        }
    }
}
