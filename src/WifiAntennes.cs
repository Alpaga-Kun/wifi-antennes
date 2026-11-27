// Wi-Fi Antennes - aide au placement des antennes Wi-Fi
// Fenetre principale, theme et controles graphiques. Le moteur de mesure est dans Engine.cs.
// Compilation : voir build.ps1 (csc .NET Framework 4.x, aucune dependance).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Wi-Fi Antennes")]
[assembly: System.Reflection.AssemblyProduct("Wi-Fi Antennes")]
[assembly: System.Reflection.AssemblyDescription("Aide au placement des antennes Wi-Fi")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.0.0.0")]
// Securite : les DLL natives (wlanapi.dll) ne sont chargees que depuis System32,
// jamais depuis le dossier de l'exe ou le dossier courant (anti DLL hijacking).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace WifiAntennes
{
    // ------------------------------------------------------------------ Theme
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(20, 20, 24);
        public static readonly Color Card = Color.FromArgb(32, 32, 38);
        public static readonly Color Hover = Color.FromArgb(48, 48, 56);
        public static readonly Color Border = Color.FromArgb(52, 52, 60);
        public static readonly Color Track = Color.FromArgb(52, 52, 60);
        public static readonly Color Fg = Color.FromArgb(236, 236, 241);
        public static readonly Color Muted = Color.FromArgb(150, 150, 162);
        public static readonly Color Accent = Color.FromArgb(88, 166, 255);
        public static readonly Color Good = Color.FromArgb(46, 204, 113);
        public static readonly Color Bad = Color.FromArgb(231, 76, 60);
        public static readonly Color Warn = Color.FromArgb(241, 160, 40);
        public static readonly Color Side = Color.FromArgb(26, 26, 31);
        public const string GHome = "\uE80F", GLive = "\uE7AD", GPro = "\uE9D9", GBolt = "\uE945", GBulb = "\uE82F",
            GLock = "\uE72E", GCopy = "\uE8C8", GDoc = "\uE8A5", GGear = "\uE713", GUndo = "\uE7A7", GWarn = "\uE7BA", GInfo = "\uE946", GLink = "\uE839";
        public const double Min = -95, Max = -45;
        public static string IconFontName = "Segoe MDL2 Assets";

        public const string GWifi = "", GStar = "", GPin = "", GEdit = "",
            GRefresh = "", GVolume = "", GPinTop = "", GSave = "",
            GUp = "", GDown = "", GFlat = "",
            GTest = "", GPlay = "", GSkip = "", GAdd = "", GCheck = "", GCancel = "";

        public static void Init()
        {
            using (var fc = new InstalledFontCollection())
                foreach (var f in fc.Families)
                    if (f.Name == "Segoe Fluent Icons") { IconFontName = f.Name; break; }
        }

        public static Font Icon(float size) { return new Font(IconFontName, size, FontStyle.Regular, GraphicsUnit.Point); }
        public static Font Ui(float size, FontStyle st = FontStyle.Regular) { return new Font("Segoe UI", size, st, GraphicsUnit.Point); }

        public static Color LevelColor(double d)
        {
            if (d >= -60) return Color.FromArgb(46, 204, 113);
            if (d >= -67) return Color.FromArgb(163, 217, 72);
            if (d >= -72) return Color.FromArgb(241, 196, 15);
            if (d >= -78) return Color.FromArgb(230, 126, 34);
            return Color.FromArgb(231, 76, 60);
        }

        public static string LevelName(double d)
        {
            if (d >= -60) return "Excellent";
            if (d >= -67) return "Bon";
            if (d >= -72) return "Moyen";
            if (d >= -78) return "Faible";
            return "Très faible";
        }

        public static string Fmt(double d) { return d.ToString("0.#"); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // ------------------------------------------------------------------ Controles graphiques
    class Card : Panel
    {
        public string Title;
        public Card(string title)
        {
            Title = title;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float k = g.DpiX / 96f;
            using (var path = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), 10 * k))
            using (var b = new SolidBrush(Theme.Card))
            using (var p = new Pen(Theme.Border))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            if (!string.IsNullOrEmpty(Title))
                using (var f = Theme.Ui(8.5f, FontStyle.Bold))
                using (var tb = new SolidBrush(Theme.Muted))
                    g.DrawString(Title.ToUpperInvariant(), f, tb, 12 * k, 8 * k);
        }
    }

    class Canvas : Control
    {
        public Canvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }
    }

    class Dial : Canvas
    {
        public double? Value, Best, Ref;

        static float Ang(double d)
        {
            double t = (d - Theme.Min) / (Theme.Max - Theme.Min);
            if (t < 0) t = 0; if (t > 1) t = 1;
            return (float)(150 + 240 * t);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            float D = Math.Min(Width - 30 * k, (Height - 12 * k) * 1.33f);
            float cx = Width / 2f, top = 6 * k;
            var outer = new RectangleF(cx - D / 2, top, D, D);
            float tw = 16 * k;

            // zones de couleur (anneau fin exterieur)
            double[] z = { -95, -78, -72, -67, -60, -45 };
            var zr = RectangleF.Inflate(outer, -3 * k, -3 * k);
            for (int i = 0; i < 5; i++)
            {
                float a0 = Ang(z[i]), a1 = Ang(z[i + 1]);
                using (var p = new Pen(Theme.LevelColor(z[i] + 0.1), 3 * k))
                    g.DrawArc(p, zr, a0 + 0.8f, a1 - a0 - 1.6f);
            }

            // piste + valeur
            var track = RectangleF.Inflate(outer, -(12 * k + tw / 2), -(12 * k + tw / 2));
            using (var p = new Pen(Theme.Track, tw))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, track, 150, 240);
            }
            if (Value.HasValue)
            {
                float sweep = Ang(Value.Value) - 150;
                if (sweep < 1) sweep = 1;
                using (var p = new Pen(Theme.LevelColor(Value.Value), tw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawArc(p, track, 150, sweep);
                }
            }

            float tcx = track.X + track.Width / 2, tcy = track.Y + track.Height / 2, tr = track.Width / 2;
            Action<double, Color> tick = (d, col) =>
            {
                double a = Ang(d) * Math.PI / 180;
                float r1 = tr - tw / 2 - 3 * k, r2 = tr + tw / 2 + 3 * k;
                using (var p = new Pen(col, 3 * k))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, tcx + r1 * (float)Math.Cos(a), tcy + r1 * (float)Math.Sin(a),
                                  tcx + r2 * (float)Math.Cos(a), tcy + r2 * (float)Math.Sin(a));
                }
            };
            if (Ref.HasValue) tick(Ref.Value, Theme.Accent);
            if (Best.HasValue) tick(Best.Value, Color.White);

            // bornes de l'echelle
            using (var f = Theme.Ui(7.5f))
            using (var b = new SolidBrush(Theme.Muted))
            {
                double a0 = 150 * Math.PI / 180, a1 = 30 * Math.PI / 180;
                float rr = tr + 4 * k;
                g.DrawString("-95", f, b, tcx + rr * (float)Math.Cos(a0) - 8 * k, tcy + rr * (float)Math.Sin(a0) - 6 * k);
                g.DrawString("-45", f, b, tcx + rr * (float)Math.Cos(a1) - 12 * k, tcy + rr * (float)Math.Sin(a1) - 6 * k);
            }

            // textes centraux
            string v = Value.HasValue ? Theme.Fmt(Value.Value) : "—";
            Color vc = Value.HasValue ? Theme.LevelColor(Value.Value) : Theme.Muted;
            using (var f = Theme.Ui(30f, FontStyle.Bold))
            using (var b = new SolidBrush(vc))
            {
                var sz = g.MeasureString(v, f);
                g.DrawString(v, f, b, tcx - sz.Width / 2, tcy - sz.Height * 0.72f);
            }
            using (var f = Theme.Ui(9.5f))
            using (var b = new SolidBrush(Theme.Muted))
            {
                var sz = g.MeasureString("dBm", f);
                g.DrawString("dBm", f, b, tcx - sz.Width / 2, tcy + 6 * k);
            }
            string lvl = Value.HasValue ? Theme.LevelName(Value.Value) : "Recherche…";
            using (var f = Theme.Ui(13f, FontStyle.Bold))
            using (var b = new SolidBrush(vc))
            {
                var sz = g.MeasureString(lvl, f);
                g.DrawString(lvl, f, b, tcx - sz.Width / 2, tcy + 26 * k);
            }
        }
    }

    class Graph : Canvas
    {
        public List<double> Data = new List<double>();
        public double? Ref;
        public int MaxPts = 72;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            double lo = -90, hi = -50;
            float L = 30 * k, R = Width - 6 * k, T = 6 * k, B = Height - 6 * k;
            Func<double, float> Y = d =>
            {
                double c = Math.Max(lo, Math.Min(hi, d));
                return (float)(B - (B - T) * (c - lo) / (hi - lo));
            };

            double[] z = { -90, -78, -72, -67, -60, -50 };
            for (int i = 0; i < 5; i++)
                using (var b = new SolidBrush(Color.FromArgb(20, Theme.LevelColor(z[i] + 0.1))))
                    g.FillRectangle(b, L, Y(z[i + 1]), R - L, Y(z[i]) - Y(z[i + 1]));

            using (var f = Theme.Ui(7.5f))
            using (var b = new SolidBrush(Theme.Muted))
                foreach (double t in new double[] { -78, -72, -67, -60 })
                {
                    float y = Y(t);
                    using (var p = new Pen(Color.FromArgb(90, Theme.LevelColor(t + 0.1))))
                    {
                        p.DashStyle = DashStyle.Dash;
                        g.DrawLine(p, L, y, R, y);
                    }
                    g.DrawString(t.ToString(), f, b, 0, y - 7 * k);
                }

            if (Ref.HasValue)
                using (var p = new Pen(Theme.Accent, 1.5f * k))
                {
                    p.DashStyle = DashStyle.Dot;
                    g.DrawLine(p, L, Y(Ref.Value), R, Y(Ref.Value));
                }

            if (Data.Count >= 2)
            {
                int start = Math.Max(0, Data.Count - MaxPts);
                float step = (R - L) / (MaxPts - 1);
                var pts = new List<PointF>();
                for (int i = start; i < Data.Count; i++) pts.Add(new PointF(L + (i - start) * step, Y(Data[i])));
                var area = new List<PointF>(pts);
                area.Add(new PointF(pts[pts.Count - 1].X, B));
                area.Add(new PointF(pts[0].X, B));
                using (var b = new SolidBrush(Color.FromArgb(26, 255, 255, 255))) g.FillPolygon(b, area.ToArray());
                using (var p = new Pen(Color.White, 2 * k)) { p.LineJoin = LineJoin.Round; g.DrawLines(p, pts.ToArray()); }
                var last = pts[pts.Count - 1];
                using (var b = new SolidBrush(Theme.LevelColor(Data[Data.Count - 1])))
                    g.FillEllipse(b, last.X - 5 * k, last.Y - 5 * k, 10 * k, 10 * k);
            }
            else
            {
                using (var f = Theme.Ui(10f))
                using (var b = new SolidBrush(Theme.Muted))
                {
                    string s = "En attente des premières mesures…";
                    var sz = g.MeasureString(s, f);
                    g.DrawString(s, f, b, (Width - sz.Width) / 2, (Height - sz.Height) / 2);
                }
            }
        }
    }

    class IconButton : Control
    {
        public string Glyph;
        public bool Toggle, Checked, Primary, Radio;
        bool hover;
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        public IconButton(string glyph, string text)
        {
            Glyph = glyph; Text = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = Theme.Ui(9.5f);
            BackColor = Theme.Bg;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { if (!Enabled) return; if (Radio) Checked = true; else if (Toggle) Checked = !Checked; Invalidate(); base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            float k = g.DpiX / 96f;
            bool on = (Toggle || Radio) && Checked;
            Color bg = Primary ? (hover ? Color.FromArgb(118, 186, 255) : Theme.Accent)
                               : (on ? Color.FromArgb(58, Theme.Accent) : (hover ? Theme.Hover : Theme.Card));
            Color bd = (on || Primary) ? Theme.Accent : Theme.Border;
            if (!Enabled) { bg = Theme.Card; bd = Theme.Border; }
            using (var path = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), 7 * k))
            using (var b = new SolidBrush(bg))
            using (var p = new Pen(bd))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
            Color fgc = (on || Primary) ? Color.White : ((Toggle || Radio) ? Theme.Muted : Theme.Fg);
            if (!Enabled) fgc = Color.FromArgb(95, 95, 105);
            using (var fi = Theme.Icon(11f))
            using (var b = new SolidBrush((on && !Primary && Enabled) ? Theme.Accent : fgc))
            {
                var sz = g.MeasureString(Glyph, fi);
                g.DrawString(Glyph, fi, b, 10 * k, (Height - sz.Height) / 2 + 1 * k);
            }
            using (var b = new SolidBrush(fgc))
            {
                var sz = g.MeasureString(Text, Font);
                g.DrawString(Text, Font, b, 32 * k, (Height - sz.Height) / 2);
            }
        }
    }

    // ------------------------------------------------------------------ Boite de saisie
    static class Prompt
    {
        static Point SP(float k, int x, int y) { return new Point((int)Math.Round(x * k), (int)Math.Round(y * k)); }
        static Size SZ(float k, int w, int h) { return new Size((int)Math.Round(w * k), (int)Math.Round(h * k)); }
        public static string Ask(IWin32Window owner, string title, string message, string def)
        {
            using (var f = new Form())
            {
                float k; using (var g0 = f.CreateGraphics()) k = g0.DpiX / 96f;
                f.AutoScaleMode = AutoScaleMode.None;
                f.Text = title; f.BackColor = Theme.Bg; f.ForeColor = Theme.Fg; f.Font = Theme.Ui(10f);
                f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MinimizeBox = false; f.MaximizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent; f.ShowInTaskbar = false; f.TopMost = true;
                f.ClientSize = SZ(k, 420, 136);
                var l = new Label { Text = message, Location = SP(k, 16, 14), Size = SZ(k, 390, 22) };
                var tb = new TextBox { Text = def, Location = SP(k, 18, 42), Size = SZ(k, 384, 26), BackColor = Theme.Card, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle };
                var ok = new Button { Text = "Enregistrer", DialogResult = DialogResult.OK, Location = SP(k, 206, 88), Size = SZ(k, 98, 32), FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White };
                var ca = new Button { Text = "Annuler", DialogResult = DialogResult.Cancel, Location = SP(k, 310, 88), Size = SZ(k, 92, 32), FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Fg };
                ok.FlatAppearance.BorderSize = 0; ca.FlatAppearance.BorderColor = Theme.Border;
                f.Controls.AddRange(new Control[] { l, tb, ok, ca });
                tb.MaxLength = 200;
                f.AcceptButton = ok; f.CancelButton = ca;
                f.Shown += (s, e) => { tb.SelectAll(); tb.Focus(); };
                return f.ShowDialog(owner) == DialogResult.OK ? tb.Text.Trim() : null;
            }
        }
    }

}
