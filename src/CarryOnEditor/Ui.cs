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

        public static Button MakeButton(string text, string style = "", int minWidth = 180)
        {
            var b = new Button { Text = text, Font = Button, Height = 62, AutoSize = false, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 14, 0), UseVisualStyleBackColor = false };
            b.Width = Math.Max(minWidth, TextRenderer.MeasureText(text, Button).Width + 44);
            if (style == "primary") { b.BackColor = Accent; b.ForeColor = Color.White; b.FlatAppearance.BorderSize = 0; }
            else if (style == "publish") { b.BackColor = Publish; b.ForeColor = Color.White; b.FlatAppearance.BorderSize = 0; }
            else { b.BackColor = Color.White; b.ForeColor = Text; b.FlatAppearance.BorderColor = Line; }
            return b;
        }

        public static void Retext(Button b, string text, int minWidth = 180)
        {
            b.Text = text; b.Width = Math.Max(minWidth, TextRenderer.MeasureText(text, Button).Width + 44);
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
            using (var f = new Form { Text = App.Name, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Font = Look.Big, BackColor = Color.White, ShowInTaskbar = owner == null, AutoScaleMode = AutoScaleMode.Dpi })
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
        Bitmap camo;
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
            var size = g.MeasureString(Title, TitleFont);
            int bandW = Math.Min(Width - 20, (int)size.Width + 70);
            using (var band = new SolidBrush(Color.FromArgb(205, 20, 36, 24))) g.FillRectangle(band, 0, 0, bandW, Height);
            g.DrawString(Title, TitleFont, Brushes.White, 30, 10);
            using (var sub = new SolidBrush(Color.FromArgb(220, 232, 214))) g.DrawString(Subtitle, SubFont, sub, 33, 62);
        }
    }

    public static class Icons
    {
        // Draft gray dot, With the editor amber clock, Edited green check, Published blue envelope, Problem red "!".
        public static ImageList Make()
        {
            var list = new ImageList { ImageSize = new Size(40, 40), ColorDepth = ColorDepth.Depth32Bit };
            foreach (var kind in new[] { "Draft", "Queued", "Edited", "Published", "Problem", "Changed" }) list.Images.Add(kind, Draw(kind));
            return list;
        }

        static Bitmap Draw(string kind)
        {
            var bmp = new Bitmap(40, 40);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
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
}
