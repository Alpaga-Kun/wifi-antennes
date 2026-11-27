// Wi-Fi Antennes - fenetre principale : navigation, reseau cible, tableau de bord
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

namespace WifiAntennes
{
    class Mark
    {
        public DateTime Time; public double Val; public string Desc;
    }

    // Une mesure du reseau cible
    class Sample
    {
        public DateTime Time = DateTime.Now;
        public int? Rssi;         // null = aucune borne du reseau cible recue pendant ce cycle
        public Bss Ap;
        public bool CycleEnd;     // mesure de fin de cycle de scan : une par cycle, c'est elle qui sert aux tests
        public bool Link;         // lue sur la connexion en cours, plusieurs fois par seconde
        public bool Repeat;       // fin de cycle sans nouvelle reception : la valeur a deja ete diffusee pendant le scan
    }

    // ------------------------------------------------------------------ Analyses partagees
    static class Diag
    {
        public static string Prefix(string bssid) { return bssid.Length >= 14 ? bssid.Substring(0, 14) : bssid; }
        public static string Tail(string bssid) { return bssid.Length >= 8 ? bssid.Substring(bssid.Length - 8) : bssid; }
        public static string Name(Bss b) { return b.Ssid.Length > 0 ? b.Ssid : "réseau masqué"; }

        public static List<Bss> Target(ScanResult r, string ssid)
        {
            return r.Networks.Where(n => n.Ssid == ssid).OrderByDescending(n => n.Rssi).ToList();
        }

        // Deux emetteurs se genent : meme canal en 5/6 GHz, canaux a moins de 5 d'ecart en 2,4 GHz
        public static bool Overlap(Bss a, Bss b)
        {
            if (a.Band != b.Band) return false;
            return a.FreqMhz < 3000 ? Math.Abs(a.Channel - b.Channel) <= 4 : a.Channel == b.Channel;
        }

        // Autres reseaux qui genent la borne « ap » (hors reseaux emis par la meme borne physique)
        public static List<Bss> Rivals(ScanResult r, string ssid, Bss ap)
        {
            var mine = new HashSet<string>(r.Networks.Where(n => n.Ssid == ssid).Select(n => Prefix(n.Bssid)));
            return r.Networks.Where(n => n.Ssid != ssid && n.Fresh && Overlap(n, ap) && !mine.Contains(Prefix(n.Bssid)))
                .OrderByDescending(n => n.Rssi).ToList();
        }

        // Le reseau auquel le PC est connecte (un partage de connexion par ex.) brouille-t-il la cible ?
        public static Bss OwnInterferer(ScanResult r, string ssid)
        {
            if (string.IsNullOrEmpty(r.ConnectedSsid) || r.ConnectedSsid == ssid) return null;
            var conn = r.Networks.FirstOrDefault(n => n.Bssid == r.ConnectedBssid);
            var best = Target(r, ssid).FirstOrDefault(n => n.Fresh);
            if (conn == null || best == null) return null;
            return Overlap(conn, best) ? conn : null;
        }

        // Conseil le plus utile a afficher sur le tableau de bord
        public static string TopHint(ScanResult r, string ssid, out int level)
        {
            level = 1;
            var mine = Target(r, ssid).Where(n => n.Fresh).ToList();
            if (mine.Count == 0) { level = 2; return "Réseau cible non reçu sur ce scan : rapproche les antennes d'une porte ou d'une fenêtre, puis lance « Orientation en direct »."; }
            var best = mine[0];
            var own = OwnInterferer(r, ssid);
            if (own != null)
            {
                level = 2;
                return "« " + Name(own) + " » (" + own.Rssi + " dBm) émet sur le même canal que ta meilleure borne cible (canal " + best.Channel
                    + "). Il gêne la réception : coupe-le pendant les réglages si tu peux.";
            }
            if (best.Rssi < -72) { level = 2; return "Signal faible (" + best.Rssi + " dBm) : lance « Orientation en direct » pour gagner des dB, puis « Optimiser »."; }
            int b24 = mine.Where(n => n.FreqMhz < 3000).Select(n => n.Rssi).DefaultIfEmpty(-200).Max();
            int b5 = mine.Where(n => n.FreqMhz >= 3000).Select(n => n.Rssi).DefaultIfEmpty(-200).Max();
            if (b24 > -200 && b5 > -200 && b24 - b5 >= 8) return "Le 2,4 GHz arrive " + (b24 - b5) + " dB plus fort que le 5 GHz : vérifie la bande privilégiée dans « Optimiser ».";
            level = 0;
            return "Rien de bloquant sur ce scan. « Tests pro » donne un bilan chiffré, « Optimiser » vérifie les réglages de la carte.";
        }
    }

    // ------------------------------------------------------------------ Liste des bornes (clic = suivre une borne)
    class ApList : Canvas
    {
        public List<Bss> Items = new List<Bss>();
        public string ConnectedBssid, LockedBssid;
        public event Action<Bss> Picked;
        float rowH = 23;

        public ApList() { Cursor = Cursors.Hand; }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int i = (int)(e.Y / rowH);
            if (i >= 0 && i < Items.Count && Picked != null) Picked(Items[i]);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            rowH = 23 * k;
            if (Items.Count == 0)
            {
                using (var f = Theme.Ui(9.5f)) using (var b = new SolidBrush(Theme.Muted))
                    g.DrawString("Aucune borne captée pour ce réseau.", f, b, 4 * k, 4 * k);
                return;
            }
            using (var f = Theme.Ui(9.5f))
            using (var fb = Theme.Ui(9.5f, FontStyle.Bold))
            using (var fs = Theme.Ui(8f))
            using (var fi = Theme.Icon(8.5f))
            using (var fg = new SolidBrush(Theme.Fg))
            using (var mu = new SolidBrush(Theme.Muted))
            using (var ac = new SolidBrush(Theme.Accent))
            {
                int n = Math.Min(Items.Count, (int)(Height / rowH));
                for (int i = 0; i < n; i++)
                {
                    var x = Items[i];
                    float y = i * rowH;
                    bool conn = ConnectedBssid != null && x.Bssid == ConnectedBssid;
                    bool locked = LockedBssid != null && x.Bssid == LockedBssid;
                    Color c = x.Fresh ? Theme.LevelColor(x.Rssi) : Color.FromArgb(110, 110, 120);
                    if (conn || locked)
                        using (var hb = new SolidBrush(Color.FromArgb(34, Theme.Accent)))
                        using (var path = Theme.Round(new RectangleF(0, y + 1 * k, Width - 1, rowH - 2 * k), 5 * k))
                            g.FillPath(hb, path);
                    using (var db = new SolidBrush(c)) g.FillEllipse(db, 6 * k, y + rowH / 2 - 4 * k, 8 * k, 8 * k);
                    g.DrawString(x.Band + " · canal " + x.Channel, f, x.Fresh ? fg : mu, 20 * k, y + 3 * k);
                    if (locked) { g.DrawString(Theme.GLock, fi, ac, 140 * k, y + 6 * k); g.DrawString("suivie", fs, ac, 154 * k, y + 5 * k); }
                    else if (conn) g.DrawString("connecté", fs, ac, 142 * k, y + 5 * k);
                    else g.DrawString(x.Fresh ? "…" + Diag.Tail(x.Bssid) : "non reçue", fs, mu, 142 * k, y + 5 * k);
                    float bx = 206 * k, bw = 56 * k, bh = 6 * k, by = y + rowH / 2 - bh / 2;
                    using (var tb = new SolidBrush(Theme.Track)) g.FillRectangle(tb, bx, by, bw, bh);
                    double t = Math.Max(0, Math.Min(1, (x.Rssi - Theme.Min) / (Theme.Max - Theme.Min)));
                    using (var cb = new SolidBrush(c)) g.FillRectangle(cb, bx, by, (float)(bw * t), bh);
                    string s = x.Rssi + " dBm";
                    var sz = g.MeasureString(s, fb);
                    using (var cb = new SolidBrush(c)) g.DrawString(s, fb, cb, Width - sz.Width - 2 * k, y + 3 * k);
                }
            }
        }
    }

    // ------------------------------------------------------------------ Temoin de fraicheur des mesures
    class Pulse : Canvas
    {
        public DateTime Last = DateTime.MinValue;
        public double PeriodMs = 0;       // intervalle moyen entre deux mesures
        public bool LinkMode;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            bool has = Last != DateTime.MinValue;
            double age = has ? (DateTime.Now - Last).TotalMilliseconds : 0;
            double period = PeriodMs > 0 ? PeriodMs : 3500;
            bool late = has && age > period * 2.5 + 1500;
            Color c = !has ? Theme.Muted : (late ? Theme.Warn : Theme.Good);
            // point qui s'allume a chaque mesure puis s'estompe
            int glow = has ? (int)Math.Max(0, 90 - age / 6) : 0;
            if (glow > 0) using (var b = new SolidBrush(Color.FromArgb(glow, c))) g.FillEllipse(b, 1 * k, 3 * k, 18 * k, 18 * k);
            using (var b = new SolidBrush(c)) g.FillEllipse(b, 6 * k, 8 * k, 8 * k, 8 * k);
            using (var f = Theme.Ui(8.5f, FontStyle.Bold)) using (var b = new SolidBrush(Theme.Fg))
                g.DrawString(!has ? "En attente…" : (late ? "Mesure en retard" : "Mesure en direct"), f, b, 24 * k, 3 * k);
            string l2 = !has ? "premier scan en cours" : "il y a " + (age / 1000).ToString("0.0") + " s";
            string l3 = LinkMode ? "4 mesures/s (connexion)" : (PeriodMs > 0 ? "1 mesure / " + (PeriodMs / 1000).ToString("0.0") + " s (scan)" : "");
            using (var f = Theme.Ui(8f)) using (var b = new SolidBrush(Theme.Muted))
            {
                g.DrawString(l2, f, b, 24 * k, 20 * k);
                g.DrawString(l3, f, b, 2 * k, 38 * k);
            }
            // barre : temps ecoule depuis la derniere mesure, par rapport au rythme habituel
            float bw = Width - 6 * k, by = 58 * k;
            using (var b = new SolidBrush(Theme.Track)) g.FillRectangle(b, 2 * k, by, bw, 3 * k);
            if (has && !LinkMode)
                using (var b = new SolidBrush(c)) g.FillRectangle(b, 2 * k, by, (float)(bw * Math.Min(1, age / period)), 3 * k);
        }
    }

    // ------------------------------------------------------------------ Fenetre principale
    class MainForm : Form
    {
        readonly string preferredSsid;
        float k = 1f;
        int S(int v) { return (int)Math.Round(v * k); }
        Point P(int x, int y) { return new Point(S(x), S(y)); }
        Size Z(int w, int h) { return new Size(S(w), S(h)); }
        public float K { get { return k; } }

        const int SideW = 172, TopH = 56, PageW = 940, PageH = 560;

        // Le dernier reseau choisi est memorise dans %APPDATA%\WifiAntennes\reseau.txt
        public static string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WifiAntennes"); }
        }
        static string SettingsFile { get { return Path.Combine(DataDir, "reseau.txt"); } }
        static string LoadSsid()
        {
            try { return File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile, Encoding.UTF8).Trim() : null; }
            catch { return null; }
        }
        static void SaveSsid(string ssid)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(SettingsFile, ssid ?? "", Encoding.UTF8);
            }
            catch { }
        }

        // ---- interface
        Panel host, pageDash;
        readonly Control[] pages = new Control[6];
        readonly IconButton[] nav = new IconButton[6];
        int page = -1;
        Dial dial; Graph graph; ApList aps; Card cardAps; Pulse pulse;
        Label lblTrendIcon, lblTrend, lblBest, lblRef, lblStatus, lblMarksEmpty, lblConn, lblConnIcon, lblHint, lblHintIcon;
        ComboBox cbSsid; ListBox lbMarks;
        IconButton btnRef, btnMark, btnExport, btnReset, btnSound, btnTop;
        System.Windows.Forms.Timer linkTimer;

        // ---- evenements pour les pages
        public event Action<ScanResult> Scanned;       // un cycle de scan complet
        public event Action<Sample> Sampled;           // une mesure du reseau cible
        public event Action TargetChanged;             // reseau cible ou borne suivie modifies
        public event Action MarksChanged;
        public string SelectedSsid { get { return selectedSsid; } }
        public string LockedBssid { get { return lockBssid; } }
        public ScanResult LastScan { get { return lastScan; } }
        public LinkInfo Link { get { return link; } }
        public bool LinkMode { get { return linkMode; } }
        public double CycleMs { get { return cycleMs; } }
        public List<Mark> Marks { get { return marks; } }
        public bool SoundOn { get { return btnSound.Checked; } }

        // ---- etat
        readonly List<double> raw = new List<double>();
        readonly List<Mark> marks = new List<Mark>();
        readonly Dictionary<string, DateTime> heardAt = new Dictionary<string, DateTime>();
        double? current, best, refv;
        string selectedSsid, ssidSignature, lockBssid;
        bool updatingCombo, linkMode;
        int misses;
        double cycleMs = 3500;
        DateTime lastSample = DateTime.MinValue;
        ScanResult lastScan;
        LinkInfo link = new LinkInfo();
        volatile bool running;
        public volatile bool ScanPaused;               // les scans faussent un test de latence : pause a la demande
        public volatile bool Scanning;                 // un scan est en cours
        bool emittedInCycle;
        Thread worker;

        readonly string captureDir;

        public MainForm(string ssid, string capture)
        {
            captureDir = capture;
            preferredSsid = string.IsNullOrEmpty(ssid) ? LoadSsid() : ssid;
            Theme.Init();
            AutoScaleMode = AutoScaleMode.None;
            using (var g0 = CreateGraphics()) k = g0.DpiX / 96f;
            Text = "Wi-Fi Antennes";
            BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.Ui(9.5f);
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = Z(SideW + PageW + 8, TopH + PageH + 26);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            SuspendLayout();
            BuildUi();
            ResumeLayout(false);
            PerformLayout();
            ShowPage(0);
        }

        Label L(Control parent, string text, int x, int y, int w, int h, Font f, Color c)
        {
            var l = new Label { Text = text, Location = P(x, y), Size = Z(w, h), Font = f, ForeColor = c, BackColor = parent.BackColor };
            parent.Controls.Add(l);
            return l;
        }

        void BuildUi()
        {
            // ---- bandeau du haut : reseau cible + etat de la connexion
            L(this, Theme.GWifi, 16, 12, 40, 36, Theme.Icon(20f), Theme.Accent);
            L(this, "Wi-Fi Antennes", 54, 14, 150, 30, Theme.Ui(13.5f, FontStyle.Bold), Theme.Fg);
            L(this, "Réseau à optimiser", 214, 21, 124, 22, Theme.Ui(9.5f), Theme.Muted);
            cbSsid = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Card, ForeColor = Theme.Fg, Font = Theme.Ui(10f),
                Location = P(340, 17), Size = Z(240, 28)
            };
            cbSsid.SelectedIndexChanged += (s, e) =>
            {
                if (updatingCombo) return;
                selectedSsid = cbSsid.SelectedItem as string;
                SaveSsid(selectedSsid);
                SetLock(null, false);
                ResetStats();
                FireTargetChanged();
            };
            Controls.Add(cbSsid);
            lblConnIcon = L(this, Theme.GInfo, 596, 20, 22, 22, Theme.Icon(11f), Theme.Muted);
            lblConn = L(this, "Recherche de la carte Wi-Fi…", 620, 12, 490, 38, Theme.Ui(8.5f), Theme.Muted);
            lblConn.TextAlign = ContentAlignment.MiddleLeft;

            // ---- menu de gauche
            var side = new Panel { Location = P(0, TopH), Size = Z(SideW, PageH + 26), BackColor = Theme.Side };
            Controls.Add(side);
            string[] names = { "Tableau de bord", "Orientation en direct", "Test guidé", "Tests pro", "Optimiser", "Conseils" };
            string[] glyphs = { Theme.GHome, Theme.GLive, Theme.GTest, Theme.GPro, Theme.GBolt, Theme.GBulb };
            for (int i = 0; i < 6; i++)
            {
                int idx = i;
                var b = new IconButton(glyphs[i], names[i]) { Location = P(8, 8 + i * 42), Size = Z(SideW - 16, 36), Radio = true, BackColor = Theme.Side, Font = Theme.Ui(9f) };
                b.Click += (s, e) => ShowPage(idx);
                side.Controls.Add(b);
                nav[i] = b;
            }
            btnSound = new IconButton(Theme.GVolume, "Sons") { Location = P(8, 300), Size = Z(SideW - 16, 32), Toggle = true, Checked = true, BackColor = Theme.Side, Font = Theme.Ui(9f) };
            btnTop = new IconButton(Theme.GPinTop, "Toujours visible") { Location = P(8, 338), Size = Z(SideW - 16, 32), Toggle = true, Checked = false, BackColor = Theme.Side, Font = Theme.Ui(9f) };
            btnTop.Click += (s, e) => TopMost = btnTop.Checked;
            side.Controls.Add(btnSound); side.Controls.Add(btnTop);
            pulse = new Pulse { Location = P(12, PageH - 62), Size = Z(SideW - 22, 66), BackColor = Theme.Side };
            side.Controls.Add(pulse);

            // ---- zone des pages
            host = new Panel { Location = P(SideW, TopH), Size = Z(PageW, PageH), BackColor = Theme.Bg };
            Controls.Add(host);
            lblStatus = L(this, "Démarrage…", SideW + 20, TopH + PageH + 2, PageW - 30, 20, Theme.Ui(8.5f), Theme.Muted);
            BuildDashboard();
        }

        void BuildDashboard()
        {
            pageDash = new Panel { Location = new Point(0, 0), Size = Z(PageW, PageH), BackColor = Theme.Bg, Visible = false };
            host.Controls.Add(pageDash);
            pages[0] = pageDash;

            var cSig = new Card("Signal du réseau cible") { Location = P(20, 6), Size = Z(360, 270) };
            pageDash.Controls.Add(cSig);
            dial = new Dial { Location = P(10, 26), Size = Z(340, 178) };
            cSig.Controls.Add(dial);
            lblTrendIcon = L(cSig, Theme.GFlat, 16, 206, 26, 26, Theme.Icon(13f), Theme.Muted);
            lblTrend = L(cSig, "Comparaison avec la référence…", 44, 207, 306, 24, Theme.Ui(10.5f, FontStyle.Bold), Theme.Muted);
            L(cSig, Theme.GStar, 16, 240, 22, 22, Theme.Icon(11f), Color.White);
            lblBest = L(cSig, "Record : —", 38, 239, 140, 22, Theme.Ui(10f, FontStyle.Bold), Theme.Fg);
            L(cSig, Theme.GPin, 186, 240, 22, 22, Theme.Icon(11f), Theme.Accent);
            lblRef = L(cSig, "Référence : —", 208, 239, 145, 22, Theme.Ui(10f), Theme.Muted);

            var cHist = new Card("Historique (une mesure par scan)") { Location = P(400, 6), Size = Z(520, 270) };
            pageDash.Controls.Add(cHist);
            graph = new Graph { Location = P(10, 28), Size = Z(500, 232) };
            cHist.Controls.Add(graph);

            cardAps = new Card("Bornes captées") { Location = P(20, 284), Size = Z(360, 150) };
            pageDash.Controls.Add(cardAps);
            aps = new ApList { Location = P(10, 30), Size = Z(340, 114) };
            aps.Picked += b => SetLock(lockBssid == b.Bssid ? null : b.Bssid, true);
            cardAps.Controls.Add(aps);

            var cMarks = new Card("Positions notées") { Location = P(400, 284), Size = Z(520, 150) };
            pageDash.Controls.Add(cMarks);
            lbMarks = new ListBox
            {
                Location = P(12, 30), Size = Z(496, 112), BorderStyle = BorderStyle.None,
                BackColor = Theme.Card, ForeColor = Theme.Fg, Font = Theme.Ui(9.5f),
                DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, ItemHeight = S(24)
            };
            lbMarks.DrawItem += DrawMark;
            cMarks.Controls.Add(lbMarks);
            lblMarksEmpty = L(cMarks, "Place les antennes, attends 2 mesures, puis clique sur « Noter la position ».", 14, 34, 490, 40, Theme.Ui(9.5f), Theme.Muted);
            lblMarksEmpty.BringToFront();

            btnRef = Btn(Theme.GPin, "Nouvelle référence", 20, 166);
            btnMark = Btn(Theme.GEdit, "Noter la position", 194, 160);
            btnExport = Btn(Theme.GSave, "Exporter (CSV)", 362, 140);
            btnReset = Btn(Theme.GRefresh, "Remettre à zéro", 510, 146);
            var btnLive = Btn(Theme.GLive, "Orientation en direct", 734, 186);
            btnLive.Primary = true;
            btnRef.Click += (s, e) => { if (current.HasValue) { refv = current; Refresh_(); } };
            btnMark.Click += (s, e) => AddMark(current);
            btnExport.Click += (s, e) => Export();
            btnReset.Click += (s, e) => ResetStats();
            btnLive.Click += (s, e) => ShowPage(1);

            var cHint = new Card("À regarder en premier") { Location = P(20, 486), Size = Z(900, 64) };
            pageDash.Controls.Add(cHint);
            lblHintIcon = L(cHint, Theme.GInfo, 14, 30, 24, 24, Theme.Icon(12f), Theme.Accent);
            lblHint = L(cHint, "Analyse du premier scan…", 42, 26, 846, 34, Theme.Ui(9.5f), Theme.Fg);
        }

        IconButton Btn(string glyph, string text, int x, int w)
        {
            var b = new IconButton(glyph, text) { Location = P(x, 444), Size = Z(w, 32) };
            pageDash.Controls.Add(b);
            return b;
        }

        // ---------------------------------------------------------------- Navigation
        public void ShowPage(int i)
        {
            if (i < 0 || i >= pages.Length) return;
            if (pages[i] == null)
            {
                Control c;
                switch (i)
                {
                    case 1: c = new LivePage(this); break;
                    case 2: c = Embed(new OrientationTest(this)); break;
                    case 3: c = new ProPage(this); break;
                    case 4: c = new OptimizePage(this); break;
                    default: c = Embed(new TipsForm(this)); break;
                }
                c.Location = new Point(0, 0);
                if (!(c is Form)) c.Size = Z(PageW, PageH);
                host.Controls.Add(c);
                pages[i] = c;
            }
            for (int j = 0; j < pages.Length; j++)
            {
                if (pages[j] != null) pages[j].Visible = j == i;
                nav[j].Checked = j == i; nav[j].Invalidate();
            }
            pages[i].BringToFront();
            page = i;
            var opt = pages[i] as OptimizePage;
            if (opt != null) opt.Opened();
        }

        static Form Embed(Form f)
        {
            f.TopLevel = false;
            f.FormBorderStyle = FormBorderStyle.None;
            return f;
        }

        void FireTargetChanged() { var h = TargetChanged; if (h != null) h(); }

        // Suivre une borne precise (null = la meilleure borne du reseau cible)
        public void SetLock(string bssid, bool notify)
        {
            if (lockBssid == bssid) return;
            lockBssid = bssid;
            aps.LockedBssid = bssid; aps.Invalidate();
            UpdateApTitle();
            if (notify) { ResetStats(); FireTargetChanged(); }
        }

        void UpdateApTitle()
        {
            cardAps.Title = lockBssid != null
                ? "Borne suivie : …" + Diag.Tail(lockBssid) + " (clic pour libérer)"
                : "Bornes captées (" + aps.Items.Count + ") · clic = suivre une borne";
            cardAps.Invalidate();
        }

        // ---------------------------------------------------------------- Cycle de vie
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            string err = Wlan.Open();
            if (err != null) { lblStatus.Text = err; lblStatus.ForeColor = Theme.Bad; lblConn.Text = err; return; }
            running = true;
            worker = new Thread(Loop) { IsBackground = true };
            worker.Start();
            linkTimer = new System.Windows.Forms.Timer { Interval = 250 };
            linkTimer.Tick += (s, a) => LinkTick();
            linkTimer.Start();
            if (captureDir != null) StartCapture();
        }

        // ---------------------------------------------------------------- Mode capture (--capture <dossier>)
        // Parcourt les pages, lance le bilan complet, enregistre une image de chaque ecran et le rapport, puis quitte.
        int capStep, capWait, capCycles;
        void Shot(string name)
        {
            try
            {
                Directory.CreateDirectory(captureDir);
                using (var bmp = new Bitmap(Width, Height))
                {
                    DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                    bmp.Save(Path.Combine(captureDir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch { }
        }
        void StartCapture()
        {
            Sampled += s => { if (s.CycleEnd) capCycles++; };
            var t = new System.Windows.Forms.Timer { Interval = 500 };
            t.Tick += (s, a) =>
            {
                capWait++;
                var pro = pages[3] as ProPage; var opt = pages[4] as OptimizePage;
                switch (capStep)
                {
                    case 0: if (capCycles >= 3 || capWait > 60) { Shot("1-tableau-de-bord"); ShowPage(1); capStep++; capWait = 0; capCycles = 0; } break;
                    case 1: if (capCycles >= 3 || capWait > 40) { Shot("2-orientation-en-direct"); ShowPage(2); capStep++; capWait = 0; } break;
                    case 2: if (capWait >= 3) { Shot("3-test-guide"); ShowPage(4); capStep++; capWait = 0; } break;
                    case 3: if ((opt != null && opt.Ready && capWait >= 3) || capWait > 40) { Shot("5-optimiser"); ShowPage(3); capStep++; capWait = 0; } break;
                    case 4: if (capWait >= 2) { ((ProPage)pages[3]).RunAll(); capStep++; capWait = 0; } break;
                    case 5: if ((pro.Idle && capWait >= 4) || capWait > 400) { Shot("4-tests-pro-bilan"); try { File.WriteAllText(Path.Combine(captureDir, "rapport.txt"), pro.ReportText(), new UTF8Encoding(true)); } catch { } pro.RunOne(1); capStep++; capWait = 0; } break;
                    case 6: if (capWait >= 2) { Shot("4-tests-pro-canaux"); pro.RunOne(2); capStep++; capWait = 0; } break;
                    case 7: if (capWait >= 2) { Shot("4-tests-pro-bornes"); ShowPage(5); capStep++; capWait = 0; } break;
                    case 8: if (capWait >= 3) { Shot("6-conseils"); t.Stop(); Close(); } break;
                }
            };
            t.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            running = false;
            if (linkTimer != null) linkTimer.Stop();
            if (worker != null && worker.IsAlive) worker.Join(3000);   // pas de fermeture du handle pendant une lecture
            Wlan.Close();
            base.OnFormClosing(e);
        }

        static ScanResult SafeRead(int ms, bool partial)
        {
            ScanResult r;
            try { r = Wlan.Read(ms); }
            catch (Exception ex) { r = new ScanResult { Error = "Erreur : " + ex.Message }; }
            r.Partial = partial;
            return r;
        }

        bool Post(ScanResult r)
        {
            try { BeginInvoke(new Action(() => OnScan(r))); return true; } catch { return false; }
        }

        // Scans enchaines : un nouveau scan part des que Windows signale la fin du precedent.
        // Pendant le scan, des lectures intermediaires remontent les bornes des qu'elles sont recues.
        void Loop()
        {
            bool first = true;
            double typical = 0;      // duree habituelle d'un scan complet sur cette carte
            int spurious = 0;
            while (running)
            {
                while (ScanPaused && running) Thread.Sleep(100);
                var t0 = DateTime.UtcNow;
                bool done = false;
                if (!first)
                {
                    Scanning = true;
                    if (Wlan.StartScan())
                    {
                        int waited = 0;
                        while (running && waited < 8000)
                        {
                            if (Wlan.WaitScanDone(350)) { done = true; break; }
                            waited += 350;
                            if (!Wlan.Notifications) { if (waited >= 2450) break; }
                            else if (!Post(SafeRead((int)(DateTime.UtcNow - t0).TotalMilliseconds, true))) return;
                        }
                    }
                    else for (int i = 0; i < 10 && running; i++) Thread.Sleep(100);
                    Scanning = false;
                }
                if (!running) break;
                int ms = first ? -1 : (int)(DateTime.UtcNow - t0).TotalMilliseconds;
                // Un scan signale « termine » presque aussitot (echec, ou fin d'un scan lance par Windows) n'a pas
                // ecoute tous les canaux : on le rejoue. Apres 4 essais, on lit quand meme, sans filtre de fraicheur.
                if (!first && Wlan.Notifications && ((done && !Wlan.LastScanOk) || (typical > 0 && ms < typical * 0.5)))
                {
                    if (++spurious < 4) { for (int i = 0; i < 6 && running; i++) Thread.Sleep(100); continue; }
                    ms = -1;
                }
                else if (ms >= 700) typical = typical == 0 ? ms : typical * 0.7 + ms * 0.3;
                spurious = 0;
                first = false;
                if (!Post(SafeRead(ms, false))) return;
                for (int rest = 900 - ms; rest > 0 && rest <= 900 && running; rest -= 100) Thread.Sleep(100);
            }
        }

        // ---------------------------------------------------------------- Mesures
        void Emit(Sample s)
        {
            lastSample = s.Time;
            pulse.Last = s.Time;
            var h = Sampled;
            if (h != null) h(s);
        }

        void LinkTick()
        {
            pulse.Invalidate();
            if (!running) return;
            LinkInfo li;
            try { li = Wlan.ReadLink(); } catch { return; }
            link = li;
            bool lm = li.Connected && li.Rssi.HasValue && li.Ssid == selectedSsid && (lockBssid == null || lockBssid == li.Bssid);
            if (lm != linkMode) { linkMode = lm; pulse.LinkMode = lm; UpdateConn(); }
            if (lm) Emit(new Sample { Rssi = li.Rssi, Link = true });
        }

        void UpdateConn()
        {
            string t; Color c = Theme.Muted; string g = Theme.GInfo;
            if (selectedSsid == null) t = "Recherche des réseaux…";
            else if (!link.Connected)
                t = "Pas connecté au Wi-Fi : « " + selectedSsid + " » est mesuré par écoute des bornes, sans connexion.";
            else if (link.Ssid == selectedSsid)
            {
                t = "Connecté au réseau cible" + (link.RxMbps > 0 ? " · débit de liaison " + link.RxMbps.ToString("0") + " Mb/s" : "")
                    + (linkMode ? " · signal lu 4 fois par seconde." : " · borne suivie différente de la borne connectée.");
                c = Theme.Good; g = Theme.GCheck;
            }
            else
            {
                t = "Connecté à « " + link.Ssid + " ». « " + selectedSsid + " » est mesuré en arrière-plan, sans s'y connecter : tu peux l'optimiser tout en restant sur ta connexion actuelle.";
                c = Theme.Accent;
            }
            lblConn.Text = t; lblConnIcon.Text = g; lblConnIcon.ForeColor = c;
        }

        void UpdateSsids(ScanResult r)
        {
            var ssids = r.Networks.Where(n => n.Ssid.Length > 0).Select(n => n.Ssid).Distinct().ToList();
            bool chosen = false;
            if (selectedSsid == null)
            {
                if (!string.IsNullOrEmpty(preferredSsid) && ssids.Contains(preferredSsid)) selectedSsid = preferredSsid;
                else if (!string.IsNullOrEmpty(r.ConnectedSsid) && ssids.Contains(r.ConnectedSsid)) selectedSsid = r.ConnectedSsid;
                else if (ssids.Count > 0)
                    selectedSsid = r.Networks.Where(n => n.Ssid.Length > 0).OrderByDescending(n => n.Rssi).First().Ssid;
                chosen = selectedSsid != null;
            }
            if (selectedSsid != null && !ssids.Contains(selectedSsid)) ssids.Add(selectedSsid);
            ssids.Sort(StringComparer.CurrentCultureIgnoreCase);
            string sig = string.Join("\n", ssids);
            if (sig != ssidSignature && !cbSsid.DroppedDown)
            {
                ssidSignature = sig;
                updatingCombo = true;
                cbSsid.BeginUpdate();
                cbSsid.Items.Clear();
                foreach (var s in ssids) cbSsid.Items.Add(s);
                if (selectedSsid != null) cbSsid.SelectedItem = selectedSsid;
                cbSsid.EndUpdate();
                updatingCombo = false;
            }
            if (chosen) FireTargetChanged();
        }

        void OnScan(ScanResult r)
        {
            if (IsDisposed || !running) return;
            if (r.Error != null)
            {
                if (!r.Partial) { lblStatus.Text = r.Error; lblStatus.ForeColor = Theme.Bad; }
                return;
            }
            if (!r.Partial)
            {
                lblStatus.ForeColor = Theme.Muted;
                UpdateSsids(r);
                lastScan = r;
                if (r.ScanMs > 0) cycleMs = cycleMs * 0.6 + Math.Max(900, r.ScanMs) * 0.4;
                pulse.PeriodMs = cycleMs;
            }
            ProcessTarget(r);
            if (r.Partial) return;

            var nets = Diag.Target(r, selectedSsid);
            aps.Items = nets;
            aps.ConnectedBssid = r.ConnectedBssid;
            aps.Invalidate();
            UpdateApTitle();
            UpdateConn();
            int lv; lblHint.Text = Diag.TopHint(r, selectedSsid, out lv);
            lblHintIcon.Text = lv >= 2 ? Theme.GWarn : (lv == 0 ? Theme.GCheck : Theme.GInfo);
            lblHintIcon.ForeColor = lv >= 2 ? Theme.Warn : (lv == 0 ? Theme.Good : Theme.Accent);
            lblStatus.Text = string.Format("Carte : {0}    •    {1} émetteurs captés    •    {2}    •    {3:HH:mm:ss}",
                Wlan.AdapterName, r.Networks.Count,
                r.ScanMs > 0 ? "scan en " + (r.ScanMs / 1000.0).ToString("0.0") + " s" + (r.AgeKnown ? ", valeurs périmées écartées" : "") : "lecture sans contrôle de fraîcheur", r.Time);
            var handler = Scanned;
            if (handler != null) handler(r);
        }

        // Transforme un resultat de scan en mesure du reseau cible.
        // Seules les bornes reellement recues pendant le cycle comptent : pas de valeur perimee.
        void ProcessTarget(ScanResult r)
        {
            if (selectedSsid == null) return;
            var nets = r.Networks.Where(n => n.Ssid == selectedSsid && (lockBssid == null || n.Bssid == lockBssid)).ToList();
            bool newObs = false;
            if (r.AgeKnown)
                foreach (var n in nets)
                {
                    if (n.AgeMs < 0) continue;
                    DateTime heard = r.Time.AddMilliseconds(-n.AgeMs), prev;
                    if (!heardAt.TryGetValue(n.Bssid, out prev) || (heard - prev).TotalMilliseconds > 400) { heardAt[n.Bssid] = heard; newObs = true; }
                }
            if (r.Partial)
            {
                if (!newObs) return;
                double window = cycleMs + 700;
                var live = nets.Where(n => n.AgeMs >= 0 && n.AgeMs <= window).OrderByDescending(n => n.Rssi).FirstOrDefault();
                if (live != null) { emittedInCycle = true; Emit(new Sample { Rssi = live.Rssi, Ap = live }); }
                return;
            }
            var fresh = nets.Where(n => n.Fresh).OrderByDescending(n => n.Rssi).FirstOrDefault();
            var s = new Sample { CycleEnd = true, Ap = fresh, Repeat = emittedInCycle && !newObs && fresh != null };
            emittedInCycle = false;
            if (fresh != null) s.Rssi = fresh.Rssi;
            OnCycleSample(s);
            Emit(s);
        }

        void OnCycleSample(Sample s)
        {
            if (!s.Rssi.HasValue)
            {
                misses++;
                if (misses >= 3) { raw.Clear(); current = null; }
                lblTrendIcon.Text = Theme.GFlat; lblTrendIcon.ForeColor = Theme.Muted;
                lblTrend.Text = misses >= 3 ? "Réseau cible introuvable" : "Borne non reçue sur ce scan…";
                lblTrend.ForeColor = Theme.Muted;
                dial.Value = current; dial.Invalidate();
                return;
            }
            misses = 0;
            raw.Add(s.Rssi.Value);
            while (raw.Count > 2) raw.RemoveAt(0);
            double cur = Math.Round(raw.Average(), 1);
            current = cur;
            graph.Data.Add(cur);
            if (graph.Data.Count > 1000) graph.Data.RemoveAt(0);
            if (!refv.HasValue) refv = cur;
            if (!best.HasValue || cur > best.Value)
            {
                bool record = best.HasValue && cur >= best.Value + 1;
                best = cur;
                if (record && btnSound.Checked && page == 0) SystemSounds.Asterisk.Play();
            }
            Refresh_();
        }

        void Refresh_()
        {
            dial.Value = current; dial.Best = best; dial.Ref = refv;
            graph.Ref = refv;
            lblBest.Text = "Record : " + (best.HasValue ? Theme.Fmt(best.Value) + " dBm" : "—");
            lblRef.Text = "Référence : " + (refv.HasValue ? Theme.Fmt(refv.Value) + " dBm" : "—");
            if (current.HasValue && refv.HasValue)
            {
                double diff = Math.Round(current.Value - refv.Value, 1);
                if (diff >= 3)
                {
                    lblTrendIcon.Text = Theme.GUp; lblTrendIcon.ForeColor = Theme.Good;
                    lblTrend.Text = "+" + Theme.Fmt(diff) + " dB : mieux qu'au départ"; lblTrend.ForeColor = Theme.Good;
                }
                else if (diff <= -3)
                {
                    lblTrendIcon.Text = Theme.GDown; lblTrendIcon.ForeColor = Theme.Bad;
                    lblTrend.Text = Theme.Fmt(diff) + " dB : moins bien qu'au départ"; lblTrend.ForeColor = Theme.Bad;
                }
                else
                {
                    lblTrendIcon.Text = Theme.GFlat; lblTrendIcon.ForeColor = Theme.Muted;
                    lblTrend.Text = "Stable (" + (diff > 0 ? "+" : "") + Theme.Fmt(diff) + " dB)"; lblTrend.ForeColor = Theme.Muted;
                }
            }
            dial.Invalidate(); graph.Invalidate();
        }

        void ResetStats()
        {
            raw.Clear(); graph.Data.Clear(); heardAt.Clear();
            current = null; best = null; refv = null; misses = 0;
            lblTrendIcon.Text = Theme.GFlat; lblTrendIcon.ForeColor = Theme.Muted;
            lblTrend.Text = "Nouvelle série de mesures…"; lblTrend.ForeColor = Theme.Muted;
            Refresh_();
        }

        // ---------------------------------------------------------------- Positions notees
        public void AddMark(double? value)
        {
            if (!value.HasValue)
            {
                MessageBox.Show(this, "Pas encore de mesure : attends quelques secondes.", "Wi-Fi Antennes", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            double val = value.Value;
            string desc = Prompt.Ask(this, "Noter la position",
                "Décris la position (ex : antennes verticales, en haut du bureau) :", "Position " + (marks.Count + 1));
            if (desc == null) return;
            if (desc.Length == 0) desc = "Position " + (marks.Count + 1);
            var m = new Mark { Time = DateTime.Now, Val = val, Desc = desc };
            marks.Add(m);
            lbMarks.Items.Add(m);
            lbMarks.TopIndex = Math.Max(0, lbMarks.Items.Count - 1);
            lblMarksEmpty.Visible = false;
            lbMarks.Invalidate();
            var h = MarksChanged; if (h != null) h();
        }

        void DrawMark(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float kk = g.DpiX / 96f;
            var m = (Mark)lbMarks.Items[e.Index];
            bool isBest = marks.Count > 0 && m == marks.OrderByDescending(x => x.Val).First();
            using (var bg = new SolidBrush(isBest ? Color.FromArgb(30, Theme.Good) : Theme.Card)) g.FillRectangle(bg, e.Bounds);
            Color c = Theme.LevelColor(m.Val);
            float cy = e.Bounds.Y + e.Bounds.Height / 2f;
            using (var b = new SolidBrush(c)) g.FillEllipse(b, e.Bounds.X + 4 * kk, cy - 4 * kk, 8 * kk, 8 * kk);
            using (var f = Theme.Ui(9.5f, FontStyle.Bold)) using (var b = new SolidBrush(c))
                g.DrawString(Theme.Fmt(m.Val) + " dBm", f, b, e.Bounds.X + 18 * kk, e.Bounds.Y + 3 * kk);
            using (var f = Theme.Ui(9.5f)) using (var b = new SolidBrush(Theme.Fg))
                g.DrawString(m.Desc, f, b, e.Bounds.X + 100 * kk, e.Bounds.Y + 3 * kk);
            using (var f = Theme.Ui(8f)) using (var b = new SolidBrush(Theme.Muted))
            {
                string t = m.Time.ToString("HH:mm") + "  ·  " + Theme.LevelName(m.Val);
                var sz = g.MeasureString(t, f);
                g.DrawString(t, f, b, e.Bounds.Right - sz.Width - (isBest ? 24 * kk : 4 * kk), e.Bounds.Y + 5 * kk);
            }
            if (isBest)
                using (var f = Theme.Icon(10f)) using (var b = new SolidBrush(Theme.Good))
                    g.DrawString(Theme.GStar, f, b, e.Bounds.Right - 20 * kk, e.Bounds.Y + 4 * kk);
        }

        // Securite : un nom de reseau Wi-Fi est choisi par n'importe qui a portee.
        // Neutralise l'injection de formules a l'ouverture dans Excel (=, +, -, @) et echappe guillemets / retours a la ligne.
        internal static string CsvText(string s)
        {
            s = s ?? "";
            if (s.Length > 0 && "=+-@\t\r".IndexOf(s[0]) >= 0) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
        }

        internal void OpenTips() { ShowPage(5); }
        internal void OpenTest() { ShowPage(2); }

        void Export()
        {
            if (marks.Count == 0)
            {
                MessageBox.Show(this, "Aucune position notée pour l'instant.", "Wi-Fi Antennes", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var d = new SaveFileDialog())
            {
                d.Filter = "Fichier CSV (*.csv)|*.csv";
                d.FileName = "positions-antennes-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv";
                d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var sb = new StringBuilder();
                sb.AppendLine("Heure;Réseau;Signal (dBm);Niveau;Description");
                foreach (var m in marks)
                    sb.AppendLine(string.Join(";", new[] { m.Time.ToString("yyyy-MM-dd HH:mm:ss"), CsvText(selectedSsid), Theme.Fmt(m.Val), CsvText(Theme.LevelName(m.Val)), CsvText(m.Desc) }));
                File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true));
            }
        }
    }

    static class Program
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetDefaultDllDirectories(uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

        [STAThread]
        static void Main(string[] args)
        {
            // Securite : toute DLL chargee ensuite ne peut venir que de System32 (LOAD_LIBRARY_SEARCH_SYSTEM32)
            try { SetDefaultDllDirectories(0x00000800); } catch { }

            // Une seule instance : si le programme tourne deja, on ramene sa fenetre au premier plan
            bool first;
            using (var mutex = new Mutex(true, "Local\\WifiAntennes.SingleInstance", out first))
            {
                if (!first)
                {
                    var me = System.Diagnostics.Process.GetCurrentProcess();
                    foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
                        if (p.Id != me.Id && p.MainWindowHandle != IntPtr.Zero)
                        {
                            ShowWindow(p.MainWindowHandle, 9);   // SW_RESTORE
                            SetForegroundWindow(p.MainWindowHandle);
                            break;
                        }
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // WifiAntennes.exe [nom du reseau]   ou   WifiAntennes.exe --capture <dossier> [nom du reseau]
                bool cap = args.Length >= 2 && args[0] == "--capture";
                string ssid = cap ? (args.Length > 2 ? args[2] : null) : (args.Length > 0 ? args[0] : null);
                Application.Run(new MainForm(ssid, cap ? args[1] : null));
            }
        }
    }
}
