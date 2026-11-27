// Wi-Fi Antennes - orientation en direct
// Grand affichage + bip dont la hauteur suit le signal : on regle les antennes sans regarder l'ecran.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace WifiAntennes
{
    // Bips joues en arriere-plan ; un bip demande pendant qu'un autre joue est ignore
    static class Tone
    {
        static int busy;
        public static void Play(params int[] freqMs)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { for (int i = 0; i + 1 < freqMs.Length; i += 2) Console.Beep(Math.Max(100, Math.Min(4000, freqMs[i])), freqMs[i + 1]); }
                catch { }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
        }
        // -95 dBm -> grave (330 Hz), -45 dBm -> aigu (1650 Hz)
        public static int Pitch(double dbm)
        {
            double t = Math.Max(0, Math.Min(1, (dbm - Theme.Min) / (Theme.Max - Theme.Min)));
            return (int)(330 * Math.Pow(5, t));
        }
    }

    class LiveMeter : Canvas
    {
        public double? Value, Ref, Best;
        public bool Missed;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            Color vc = !Value.HasValue || Missed ? Theme.Muted : Theme.LevelColor(Value.Value);
            string v = Value.HasValue ? Theme.Fmt(Value.Value) : "—";

            float vx = 10 * k, vw;
            using (var f = Theme.Ui(50f, FontStyle.Bold)) using (var b = new SolidBrush(vc))
            {
                var sz = g.MeasureString(v, f);
                vw = sz.Width;
                g.DrawString(v, f, b, vx - 6 * k, -4 * k);
            }
            using (var f = Theme.Ui(12f)) using (var b = new SolidBrush(Theme.Muted))
                g.DrawString("dBm", f, b, vx + vw - 14 * k, 50 * k);
            string lvl = !Value.HasValue ? "En attente de la première mesure…" : (Missed ? "Borne non reçue sur ce scan" : Theme.LevelName(Value.Value));
            using (var f = Theme.Ui(14f, FontStyle.Bold)) using (var b = new SolidBrush(vc))
                g.DrawString(lvl, f, b, vx, 86 * k);

            // ecart par rapport au point de depart
            if (Value.HasValue && Ref.HasValue)
            {
                double d = Math.Round(Value.Value - Ref.Value, 1);
                Color dc = d >= 2 ? Theme.Good : (d <= -2 ? Theme.Bad : Theme.Muted);
                string glyph = d >= 2 ? Theme.GUp : (d <= -2 ? Theme.GDown : Theme.GFlat);
                string txt = (d > 0 ? "+" : "") + Theme.Fmt(d) + " dB";
                string cap = d >= 2 ? "mieux qu'au départ" : (d <= -2 ? "moins bien qu'au départ" : "comme au départ");
                float rx = Width - 236 * k;
                using (var f = Theme.Icon(26f)) using (var b = new SolidBrush(dc)) g.DrawString(glyph, f, b, rx, 12 * k);
                using (var f = Theme.Ui(26f, FontStyle.Bold)) using (var b = new SolidBrush(dc)) g.DrawString(txt, f, b, rx + 48 * k, 2 * k);
                using (var f = Theme.Ui(10.5f)) using (var b = new SolidBrush(dc)) g.DrawString(cap, f, b, rx + 54 * k, 50 * k);
            }

            // barre de niveau avec reperes « depart » et « record »
            float bx = 12 * k, bw = Width - 24 * k, by = 140 * k, bh = 22 * k;
            Func<double, float> X = d => bx + bw * (float)Math.Max(0, Math.Min(1, (d - Theme.Min) / (Theme.Max - Theme.Min)));
            using (var path = Theme.Round(new RectangleF(bx, by, bw, bh), bh / 2)) using (var b = new SolidBrush(Theme.Track)) g.FillPath(b, path);
            if (Value.HasValue)
            {
                float w = Math.Max(bh, X(Value.Value) - bx);
                using (var path = Theme.Round(new RectangleF(bx, by, w, bh), bh / 2)) using (var b = new SolidBrush(vc)) g.FillPath(b, path);
            }
            double[] z = { -78, -72, -67, -60 };
            using (var p = new Pen(Color.FromArgb(70, 0, 0, 0), 1.5f * k))
                foreach (double t in z) g.DrawLine(p, X(t), by + 3 * k, X(t), by + bh - 3 * k);
            using (var f = Theme.Ui(8f)) using (var mu = new SolidBrush(Theme.Muted))
            {
                g.DrawString("-95", f, mu, bx, by + bh + 4 * k);
                var sz = g.MeasureString("-45 dBm", f);
                g.DrawString("-45 dBm", f, mu, bx + bw - sz.Width, by + bh + 4 * k);
                Action<double, Color, string, float> mark = (d, col, text, dy) =>
                {
                    float x = X(d);
                    using (var p = new Pen(col, 3 * k)) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; g.DrawLine(p, x, by - 5 * k, x, by + bh + 5 * k); }
                    var ts = g.MeasureString(text, f);
                    float tx = Math.Max(bx + 26 * k, Math.Min(bx + bw - ts.Width - 52 * k, x - ts.Width / 2));
                    using (var b = new SolidBrush(col)) g.DrawString(text, f, b, tx, by + bh + dy * k);
                };
                if (Ref.HasValue) mark(Ref.Value, Theme.Accent, "départ " + Theme.Fmt(Ref.Value), 6);
                if (Best.HasValue) mark(Best.Value, Color.White, "record " + Theme.Fmt(Best.Value), 22);
            }
        }
    }

    class MarksView : Canvas
    {
        public List<Mark> Marks;
        public double? Current;
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            using (var f = Theme.Ui(9f)) using (var fb = Theme.Ui(9f, FontStyle.Bold))
            using (var fg = new SolidBrush(Theme.Fg)) using (var mu = new SolidBrush(Theme.Muted))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                if (Marks == null || Marks.Count == 0)
                {
                    g.DrawString("Quand une position est bonne, clique sur « Mémoriser la position » : elle apparaît ici, classée.", f, mu, new RectangleF(0, 2 * k, Width, 60 * k));
                    return;
                }
                float rowH = 27 * k;
                var top = Marks.OrderByDescending(m => m.Val).Take((int)(Height / rowH)).ToList();
                for (int i = 0; i < top.Count; i++)
                {
                    var m = top[i];
                    float y = i * rowH;
                    Color c = Theme.LevelColor(m.Val);
                    string val = Theme.Fmt(m.Val) + " dBm";
                    var vs = g.MeasureString(val, fb);
                    using (var cb = new SolidBrush(c)) g.DrawString(val, fb, cb, Width - vs.Width, y + 3 * k);
                    if (i == 0) using (var fi = Theme.Icon(9f)) using (var gb = new SolidBrush(Theme.Good)) g.DrawString(Theme.GStar, fi, gb, 0, y + 5 * k);
                    g.DrawString(m.Desc, i == 0 ? fb : f, fg, new RectangleF(18 * k, y + 3 * k, Width - vs.Width - 22 * k, 20 * k), sf);
                }
            }
        }
    }

    class LivePage : Panel
    {
        readonly MainForm main;
        readonly float k;
        int S(int v) { return (int)Math.Round(v * k); }
        Point P(int x, int y) { return new Point(S(x), S(y)); }
        Size Z(int w, int h) { return new Size(S(w), S(h)); }

        LiveMeter meter; InfoList guide; Graph graph; MarksView marksView;
        Label lblSub, lblStatus;
        IconButton btnRef, btnMark, btnReset, btnTone;

        readonly List<double> recent = new List<double>();
        double? display, refv, best;
        // Assistant de reglage antenne par antenne (montee de colline guidee)
        bool asst; int aAntenna = 1, aDir = 1, aPhase, aSince; bool aTriedOther; double aBest, aCompare;
        Label lblAsst; IconButton btnAsstGo, btnAsstStop, btnAsstToggle;
        bool missed, wasLink;
        DateTime lastBeep = DateTime.MinValue;
        double lastBeepVal = double.NaN;
        int count;

        public LivePage(MainForm owner)
        {
            main = owner; k = owner.K;
            BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.Ui(9.5f);
            BuildUi();
            main.Sampled += OnSample;
            main.TargetChanged += () => { if (asst) StopAssistant(); Reset("Réseau ou borne changé : nouvelle série."); };
            main.MarksChanged += () => { marksView.Invalidate(); };
            UpdateGuide();
        }

        Label L(Control parent, string text, int x, int y, int w, int h, Font f, Color c)
        {
            var l = new Label { Text = text, Location = P(x, y), Size = Z(w, h), Font = f, ForeColor = c, BackColor = parent.BackColor };
            parent.Controls.Add(l);
            return l;
        }

        void BuildUi()
        {
            L(this, Theme.GLive, 18, 12, 40, 36, Theme.Icon(20f), Theme.Accent);
            L(this, "Orientation en direct", 56, 6, 600, 30, Theme.Ui(15f, FontStyle.Bold), Theme.Fg);
            lblSub = L(this, "Bouge une antenne, lâche-la, attends le bip : plus il est aigu, mieux tu captes.", 58, 34, 860, 20, Theme.Ui(9f), Theme.Muted);

            var cMeter = new Card("Signal du réseau cible, en direct") { Location = P(20, 62), Size = Z(590, 250) };
            Controls.Add(cMeter);
            meter = new LiveMeter { Location = P(10, 28), Size = Z(570, 214) };
            cMeter.Controls.Add(meter);

            var cGuide = new Card("Guidage") { Location = P(620, 62), Size = Z(300, 250) };
            Controls.Add(cGuide);
            guide = new InfoList { Location = P(12, 32), Size = Z(278, 168) };
            cGuide.Controls.Add(guide);
            btnAsstToggle = new IconButton(Theme.GPro, "Régler antenne par antenne") { Location = P(12, 206), Size = Z(278, 34), Font = Theme.Ui(9f) };
            btnAsstToggle.Click += (s, e) => StartAssistant();
            cGuide.Controls.Add(btnAsstToggle);
            lblAsst = new Label { Location = P(12, 32), Size = Z(278, 150), Font = Theme.Ui(10f), ForeColor = Theme.Fg, BackColor = Theme.Card, Visible = false };
            btnAsstGo = new IconButton(Theme.GPlay, "Commencer") { Location = P(12, 190), Size = Z(186, 34), Primary = true, Visible = false };
            btnAsstStop = new IconButton(Theme.GCancel, "Arrêter") { Location = P(204, 190), Size = Z(86, 34), Visible = false, Font = Theme.Ui(9f) };
            btnAsstGo.Click += (s, e) => AssistStep();
            btnAsstStop.Click += (s, e) => StopAssistant();
            cGuide.Controls.AddRange(new Control[] { lblAsst, btnAsstGo, btnAsstStop });

            var cHist = new Card("Dernières mesures") { Location = P(20, 320), Size = Z(590, 180) };
            Controls.Add(cHist);
            graph = new Graph { Location = P(10, 28), Size = Z(570, 144), MaxPts = 40 };
            cHist.Controls.Add(graph);

            var cMarks = new Card("Meilleures positions notées") { Location = P(620, 320), Size = Z(300, 180) };
            Controls.Add(cMarks);
            marksView = new MarksView { Location = P(12, 32), Size = Z(278, 140), Marks = main.Marks };
            cMarks.Controls.Add(marksView);

            btnRef = Btn(Theme.GPin, "Départ ici", 20, 130);
            btnMark = Btn(Theme.GEdit, "Mémoriser la position", 156, 196); btnMark.Primary = true;
            btnReset = Btn(Theme.GRefresh, "Recommencer", 358, 140);
            btnTone = Btn(Theme.GVolume, "Bip de guidage", 504, 154); btnTone.Toggle = true; btnTone.Checked = true;
            btnRef.Click += (s, e) => { if (display.HasValue) { refv = display; Render(); lblStatus.Text = "Nouveau point de départ : " + Theme.Fmt(display.Value) + " dBm."; } };
            btnMark.Click += (s, e) => main.AddMark(display);
            btnReset.Click += (s, e) => Reset("Série remise à zéro.");
            lblStatus = L(this, "", 668, 517, 252, 20, Theme.Ui(8.5f), Theme.Muted);
        }

        IconButton Btn(string glyph, string text, int x, int w)
        {
            var b = new IconButton(glyph, text) { Location = P(x, 510), Size = Z(w, 34) };
            Controls.Add(b);
            return b;
        }

        void Reset(string msg)
        {
            recent.Clear(); graph.Data.Clear();
            display = null; refv = null; best = null; missed = false; count = 0;
            lblStatus.Text = msg;
            Render();
        }

        void OnSample(Sample s)
        {
            if (IsDisposed) return;
            bool link = main.LinkMode;
            if (link != wasLink) { wasLink = link; recent.Clear(); graph.Data.Clear(); graph.MaxPts = link ? 160 : 40; }
            if (link && !s.Link) return;             // connecte a la cible : on suit le signal de la connexion
            if (s.Repeat) return;                    // meme reception qu'une mesure deja affichee

            if (!s.Rssi.HasValue) { missed = true; Render(); return; }
            missed = false;
            count++;
            recent.Add(s.Rssi.Value);
            while (recent.Count > 3) recent.RemoveAt(0);
            double val = link ? Math.Round(Stats.Median(recent), 1) : s.Rssi.Value;
            display = val;
            graph.Data.Add(val);
            if (graph.Data.Count > 600) graph.Data.RemoveAt(0);
            if (!refv.HasValue && (!link || recent.Count >= 3)) refv = val;
            bool record = false;
            if (!best.HasValue || val > best.Value) { record = best.HasValue && val >= best.Value + 1; best = val; }
            Beep(val, record, link);
            Render();
        }

        void Beep(double val, bool record, bool link)
        {
            if (!Visible || !main.SoundOn || !btnTone.Checked) return;
            if (record) { Tone.Play(Tone.Pitch(val), 90, (int)(Tone.Pitch(val) * 1.5), 140); lastBeep = DateTime.Now; lastBeepVal = val; return; }
            if (link)
            {
                // en direct sur la connexion : un bip quand le signal change, au plus toutes les 600 ms
                double since = (DateTime.Now - lastBeep).TotalMilliseconds;
                if (since < 600 || (Math.Abs(val - lastBeepVal) < 1 && since < 2500)) return;
            }
            lastBeep = DateTime.Now; lastBeepVal = val;
            Tone.Play(Tone.Pitch(val), 110);
        }

        bool Stable()
        {
            int need = main.LinkMode ? 3 : 2;
            if (graph.Data.Count < need) return false;
            var last = graph.Data.Skip(graph.Data.Count - need).ToList();
            return last.Max() - last.Min() <= 2;
        }

        void Render()
        {
            meter.Value = display; meter.Ref = refv; meter.Best = best; meter.Missed = missed;
            meter.Invalidate();
            graph.Ref = refv; graph.Invalidate();
            marksView.Current = display; marksView.Invalidate();
            UpdateGuide();
        }

        static string DirWord(int d) { return d > 0 ? "la DROITE →" : "la GAUCHE ←"; }

        // Mesure fiable = médiane des 2-3 dernières valeurs, si elles sont stables
        bool Measure(out double v)
        {
            v = 0;
            var last = recent.Count > 3 ? recent.GetRange(recent.Count - 3, 3) : new List<double>(recent);
            if (last.Count < 2) return false;
            if (last.Max() - last.Min() > 3) return false;
            v = Math.Round(Stats.Median(last), 1);
            return true;
        }

        void ShowAsst(bool on)
        {
            asst = on;
            guide.Visible = !on; btnAsstToggle.Visible = !on;
            lblAsst.Visible = on; btnAsstGo.Visible = on; btnAsstStop.Visible = on;
        }

        void StartAssistant()
        {
            if (!display.HasValue) { lblStatus.Text = "Attends la première mesure avant de lancer l'assistant."; return; }
            ShowAsst(true);
            aAntenna = 1;
            BeginAntenna();
        }

        void StopAssistant()
        {
            ShowAsst(false);
            lblStatus.Text = "Assistant arrêté. Ton meilleur réglage reste en place.";
            Render();
        }

        void BeginAntenna()
        {
            aPhase = 0; aDir = 1; aTriedOther = false;
            lblAsst.Text = "Antenne " + aAntenna + "\n\nMets-la à peu près droite pour partir, lâche-la, attends une mesure, puis clique « Commencer ».";
            btnAsstGo.Glyph = Theme.GPlay; btnAsstGo.Text = "Commencer"; btnAsstGo.Invalidate();
        }

        void Instruct(string text, string btn)
        {
            lblAsst.Text = text;
            aSince = count;
            btnAsstGo.Glyph = Theme.GEdit; btnAsstGo.Text = btn; btnAsstGo.Invalidate();
        }

        void AssistStep()
        {
            double v;
            if (aPhase == 0)
            {
                if (!Measure(out v)) { lblStatus.Text = "Attends 2 mesures stables (lâche l'antenne)."; return; }
                aBest = v; aCompare = v; aDir = 1; aTriedOther = false; aPhase = 1;
                Instruct("Antenne " + aAntenna + " : tourne-la d'un petit cran (~15°) vers " + DirWord(aDir) + ", lâche-la, attends le bip, puis clique.", "J'ai tourné, mesure");
                return;
            }
            if (aPhase == 1)
            {
                if (count - aSince < 2 || !Measure(out v)) { lblStatus.Text = "Lâche l'antenne et attends le bip avant de mesurer."; return; }
                double delta = Math.Round(v - aCompare, 1);
                if (v > aBest) aBest = v;
                if (delta >= 1.5)
                {
                    aCompare = v; aTriedOther = false;
                    Instruct("Gagné +" + Theme.Fmt(delta) + " dB (" + Theme.Fmt(v) + " dBm), tu chauffes !\n\nContinue : encore ~15° vers " + DirWord(aDir) + ".", "J'ai tourné, mesure");
                }
                else if (!aTriedOther)
                {
                    aDir = -aDir; aTriedOther = true; aCompare = aBest;
                    Instruct("Pas mieux (" + Theme.Fmt(delta) + " dB).\n\nReviens à la meilleure position, puis tourne ~15° vers " + DirWord(aDir) + ".", "J'ai tourné, mesure");
                }
                else
                {
                    aPhase = 2;
                    string tail = aAntenna == 1 ? "Passe à l'antenne 2." : "Les deux antennes sont réglées : garde cette orientation, puis clique « Mémoriser la position ».";
                    Instruct("Antenne " + aAntenna + " réglée : meilleur " + Theme.Fmt(aBest) + " dBm.\n\n" + tail, aAntenna == 1 ? "Régler l'antenne 2" : "Terminer");
                    if (main.SoundOn && btnTone.Checked) Tone.Play(Tone.Pitch(aBest), 90, (int)(Tone.Pitch(aBest) * 1.4), 150);
                }
                return;
            }
            // phase 2 : antenne suivante ou fin
            if (aAntenna == 1) { aAntenna = 2; BeginAntenna(); }
            else { StopAssistant(); lblStatus.Text = "Réglage terminé : clique « Mémoriser la position » pour la garder."; }
        }

        void UpdateGuide()
        {
            if (asst) return;
            var items = new List<InfoItem>();
            bool link = main.LinkMode;
            double cycle = main.CycleMs / 1000.0;
            if (!display.HasValue)
            {
                items.Add(new InfoItem(1, "En attente de la première mesure", "Le réseau cible est « " + (main.SelectedSsid ?? "…") + " ». Il n'est pas nécessaire d'y être connecté."));
            }
            else
            {
                if (missed)
                    items.Add(new InfoItem(2, "Borne non reçue sur ce scan", "Le signal est trop faible ou masqué dans cette position : reviens à la position précédente."));
                else if (refv.HasValue)
                {
                    double d = Math.Round(display.Value - refv.Value, 1);
                    if (d >= 2) items.Add(new InfoItem(0, "Mieux qu'au départ : +" + Theme.Fmt(d) + " dB", d >= 5 ? "Vrai gain. Mémorise cette position." : "Petit gain : continue dans ce sens."));
                    else if (d <= -2) items.Add(new InfoItem(3, "Moins bien : " + Theme.Fmt(d) + " dB", "Reviens en arrière, puis essaie l'autre sens."));
                    else items.Add(new InfoItem(1, "Comme au départ (" + (d > 0 ? "+" : "") + Theme.Fmt(d) + " dB)", "Moins de 2 dB d'écart, c'est du bruit de mesure."));
                }
                if (best.HasValue)
                {
                    double gap = Math.Round(best.Value - display.Value, 1);
                    items.Add(gap <= 1
                        ? new InfoItem(0, "Tu es sur le record : " + Theme.Fmt(best.Value) + " dBm", "C'est la meilleure position de cette série.")
                        : new InfoItem(1, "Record : " + Theme.Fmt(best.Value) + " dBm", "Tu es " + Theme.Fmt(gap) + " dB en dessous de ta meilleure position."));
                }
                items.Add(Stable()
                    ? new InfoItem(0, "Mesure fiable", "Les dernières mesures tiennent dans 2 dB : tu peux mémoriser.")
                    : new InfoItem(1, "Stabilisation…", "Lâche les antennes et attends " + (link ? "une seconde." : "2 mesures (~" + Math.Round(cycle * 2) + " s).")));
            }
            lblSub.Text = link
                ? "Connecté à la cible : signal lu 4 fois par seconde. Plus le bip est aigu, mieux tu captes."
                : "Un geste, puis une mesure : ta carte écoute tous les canaux en " + cycle.ToString("0.0") + " s. Plus le bip est aigu, mieux tu captes.";
            guide.Items = items;
            guide.Invalidate();
        }
    }
}
