using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Lain {
    public enum RadioStyle {
        Radio,
        Swatch,
        Segment
    }

    // Owner-drawn radio: classic dot, color swatch, or segmented pill.
    [DesignerCategory("Code")]
    public sealed class MoonRadio : RadioButton {
        bool _over;

        public MoonRadio()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            ForeColor = Fluent.Text;
            Font = Fluent.Ui(10f);
            AutoSize = false;
        }

        protected override void OnParentBackColorChanged(EventArgs e)
        {
            base.OnParentBackColorChanged(e);
            Invalidate();
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            Invalidate();
        }

        [DefaultValue(RadioStyle.Radio)]
        public RadioStyle Style { get; set; } = RadioStyle.Radio;

        [DefaultValue("")]
        public string Glyph { get; set; } = string.Empty;

        public Color SwatchColor { get; set; } = Color.Gray;

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs eventargs) { _over = true; Invalidate(); base.OnMouseEnter(eventargs); }
        protected override void OnMouseLeave(EventArgs eventargs) { _over = false; Invalidate(); base.OnMouseLeave(eventargs); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color back = Fluent.EffectiveBackColor(Parent);
            g.Clear(back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color accent = Fluent.Accent;

            switch (Style)
            {
                case RadioStyle.Segment:
                    {
                        RectangleF r = new RectangleF(1.5f, 1.5f, Width - 3f, Height - 3f);
                        Color fill = Checked ? accent : (_over ? Fluent.ControlHover : back);
                        using (GraphicsPath path = Fluent.RoundedRect(r, Fluent.Scale(this, 5)))
                        using (SolidBrush b = new SolidBrush(fill))
                        {
                            if (fill != back) g.FillPath(b, path);
                        }
                        Color foreColor = Checked ? Fluent.OnAccent : (_over ? Fluent.Text : Fluent.TextSecondary);
                        if (!string.IsNullOrEmpty(Glyph) && Fluent.HasIcons)
                        {
                            Font glyphFont = Fluent.IconFont((float)Math.Round(Font.SizeInPoints * 1.15f, 1));
                            TextFormatFlags measureFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
                            Size glyphSize = Fluent.MeasureText(g, Glyph, glyphFont, Size.Empty, measureFlags);
                            Size textSize = Fluent.MeasureText(g, Text, Font, Size.Empty, measureFlags);
                            int gap = Fluent.Scale(this, 6);
                            int totalWidth = glyphSize.Width + gap + textSize.Width;
                            int left = Math.Max(0, (Width - totalWidth) / 2);

                            Fluent.DrawText(g, Glyph, glyphFont,
                                new Rectangle(left, 0, glyphSize.Width + 1, Height), foreColor,
                                TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                            Fluent.DrawText(g, Text, Font,
                                new Rectangle(left + glyphSize.Width + gap, 0, textSize.Width + 1, Height), foreColor,
                                TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                        }
                        else
                        {
                            Fluent.DrawText(g, Text, Font, ClientRectangle, foreColor,
                                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                        }
                        break;
                    }
                case RadioStyle.Swatch:
                    {
                        int size = Fluent.Scale(this, 22);
                        RectangleF dot = new RectangleF(Fluent.Scale(this, 3), (Height - size) / 2f, size, size);
                        if (Checked || _over)
                        {
                            float grow = Fluent.Scale(this, 3);
                            RectangleF ring = RectangleF.Inflate(dot, grow, grow);
                            using (Pen p = new Pen(Checked ? Fluent.Text : Fluent.BorderStrong, 2f)) g.DrawEllipse(p, ring);
                        }
                        using (SolidBrush b = new SolidBrush(SwatchColor)) g.FillEllipse(b, dot);
                        if (Checked)
                        {
                            Color mark = Fluent.OnColor(SwatchColor);
                            using (Pen p = new Pen(mark, Math.Max(1.5f, size / 11f)))
                            {
                                p.StartCap = p.EndCap = LineCap.Round;
                                g.DrawLines(p, new[]
                                {
                                    new PointF(dot.X + size * 0.28f, dot.Y + size * 0.52f),
                                    new PointF(dot.X + size * 0.44f, dot.Y + size * 0.68f),
                                    new PointF(dot.X + size * 0.74f, dot.Y + size * 0.36f)
                                });
                            }
                        }
                        int left = (int)dot.Right + Fluent.Scale(this, 10);
                        Fluent.DrawText(g, Text, Font, new Rectangle(left, 0, Width - left, Height), Checked ? Fluent.Text : Fluent.TextSecondary,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
                        break;
                    }
                default:
                    {
                        int size = Fluent.Scale(this, 18);
                        RectangleF outer = new RectangleF(0.5f, (Height - size) / 2f, size, size);
                        if (Checked)
                        {
                            using (SolidBrush b = new SolidBrush(accent)) g.FillEllipse(b, outer);
                            float inner = size * (_over ? 0.5f : 0.42f);
                            using (SolidBrush b = new SolidBrush(Fluent.OnAccent))
                                g.FillEllipse(b, outer.X + (size - inner) / 2f, outer.Y + (size - inner) / 2f, inner, inner);
                        }
                        else
                        {
                            using (SolidBrush b = new SolidBrush(_over ? Fluent.ControlHover : Fluent.Control)) g.FillEllipse(b, outer);
                            using (Pen p = new Pen(Fluent.TextSecondary)) g.DrawEllipse(p, outer);
                        }
                        int left = size + Fluent.Scale(this, 10);
                        Fluent.DrawText(g, Text, Font, new Rectangle(left, 0, Width - left, Height), Fluent.Text,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
                        break;
                    }
            }

            if (Focused && ShowFocusCues)
            {
                using (Pen p = new Pen(Fluent.TextSecondary) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }
        }
    }
}
