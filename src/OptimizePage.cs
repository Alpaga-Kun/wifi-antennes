// Wi-Fi Antennes - optimisation : verifie les reglages qui degradent le Wi-Fi et propose de les corriger
// Rien n'est modifie sans clic. Les reglages du pilote demandent une elevation (invite Windows).
// Chaque valeur remplacee est notee dans %APPDATA%\WifiAntennes\restauration.txt pour pouvoir revenir en arriere.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WifiAntennes
{
    class Fix
    {
        public int Level;                  // 0 ok, 1 info, 2 a corriger, 3 probleme
        public string Title, Detail, Action;
        public Action Run;
    }

    class DrvParam
    {
        public string Keyword, Desc, Current;
        public List<KeyValuePair<string, string>> Enum = new List<KeyValuePair<string, string>>();   // valeur -> libelle
        public string Label(string value)
        {
            foreach (var e in Enum) if (e.Key == value) return e.Value;
            return value;
        }
    }

    class OptState
    {
        public string SchemeGuid = "", SchemeName = "", ClassKey, Alias, DriverVersion = "", Error;
        public DateTime? DriverDate;
        public int Aspm = -1, WlanPower = -1;
        public int? Pnp;
        public List<DrvParam> Params = new List<DrvParam>();
    }

    // Liste de constats avec, a droite, un bouton d'action
    class FixList : Canvas
    {
        public List<Fix> Items = new List<Fix>();
        public bool Busy;
        readonly List<KeyValuePair<RectangleF, Fix>> hits = new List<KeyValuePair<RectangleF, Fix>>();
        Fix hover;

        Fix At(Point p) { foreach (var h in hits) if (h.Key.Contains(p)) return h.Value; return null; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var f = Busy ? null : At(e.Location);
            if (f != hover) { hover = f; Cursor = f != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != null) { hover = null; Invalidate(); } }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            var f = Busy ? null : At(e.Location);
            if (f != null && f.Run != null) f.Run();
        }

        static Color LevelColor(int l) { return l == 0 ? Theme.Good : (l == 1 ? Theme.Accent : (l == 2 ? Theme.Warn : Theme.Bad)); }
        static string LevelGlyph(int l) { return l == 0 ? Theme.GCheck : (l == 1 ? Theme.GInfo : (l == 2 ? Theme.GWarn : Theme.GCancel)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            float k = g.DpiX / 96f;
            hits.Clear();
            float rowH = 53 * k, y = 0;
            using (var fi = Theme.Icon(11f))
            using (var ft = Theme.Ui(9.5f, FontStyle.Bold))
            using (var fd = Theme.Ui(8.5f))
            using (var fbn = Theme.Ui(9f, FontStyle.Bold))
            using (var fg = new SolidBrush(Theme.Fg))
            using (var mu = new SolidBrush(Theme.Muted))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisWord })
            using (var sfc = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                foreach (var it in Items)
                {
                    if (y + rowH > Height + 1) break;
                    Color c = LevelColor(it.Level);
                    using (var b = new SolidBrush(Color.FromArgb(40, c))) g.FillEllipse(b, 2 * k, y + 6 * k, 26 * k, 26 * k);
                    using (var b = new SolidBrush(c))
                    {
                        string gl = LevelGlyph(it.Level);
                        var gs = g.MeasureString(gl, fi);
                        g.DrawString(gl, fi, b, 15 * k - gs.Width / 2, y + 19 * k - gs.Height / 2 + 1 * k);
                    }
                    float bwid = it.Action != null ? 176 * k : 0;
                    float tx = 38 * k, tw = Width - tx - bwid - 14 * k;
                    using (var tb = new SolidBrush(it.Level >= 2 ? c : Theme.Fg))
                        g.DrawString(it.Title, ft, tb, new RectangleF(tx, y + 2 * k, tw, 18 * k), sf);
                    g.DrawString(it.Detail ?? "", fd, mu, new RectangleF(tx, y + 20 * k, tw, 30 * k), sf);
                    if (it.Action != null)
                    {
                        var r = new RectangleF(Width - bwid - 2 * k, y + 8 * k, bwid, 32 * k);
                        bool hot = hover == it && !Busy;
                        using (var path = Theme.Round(r, 7 * k))
                        using (var b = new SolidBrush(Busy ? Theme.Card : (hot ? Theme.Accent : Color.FromArgb(50, Theme.Accent))))
                        using (var p = new Pen(Busy ? Theme.Border : Theme.Accent))
                        {
                            g.FillPath(b, path);
                            g.DrawPath(p, path);
                        }
                        using (var b = new SolidBrush(Busy ? Theme.Muted : Color.White)) g.DrawString(it.Action, fbn, b, r, sfc);
                        hits.Add(new KeyValuePair<RectangleF, Fix>(r, it));
                    }
                    using (var p = new Pen(Color.FromArgb(40, Theme.Muted))) g.DrawLine(p, tx, y + rowH - 3 * k, Width - 2 * k, y + rowH - 3 * k);
                    y += rowH;
                }
            }
        }
    }

    class OptimizePage : Panel
    {
        const string ClassRoot = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        const string PowerSaver = "a1841308-3541-4fab-bc81-f71556f20b4a", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        const string SubPci = "501a4d13-42af-4429-9fd1-a8218c268e20", SetAspm = "ee12f906-d277-404b-b6da-e5fa1a576df5";
        const string SubWlan = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", SetWlan = "12bbebe6-58d6-4636-95bb-3217ef867c1a";

        readonly MainForm main;
        readonly float k;
        int S(int v) { return (int)Math.Round(v * k); }
        Point P(int x, int y) { return new Point(S(x), S(y)); }
        Size Z(int w, int h) { return new Size(S(w), S(h)); }

        FixList list; Label lblStatus, lblSub;
        IconButton btnScan, btnAll, btnUndo;
        OptState state;
        bool busy;
        DateTime lastApRefresh = DateTime.MinValue;

        public bool Ready { get { return state != null && !busy; } }
        public void Opened() { if (state == null && !busy) Analyse(); else if (!busy) Render(); }
        static string RestoreFile { get { return Path.Combine(MainForm.DataDir, "restauration.txt"); } }

        public OptimizePage(MainForm owner)
        {
            main = owner; k = owner.K;
            BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.Ui(9.5f);
            BuildUi();
            main.Scanned += r => { if (Visible && !busy && state != null && (DateTime.Now - lastApRefresh).TotalSeconds > 8) Render(); };
            main.TargetChanged += () => { if (!busy && state != null) Render(); };

        }

        Label L(Control parent, string text, int x, int y, int w, int h, Font f, Color c)
        {
            var l = new Label { Text = text, Location = P(x, y), Size = Z(w, h), Font = f, ForeColor = c, BackColor = parent.BackColor };
            parent.Controls.Add(l);
            return l;
        }

        void BuildUi()
        {
            L(this, Theme.GBolt, 18, 12, 40, 36, Theme.Icon(20f), Theme.Accent);
            L(this, "Optimiser", 56, 6, 400, 30, Theme.Ui(15f, FontStyle.Bold), Theme.Fg);
            lblSub = L(this, "Réglages de Windows et de la carte qui font perdre du signal ou provoquent des coupures. Rien ne change sans ton clic.", 58, 34, 860, 20, Theme.Ui(9f), Theme.Muted);
            var card = new Card("Constats et corrections") { Location = P(20, 62), Size = Z(900, 440) };
            Controls.Add(card);
            list = new FixList { Location = P(12, 30), Size = Z(876, 404) };
            card.Controls.Add(list);
            btnScan = new IconButton(Theme.GRefresh, "Analyser à nouveau") { Location = P(20, 512), Size = Z(178, 34) };
            btnAll = new IconButton(Theme.GBolt, "Tout corriger") { Location = P(204, 512), Size = Z(146, 34), Primary = true };
            btnUndo = new IconButton(Theme.GUndo, "Annuler mes changements") { Location = P(356, 512), Size = Z(214, 34) };
            btnScan.Click += (s, e) => Analyse();
            btnAll.Click += (s, e) => FixAll();
            btnUndo.Click += (s, e) => Undo();
            Controls.AddRange(new Control[] { btnScan, btnAll, btnUndo });
            lblStatus = L(this, "", 582, 512, 338, 34, Theme.Ui(8.5f), Theme.Muted);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        }

        void SetBusy(bool b, string msg)
        {
            busy = b; list.Busy = b; list.Invalidate();
            btnScan.Enabled = !b; btnAll.Enabled = !b; btnUndo.Enabled = !b && File.Exists(RestoreFile);
            if (msg != null) lblStatus.Text = msg;
        }

        // ---------------------------------------------------------------- Outils systeme
        static string Sys(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }

        static string RunTool(string exe, string args, out int code)
        {
            code = -1;
            try
            {
                var psi = new ProcessStartInfo(Sys(exe), args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                try { psi.StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { }
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(10000);
                    code = p.HasExited ? p.ExitCode : -1;
                    return o;
                }
            }
            catch { return ""; }
        }

        // Lance un script PowerShell avec elevation (invite Windows). Renvoie null si tout s'est bien passe.
        // Le script est ecrit en clair dans un fichier .ps1 lisible et execute avec -File : pas de commande
        // encodee en base64 (que les antivirus signalent a juste titre comme suspecte). Le fichier est supprime ensuite.
        static string RunElevated(string script)
        {
            string file = Path.Combine(MainForm.DataDir, "reglage-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".ps1");
            try
            {
                Directory.CreateDirectory(MainForm.DataDir);
                File.WriteAllText(file, "# Wi-Fi Antennes - réglages appliqués à ta demande\r\n$ErrorActionPreference='Stop'\r\ntry {\r\n" + script + "\r\n} catch { exit 3 }\r\nexit 0", new UTF8Encoding(false));
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + file + "\"")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                using (var p = Process.Start(psi))
                {
                    if (!p.WaitForExit(60000)) return "La commande n'a pas répondu.";
                    return p.ExitCode == 0 ? null : "Windows a refusé la modification (code " + p.ExitCode + ").";
                }
            }
            catch (Win32Exception ex) { return ex.NativeErrorCode == 1223 ? "Autorisation refusée : rien n'a été modifié." : ex.Message; }
            catch (Exception ex) { return ex.Message; }
            finally { try { File.Delete(file); } catch { } }
        }

        static int PowerIndex(string scheme, string sub, string setting)
        {
            int code;
            string o = RunTool("powercfg.exe", "/q " + scheme + " " + sub + " " + setting, out code);
            var m = Regex.Matches(o, "0x([0-9a-fA-F]{8})");
            if (code != 0 || m.Count < 2) return -1;
            return Convert.ToInt32(m[m.Count - 2].Groups[1].Value, 16);   // avant-dernier = secteur, dernier = batterie
        }

        // ---------------------------------------------------------------- Analyse
        void Analyse()
        {
            if (busy) return;
            SetBusy(true, "Analyse des réglages…");
            var t = new Thread(() =>
            {
                var st = new OptState();
                try { Read(st); } catch (Exception ex) { st.Error = ex.Message; }
                try { BeginInvoke(new Action(() => { state = st; SetBusy(false, "Analyse terminée à " + DateTime.Now.ToString("HH:mm:ss") + "."); Render(); })); } catch { }
            }) { IsBackground = true };
            t.Start();
        }

        static void Read(OptState st)
        {
            int code;
            string o = RunTool("powercfg.exe", "/getactivescheme", out code);
            var m = Regex.Match(o, "([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\\s*\\(([^)]*)\\)");
            if (m.Success)
            {
                st.SchemeGuid = m.Groups[1].Value.ToLowerInvariant(); st.SchemeName = m.Groups[2].Value.Trim();
                st.Aspm = PowerIndex(st.SchemeGuid, SubPci, SetAspm);
                st.WlanPower = PowerIndex(st.SchemeGuid, SubWlan, SetWlan);
            }
            string id = Wlan.InterfaceGuid.ToString("B");
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                    if (string.Equals(ni.Id, id, StringComparison.OrdinalIgnoreCase)) st.Alias = ni.Name;
            }
            catch { }
            using (var root = Registry.LocalMachine.OpenSubKey(ClassRoot))
            {
                if (root == null) return;
                foreach (string sub in root.GetSubKeyNames())
                {
                    if (!Regex.IsMatch(sub, "^[0-9]{4}$")) continue;
                    RegistryKey key = null;
                    try { key = root.OpenSubKey(sub); } catch { }
                    if (key == null) continue;
                    using (key)
                    {
                        if (!string.Equals(key.GetValue("NetCfgInstanceId") as string, id, StringComparison.OrdinalIgnoreCase)) continue;
                        st.ClassKey = sub;
                        st.DriverVersion = (key.GetValue("DriverVersion") as string) ?? "";
                        DateTime d;
                        if (DateTime.TryParseExact((key.GetValue("DriverDate") as string) ?? "", new[] { "M-d-yyyy", "MM-dd-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) st.DriverDate = d;
                        object pnp = key.GetValue("PnPCapabilities");
                        st.Pnp = pnp is int ? (int?)(int)pnp : null;
                        using (var pars = key.OpenSubKey(@"Ndi\Params"))
                            if (pars != null)
                                foreach (string kw in pars.GetSubKeyNames())
                                    using (var pk = pars.OpenSubKey(kw))
                                    {
                                        if (pk == null) continue;
                                        var p = new DrvParam { Keyword = kw, Desc = (pk.GetValue("ParamDesc") as string) ?? kw };
                                        object cur = key.GetValue(kw) ?? pk.GetValue("default");
                                        p.Current = cur == null ? "" : Convert.ToString(cur, CultureInfo.InvariantCulture).Trim();
                                        using (var en = pk.OpenSubKey("enum"))
                                            if (en != null)
                                                foreach (string v in en.GetValueNames())
                                                    p.Enum.Add(new KeyValuePair<string, string>(v, Convert.ToString(en.GetValue(v)) ?? v));
                                        if (p.Enum.Count > 0) st.Params.Add(p);
                                    }
                        break;
                    }
                }
            }
        }

        // ---------------------------------------------------------------- Regles de recommandation
        static string Norm(string s) { return (s ?? "").Replace(' ', ' ').Replace(' ', ' ').ToLowerInvariant(); }

        static string Pick(DrvParam p, params string[] patterns)
        {
            foreach (string pat in patterns)
                foreach (var e in p.Enum)
                    if (Regex.IsMatch(Norm(e.Value), pat)) return e.Key;
            return null;
        }

        // Valeur conseillee pour un reglage du pilote, ou null si le reglage n'est pas concerne.
        // bandPref : 24 = le 2,4 GHz porte nettement mieux, 5 = le 5 GHz est assez fort, 0 = pas d'avis
        static string Want(DrvParam p, int bandPref)
        {
            string kw = Norm(p.Keyword), d = Norm(p.Desc);
            if (kw.Contains("preferredband") || d.Contains("bande privil") || d.Contains("preferred band"))
            {
                if (bandPref == 24) return Pick(p, "2[.,]4");
                if (bandPref == 5) return Pick(p, "(^|[^0-9.,])5 ?g");
                return null;
            }
            if (kw.Contains("roam") || d.Contains("itin") || d.Contains("roaming")) return Pick(p, "\\bmin", "lowest", "faible", "\\blow\\b");
            if (kw.Contains("txpower") || d.Contains("transmit power") || d.Contains("puissance")) return Pick(p, "\\bmax", "highest", "100");
            if (kw.Contains("uapsd")) return Pick(p, "d[ée]sactiv", "disable");
            if (kw.Contains("smps") || d.Contains("mimo power")) return Pick(p, "no smps", "d[ée]sactiv", "disable");
            bool is24 = kw.Contains("24") || d.Contains("2.4") || d.Contains("2,4");
            bool isWidth = kw.Contains("bw") || kw.Contains("width") || d.Contains("bandwidth") || d.Contains("width") || d.Contains("largeur");
            if (is24 && isWidth) return Pick(p, "20");
            return null;
        }

        int BandPref()
        {
            var r = main.LastScan;
            if (r == null || main.SelectedSsid == null) return 0;
            var mine = Diag.Target(r, main.SelectedSsid).Where(n => n.Fresh).ToList();
            int b24 = mine.Where(n => n.FreqMhz < 3000).Select(n => n.Rssi).DefaultIfEmpty(-200).Max();
            int b5 = mine.Where(n => n.FreqMhz >= 3000).Select(n => n.Rssi).DefaultIfEmpty(-200).Max();
            if (b24 > -200 && (b5 == -200 || b24 - b5 >= 8)) return 24;
            if (b5 >= -67) return 5;
            return 0;
        }

        List<KeyValuePair<DrvParam, string>> ParamFixes()
        {
            var res = new List<KeyValuePair<DrvParam, string>>();
            if (state == null) return res;
            int pref = BandPref();
            foreach (var p in state.Params)
            {
                string want = Want(p, pref);
                if (want != null && want != p.Current) res.Add(new KeyValuePair<DrvParam, string>(p, want));
            }
            return res;
        }

        // ---------------------------------------------------------------- Affichage
        void Render()
        {
            lastApRefresh = DateTime.Now;
            var items = new List<Fix>();
            var st = state;
            if (st == null) return;
            if (st.Error != null) items.Add(new Fix { Level = 1, Title = "Analyse partielle", Detail = st.Error });

            // 1. mode d'alimentation
            if (st.SchemeGuid == PowerSaver)
                items.Add(new Fix { Level = 2, Title = "Mode d'alimentation Windows : « " + st.SchemeName + " »", Action = "Passer en normal",
                    Detail = "Ce mode bride les périphériques pour économiser le courant, carte Wi-Fi comprise. Sur un PC fixe, « Utilisation normale » convient mieux.",
                    Run = () => Apply("Mode d'alimentation", () => { Remember("scheme", "", st.SchemeGuid); return Power("/setactive " + Balanced); }) });
            else if (st.SchemeGuid.Length > 0)
                items.Add(new Fix { Level = 0, Title = "Mode d'alimentation Windows : « " + st.SchemeName + " »", Detail = "Ce mode ne bride pas le Wi-Fi." });

            // 2. economie d'energie de la liaison PCIe
            if (st.Aspm > 0)
                items.Add(new Fix { Level = 2, Title = "Mise en veille de la liaison PCIe : " + (st.Aspm == 1 ? "modérée" : "maximale"), Action = "Désactiver",
                    Detail = "Windows endort le lien entre la carte mère et la carte Wi-Fi entre deux échanges. C'est une cause connue de coupures (« déconnecté par le pilote »).",
                    Run = () => Apply("Liaison PCIe", () => { Remember("aspm", st.SchemeGuid, st.Aspm.ToString()); return Power("/setacvalueindex " + st.SchemeGuid + " " + SubPci + " " + SetAspm + " 0") && Power("/setactive " + st.SchemeGuid); }) });
            else if (st.Aspm == 0)
                items.Add(new Fix { Level = 0, Title = "Mise en veille de la liaison PCIe : désactivée", Detail = "Le lien vers la carte Wi-Fi reste actif en permanence." });

            // 3. economie d'energie de la carte sans fil
            if (st.WlanPower > 0)
                items.Add(new Fix { Level = 2, Title = "Carte sans fil en économie d'énergie (niveau " + st.WlanPower + " sur 3)", Action = "Performances max.",
                    Detail = "La carte réduit sa puissance et s'endort entre deux trames : débit plus bas et décrochages à signal faible.",
                    Run = () => Apply("Carte sans fil", () => { Remember("wlanpower", st.SchemeGuid, st.WlanPower.ToString()); return Power("/setacvalueindex " + st.SchemeGuid + " " + SubWlan + " " + SetWlan + " 0") && Power("/setactive " + st.SchemeGuid); }) });
            else if (st.WlanPower == 0)
                items.Add(new Fix { Level = 0, Title = "Carte sans fil : performances maximales", Detail = "Aucune économie d'énergie sur la radio." });

            // 4. extinction de la carte par Windows
            if (st.ClassKey != null)
            {
                bool off = st.Pnp.HasValue && (st.Pnp.Value & 0x10) != 0;
                if (off) items.Add(new Fix { Level = 0, Title = "Windows ne peut pas éteindre la carte Wi-Fi", Detail = "L'option « Autoriser l'ordinateur à éteindre ce périphérique » est décochée." });
                else items.Add(new Fix { Level = 2, Title = "Windows peut éteindre la carte Wi-Fi pour économiser l'énergie", Action = "Empêcher (admin)",
                    Detail = "Option « Autoriser l'ordinateur à éteindre ce périphérique ». Demande les droits administrateur ; pris en compte au redémarrage.",
                    Run = () => Apply("Extinction de la carte", () => Elevate(PnpScript(), false)) });
            }

            // 5. reglages avances du pilote
            var fixes = ParamFixes();
            if (fixes.Count > 0)
                items.Add(new Fix { Level = 2, Title = "Réglages de la carte : " + fixes.Count + " à corriger", Action = "Appliquer (admin)",
                    Detail = string.Join(" · ", fixes.Select(f => f.Key.Desc + " : " + f.Key.Label(f.Key.Current) + " → " + f.Key.Label(f.Value))) + ". Le Wi-Fi se coupe 5 à 10 s pendant l'application.",
                    Run = () => Apply("Réglages de la carte", () => Elevate(ParamScript(fixes), true)) });
            else if (st.Params.Count > 0)
            {
                int pref = BandPref();
                var shown = st.Params.Where(p => Want(p, pref == 0 ? 24 : pref) != null).Select(p => p.Desc + " : " + p.Label(p.Current)).Take(4).ToList();
                items.Add(new Fix { Level = 0, Title = "Réglages de la carte adaptés", Detail = shown.Count > 0 ? string.Join(" · ", shown) : "Aucun réglage à corriger." });
            }

            // 6. pilote
            if (st.DriverVersion.Length > 0)
            {
                bool old = st.DriverDate.HasValue && (DateTime.Now - st.DriverDate.Value).TotalDays > 540;
                string when = st.DriverDate.HasValue ? " du " + st.DriverDate.Value.ToString("dd/MM/yyyy") : "";
                items.Add(new Fix { Level = old ? 2 : 0, Title = "Pilote " + st.DriverVersion + when + (old ? " : ancien" : ""), Action = old ? "Chercher une mise à jour" : null,
                    Detail = old ? "Plus de 18 mois. Les versions récentes corrigent des décrochages : regarde les mises à jour facultatives de Windows, ou le site du fabricant du PC ou de la carte."
                                 : "Pilote récent.",
                    Run = () => { try { Process.Start("ms-settings:windowsupdate-optionalupdates"); } catch (Exception ex) { lblStatus.Text = ex.Message; } } });
            }

            // 7. borne utilisee / connexion a la cible
            var r = main.LastScan; string ssid = main.SelectedSsid;
            if (r != null && ssid != null)
            {
                var mine = Diag.Target(r, ssid).Where(n => n.Fresh).ToList();
                var top = mine.FirstOrDefault();
                if (top != null && r.ConnectedSsid == ssid)
                {
                    var conn = mine.FirstOrDefault(n => n.Bssid == r.ConnectedBssid);
                    int cr = conn != null ? conn.Rssi : (main.Link.Rssi ?? -100);
                    if (top.Bssid != r.ConnectedBssid && top.Rssi - cr >= 8)
                        items.Add(new Fix { Level = 2, Title = "Connecté à une borne faible (" + cr + " dBm) alors qu'une autre est à " + top.Rssi + " dBm", Action = "Basculer",
                            Detail = "Windows reste accroché à la première borne trouvée. Bascule sur " + top.Band + " canal " + top.Channel + " : coupure de 2 à 5 s.",
                            Run = () => ConnectTo(main.Link.Profile ?? ssid, top) });
                    else items.Add(new Fix { Level = 0, Title = "Connecté à la meilleure borne du réseau cible", Detail = (conn ?? top).Band + " canal " + (conn ?? top).Channel + ", " + cr + " dBm." });
                }
                else if (top != null)
                    items.Add(new Fix { Level = 1, Title = "Réseau cible : meilleure borne en " + top.Band + " canal " + top.Channel + " (" + top.Rssi + " dBm)", Action = "S'y connecter",
                        Detail = (string.IsNullOrEmpty(r.ConnectedSsid) ? "Ce PC n'est connecté à aucun réseau Wi-Fi." : "Ce PC est connecté à « " + r.ConnectedSsid + " ».") + " Le bouton connecte directement à cette borne (le réseau doit déjà être enregistré dans Windows).",
                        Run = () => ConnectTo(ssid, top) });
                var own = Diag.OwnInterferer(r, ssid);
                if (own != null)
                    items.Add(new Fix { Level = 2, Title = "« " + Diag.Name(own) + " » brouille le réseau cible (même canal, " + own.Rssi + " dBm)",
                        Detail = "Un partage de connexion émet sur le canal du réseau qu'il relaie : rien à régler ici, mais il coûte du débit aux deux réseaux tant qu'il est allumé." });
            }
            list.Items = items; list.Invalidate();
            int todo = items.Count(i => i.Level >= 2 && i.Action != null);
            lblSub.Text = todo == 0 ? "Aucun réglage à corriger. Si le signal reste faible, le gain viendra du placement des antennes."
                                    : todo + " point(s) à corriger. Chaque bouton explique ce qu'il change ; « Annuler mes changements » remet tout comme avant.";
            btnUndo.Enabled = !busy && File.Exists(RestoreFile); btnUndo.Invalidate();
        }

        // ---------------------------------------------------------------- Corrections
        static bool Power(string args) { int code; RunTool("powercfg.exe", args, out code); return code == 0; }

        // Note l'ancienne valeur d'un reglage, une seule fois, pour pouvoir la restaurer
        static void Remember(string kind, string key, string old)
        {
            try
            {
                Directory.CreateDirectory(MainForm.DataDir);
                string prefix = kind + "|" + key + "|";
                if (File.Exists(RestoreFile) && File.ReadAllLines(RestoreFile).Any(l => l.StartsWith(prefix))) return;
                File.AppendAllText(RestoreFile, prefix + old + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        string PnpScript()
        {
            Remember("pnp", state.ClassKey, state.Pnp.HasValue ? state.Pnp.Value.ToString() : "-");
            return PnpSet(state.ClassKey, 24);
        }
        static string PnpSet(string classKey, int value)
        {
            if (!Regex.IsMatch(classKey ?? "", "^[0-9]{4}$")) return "throw 'cle'";
            return "Set-ItemProperty -Path 'HKLM:\\" + ClassRoot + "\\" + classKey + "' -Name 'PnPCapabilities' -Value " + value + " -Type DWord";
        }

        string ParamScript(List<KeyValuePair<DrvParam, string>> fixes)
        {
            var sb = new StringBuilder();
            foreach (var f in fixes)
            {
                Remember("param", f.Key.Keyword, f.Key.Current);
                sb.AppendLine(ParamSet(state.Alias, f.Key.Keyword, f.Value));
            }
            return sb.ToString();
        }
        // Securite : seuls des mots-cles et valeurs alphanumeriques lus dans le registre sont injectes dans la commande
        static string ParamSet(string alias, string keyword, string value)
        {
            if (string.IsNullOrEmpty(alias) || !Regex.IsMatch(keyword ?? "", "^[A-Za-z0-9_*]{1,64}$") || !Regex.IsMatch(value ?? "", "^[A-Za-z0-9]{1,32}$")) return "throw 'valeur'";
            return "Set-NetAdapterAdvancedProperty -Name '" + alias.Replace("'", "''") + "' -RegistryKeyword '" + keyword + "' -RegistryValue '" + value + "'";
        }

        bool Elevate(string script, bool wifiDrops)
        {
            string err = RunElevated(script);
            if (err != null) { lastError = err; return false; }
            if (wifiDrops) Thread.Sleep(4000);
            return true;
        }
        string lastError;

        // Execute une correction en arriere-plan, puis relance l'analyse
        void Apply(string name, Func<bool> work)
        {
            if (busy) return;
            SetBusy(true, name + " : application…");
            lastError = null;
            var t = new Thread(() =>
            {
                bool ok = false;
                try { ok = work(); } catch (Exception ex) { lastError = ex.Message; }
                var st = new OptState();
                try { Read(st); } catch (Exception ex) { st.Error = ex.Message; }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        state = st;
                        SetBusy(false, ok ? name + " : corrigé. « Annuler mes changements » revient en arrière." : name + " : non appliqué. " + (lastError ?? "Windows a refusé la commande."));
                        Render();
                    }));
                }
                catch { }
            }) { IsBackground = true };
            t.Start();
        }

        void FixAll()
        {
            if (busy || state == null) return;
            var st = state;
            var fixes = ParamFixes();
            bool needPnp = st.ClassKey != null && !(st.Pnp.HasValue && (st.Pnp.Value & 0x10) != 0);
            bool power = st.SchemeGuid == PowerSaver || st.Aspm > 0 || st.WlanPower > 0;
            if (!power && !needPnp && fixes.Count == 0) { lblStatus.Text = "Rien à corriger."; return; }
            string msg = "Corrections prévues :\n"
                + (st.SchemeGuid == PowerSaver ? "\n• Mode d'alimentation : « Utilisation normale »" : "")
                + (st.Aspm > 0 ? "\n• Mise en veille de la liaison PCIe : désactivée" : "")
                + (st.WlanPower > 0 ? "\n• Carte sans fil : performances maximales" : "")
                + (needPnp ? "\n• Windows ne pourra plus éteindre la carte Wi-Fi (admin)" : "")
                + string.Join("", fixes.Select(f => "\n• " + f.Key.Desc + " : " + f.Key.Label(f.Value) + " (admin)"))
                + (fixes.Count > 0 ? "\n\nLe Wi-Fi se coupera 5 à 10 secondes." : "")
                + "\n\nContinuer ?";
            if (MessageBox.Show(FindForm(), msg, "Optimiser", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Apply("Corrections", () =>
            {
                bool ok = true;
                string scheme = st.SchemeGuid;
                if (scheme == PowerSaver) { Remember("scheme", "", scheme); ok &= Power("/setactive " + Balanced); scheme = Balanced; }
                int aspm = scheme == st.SchemeGuid ? st.Aspm : PowerIndex(scheme, SubPci, SetAspm);
                int wl = scheme == st.SchemeGuid ? st.WlanPower : PowerIndex(scheme, SubWlan, SetWlan);
                if (aspm > 0) { Remember("aspm", scheme, aspm.ToString()); ok &= Power("/setacvalueindex " + scheme + " " + SubPci + " " + SetAspm + " 0"); }
                if (wl > 0) { Remember("wlanpower", scheme, wl.ToString()); ok &= Power("/setacvalueindex " + scheme + " " + SubWlan + " " + SetWlan + " 0"); }
                if (aspm > 0 || wl > 0) ok &= Power("/setactive " + scheme);
                string script = (needPnp ? PnpScript() + "\r\n" : "") + (fixes.Count > 0 ? ParamScript(fixes) : "");
                if (script.Length > 0) ok &= Elevate(script, fixes.Count > 0);
                return ok;
            });
        }

        void Undo()
        {
            if (busy || !File.Exists(RestoreFile)) return;
            string[] lines;
            try { lines = File.ReadAllLines(RestoreFile, Encoding.UTF8); } catch { return; }
            if (MessageBox.Show(FindForm(), "Remettre les " + lines.Length + " réglage(s) modifié(s) à leur valeur d'origine ?", "Optimiser", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string alias = state != null ? state.Alias : null;
            Apply("Restauration", () =>
            {
                bool ok = true; var script = new StringBuilder(); string scheme = null;
                foreach (string line in lines.Reverse())
                {
                    var p = line.Split('|');
                    if (p.Length != 3) continue;
                    bool guid = Regex.IsMatch(p[1], "^[0-9a-f-]{36}$"), num = Regex.IsMatch(p[2], "^[0-9]{1,3}$");
                    if (p[0] == "scheme" && Regex.IsMatch(p[2], "^[0-9a-f-]{36}$")) scheme = p[2];
                    else if (p[0] == "aspm" && guid && num) ok &= Power("/setacvalueindex " + p[1] + " " + SubPci + " " + SetAspm + " " + p[2]) && Power("/setactive SCHEME_CURRENT");
                    else if (p[0] == "wlanpower" && guid && num) ok &= Power("/setacvalueindex " + p[1] + " " + SubWlan + " " + SetWlan + " " + p[2]) && Power("/setactive SCHEME_CURRENT");
                    else if (p[0] == "pnp") script.AppendLine(PnpSet(p[1], num ? int.Parse(p[2]) : 0));
                    else if (p[0] == "param") script.AppendLine(ParamSet(alias, p[1], p[2]));
                }
                if (scheme != null) ok &= Power("/setactive " + scheme);
                if (script.Length > 0) ok &= Elevate(script.ToString(), true);
                if (ok) try { File.Delete(RestoreFile); } catch { }
                return ok;
            });
        }

        void ConnectTo(string profile, Bss ap)
        {
            if (busy) return;
            string msg = "Connecter ce PC à « " + ap.Ssid + " » sur la borne " + ap.Band + " canal " + ap.Channel + " (" + ap.Rssi + " dBm) ?\n\nLa connexion Wi-Fi actuelle sera coupée.";
            if (MessageBox.Show(FindForm(), msg, "Optimiser", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string err = Wlan.Connect(profile, ap.Bssid);
            lblStatus.Text = err ?? "Connexion demandée : résultat dans quelques secondes (bandeau du haut).";
        }
    }
}
