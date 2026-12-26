// Carry-on Editor: look and feel (extra large type, colors, the camo banner, big dialogs).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CarryOnEditor
{
    public static class Look
    {
        public static readonly Font Big = new Font("Segoe UI", 16f);
        public static readonly Font Small = new Font("Segoe UI", 13f);
        public static readonly Font Head = new Font("Segoe UI Semibold", 20f);
        public static readonly Font Button = new Font("Segoe UI Semibold", 16f);
        public static readonly Font Mono = new Font("Consolas", 14f);
        public static readonly Color Accent = Color.FromArgb(37, 99, 235);
        public static readonly Color Publish = Color.FromArgb(22, 128, 61);
        public static readonly Color Side = Color.FromArgb(243, 244, 246);
        public static readonly Color Note = Color.FromArgb(254, 249, 231);
        public static readonly Color Warn = Color.FromArgb(254, 226, 226);
        public static readonly Color Text = Color.FromArgb(31, 41, 55);
        public static readonly Color Muted = Color.FromArgb(107, 114, 128);
        public static readonly Color Line = Color.FromArgb(209, 213, 219);
        public static readonly Color Forest = Color.FromArgb(34, 70, 42);

        public static readonly Color Selected = Color.FromArgb(219, 234, 254);
        public static readonly Color Field = Color.FromArgb(252, 252, 250);

        static Icon icon;
        // The app's own multi-size icon (crisp in the taskbar and title bar).
        public static Icon AppIcon
        {
            get
            {
                if (icon != null) return icon;
                try { using (var st = typeof(Look).Assembly.GetManifestResourceStream("app.ico")) icon = new Icon(st); } catch { }
                return icon;
            }
        }

        public static Bitmap AppImage(int px)
        {
            try
            {
                using (var st = typeof(Look).Assembly.GetManifestResourceStream("mark.png"))
                using (var img = Image.FromStream(st))
                {
                    var b = new Bitmap(px, px);
                    using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, px, px); }
                    return b;
                }
            }
            catch { return null; }
        }

        public static Button MakeButton(string text, string style = "", int minWidth = 180)
        {
            var b = new RoundButton { Text = text, Font = Button, Height = 62, AutoSize = false, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 14, 0) };
            b.Width = Math.Max(minWidth, TextRenderer.MeasureText(text, Button).Width + 48);
            if (style == "primary") { b.BackColor = Accent; b.ForeColor = Color.White; }
            else if (style == "publish") { b.BackColor = Publish; b.ForeColor = Color.White; }
            else { b.BackColor = Color.White; b.ForeColor = Text; b.Border = Line; }
            return b;
        }

        public static void Retext(Button b, string text, int minWidth = 180)
        {
            b.Text = text; b.Width = Math.Max(minWidth, TextRenderer.MeasureText(text, Button).Width + 44);
        }
    }

    public static class Round
    {
        public static GraphicsPath Path(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Mix(Color a, Color b, double t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        // Puts a text box inside a rounded frame in the same spot. The text box keeps working as before.
        // Whether the box itself is set to show. t.Visible is false for every box on a window that isn't open yet,
        // which used to hide the frame (and the box) for good on dialogs like "Email to publisher".
        static bool OwnVisible(Control c)
        {
            try
            {
                var m = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new[] { typeof(int) }, null);
                if (m != null) return (bool)m.Invoke(c, new object[] { 0x2 });   // STATE_VISIBLE in .NET Framework
                var f = typeof(Control).GetField("is_visible", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (f != null) return (bool)f.GetValue(c);   // Mono, for tests
            }
            catch { }
            return c.Parent == null || c.Parent.Visible ? c.Visible : true;
        }

        public static Control Frame(TextBox t, int radius = 12)
        {
            var parent = t.Parent;
            var box = new RoundPanel { Radius = radius, Border = Look.Line, Focus = t, BackColor = Color.White };
            t.BorderStyle = BorderStyle.None; t.BackColor = Color.White;
            if (t.Dock != DockStyle.None)
            {
                box.Dock = t.Dock; t.Dock = DockStyle.Fill; box.Padding = new Padding(14, 10, 6, 10);
            }
            else
            {
                int line = Math.Max(t.PreferredHeight, TextRenderer.MeasureText("Ag", t.Font).Height + 2);
                int h = t.Multiline ? t.Height : Math.Max(line, t.Height);
                box.Location = new Point(t.Left, t.Top - 4); box.Size = new Size(t.Width, h + 18); box.Anchor = t.Anchor;
                t.Width = box.Width - 24;
                if (t.Multiline) { t.Location = new Point(14, 9); t.Height = box.Height - 18; }
                else
                {
                    t.Location = new Point(14, (box.Height - t.Height) / 2);
                    t.SizeChanged += (o, e) =>
                    {
                        if (box.Height < t.Height + 18) box.Height = t.Height + 18;
                        t.Top = (box.Height - t.Height) / 2;
                    };
                }
                t.Anchor = t.Multiline ? AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            }
            box.Visible = OwnVisible(t);
            if (parent != null)
            {
                int idx = parent.Controls.GetChildIndex(t);
                parent.Controls.Remove(t); parent.Controls.Add(box); parent.Controls.SetChildIndex(box, idx);
            }
            box.Controls.Add(t);
            t.GotFocus += (o, e) => box.Invalidate(); t.LostFocus += (o, e) => box.Invalidate();
            return box;
        }
    }

    // A panel with rounded corners. Corners show the parent's color; Border draws an outline.
    public class RoundPanel : Panel
    {
        public int Radius = 14;
        public Color Border = Color.Empty;
        public Control Focus;
        public RoundPanel() { DoubleBuffered = true; ResizeRedraw = true; SetStyle(ControlStyles.SupportsTransparentBackColor, true); }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool focused = Focus != null && Focus.ContainsFocus;
            float inset = Border.IsEmpty && !focused ? 0 : 1.5f;
            using (var path = Round.Path(new RectangleF(inset, inset, Width - 1 - inset * 2, Height - 1 - inset * 2), Radius))
            {
                using (var b = new SolidBrush(BackColor)) g.FillPath(b, path);
                if (focused) using (var pen = new Pen(Look.Accent, 2.5f)) g.DrawPath(pen, path);
                else if (!Border.IsEmpty) using (var pen = new Pen(Border, 1.5f)) g.DrawPath(pen, path);
            }
        }
    }

    // A button with rounded corners, a hover color and a pressed color.
    public class RoundButton : Button
    {
        public int Radius = 14;
        public Color Border = Color.Empty;
        bool hover, down;

        public RoundButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Color.White);
            try { ButtonRenderer.DrawParentBackground(g, ClientRectangle, this); } catch { }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool light = BackColor.GetBrightness() > 0.85f;
            Color fill = BackColor, text = ForeColor, edge = Border;
            if (!Enabled) { fill = Look.Side; text = Look.Muted; edge = Look.Line; }
            else if (down) fill = light ? Color.FromArgb(229, 231, 235) : Round.Mix(BackColor, Color.Black, 0.22);
            else if (hover) fill = light ? Color.FromArgb(243, 244, 246) : Round.Mix(BackColor, Color.Black, 0.12);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            // soft shadow under colored buttons
            if (Enabled && !light && !down)
                using (var sp = Round.Path(new RectangleF(1, 3, Width - 3, Height - 4), Radius))
                using (var sb = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillPath(sb, sp);
            using (var path = Round.Path(r, Radius))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!edge.IsEmpty) using (var pen = new Pen(hover && Enabled ? Look.Muted : edge, 1.5f)) g.DrawPath(pen, path);
                if (Focused && ShowFocusCues)
                    using (var fr = Round.Path(new RectangleF(4, 4, Width - 9, Height - 9), Math.Max(4, Radius - 3)))
                    using (var pen = new Pen(light ? Look.Accent : Color.FromArgb(200, 255, 255, 255), 2f) { DashStyle = DashStyle.Solid }) g.DrawPath(pen, fr);
            }
            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(r), text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    public static class Fit
    {
        // Keeps a window inside the screen (laptops with display scaling have less room than it looks).
        public static void ToScreen(Form f)
        {
            f.Load += (o, e) =>
            {
                var area = Screen.FromControl(f).WorkingArea;
                int w = Math.Min(f.Width, area.Width - 20), h = Math.Min(f.Height, area.Height - 20);
                f.Size = new Size(w, h);
                f.Location = new Point(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2);
            };
        }
    }

    // A large, plain message box with buttons labelled in words.
    public static class Dialogs
    {
        public static int Show(IWin32Window owner, string text, params string[] buttons)
        {
            if (buttons.Length == 0) buttons = new[] { "OK" };
            using (var f = new Form { Text = App.Name, ShowIcon = false, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Font = Look.Big, BackColor = Color.White, ShowInTaskbar = owner == null, AutoScaleMode = AutoScaleMode.Dpi })
            {
                var label = new Label { Text = text, Font = new Font("Segoe UI", 18f), ForeColor = Look.Text, Location = new Point(32, 28), MaximumSize = new Size(700, 0), AutoSize = true };
                f.Controls.Add(label);
                var h = label.GetPreferredSize(new Size(700, 0)).Height;
                var bar = new Panel { Dock = DockStyle.Bottom, Height = 92, BackColor = Color.FromArgb(249, 250, 251) };
                f.Controls.Add(bar);
                f.ClientSize = new Size(764, Math.Max(220, h + 28 + 40 + 92));
                int result = -1, x = f.ClientSize.Width - 24;
                for (int i = buttons.Length - 1; i >= 0; i--)
                {
                    var b = Look.MakeButton(buttons[i], i == 0 ? "primary" : "", 150);
                    b.Height = 58; x -= b.Width; b.Location = new Point(x, 17); x -= 12;
                    int idx = i; b.Click += (s, e) => { result = idx; f.Close(); };
                    bar.Controls.Add(b);
                    if (i == 0) f.AcceptButton = b;
                }
                f.ShowDialog(owner);
                return result;
            }
        }

        public static void Info(IWin32Window owner, string text) => Show(owner, text, "OK");
        public static bool Ask(IWin32Window owner, string text, string yes, string no) => Show(owner, text, yes, no) == 0;
    }

    // Woodland camo drawn in code, with a dark band behind the title so the white text stays readable.
    public class CamoBanner : Panel
    {
        Bitmap camo, mark;
        public string Title = App.Name;
        public string Subtitle = "Write it. Polish it. Publish it.";
        static readonly Font TitleFont = new Font("Georgia", 30f, FontStyle.Bold);
        static readonly Font SubFont = new Font("Segoe UI Semibold", 15f);

        public CamoBanner() { Dock = DockStyle.Top; Height = 104; BackColor = Look.Forest; DoubleBuffered = true; ResizeRedraw = true; }

        static Bitmap Draw(int w, int h)
        {
            var bmp = new Bitmap(Math.Max(w, 1), Math.Max(h, 1));
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.FromArgb(86, 107, 62));
                var shades = new[] { Color.FromArgb(52, 74, 40), Color.FromArgb(107, 89, 59), Color.FromArgb(128, 135, 88), Color.FromArgb(33, 40, 28) };
                var rnd = new Random(1944);
                int count = w * h / 900;
                for (int i = 0; i < count; i++)
                {
                    using (var brush = new SolidBrush(shades[i % shades.Length]))
                    {
                        int cx = rnd.Next(-40, w + 40), cy = rnd.Next(-30, h + 30), r = rnd.Next(14, 46);
                        var pts = new PointF[7];
                        for (int k = 0; k < 7; k++)
                        {
                            double a = 2 * Math.PI * k / 7, rr = r * (0.55 + rnd.NextDouble() * 0.7);
                            pts[k] = new PointF((float)(cx + Math.Cos(a) * rr * 1.7), (float)(cy + Math.Sin(a) * rr));
                        }
                        g.FillClosedCurve(brush, pts, FillMode.Winding, 0.6f);
                    }
                }
            }
            return bmp;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            try
            {
                if (camo == null || camo.Width < Width || camo.Height != Height) { camo?.Dispose(); camo = Draw(Width + 200, Height); }
                g.DrawImage(camo, 0, 0);
            }
            catch { g.Clear(Look.Forest); }
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var size = g.MeasureString(Title, TitleFont);
            if (mark == null) mark = Look.AppImage(64);
            int tx = mark != null ? 112 : 30;
            int bandW = Math.Min(Width - 20, (int)size.Width + tx + 44);
            using (var band = new SolidBrush(Color.FromArgb(205, 20, 36, 24)))
            using (var path = Round.Path(new RectangleF(-30, -30, bandW + 30, Height + 30), 26))
                g.FillPath(band, path);
            if (mark != null) g.DrawImage(mark, 30, (Height - 64) / 2, 64, 64);
            g.DrawString(Title, TitleFont, Brushes.White, tx, 10);
            using (var sub = new SolidBrush(Color.FromArgb(220, 232, 214))) g.DrawString(Subtitle, SubFont, sub, tx + 3, 62);
            // soft shadow along the bottom edge
            using (var sh = new LinearGradientBrush(new Rectangle(0, Height - 8, Width, 8), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(70, 0, 0, 0), LinearGradientMode.Vertical))
                g.FillRectangle(sh, 0, Height - 8, Width, 8);
        }
    }

    public static class Icons
    {
        // Draft gray dot, With the editor amber clock, Edited green check, Published blue envelope, Problem red "!".
        public static ImageList Make()
        {
            var list = new ImageList { ImageSize = new Size(44, 56), ColorDepth = ColorDepth.Depth32Bit };
            foreach (var kind in new[] { "Draft", "Queued", "Edited", "Published", "Problem", "Changed" }) list.Images.Add(kind, Draw(kind));
            return list;
        }

        static Bitmap Draw(string kind)
        {
            var bmp = new Bitmap(44, 56);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(2, 8);
                var col = kind == "Queued" ? Color.FromArgb(245, 158, 11) : kind == "Edited" ? Look.Publish : kind == "Published" ? Look.Accent : kind == "Problem" ? Color.FromArgb(220, 38, 38) : kind == "Changed" ? Color.FromArgb(156, 163, 175) : Look.Line;
                using (var b = new SolidBrush(col)) g.FillEllipse(b, 6, 6, 28, 28);
                using (var pen = new Pen(Color.White, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    switch (kind)
                    {
                        case "Edited": g.DrawLines(pen, new[] { new Point(13, 20), new Point(18, 25), new Point(27, 15) }); break;
                        case "Published": pen.Width = 2; g.DrawRectangle(pen, 12, 14, 16, 12); g.DrawLines(pen, new[] { new Point(12, 14), new Point(20, 21), new Point(28, 14) }); break;
                        case "Queued": pen.Width = 2; g.DrawEllipse(pen, 12, 12, 16, 16); g.DrawLines(pen, new[] { new Point(20, 15), new Point(20, 20), new Point(24, 22) }); break;
                        case "Problem": using (var f = new Font("Segoe UI", 15f, FontStyle.Bold)) g.DrawString("!", f, Brushes.White, 13, 5); break;
                        case "Changed": pen.Width = 2.5f; g.DrawLine(pen, 13, 27, 26, 14); g.DrawLine(pen, 13, 27, 17, 27); break;
                        default: g.FillEllipse(Brushes.White, 15, 15, 10, 10); break;
                    }
                }
            }
            return bmp;
        }
    }
    // The "Email to publisher" window: who it goes to, the file, then the subject and message he can change.
    // Rows size themselves to the text, so nothing is cut off at large fonts or high screen scaling.
    public static class EmailReview
    {
        public static Form Build(string to, string subject, string body, string attachment, out TextBox subj, out TextBox bodyBox)
        {
            var f = new Form { Text = App.Name + "  -  Email to publisher", Size = new Size(1040, 780), MinimumSize = new Size(760, 600), StartPosition = FormStartPosition.CenterParent, Font = Look.Big, AutoScaleMode = AutoScaleMode.Dpi, BackColor = Color.White };
            if (Look.AppIcon != null) f.Icon = Look.AppIcon;
            Fit.ToScreen(f);
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20, 16, 20, 8), BackColor = Color.White };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Label Line(string text, Font font, Color color) => new Label { Text = text, AutoSize = true, Font = font, ForeColor = color, Margin = new Padding(0, 4, 0, 4), MaximumSize = new Size(960, 0) };
            grid.Controls.Add(Line("To:  " + to, Look.Big, Look.Text));
            grid.Controls.Add(Line("Attached:  " + attachment, Look.Big, Look.Text));
            grid.Controls.Add(Line("Subject", Look.Small, Look.Muted));
            subj = new TextBox { Text = subject, Dock = DockStyle.Fill };
            var subjHolder = new Panel { Dock = DockStyle.Fill, Height = subj.PreferredHeight + 22, Margin = new Padding(0, 0, 0, 10) };
            subjHolder.Controls.Add(subj);
            grid.Controls.Add(subjHolder);
            grid.Controls.Add(Line("Message", Look.Small, Look.Muted));
            bodyBox = new TextBox { Text = body, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 18f), AcceptsReturn = true };
            var bodyHolder = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            bodyHolder.Controls.Add(bodyBox);
            grid.Controls.Add(bodyHolder);
            for (int i = 0; i < 6; i++) grid.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Absolute, subjHolder.Height + 10) : new RowStyle(SizeType.AutoSize));
            grid.RowStyles[5] = new RowStyle(SizeType.Percent, 100);
            Round.Frame(subj, 10); Round.Frame(bodyBox, 12);

            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 92, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 14, 16, 14), BackColor = Color.FromArgb(249, 250, 251) };
            var send = Look.MakeButton("Send it", "primary", 180); send.DialogResult = DialogResult.OK;
            var cancel = Look.MakeButton("Don't send", "", 180); cancel.DialogResult = DialogResult.Cancel;
            row.Controls.Add(send); row.Controls.Add(cancel);
            f.Controls.Add(grid); f.Controls.Add(row);
            f.AcceptButton = send; f.CancelButton = cancel;
            var b = bodyBox;
            f.Shown += (o, e) => { b.Focus(); b.SelectionStart = b.TextLength; b.SelectionLength = 0; };
            return f;
        }
    }
}
