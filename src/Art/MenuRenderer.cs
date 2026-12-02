using System;
using System.Drawing;
using System.Windows.Forms;
using CyberFish.Core;

namespace CyberFish.Art
{
    /// <summary>深色霓虹风格的菜单配色表。</summary>
    internal class NeonColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Ink; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Ink; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Ink; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Ink; } }
        public override Color MenuBorder { get { return Color.FromArgb(70, 34, 211, 238); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(0, 0, 0, 0); } }
        public override Color MenuItemSelected { get { return Theme.CardFillHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.CardFillHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.CardFillHover; } }
        public override Color MenuItemPressedGradientBegin { get { return Theme.CardFillActive; } }
        public override Color MenuItemPressedGradientEnd { get { return Theme.CardFillActive; } }
        public override Color SeparatorDark { get { return Theme.Divider; } }
        public override Color SeparatorLight { get { return Theme.Divider; } }
        public override Color CheckBackground { get { return Color.FromArgb(0, 0, 0, 0); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(0, 0, 0, 0); } }
        public override Color CheckPressedBackground { get { return Color.FromArgb(0, 0, 0, 0); } }
    }

    internal class NeonMenuRenderer : ToolStripProfessionalRenderer
    {
        public NeonMenuRenderer() : base(new NeonColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.TextHigh : Theme.TextLow;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            Rectangle r = e.AffectedBounds;
            using (SolidBrush b = new SolidBrush(Theme.Ink))
            {
                e.Graphics.FillRectangle(b, r);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (Pen p = new Pen(Color.FromArgb(72, 34, 211, 238)))
            {
                e.Graphics.DrawRectangle(p, r);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            Rectangle r = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            using (SolidBrush b = new SolidBrush(Theme.CardFillHover))
            {
                e.Graphics.FillRectangle(b, r);
            }
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle b = e.ImageRectangle;
            using (Pen p = new Pen(Theme.Accent, 2f))
            {
                float cx = b.Left + b.Width * 0.5f;
                float cy = b.Top + b.Height * 0.5f;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawLines(p, new PointF[]
                {
                    new PointF(cx - 4.5f, cy),
                    new PointF(cx - 1.2f, cy + 3.4f),
                    new PointF(cx + 4.8f, cy - 3.6f)
                });
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            Rectangle r = e.Item.Bounds;
            using (Pen p = new Pen(Theme.Divider))
            {
                e.Graphics.DrawLine(p, r.Left + 8, r.Top + r.Height / 2, r.Right - 8, r.Top + r.Height / 2);
            }
        }
    }
}
