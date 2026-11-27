// Wi-Fi Antennes - tests pro : stabilite, canaux et brouillage, bornes, qualite de liaison, historique des coupures
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace WifiAntennes
{
    class Bar
    {
        public string Label, Top;
        public double Frac;
        public Color Color;
        public bool Mark;
    }

    // Graphique simple : courbe (avec valeurs manquantes) ou barres
    class ProChart : Canvas
    {
        public List<double> Series;            // NaN = mesure manquante
        public double Lo = -90, Hi = -50;
        public bool DbmBands = true;
        public string Unit = "dBm";
        public List<Bar> Bars;
        public string Empty = "Lance un test pour voir le graphique.";

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            using (var f = Theme.Ui(8f)) using (var fb = Theme.Ui(8f, FontStyle.Bold)) using (var mu = new SolidBrush(Theme.Muted)) using (var fg = new SolidBrush(Theme.Fg))
            {
                if (Bars != null && Bars.Count > 0)
                {
                    float L = 4 * k, R = Width - 4 * k, T = 18 * k, B = Height - 20 * k;
                    float slot = (R - L) / Bars.Count, bw = Math.Min(slot * 0.62f, 46 * k);
                    using (var p = new Pen(Theme.Border)) g.DrawLine(p, L, B, R, B);
                    for (int i = 0; i < Bars.Count; i++)
                    {
                        var b = Bars[i];
                        float cx = L + slot * (i + 0.5f);
                        float h = (float)(Math.Max(0, Math.Min(1, b.Frac)) * (B - T));
                        if (b.Mark) using (var hb = new SolidBrush(Color.FromArgb(26, Theme.Accent))) g.FillRectangle(hb, cx - slot / 2 + 1, 0, slot - 2, Height);
                        if (h >= 1) using (var cb = new SolidBrush(b.Color)) g.FillRectangle(cb, cx - bw / 2, B - h, bw, h);
                        if (!string.IsNullOrEmpty(b.Top)) { var ts = g.MeasureString(b.Top, f); g.DrawString(b.Top, f, mu, cx - ts.Width / 2, Math.Max(0, B - h - 15 * k)); }
                        var ls = g.MeasureString(b.Label, b.Mark ? fb : f);
                        g.DrawString(b.Label, b.Mark ? fb : f, b.Mark ? fg : mu, cx - ls.Width / 2, B + 3 * k);
                    }
                    return;
                }
                if (Series == null || Series.Count == 0)
                {
                    var sz = g.MeasureString(Empty, f);
                    g.DrawString(Empty, f, mu, (Width - sz.Width) / 2, (Height - sz.Height) / 2);
                    return;
                }
                float l = 34 * k, r = Width - 6 * k, t = 6 * k, bt = Height - 6 * k;
                Func<double, float> Y = d => (float)(bt - (bt - t) * (Math.Max(Lo, Math.Min(Hi, d)) - Lo) / (Hi - Lo));
                if (DbmBands)
                {
                    double[] z = { Lo, -78, -72, -67, -60, Hi };
                    for (int i = 0; i < 5; i++)
                        using (var b = new SolidBrush(Color.FromArgb(20, Theme.LevelColor(z[i] + 0.1))))
                            g.FillRectangle(b, l, Y(z[i + 1]), r - l, Y(z[i]) - Y(z[i + 1]));
                }
                for (int i = 0; i <= 4; i++)
                {
                    double v = Lo + (Hi - Lo) * i / 4;
                    using (var p = new Pen(Color.FromArgb(60, Theme.Muted))) { p.DashStyle = DashStyle.Dash; g.DrawLine(p, l, Y(v), r, Y(v)); }
                    g.DrawString(v.ToString("0"), f, mu, 0, Y(v) - 7 * k);
                }
                int n = Math.Max(Series.Count, 2);
                float step = (r - l) / (n - 1);
                var run = new List<PointF>();
                using (var pen = new Pen(Color.White, 2 * k) { LineJoin = LineJoin.Round })
                using (var bad = new SolidBrush(Theme.Bad))
                {
                    for (int i = 0; i < Series.Count; i++)
                    {
                        float x = l + i * step;
                        if (double.IsNaN(Series[i]))
                        {
                            if (run.Count >= 2) g.DrawLines(pen, run.ToArray());
                            run.Clear();
                            g.FillRectangle(bad, x - 2 * k, t, 4 * k, 8 * k);
                            continue;
                        }
                        run.Add(new PointF(x, Y(Series[i])));
                        using (var db = new SolidBrush(DbmBands ? Theme.LevelColor(Series[i]) : Theme.Accent)) g.FillEllipse(db, x - 3 * k, Y(Series[i]) - 3 * k, 6 * k, 6 * k);
                    }
                    if (run.Count >= 2) g.DrawLines(pen, run.ToArray());
                }
            }
        }
    }

    class ProPage : Panel
    {
        const int StabCycles = 12;
        readonly MainForm main;
        readonly float k;
        int S(int v) { return (int)Math.Round(v * k); }
        Point P(int x, int y) { return new Point(S(x), S(y)); }
        Size Z(int w, int h) { return new Size(S(w), S(h)); }

        static readonly string[] Names = { "Stabilité du signal", "Canaux et brouillage", "Bornes du réseau", "Qualité de liaison", "Historique des coupures" };
        static readonly string[] Subs = {
            "12 scans d'affilée, antennes immobiles (~45 s) : niveau médian, pire cas, variations.",
            "Qui émet sur les canaux de ta meilleure borne, et avec quelle force.",
            "Toutes les bornes du réseau cible : bande, canal, norme, charge. Laquelle viser.",
            "40 pings vers la box / passerelle de ta connexion actuelle : latence, gigue, pertes.",
            "Coupures Wi-Fi enregistrées par Windows sur 7 jours, par réseau et par cause." };

        Card cRes; ProChart chart; InfoList list; ProgressBarX progress;
        Label lblStatus, lblSub;
        readonly IconButton[] btn = new IconButton[5];
        IconButton btnAll, btnCopy, btnSave;

        readonly List<ScanResult> lastScans = new List<ScanResult>();
        readonly List<InfoItem>[] results = new List<InfoItem>[5];
        readonly Queue<int> queue = new Queue<int>();
        int running = -1;
        bool fullRun;
        readonly List<Sample> stab = new List<Sample>();

        public ProPage(MainForm owner)
        {
            main = owner; k = owner.K;
            BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.Ui(9.5f);
            BuildUi();
            main.Scanned += r => { lastScans.Add(r); while (lastScans.Count > 3) lastScans.RemoveAt(0); };
            main.Sampled += OnSample;
            main.TargetChanged += () => { if (running == 0) { running = -1; main.ScanPaused = false; queue.Clear(); fullRun = false; lblStatus.Text = "Réseau changé : test interrompu."; SetBusy(false); } };
            if (main.LastScan != null) lastScans.Add(main.LastScan);
            ShowIntro();
        }

        Label L(Control parent, string text, int x, int y, int w, int h, Font f, Color c)
        {
            var l = new Label { Text = text, Location = P(x, y), Size = Z(w, h), Font = f, ForeColor = c, BackColor = parent.BackColor };
            parent.Controls.Add(l);
            return l;
        }

        void BuildUi()
        {
            L(this, Theme.GPro, 18, 12, 40, 36, Theme.Icon(20f), Theme.Accent);
            L(this, "Tests pro", 56, 6, 400, 30, Theme.Ui(15f, FontStyle.Bold), Theme.Fg);
            lblSub = L(this, "Des mesures chiffrées, avec un verdict clair. Le bilan complet enchaîne les cinq tests (~1 min).", 58, 34, 860, 20, Theme.Ui(9f), Theme.Muted);

            var cTests = new Card("Tests") { Location = P(20, 62), Size = Z(236, 438) };
            Controls.Add(cTests);
            string[] glyphs = { Theme.GWifi, Theme.GWarn, Theme.GHome, Theme.GLink, Theme.GDoc };
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                btn[i] = new IconButton(glyphs[i], Names[i]) { Location = P(12, 32 + i * 42), Size = Z(212, 36), BackColor = Theme.Card, Font = Theme.Ui(9f) };
                btn[i].Click += (s, e) => { queue.Clear(); fullRun = false; Start(idx); };
                cTests.Controls.Add(btn[i]);
            }
            btnAll = new IconButton(Theme.GPlay, "Bilan complet") { Location = P(12, 262), Size = Z(212, 40), Primary = true, BackColor = Theme.Card };
            btnCopy = new IconButton(Theme.GCopy, "Copier le rapport") { Location = P(12, 346), Size = Z(212, 36), BackColor = Theme.Card, Font = Theme.Ui(9f) };
            btnSave = new IconButton(Theme.GSave, "Enregistrer le rapport") { Location = P(12, 388), Size = Z(212, 36), BackColor = Theme.Card, Font = Theme.Ui(9f) };
            btnAll.Click += (s, e) => StartAll();
            btnCopy.Click += (s, e) => CopyReport();
            btnSave.Click += (s, e) => SaveReport();
            cTests.Controls.AddRange(new Control[] { btnAll, btnCopy, btnSave });
            L(cTests, "Le rapport reprend tous les tests déjà lancés : utile pour un ticket d'assistance.", 14, 306, 210, 36, Theme.Ui(8f), Theme.Muted);

            cRes = new Card("Résultat") { Location = P(266, 62), Size = Z(654, 438) };
            Controls.Add(cRes);
            chart = new ProChart { Location = P(12, 32), Size = Z(630, 128) };
            progress = new ProgressBarX { Location = P(12, 164), Size = Z(630, 6), Max = StabCycles, Visible = false };
            list = new InfoList { Location = P(12, 178), Size = Z(630, 254) };
            cRes.Controls.AddRange(new Control[] { chart, progress, list });
            lblStatus = L(this, "", 20, 512, 900, 20, Theme.Ui(8.5f), Theme.Muted);
        }

        void ShowIntro()
        {
            var items = new List<InfoItem>();
            for (int i = 0; i < 5; i++) items.Add(new InfoItem(1, Names[i], Subs[i]));
            list.Items = items; list.Invalidate();
        }

        void SetBusy(bool busy)
        {
            foreach (var b in btn) { b.Enabled = !busy; }
            btnAll.Enabled = !busy;
            progress.Visible = busy && (running == 0 || running == 3);
        }

        string extra;
        List<double> stabSeries;
        void Title(int i, string extra)
        {
            cRes.Title = Names[i] + (string.IsNullOrEmpty(extra) ? "" : " · " + extra);
            cRes.Invalidate();
        }

        public bool Idle { get { return running < 0 && queue.Count == 0; } }
        public void RunAll() { StartAll(); }
        public void RunOne(int i) { queue.Clear(); fullRun = false; Start(i); }
        public string ReportText() { return Report(); }

        // ---------------------------------------------------------------- Enchainement
        void StartAll()
        {
            if (running >= 0) return;
            queue.Clear();
            foreach (int i in new[] { 4, 1, 2, 0, 3 }) queue.Enqueue(i);
            fullRun = true;
            Start(queue.Dequeue());
        }

        void Start(int i)
        {
            if (running >= 0) return;
            if (main.SelectedSsid == null || main.LastScan == null) { lblStatus.Text = "Attends le premier scan avant de lancer un test."; return; }
            running = i;
            SetBusy(true);
            extra = null;
            Title(i, "en cours…");
            chart.Bars = null; chart.Series = null; chart.Invalidate();
            lblStatus.Text = Subs[i];
            switch (i)
            {
                case 0: StartStability(); break;
                case 1: Done(1, Channels()); break;
                case 2: Done(2, Aps()); break;
                case 3: StartPing(); break;
                default: StartOutages(); break;
            }
        }

        void Done(int i, List<InfoItem> items)
        {
            results[i] = items;
            running = -1;
            SetBusy(false);
            Title(i, extra);
            list.Items = items; list.Invalidate();
            if (queue.Count > 0) { Start(queue.Dequeue()); return; }
            if (fullRun)
            {
                fullRun = false;
                cRes.Title = "Bilan complet" + (stabSeries != null ? " · signal du réseau cible pendant le test de stabilité (dBm)" : ""); cRes.Invalidate();
                if (stabSeries != null) { chart.Bars = null; chart.Series = stabSeries; chart.Lo = -90; chart.Hi = -50; chart.DbmBands = true; chart.Invalidate(); }
                var sum = new List<InfoItem>();
                for (int j = 0; j < 5; j++)
                    if (results[j] != null && results[j].Count > 0)
                        sum.Add(new InfoItem(results[j][0].Level, Names[j] + " : " + results[j][0].Title, results[j][0].Detail));
                list.Items = sum; list.Invalidate();
                lblStatus.Text = "Bilan terminé. Clique sur un test pour revoir son détail, ou copie le rapport.";
                if (main.SoundOn) System.Media.SystemSounds.Asterisk.Play();
            }
            else lblStatus.Text = "Test terminé à " + DateTime.Now.ToString("HH:mm:ss") + ".";
        }

        // Fusionne les 3 derniers scans : derniere reception connue de chaque borne
        ScanResult Merged()
        {
            var last = lastScans[lastScans.Count - 1];
            var res = new ScanResult { ConnectedSsid = last.ConnectedSsid, ConnectedBssid = last.ConnectedBssid, Link = last.Link, Time = last.Time, ScanMs = last.ScanMs, AgeKnown = last.AgeKnown };
            var seen = new Dictionary<string, Bss>();
            for (int i = lastScans.Count - 1; i >= 0; i--)
                foreach (var n in lastScans[i].Networks)
                    if (n.Fresh && !seen.ContainsKey(n.Bssid)) seen[n.Bssid] = n;
            res.Networks = seen.Values.ToList();
            return res;
        }

        // ---------------------------------------------------------------- 1. Stabilite
        void StartStability()
        {
            stab.Clear();
            chart.Series = new List<double>(); chart.Lo = -90; chart.Hi = -50; chart.DbmBands = true; chart.Bars = null;
            progress.Max = StabCycles; progress.Value = 0; progress.Invalidate();
            list.Items = new List<InfoItem> { new InfoItem(1, "Ne touche plus aux antennes", "Le test écoute le réseau cible pendant " + StabCycles + " scans (~" + Math.Round(StabCycles * main.CycleMs / 1000) + " s).") };
            list.Invalidate();
        }

        void OnSample(Sample s)
        {
            if (running != 0 || !s.CycleEnd || IsDisposed) return;
            stab.Add(s);
            chart.Series.Add(s.Rssi.HasValue ? s.Rssi.Value : double.NaN); chart.Invalidate();
            progress.Value = stab.Count; progress.Invalidate();
            if (stab.Count >= StabCycles) { stabSeries = chart.Series.ToList(); extra = "signal mesuré à chaque scan (dBm)"; Done(0, StabilityResult()); }
        }

        List<InfoItem> StabilityResult()
        {
            var items = new List<InfoItem>();
            var vals = stab.Where(s => s.Rssi.HasValue).Select(s => (double)s.Rssi.Value).ToList();
            int miss = stab.Count - vals.Count;
            if (vals.Count < 3)
            {
                items.Add(new InfoItem(3, "Réseau presque introuvable", "Reçu sur " + vals.Count + " scan(s) sur " + stab.Count + " : la position actuelle ne permet pas une connexion fiable."));
                return items;
            }
            double med = Stats.Median(vals), p10 = Stats.Percentile(vals, 0.1), sd = Stats.Sd(vals);
            double missRate = miss / (double)stab.Count;
            string st = sd < 1.5 ? "très stable" : (sd < 3 ? "stable" : (sd < 5 ? "fluctuant" : "instable"));
            int lv = (med >= -67 && sd < 3 && missRate < 0.1) ? 0 : ((med >= -72 && sd < 5 && missRate < 0.25) ? 2 : 3);
            if (lv == 0 && p10 < -72) lv = 2;
            items.Add(new InfoItem(lv, "Signal " + Theme.LevelName(med).ToLowerInvariant() + " et " + st + " (médiane " + Theme.Fmt(med) + " dBm)",
                lv == 0 ? "Réception suffisante pour une connexion fiable." : (lv == 2
                    ? "Utilisable, mais sans marge : quelques dB de plus (orientation, hauteur) feront la différence."
                    : "Insuffisant pour une connexion fiable dans cette position : il faut déplacer les antennes ou passer par un relais filaire.")));
            items.Add(new InfoItem(p10 >= -72 ? 0 : (p10 >= -78 ? 2 : 3), "Pire 10 % du temps : " + Theme.Fmt(p10) + " dBm",
                "Ce sont les creux qui font décrocher : en dessous de -75 dBm environ, la carte perd la borne."));
            items.Add(new InfoItem(sd < 3 ? 0 : (sd < 5 ? 2 : 3), "Variation : ±" + Theme.Fmt(sd) + " dB (de " + vals.Min() + " à " + vals.Max() + " dBm)",
                sd < 3 ? "Signal régulier." : "Signal irrégulier : passages de personnes, brouillage ou sauts entre bornes."));
            items.Add(new InfoItem(miss == 0 ? 0 : (missRate < 0.25 ? 2 : 3), "Scans sans réception : " + miss + " sur " + stab.Count,
                miss == 0 ? "La borne a été reçue à chaque scan." : "La borne disparaît par moments : signal à la limite de ce que la carte peut décoder."));
            if (main.LockedBssid == null)
            {
                int changes = 0; string prev = null;
                foreach (var s in stab.Where(x => x.Ap != null)) { if (prev != null && s.Ap.Bssid != prev) changes++; prev = s.Ap.Bssid; }
                items.Add(new InfoItem(changes <= 1 ? 0 : 1, "La borne la plus forte a changé " + changes + " fois",
                    changes <= 1 ? "Une borne domine : pas de risque de sauts." : "Plusieurs bornes de force proche : la carte peut sauter de l'une à l'autre (itinérance)."));
            }
            return items;
        }

        // ---------------------------------------------------------------- 2. Canaux et brouillage
        static double AdjLoss(int d) { d = Math.Abs(d); return d == 0 ? 0 : (d == 1 ? 3 : (d == 2 ? 8 : (d == 3 ? 16 : 28))); }

        List<InfoItem> Channels()
        {
            var items = new List<InfoItem>();
            var r = Merged();
            string ssid = main.SelectedSsid;
            var mine = Diag.Target(r, ssid);
            if (main.LockedBssid != null) mine = mine.Where(n => n.Bssid == main.LockedBssid).ToList();
            if (mine.Count == 0) { items.Add(new InfoItem(3, "Réseau cible non reçu", "Aucune borne « " + ssid + " » captée sur les 3 derniers scans.")); return items; }
            var best = mine[0];
            var myRadios = new HashSet<string>(Diag.Target(r, ssid).Select(n => Diag.Prefix(n.Bssid)));
            var others = r.Networks.Where(n => n.Ssid != ssid && !myRadios.Contains(Diag.Prefix(n.Bssid))).ToList();

            // graphique : puissance des autres reseaux sur chaque canal de la bande de la meilleure borne
            var bars = new List<Bar>();
            Func<double, Color> col = v => double.IsNaN(v) ? Theme.Track : (v >= -60 ? Theme.Bad : (v >= -72 ? Theme.Warn : Theme.Good));
            if (best.FreqMhz < 3000)
                for (int c = 1; c <= 13; c++)
                {
                    double v = Stats.SumDbm(others.Where(n => n.FreqMhz < 3000 && Math.Abs(n.Channel - c) <= 4).Select(n => n.Rssi - AdjLoss(n.Channel - c)));
                    if (v < -95) v = double.NaN;
                    bars.Add(new Bar { Label = c.ToString(), Frac = double.IsNaN(v) ? 0 : (v + 95) / 55, Color = col(v), Top = double.IsNaN(v) ? "" : v.ToString("0"), Mark = c == best.Channel });
                }
            else
                foreach (int c in r.Networks.Where(n => n.Band == best.Band).Select(n => n.Channel).Distinct().OrderBy(c => c).Take(16))
                {
                    double v = Stats.SumDbm(others.Where(n => n.Band == best.Band && n.Channel == c).Select(n => (double)n.Rssi));
                    if (v < -95) v = double.NaN;
                    bars.Add(new Bar { Label = c.ToString(), Frac = double.IsNaN(v) ? 0 : (v + 95) / 55, Color = col(v), Top = double.IsNaN(v) ? "" : v.ToString("0"), Mark = c == best.Channel });
                }
            chart.Bars = bars; chart.Invalidate();
            extra = "puissance des autres réseaux en " + best.Band + " (dBm), ton canal en surbrillance";

            var rivals = Diag.Rivals(r, ssid, best);
            double noise = Stats.SumDbm(rivals.Select(n => n.Rssi - (best.FreqMhz < 3000 ? AdjLoss(n.Channel - best.Channel) : 0)));
            if (rivals.Count == 0 || double.IsNaN(noise))
                items.Add(new InfoItem(0, "Canal " + best.Channel + " dégagé", "Aucun autre réseau reçu sur le canal de ta meilleure borne (" + best.Band + ", " + best.Rssi + " dBm)."));
            else
            {
                double margin = best.Rssi - noise;
                int lv = margin >= 15 ? 0 : (margin >= 5 ? 2 : 3);
                items.Add(new InfoItem(lv, (lv == 0 ? "Brouillage faible" : (lv == 2 ? "Brouillage gênant" : "Brouillage fort")) + " : ta borne est " + (margin >= 0 ? Theme.Fmt(margin) + " dB au-dessus" : Theme.Fmt(-margin) + " dB en dessous") + " des autres réseaux",
                    "Borne cible : " + best.Band + " canal " + best.Channel + ", " + best.Rssi + " dBm. Autres réseaux sur ce canal : " + Theme.Fmt(noise) + " dBm au total. Il faut au moins 15 dB de marge pour un bon débit."));
                items.Add(new InfoItem(1, "Principaux brouilleurs",
                    string.Join(" · ", rivals.Take(4).Select(n => "« " + Diag.Name(n) + " » " + n.Rssi + " dBm (canal " + n.Channel + ")"))));
            }
            var own = Diag.OwnInterferer(r, ssid);
            if (own != null)
                items.Add(new InfoItem(3, "Ta propre connexion brouille la cible",
                    "« " + Diag.Name(own) + " », auquel ce PC est connecté, émet à " + own.Rssi + " dBm sur le canal " + own.Channel + ". Un partage de connexion Wi-Fi émet toujours sur le canal du réseau qu'il relaie : il masque la borne et fausse les mesures. Coupe-le pendant les réglages."));
            int crowd = r.Networks.Count(n => n.Band == best.Band && n.Channel == best.Channel);
            items.Add(new InfoItem(crowd >= 8 ? 2 : 1, crowd + " émetteurs sur le canal " + best.Channel, crowd >= 8 ? "Canal très partagé : chaque émetteur attend son tour, le débit baisse aux heures de pointe." : "Partage du canal raisonnable."));
            var alt = mine.Where(n => n.Bssid != best.Bssid && n.Rssi >= best.Rssi - 8 && Diag.Rivals(r, ssid, n).Count == 0).FirstOrDefault();
            if (alt != null && rivals.Count > 0)
                items.Add(new InfoItem(1, "Autre borne sur un canal libre : " + alt.Band + " canal " + alt.Channel + " (" + alt.Rssi + " dBm)",
                    "Un peu moins forte mais sans brouillage : elle peut donner une connexion plus propre. Clique dessus dans le tableau de bord pour la suivre."));
            return items;
        }

        // ---------------------------------------------------------------- 3. Bornes du reseau cible
        static double Score(Bss b)
        {
            double s = b.Rssi;
            if (b.FreqMhz > 3000 && b.Rssi >= -70) s += 6;      // 5/6 GHz : plus rapide quand le signal suffit
            if (b.Load >= 0) s -= b.Load / 10.0;                // borne chargee
            return s;
        }

        List<InfoItem> Aps()
        {
            var items = new List<InfoItem>();
            var r = Merged();
            var mine = Diag.Target(r, main.SelectedSsid).OrderByDescending(Score).ToList();
            if (mine.Count == 0) { items.Add(new InfoItem(3, "Réseau cible non reçu", "Aucune borne captée sur les 3 derniers scans.")); return items; }
            chart.Bars = mine.Take(12).Select(b => new Bar
            {
                Label = (b.FreqMhz < 3000 ? "2,4" : (b.FreqMhz < 5925 ? "5" : "6")) + "/c" + b.Channel, Top = b.Rssi.ToString(),
                Frac = (b.Rssi + 95) / 50.0, Color = Theme.LevelColor(b.Rssi), Mark = b == mine[0]
            }).ToList();
            chart.Invalidate();
            extra = mine.Count + " borne(s) reçue(s), signal en dBm";
            var top = mine[0];
            bool connHere = r.ConnectedSsid == main.SelectedSsid;
            var conn = connHere ? mine.FirstOrDefault(n => n.Bssid == r.ConnectedBssid) : null;
            string advice = "Clique sur cette borne dans le tableau de bord pour la suivre, puis règle les antennes pour elle.";
            if (conn != null && conn.Bssid != top.Bssid && top.Rssi - conn.Rssi >= 6) advice = "Tu es connecté à une borne plus faible (" + conn.Rssi + " dBm) : « Optimiser » peut te basculer sur celle-ci.";
            else if (conn != null && conn.Bssid == top.Bssid) advice = "C'est celle à laquelle tu es connecté : bon choix.";
            items.Add(new InfoItem(top.Rssi >= -67 ? 0 : (top.Rssi >= -72 ? 2 : 3), "Borne à viser : " + top.Band + " canal " + top.Channel + " (" + top.Rssi + " dBm)", advice));
            foreach (var b in mine.Take(6))
            {
                var parts = new List<string> { "…" + Diag.Tail(b.Bssid), b.GenName, b.Width + " MHz" };
                if (b.Load >= 0) parts.Add("canal occupé à " + b.Load + " %");
                if (b.Stations >= 0) parts.Add(b.Stations + " appareils connectés");
                if (conn != null && conn.Bssid == b.Bssid) parts.Add("connecté");
                items.Add(new InfoItem(b.Rssi >= -67 ? 0 : (b.Rssi >= -72 ? 1 : 2), b.Band + " · canal " + b.Channel + " · " + b.Rssi + " dBm (" + Theme.LevelName(b.Rssi).ToLowerInvariant() + ")", string.Join(" · ", parts)));
            }
            return items;
        }

        // ---------------------------------------------------------------- 4. Qualite de liaison (ping de la passerelle)
        static IPAddress Gateway()
        {
            try
            {
                string id = Wlan.InterfaceGuid.ToString("B");
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                    if (string.Equals(ni.Id, id, StringComparison.OrdinalIgnoreCase))
                        foreach (var gw in ni.GetIPProperties().GatewayAddresses)
                            if (gw.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !gw.Address.Equals(IPAddress.Any)) return gw.Address;
            }
            catch { }
            return null;
        }

        void StartPing()
        {
            var link = main.Link;
            IPAddress gw = link.Connected ? Gateway() : null;
            if (gw == null)
            {
                Done(3, new List<InfoItem> { new InfoItem(1, "Test impossible sans connexion Wi-Fi", "Ce test mesure la connexion en cours. Connecte ce PC à un réseau Wi-Fi, puis relance-le.") });
                return;
            }
            const int count = 40;
            string ssid = link.Ssid;
            chart.Series = new List<double>(); chart.DbmBands = false; chart.Lo = 0; chart.Hi = 40; chart.Bars = null;
            progress.Max = count; progress.Value = 0; progress.Invalidate();
            list.Items = new List<InfoItem> { new InfoItem(1, "Ping de la passerelle " + gw + " en cours…", "Les scans sont mis en pause pendant ce test pour ne pas fausser la latence.") };
            list.Invalidate();
            main.ScanPaused = true;
            var t = new Thread(() =>
            {
                var rtts = new List<double>();
                try
                {
                    for (int w = 0; w < 80 && main.Scanning; w++) Thread.Sleep(100);   // laisse finir le scan en cours
                    Thread.Sleep(600);
                    using (var ping = new Ping())
                        for (int i = 0; i < count; i++)
                        {
                            double v = double.NaN;
                            try { var rep = ping.Send(gw, 1000); if (rep != null && rep.Status == IPStatus.Success) v = rep.RoundtripTime; } catch { }
                            rtts.Add(v);
                            var copy = rtts.ToList();
                            try { BeginInvoke(new Action(() => { if (running != 3) return; chart.Hi = Math.Max(20, copy.Where(x => !double.IsNaN(x)).DefaultIfEmpty(20).Max() * 1.25); chart.Series = copy; chart.Invalidate(); progress.Value = copy.Count; progress.Invalidate(); })); } catch { return; }
                            Thread.Sleep(120);
                        }
                }
                finally { main.ScanPaused = false; }
                try { BeginInvoke(new Action(() => { if (running == 3) Done(3, PingResult(rtts, ssid, gw)); })); } catch { }
            }) { IsBackground = true };
            t.Start();
        }

        List<InfoItem> PingResult(List<double> rtts, string ssid, IPAddress gw)
        {
            var items = new List<InfoItem>();
            var ok = rtts.Where(x => !double.IsNaN(x)).ToList();
            int lost = rtts.Count - ok.Count;
            double loss = 100.0 * lost / rtts.Count;
            extra = "latence vers " + gw + " (ms), via « " + ssid + " »";
            if (ok.Count == 0) { items.Add(new InfoItem(3, "Aucune réponse de la passerelle", "Tous les pings sont perdus : la liaison est coupée ou la passerelle ne répond pas au ping.")); return items; }
            double med = Stats.Median(ok), p95 = Stats.Percentile(ok, 0.95), jit = 0;
            for (int i = 1; i < ok.Count; i++) jit += Math.Abs(ok[i] - ok[i - 1]);
            jit = ok.Count > 1 ? jit / (ok.Count - 1) : 0;
            int lv = (loss > 5 || p95 > 150) ? 3 : ((lost > 0 || p95 > 60 || jit > 15) ? 2 : 0);
            items.Add(new InfoItem(lv, (lv == 0 ? "Liaison saine" : (lv == 2 ? "Liaison irrégulière" : "Liaison dégradée")) + " : " + Theme.Fmt(med) + " ms, " + loss.ToString("0") + " % de pertes",
                lv == 0 ? "Latence basse et régulière, aucun paquet perdu." : "Des paquets se perdent ou arrivent en retard : visio et jeux en souffrent en premier."));
            items.Add(new InfoItem(p95 <= 60 ? 0 : (p95 <= 150 ? 2 : 3), "Latence : médiane " + Theme.Fmt(med) + " ms · 95 % sous " + Theme.Fmt(p95) + " ms", "Sur un bon Wi-Fi, la passerelle répond en moins de 10 ms, avec de rares pointes."));
            items.Add(new InfoItem(jit <= 5 ? 0 : (jit <= 15 ? 2 : 3), "Gigue : " + Theme.Fmt(Math.Round(jit, 1)) + " ms", "Écart moyen entre deux pings successifs. Une gigue élevée signale des retransmissions radio."));
            items.Add(new InfoItem(lost == 0 ? 0 : (loss <= 5 ? 2 : 3), "Pertes : " + lost + " sur " + rtts.Count, lost == 0 ? "Aucun paquet perdu." : "Chaque perte est une trame radio que la carte n'a pas réussi à faire passer."));
            if (main.Link.RxMbps > 0)
                items.Add(new InfoItem(1, "Débit de liaison négocié : " + main.Link.RxMbps.ToString("0") + " Mb/s", "Vitesse radio entre la carte et la borne (le débit Internet réel est plus bas)."));
            if (ssid != main.SelectedSsid)
                items.Add(new InfoItem(1, "Mesuré sur « " + ssid + " », pas sur le réseau cible", "Ce test ne peut porter que sur la connexion en cours. Pour tester « " + main.SelectedSsid + " », connecte-toi dessus puis relance."));
            return items;
        }

        // ---------------------------------------------------------------- 5. Historique des coupures (journal Windows)
        void StartOutages()
        {
            list.Items = new List<InfoItem> { new InfoItem(1, "Lecture du journal Wi-Fi de Windows…", "Journal « WLAN-AutoConfig », 7 derniers jours. Rien n'est modifié.") };
            list.Invalidate();
            var t = new Thread(() =>
            {
                string xml = null, err = null;
                try
                {
                    var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wevtutil.exe"),
                        "qe Microsoft-Windows-WLAN-AutoConfig/Operational /q:\"*[System[(EventID=8003) and TimeCreated[timediff(@SystemTime) <= 604800000]]]\" /f:xml /c:600 /rd:true")
                    { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                    psi.StandardOutputEncoding = Encoding.Default;   // wevtutil ecrit dans la page de codes Windows
                    using (var p = Process.Start(psi))
                    {
                        xml = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(8000);
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                try { BeginInvoke(new Action(() => { if (running == 4) Done(4, OutagesResult(xml, err)); })); } catch { }
            }) { IsBackground = true };
            t.Start();
        }

        static string Field(string ev, string name)
        {
            var m = Regex.Match(ev, "<Data Name='" + name + "'>([^<]*)</Data>");
            return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : "";
        }

        List<InfoItem> OutagesResult(string xml, string err)
        {
            var items = new List<InfoItem>();
            if (xml == null) { items.Add(new InfoItem(1, "Journal illisible", "Windows n'a pas donné accès au journal Wi-Fi (" + err + ").")); return items; }
            var evs = new List<Tuple<DateTime, string, string>>();
            foreach (Match m in Regex.Matches(xml, "<Event .*?</Event>", RegexOptions.Singleline))
            {
                var tm = Regex.Match(m.Value, "TimeCreated SystemTime='([^']+)'");
                DateTime when;
                if (!tm.Success || !DateTime.TryParse(tm.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out when)) continue;
                evs.Add(Tuple.Create(when.ToLocalTime(), Field(m.Value, "SSID"), Field(m.Value, "Reason")));
            }
            var bars = new List<Bar>();
            string target = main.SelectedSsid;
            int max = 1;
            var days = Enumerable.Range(0, 7).Select(i => DateTime.Today.AddDays(i - 6)).ToList();
            foreach (var d in days) max = Math.Max(max, evs.Count(e => e.Item1.Date == d));
            foreach (var d in days)
            {
                int c = evs.Count(e => e.Item1.Date == d);
                bars.Add(new Bar { Label = d.ToString("ddd dd"), Top = c.ToString(), Frac = c / (double)max * 0.85, Color = c == 0 ? Theme.Good : (c <= 2 ? Theme.Warn : Theme.Bad), Mark = d == DateTime.Today });
            }
            chart.Bars = bars; chart.Invalidate();
            extra = "déconnexions Wi-Fi par jour, tous réseaux";
            if (evs.Count == 0) { items.Add(new InfoItem(0, "Aucune coupure en 7 jours", "Windows n'a enregistré aucune déconnexion Wi-Fi sur la période.")); return items; }
            int mineN = evs.Count(e => e.Item2 == target);
            items.Add(new InfoItem(mineN == 0 ? 1 : (mineN <= 3 ? 2 : 3), "« " + target + " » : " + mineN + " déconnexion(s) en 7 jours",
                mineN == 0 ? "Aucune sur le réseau cible (le PC y a peut-être été peu connecté). " + evs.Count + " au total, tous réseaux confondus."
                           : "Dernière : " + evs.Where(e => e.Item2 == target).Max(e => e.Item1).ToString("dddd dd/MM à HH:mm") + ". Les déconnexions manuelles sont comptées aussi."));
            foreach (var grp in evs.Where(e => e.Item2 != target).GroupBy(e => e.Item2).OrderByDescending(x => x.Count()).Take(2))
                items.Add(new InfoItem(1, "« " + (grp.Key.Length > 0 ? grp.Key : "réseau inconnu") + " » : " + grp.Count() + " déconnexion(s)", "Dernière : " + grp.Max(e => e.Item1).ToString("dddd dd/MM à HH:mm") + "."));
            foreach (var grp in evs.GroupBy(e => e.Item3).OrderByDescending(x => x.Count()).Take(3))
                items.Add(new InfoItem(1, grp.Count() + " × " + (grp.Key.Length > 0 ? grp.Key.TrimEnd('.') : "cause non précisée"),
                    grp.Key.IndexOf("pilote", StringComparison.OrdinalIgnoreCase) >= 0 || grp.Key.IndexOf("driver", StringComparison.OrdinalIgnoreCase) >= 0
                        ? "Coupure décidée par le pilote de la carte : signal perdu, ou pilote instable (voir « Optimiser »)."
                        : "Cause rapportée par Windows."));
            return items;
        }

        // ---------------------------------------------------------------- Rapport
        string Report()
        {
            var sb = new StringBuilder();
            var r = main.LastScan;
            sb.AppendLine("Wi-Fi Antennes - rapport de tests");
            sb.AppendLine("Date : " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
            sb.AppendLine("Carte Wi-Fi : " + Wlan.AdapterName);
            sb.AppendLine("Réseau cible : " + main.SelectedSsid + (main.LockedBssid != null ? " (borne " + main.LockedBssid + ")" : ""));
            sb.AppendLine("Connecté à : " + (r != null && !string.IsNullOrEmpty(r.ConnectedSsid) ? r.ConnectedSsid : "aucun réseau Wi-Fi"));
            string[] tag = { "[OK]", "[info]", "[à surveiller]", "[problème]" };
            for (int i = 0; i < 5; i++)
            {
                if (results[i] == null) continue;
                sb.AppendLine();
                sb.AppendLine("== " + Names[i] + " ==");
                foreach (var it in results[i])
                    sb.AppendLine((it.Level >= 0 && it.Level <= 3 ? tag[it.Level] : "[info]") + " " + it.Title + (string.IsNullOrEmpty(it.Detail) ? "" : "\r\n      " + it.Detail));
            }
            return sb.ToString();
        }

        bool HasResults()
        {
            if (results.Any(x => x != null)) return true;
            lblStatus.Text = "Lance au moins un test avant de créer le rapport.";
            return false;
        }

        void CopyReport()
        {
            if (!HasResults()) return;
            try { Clipboard.SetText(Report()); lblStatus.Text = "Rapport copié dans le presse-papiers."; }
            catch (Exception ex) { lblStatus.Text = "Copie impossible : " + ex.Message; }
        }

        void SaveReport()
        {
            if (!HasResults()) return;
            using (var d = new SaveFileDialog())
            {
                d.Filter = "Fichier texte (*.txt)|*.txt";
                d.FileName = "rapport-wifi-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt";
                d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                File.WriteAllText(d.FileName, Report(), new UTF8Encoding(true));
                lblStatus.Text = "Rapport enregistré : " + Path.GetFileName(d.FileName);
            }
        }
    }
}
