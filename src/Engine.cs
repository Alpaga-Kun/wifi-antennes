// Wi-Fi Antennes - moteur de mesure
// Lit les bornes via l'API Wi-Fi native de Windows (wlanapi.dll).
//  - scans enchaines : un nouveau scan part des que Windows signale la fin du precedent
//  - fraicheur : chaque borne porte l'age de sa derniere reception, les valeurs perimees sont ecartees
//  - liaison : signal et debits de la connexion en cours, lus plusieurs fois par seconde
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WifiAntennes
{
    // ------------------------------------------------------------------ Donnees
    class Bss
    {
        public string Ssid, Bssid;
        public int Rssi, FreqMhz;
        public double AgeMs = -1;      // age de la derniere reception de cette borne (-1 = inconnu)
        public bool Fresh = true;      // recue pendant le dernier scan
        public int Load = -1;          // occupation du canal annoncee par la borne, en % (-1 = non annoncee)
        public int Stations = -1;      // nombre d'appareils connectes annonce par la borne
        public int Gen = 0;            // generation Wi-Fi : 4, 5, 6, 7 (0 = ancienne / inconnue)
        public int Width = 20;         // largeur de canal en MHz

        public string Band { get { return FreqMhz < 3000 ? "2,4 GHz" : (FreqMhz < 5925 ? "5 GHz" : "6 GHz"); } }
        public int Channel
        {
            get
            {
                if (FreqMhz == 2484) return 14;
                if (FreqMhz < 3000) return (FreqMhz - 2407) / 5;
                if (FreqMhz < 5925) return (FreqMhz - 5000) / 5;
                return (FreqMhz - 5950) / 5;
            }
        }
        public string GenName { get { return Gen >= 4 ? "Wi-Fi " + Gen : "Wi-Fi ancien"; } }
    }

    class LinkInfo
    {
        public bool Connected;
        public string Ssid, Bssid, Profile;
        public int? Rssi;              // dBm, lu en direct sur la connexion
        public int Quality;            // 0-100
        public double RxMbps, TxMbps;
    }

    class ScanResult
    {
        public List<Bss> Networks = new List<Bss>();
        public string ConnectedSsid, ConnectedBssid, Error;
        public LinkInfo Link;
        public DateTime Time = DateTime.Now;
        public int ScanMs;             // duree du cycle de scan qui a produit ce resultat
        public bool Partial;           // lecture intermediaire, pendant qu'un scan est en cours
        public bool AgeKnown;          // la carte fournit l'age des receptions
    }

    // ------------------------------------------------------------------ Statistiques
    static class Stats
    {
        public static double Mean(IList<double> l) { return l.Count == 0 ? double.NaN : l.Average(); }
        public static double Sd(IList<double> l)
        {
            if (l.Count < 2) return 0;
            double m = l.Average();
            return Math.Sqrt(l.Sum(v => (v - m) * (v - m)) / (l.Count - 1));
        }
        public static double Percentile(IList<double> l, double p)
        {
            if (l.Count == 0) return double.NaN;
            var s = l.OrderBy(v => v).ToList();
            double pos = (s.Count - 1) * p;
            int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
            return s[lo] + (s[hi] - s[lo]) * (pos - lo);
        }
        public static double Median(IList<double> l) { return Percentile(l, 0.5); }
        // Somme de puissances exprimees en dBm
        public static double SumDbm(IEnumerable<double> dbm)
        {
            double mw = 0; bool any = false;
            foreach (double d in dbm) { mw += Math.Pow(10, d / 10); any = true; }
            return any ? 10 * Math.Log10(mw) : double.NaN;
        }
    }

    // ------------------------------------------------------------------ API Wi-Fi native
    static class Wlan
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void NotifCallback(IntPtr data, IntPtr ctx);

        [StructLayout(LayoutKind.Sequential)]
        struct ConnParams
        {
            public int Mode;
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid, BssidList;
            public int BssType, Flags;
        }

        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint ver, IntPtr res, out uint negVer, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h, IntPtr res);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr h, IntPtr res, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanScan(IntPtr h, ref Guid g, IntPtr ssid, IntPtr ie, IntPtr res);
        [DllImport("wlanapi.dll")] static extern int WlanGetNetworkBssList(IntPtr h, ref Guid g, IntPtr ssid, int bssType, bool secEnabled, IntPtr res, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr h, ref Guid g, int opCode, IntPtr res, out int size, out IntPtr data, IntPtr opType);
        [DllImport("wlanapi.dll")] static extern int WlanRegisterNotification(IntPtr h, uint source, bool ignoreDup, NotifCallback cb, IntPtr ctx, IntPtr res, out uint prev);
        [DllImport("wlanapi.dll")] static extern int WlanConnect(IntPtr h, ref Guid g, ref ConnParams p, IntPtr res);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        const int EntrySize = 360;                       // sizeof(WLAN_BSS_ENTRY)
        const int OpCurrentConnection = 7, OpRssi = 0x10000102;

        static IntPtr handle = IntPtr.Zero;
        static Guid iface;
        static bool ready;
        static NotifCallback callback;                   // garde une reference : appele par Windows
        static readonly AutoResetEvent scanDone = new AutoResetEvent(false);
        public static bool Notifications;                // Windows signale la fin des scans
        public static volatile bool LastScanOk = true;   // le dernier scan signale s'est termine normalement
        public static string AdapterName = "";
        public static Guid InterfaceGuid { get { return iface; } }

        public static string Open()
        {
            uint v;
            int r = WlanOpenHandle(2, IntPtr.Zero, out v, out handle);
            if (r != 0) return "Impossible d'ouvrir le service Wi-Fi (code " + r + ").";
            IntPtr list;
            r = WlanEnumInterfaces(handle, IntPtr.Zero, out list);
            if (r != 0) return "Impossible de lister les cartes Wi-Fi (code " + r + ").";
            try
            {
                if (Marshal.ReadInt32(list, 0) == 0) return "Aucune carte Wi-Fi trouvée.";
                IntPtr p = new IntPtr(list.ToInt64() + 8);
                byte[] g = new byte[16];
                Marshal.Copy(p, g, 0, 16);
                iface = new Guid(g);
                AdapterName = Marshal.PtrToStringUni(new IntPtr(p.ToInt64() + 16));
                ready = true;
            }
            finally { WlanFreeMemory(list); }
            try
            {
                callback = OnNotification;
                uint prev;
                Notifications = WlanRegisterNotification(handle, 0x8, true, callback, IntPtr.Zero, IntPtr.Zero, out prev) == 0;   // source ACM
            }
            catch { Notifications = false; }
            return null;
        }

        public static void Close()
        {
            ready = false;
            if (handle != IntPtr.Zero) { WlanCloseHandle(handle, IntPtr.Zero); handle = IntPtr.Zero; }
        }

        static void OnNotification(IntPtr data, IntPtr ctx)
        {
            try
            {
                if (data == IntPtr.Zero) return;
                int code = Marshal.ReadInt32(data, 4);
                if (code == 7) { LastScanOk = true; scanDone.Set(); }         // scan termine
                else if (code == 8) { LastScanOk = false; scanDone.Set(); }   // scan en echec
            }
            catch { }
        }

        // Lance un scan. Renvoie false si Windows l'a refuse.
        public static bool StartScan()
        {
            if (!ready) return false;
            scanDone.Reset();
            return WlanScan(handle, ref iface, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0;
        }

        // Attend jusqu'a « ms » que Windows signale la fin du scan. Renvoie true si c'est le cas.
        public static bool WaitScanDone(int ms)
        {
            bool done = scanDone.WaitOne(ms);
            return done && Notifications;
        }

        static string ReadSsid(long addr)
        {
            int len = Marshal.ReadInt32(new IntPtr(addr));
            if (len < 0 || len > 32) len = 0;
            byte[] s = new byte[len];
            if (len > 0) Marshal.Copy(new IntPtr(addr + 4), s, 0, len);
            return Encoding.UTF8.GetString(s);
        }

        static string ReadMac(long addr)
        {
            byte[] mac = new byte[6];
            Marshal.Copy(new IntPtr(addr), mac, 0, 6);
            return BitConverter.ToString(mac).Replace('-', ':').ToLowerInvariant();
        }

        // Elements d'information de la balise : generation Wi-Fi, largeur de canal, charge de la borne
        static void ParseIes(byte[] ie, Bss x)
        {
            int i = 0;
            bool ht = false, vht = false, he = false, eht = false;
            int htOffset = 0, vhtWidth = -1, vhtSeg0 = 0, vhtSeg1 = 0;
            while (i + 2 <= ie.Length)
            {
                int id = ie[i], len = ie[i + 1], d = i + 2;
                if (d + len > ie.Length) break;
                if (id == 11 && len >= 5) { x.Stations = ie[d] | (ie[d + 1] << 8); x.Load = (int)Math.Round(ie[d + 2] * 100 / 255.0); }
                else if (id == 45) ht = true;
                else if (id == 61 && len >= 2) htOffset = ie[d + 1] & 3;
                else if (id == 191) vht = true;
                else if (id == 192 && len >= 3) { vhtWidth = ie[d]; vhtSeg0 = ie[d + 1]; vhtSeg1 = ie[d + 2]; }
                else if (id == 255 && len >= 1) { if (ie[d] == 35) he = true; else if (ie[d] == 108) eht = true; }
                i = d + len;
            }
            x.Gen = eht ? 7 : (he ? 6 : (vht && x.FreqMhz > 3000 ? 5 : (ht ? 4 : 0)));
            x.Width = (htOffset == 1 || htOffset == 3) ? 40 : 20;
            if (x.FreqMhz > 3000 && vhtWidth >= 1)
            {
                x.Width = 80;
                if (vhtWidth >= 2 || (vhtSeg1 != 0 && Math.Abs(vhtSeg1 - vhtSeg0) == 8)) x.Width = 160;
            }
        }

        public static LinkInfo ReadLink()
        {
            var li = new LinkInfo();
            if (!ready) return li;
            int size; IntPtr data;
            if (WlanQueryInterface(handle, ref iface, OpCurrentConnection, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) return li;
            try
            {
                long a = data.ToInt64();
                if (size < 588 || Marshal.ReadInt32(data) != 1) return li;   // wlan_interface_state_connected
                li.Connected = true;
                li.Profile = Marshal.PtrToStringUni(new IntPtr(a + 8), 256);
                int z = li.Profile.IndexOf('\0'); if (z >= 0) li.Profile = li.Profile.Substring(0, z);
                li.Ssid = ReadSsid(a + 520);
                li.Bssid = ReadMac(a + 560);
                li.Quality = Marshal.ReadInt32(new IntPtr(a + 576));
                li.RxMbps = (uint)Marshal.ReadInt32(new IntPtr(a + 580)) / 1000.0;
                li.TxMbps = (uint)Marshal.ReadInt32(new IntPtr(a + 584)) / 1000.0;
            }
            finally { WlanFreeMemory(data); }
            if (WlanQueryInterface(handle, ref iface, OpRssi, IntPtr.Zero, out size, out data, IntPtr.Zero) == 0)
            {
                try { if (size >= 4) { int v = Marshal.ReadInt32(data); if (v < 0 && v > -120) li.Rssi = v; } }
                finally { WlanFreeMemory(data); }
            }
            if (!li.Rssi.HasValue && li.Quality > 0) li.Rssi = li.Quality / 2 - 100;
            return li;
        }

        public static ScanResult Read(int scanMs)
        {
            var res = new ScanResult { ScanMs = scanMs };
            if (!ready) { res.Error = "Carte Wi-Fi indisponible."; return res; }
            IntPtr list;
            int r = WlanGetNetworkBssList(handle, ref iface, IntPtr.Zero, 3, false, IntPtr.Zero, out list);
            if (r != 0)
            {
                res.Error = r == 5
                    ? "Accès refusé : autorise la localisation pour les applications de bureau (Paramètres > Confidentialité > Localisation)."
                    : "Lecture des bornes impossible (code " + r + ").";
                return res;
            }
            long nowFt = DateTime.UtcNow.ToFileTimeUtc();
            try
            {
                // Securite : on ne lit jamais au-dela de la taille annoncee par Windows
                int total = Marshal.ReadInt32(list, 0);
                int n = Marshal.ReadInt32(list, 4);
                if (n < 0 || 8 + (long)n * EntrySize > total) n = Math.Max(0, (total - 8) / EntrySize);
                for (int i = 0; i < n; i++)
                {
                    long off = 8 + (long)i * EntrySize;
                    long b = list.ToInt64() + off;
                    var x = new Bss();
                    x.Ssid = ReadSsid(b);
                    x.Bssid = ReadMac(b + 40);
                    x.Rssi = Marshal.ReadInt32(new IntPtr(b + 56));
                    x.FreqMhz = Marshal.ReadInt32(new IntPtr(b + 92)) / 1000;
                    long host = Marshal.ReadInt64(new IntPtr(b + 80));
                    double age = (nowFt - host) / 10000.0;
                    if (host > 0 && age > -5000 && age < 3600000) x.AgeMs = Math.Max(0, age);
                    int ieOff = Marshal.ReadInt32(new IntPtr(b + 352)), ieLen = Marshal.ReadInt32(new IntPtr(b + 356));
                    if (ieOff >= EntrySize && ieLen > 0 && ieLen <= 8192 && off + ieOff + ieLen <= total)
                    {
                        byte[] ie = new byte[ieLen];
                        Marshal.Copy(new IntPtr(b + ieOff), ie, 0, ieLen);
                        try { ParseIes(ie, x); } catch { }
                    }
                    res.Networks.Add(x);
                }
            }
            finally { WlanFreeMemory(list); }

            // Fraicheur : une borne est « fraiche » si elle a ete recue pendant le dernier cycle de scan
            res.AgeKnown = scanMs >= 0 && res.Networks.Count > 0 && res.Networks.Count(x => x.AgeMs >= 0) * 2 >= res.Networks.Count
                && res.Networks.Any(x => x.AgeMs >= 0 && x.AgeMs < 30000);
            double limit = Math.Max(scanMs, 1500) + 700;
            foreach (var x in res.Networks) x.Fresh = !res.AgeKnown || (x.AgeMs >= 0 && x.AgeMs <= limit);

            res.Link = ReadLink();
            if (res.Link.Connected) { res.ConnectedSsid = res.Link.Ssid; res.ConnectedBssid = res.Link.Bssid; }
            return res;
        }

        // Connexion au profil Wi-Fi enregistre « profile », en imposant la borne « bssid » (aa:bb:cc:dd:ee:ff)
        public static string Connect(string profile, string bssid)
        {
            if (!ready) return "Carte Wi-Fi indisponible.";
            IntPtr mem = IntPtr.Zero;
            try
            {
                var p = new ConnParams { Mode = 0, Profile = profile, Ssid = IntPtr.Zero, BssidList = IntPtr.Zero, BssType = 1, Flags = 0 };
                if (!string.IsNullOrEmpty(bssid))
                {
                    byte[] mac = bssid.Split(':').Select(h => Convert.ToByte(h, 16)).ToArray();
                    if (mac.Length != 6) return "Adresse de borne invalide.";
                    byte[] buf = new byte[20];                 // DOT11_BSSID_LIST avec une seule entree
                    buf[0] = 0x80; buf[1] = 1; buf[2] = 20;    // en-tete NDIS : type, revision, taille
                    buf[4] = 1; buf[8] = 1;                    // uNumOfEntries, uTotalNumOfEntries
                    Array.Copy(mac, 0, buf, 12, 6);
                    mem = Marshal.AllocHGlobal(buf.Length);
                    Marshal.Copy(buf, 0, mem, buf.Length);
                    p.BssidList = mem;
                }
                int rc = WlanConnect(handle, ref iface, ref p, IntPtr.Zero);
                if (rc == 0) return null;
                if (rc == 1168 || rc == 87) return "Aucun profil enregistré pour « " + profile + " » : connecte-toi une première fois depuis Windows.";
                if (rc == 5) return "Accès refusé par Windows.";
                return "Connexion refusée (code " + rc + ").";
            }
            catch (Exception ex) { return "Erreur : " + ex.Message; }
            finally { if (mem != IntPtr.Zero) Marshal.FreeHGlobal(mem); }
        }
    }
}
