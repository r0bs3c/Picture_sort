// Bilder-Kopierer  -  Fotos durchsehen und die besten mit einem Klick kopieren.
// Kompilieren: build.ps1 (nutzt den in Windows eingebauten C#-Compiler, C# 5)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Bilder-Kopierer")]
[assembly: AssemblyProduct("Bilder-Kopierer")]
[assembly: AssemblyDescription("Fotos durchsehen und die besten mit einem Klick kopieren")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

// =====================================================================
//  Start
// =====================================================================
public static class Program {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    public static void Main() {
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) {
            MessageBox.Show("Unerwarteter Fehler:\n\n" + e.Exception.Message, "Bilder-Kopierer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        while (true) {
            StartForm start = new StartForm();
            if (start.ShowDialog() != DialogResult.OK) break;
            ViewerForm viewer = new ViewerForm(start.Quelle, start.Ziel, start.Dateien, start.VonVorne);
            viewer.ShowDialog();
            bool zurueck = viewer.ZurueckZumStart;
            viewer.Dispose();
            start.Dispose();
            if (!zurueck) break;
        }
    }

    static Icon icon;
    public static Icon AppIcon {
        get {
            if (icon == null) { try { icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { } }
            return icon;
        }
    }
}

// =====================================================================
//  Farben / Zeichenhilfen
// =====================================================================
public static class Stil {
    public static readonly Color Gelb   = Color.FromArgb(245, 200, 50);
    public static readonly Color Gruen  = Color.FromArgb(40, 165, 80);
    public static readonly Color Rot    = Color.FromArgb(215, 70, 60);
    public static readonly Color Orange = Color.FromArgb(220, 125, 20);
    public static readonly Color Glas   = Color.FromArgb(70, 255, 255, 255);

    public static GraphicsPath Rund(RectangleF r, float rad) {
        GraphicsPath p = new GraphicsPath();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Cover(Graphics g, Image im, RectangleF r) {
        float s = Math.Max(r.Width / im.Width, r.Height / im.Height);
        float w = im.Width * s, h = im.Height * s;
        g.DrawImage(im, r.X + (r.Width - w) / 2f, r.Y + (r.Height - h) / 2f, w, h);
    }

    public static Color Heller(Color c, int plus) {
        return Color.FromArgb(Math.Min(255, c.A + plus), Math.Min(255, c.R + plus / 2), Math.Min(255, c.G + plus / 2), Math.Min(255, c.B + plus / 2));
    }

    public static void Haken(Graphics g, float cx, float cy, float r) {
        using (SolidBrush b = new SolidBrush(Gruen)) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
        using (Pen p = new Pen(Color.White, Math.Max(2f, r / 4.5f))) {
            p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            g.DrawLines(p, new PointF[] { new PointF(cx - r * 0.45f, cy), new PointF(cx - r * 0.1f, cy + r * 0.38f), new PointF(cx + r * 0.48f, cy - r * 0.35f) });
        }
    }
}

// =====================================================================
//  Moderner Fensterrahmen: folgt dem Windows-Dark/Light-Mode,
//  runde Ecken, Titelleiste in der Farbe des Inhalts (Windows 11)
// =====================================================================
public class ModernForm : Form {
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int wert, int groesse);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr nach, int x, int y, int cx, int cy, uint flags);

    const int DWMWA_USE_IMMERSIVE_DARK_MODE_ALT = 19;   // Windows 10 vor 20H1
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_CAPTION_COLOR = 35;
    const int DWMWA_TEXT_COLOR = 36;
    const int DWMWCP_ROUND = 2;
    const int FARBE_STANDARD = unchecked((int)0xFFFFFFFF);
    const int WM_SETTINGCHANGE = 0x001A, WM_THEMECHANGED = 0x031A, WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;

    // Farbe, mit der die Titelleiste im Dark Mode nahtlos in den Inhalt uebergeht
    protected virtual Color RahmenFarbe { get { return BackColor; } }

    public static bool WindowsDunkel() {
        try {
            object v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            return v is int && (int)v == 0;
        } catch { return false; }
    }

    static bool AkzentInTitelleiste() {
        try {
            object v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "ColorPrevalence", 0);
            return v is int && (int)v == 1;
        } catch { return false; }
    }

    static int Ref(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

    void Setze(int attr, int wert) {
        try { DwmSetWindowAttribute(Handle, attr, ref wert, 4); } catch { }
    }

    public void RahmenAnwenden() {
        if (!IsHandleCreated) return;
        bool dunkel = WindowsDunkel();
        int an = dunkel ? 1 : 0;
        int r = 1;
        try { r = DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref an, 4); } catch { }
        if (r != 0) Setze(DWMWA_USE_IMMERSIVE_DARK_MODE_ALT, an);
        Setze(DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND);
        if (dunkel && !AkzentInTitelleiste()) {
            Color c = RahmenFarbe;
            Setze(DWMWA_CAPTION_COLOR, Ref(c));
            Setze(DWMWA_BORDER_COLOR, Ref(Stil.Heller(Color.FromArgb(255, c), 70)));
            Setze(DWMWA_TEXT_COLOR, Ref(Color.FromArgb(225, 225, 230)));
        } else {
            Setze(DWMWA_CAPTION_COLOR, FARBE_STANDARD);
            Setze(DWMWA_BORDER_COLOR, FARBE_STANDARD);
            Setze(DWMWA_TEXT_COLOR, FARBE_STANDARD);
        }
        // Rahmen sofort neu zeichnen lassen (SWP_NOMOVE|NOSIZE|NOZORDER|NOACTIVATE|FRAMECHANGED)
        try { SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0004 | 0x0010 | 0x0020); } catch { }
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        RahmenAnwenden();
    }

    protected override void WndProc(ref Message m) {
        base.WndProc(ref m);
        if (m.Msg == WM_SETTINGCHANGE || m.Msg == WM_THEMECHANGED || m.Msg == WM_DWMCOLORIZATIONCOLORCHANGED) {
            if (m.Msg != WM_SETTINGCHANGE || m.LParam == IntPtr.Zero || Marshal.PtrToStringUni(m.LParam) == "ImmersiveColorSet")
                RahmenAnwenden();
        }
    }
}

// =====================================================================
//  Bilder: suchen, laden, Datum, Schaerfe
// =====================================================================
public static class BildTools {
    public static readonly string[] Endungen = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };

    public static bool IstBild(string name) {
        return Array.IndexOf(Endungen, Path.GetExtension(name).ToLowerInvariant()) >= 0;
    }

    public static List<FileInfo> Suche(string ordner, Action<int> fortschritt, Func<bool> abbrechen, out int ordnerMitBildern) {
        List<FileInfo> liste = new List<FileInfo>();
        HashSet<string> ordnerSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Stack<DirectoryInfo> stapel = new Stack<DirectoryInfo>();
        stapel.Push(new DirectoryInfo(ordner));
        while (stapel.Count > 0) {
            if (abbrechen != null && abbrechen()) break;
            DirectoryInfo d = stapel.Pop();
            try {
                foreach (DirectoryInfo u in d.GetDirectories())
                    if ((u.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0) stapel.Push(u);
            } catch { }
            try {
                foreach (FileInfo f in d.GetFiles()) {
                    if ((f.Attributes & FileAttributes.Hidden) != 0 || !IstBild(f.Name)) continue;
                    liste.Add(f);
                    ordnerSet.Add(d.FullName);
                    if (fortschritt != null && liste.Count % 250 == 0) fortschritt(liste.Count);
                }
            } catch { }
        }
        ordnerMitBildern = ordnerSet.Count;
        liste.Sort(delegate(FileInfo a, FileInfo b) { return StringComparer.CurrentCultureIgnoreCase.Compare(a.FullName, b.FullName); });
        return liste;
    }

    public static void Ausrichten(Image img, Image orig) {
        try {
            if (Array.IndexOf(orig.PropertyIdList, 0x0112) < 0) return;
            switch (orig.GetPropertyItem(0x0112).Value[0]) {
                case 2: img.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                case 3: img.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                case 4: img.RotateFlip(RotateFlipType.RotateNoneFlipY); break;
                case 5: img.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                case 6: img.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                case 7: img.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                case 8: img.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
            }
        } catch { }
    }

    public static Image Vorschau(string pfad, int maxW, int maxH) {
        try {
            using (FileStream fs = File.OpenRead(pfad))
            using (Image img = Image.FromStream(fs, false, false)) {
                double r = Math.Min((double)maxW / img.Width, (double)maxH / img.Height);
                int w = Math.Max(1, (int)(img.Width * r)), h = Math.Max(1, (int)(img.Height * r));
                Image t = img.GetThumbnailImage(w, h, null, IntPtr.Zero);
                Ausrichten(t, img);
                return t;
            }
        } catch { return null; }
    }

    public static Image LadeVoll(string pfad) {
        MemoryStream ms = new MemoryStream(File.ReadAllBytes(pfad));
        Image img = Image.FromStream(ms);
        Ausrichten(img, img);
        return img;
    }

    // Aufnahmedatum aus EXIF, null wenn keins vorhanden
    public static DateTime? ExifDatum(string pfad) {
        try {
            using (FileStream fs = File.OpenRead(pfad))
            using (Image img = Image.FromStream(fs, false, false)) {
                foreach (int id in new int[] { 0x9003, 0x9004, 0x0132 }) {
                    if (Array.IndexOf(img.PropertyIdList, id) < 0) continue;
                    string s = Encoding.ASCII.GetString(img.GetPropertyItem(id).Value).Trim('\0', ' ');
                    DateTime d;
                    if (DateTime.TryParseExact(s, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                        return d;
                }
            }
        } catch { }
        return null;
    }

    public static DateTime Aufnahmedatum(string pfad, DateTime fallback) {
        DateTime? d = ExifDatum(pfad);
        return d.HasValue ? d.Value : fallback;
    }

    // Kurzer Fingerabdruck fuer identische Dateien: Groesse + Anfang + Ende
    public static string SchnellHash(FileInfo f) {
        try {
            using (FileStream fs = File.OpenRead(f.FullName))
            using (MD5 md5 = MD5.Create()) {
                byte[] puffer = new byte[256 * 1024];
                int n = fs.Read(puffer, 0, puffer.Length);
                md5.TransformBlock(puffer, 0, n, null, 0);
                if (fs.Length > puffer.Length) {
                    // die letzten 64 KB (bei kleineren Dateien: der ganze Rest)
                    fs.Seek(Math.Max(puffer.Length, fs.Length - 65536), SeekOrigin.Begin);
                    while ((n = fs.Read(puffer, 0, 65536)) > 0) md5.TransformBlock(puffer, 0, n, null, 0);
                }
                md5.TransformFinalBlock(new byte[0], 0, 0);
                return f.Length + ":" + Convert.ToBase64String(md5.Hash);
            }
        } catch { return null; }
    }

    // Mini-Graustufenbild 16x12 zum Vergleichen, ob zwei Fotos aehnlich aussehen
    public static byte[] Signatur(Image thumb) {
        if (thumb == null) return null;
        const int W = 16, H = 12;
        byte[] s = new byte[W * H];
        using (Bitmap b = new Bitmap(W, H)) {
            using (Graphics g = Graphics.FromImage(b)) {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(thumb, 0, 0, W, H);
            }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++) {
                    Color c = b.GetPixel(x, y);
                    s[y * W + x] = (byte)(0.299 * c.R + 0.587 * c.G + 0.114 * c.B);
                }
        }
        return s;
    }

    public static double SignaturAbstand(byte[] a, byte[] b) {
        if (a == null || b == null || a.Length != b.Length) return 999;
        // Helligkeit angleichen (Belichtung schwankt bei Serien)
        double ma = 0, mb = 0;
        for (int i = 0; i < a.Length; i++) { ma += a[i]; mb += b[i]; }
        ma /= a.Length; mb /= b.Length;
        double sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs((a[i] - ma) - (b[i] - mb));
        return sum / a.Length;
    }

    // Komplett dekodiertes Bild (schnell zu zeichnen); sehr grosse Bilder werden auf 8000 px begrenzt
    public static Bitmap Dekodiere(string pfad) {
        using (Image src = LadeVoll(pfad)) {
            double f = Math.Min(1.0, 8000.0 / Math.Max(src.Width, src.Height));
            int w = Math.Max(1, (int)(src.Width * f)), h = Math.Max(1, (int)(src.Height * f));
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b)) {
                g.InterpolationMode = f < 1.0 ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(src, 0, 0, w, h);
            }
            return b;
        }
    }

    public static Bitmap Verkleinert(Image src, int maxSeite) {
        double f = Math.Min(1.0, (double)maxSeite / Math.Max(src.Width, src.Height));
        int w = Math.Max(1, (int)(src.Width * f)), h = Math.Max(1, (int)(src.Height * f));
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(b)) {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(src, 0, 0, w, h);
        }
        return b;
    }

    // Schaerfe = hoechste Laplace-Varianz ueber 4x4 Kacheln (scharfes Motiv zaehlt auch bei unscharfem Hintergrund)
    public static double Schaerfe(Image img) {
        double f = Math.Min(1.0, 1000.0 / Math.Max(img.Width, img.Height));
        int w = Math.Max(16, (int)(img.Width * f)), h = Math.Max(16, (int)(img.Height * f));
        using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb)) {
            using (Graphics g = Graphics.FromImage(bmp)) {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(img, 0, 0, w, h);
            }
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            byte[] px = new byte[bd.Stride * h];
            Marshal.Copy(bd.Scan0, px, 0, px.Length);
            int stride = bd.Stride;
            bmp.UnlockBits(bd);
            double[] grau = new double[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) {
                    int i = y * stride + x * 3;
                    grau[y * w + x] = 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
                }
            const int K = 4;
            double[] sum = new double[K * K], sq = new double[K * K];
            int[] cnt = new int[K * K];
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++) {
                    int p = y * w + x;
                    double lap = 4 * grau[p] - grau[p - 1] - grau[p + 1] - grau[p - w] - grau[p + w];
                    int t = (y * K / h) * K + (x * K / w);
                    sum[t] += lap; sq[t] += lap * lap; cnt[t]++;
                }
            double best = 0;
            for (int t = 0; t < K * K; t++) {
                if (cnt[t] == 0) continue;
                double m = sum[t] / cnt[t];
                best = Math.Max(best, sq[t] / cnt[t] - m * m);
            }
            return best;
        }
    }

    public static bool DateienGleich(string a, string b) {
        try {
            using (FileStream fa = File.OpenRead(a))
            using (FileStream fb = File.OpenRead(b)) {
                if (fa.Length != fb.Length) return false;
                byte[] pa = new byte[1 << 16], pb = new byte[1 << 16];
                while (true) {
                    int na = fa.Read(pa, 0, pa.Length);
                    int nb = 0;
                    while (nb < na) { int r = fb.Read(pb, nb, na - nb); if (r <= 0) return false; nb += r; }
                    if (na == 0) return true;
                    for (int i = 0; i < na; i++) if (pa[i] != pb[i]) return false;
                }
            }
        } catch { return false; }
    }

    public static string Md5Hex(string s) {
        using (MD5 md5 = MD5.Create()) {
            StringBuilder sb = new StringBuilder();
            foreach (byte b in md5.ComputeHash(Encoding.UTF8.GetBytes(s))) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    public static bool Gleich(string a, string b) {
        if (a == null || b == null) return false;
        return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IstUnter(string kind, string eltern) {
        if (kind == null || eltern == null || Gleich(kind, eltern)) return false;
        return (kind.TrimEnd('\\') + "\\").StartsWith(eltern.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    public static string Anzeigename(string pfad) {
        string n = Path.GetFileName(pfad.TrimEnd('\\'));
        return string.IsNullOrEmpty(n) ? pfad : n;
    }
}

// =====================================================================
//  Einstellungen + Fortschritt  (%APPDATA%\BilderKopierer, gleiches Format wie die PowerShell-Version)
// =====================================================================
public class Profil {
    public string Name, Quelle, Ziel, Sortierung = "ordner";
    public DateTime Benutzt;
}

public class Einstellungen {
    public string Quelle, Ziel, Sortierung = "ordner";
    public List<string> Zuletzt = new List<string>();
    public List<Profil> Profile = new List<Profil>();
    public string AktivesProfil;

    public Profil Aktiv { get { return Finde(AktivesProfil); } }

    public Profil Finde(string name) {
        if (name == null) return null;
        foreach (Profil p in Profile) if (string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)) return p;
        return null;
    }
}

public class Fortschritt {
    public string Letztes;
    public Dictionary<string, string> Kopiert = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

public static class Speicher {
    public static string Ordner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BilderKopierer");

    static string EinstDatei { get { return Path.Combine(Ordner, "einstellungen.json"); } }

    static JavaScriptSerializer Json() {
        JavaScriptSerializer j = new JavaScriptSerializer();
        j.MaxJsonLength = int.MaxValue;
        return j;
    }

    static Dictionary<string, object> Lade(string datei) {
        try {
            if (!File.Exists(datei)) return null;
            return Json().DeserializeObject(File.ReadAllText(datei, Encoding.UTF8)) as Dictionary<string, object>;
        } catch { return null; }
    }

    // erst in eine Hilfsdatei schreiben, dann austauschen: ein Absturz mitten im Schreiben
    // kann so nie den gespeicherten Fortschritt zerstoeren
    static void Schreibe(string datei, object daten) {
        try {
            Directory.CreateDirectory(Ordner);
            string tmp = datei + ".tmp";
            File.WriteAllText(tmp, Json().Serialize(daten), new UTF8Encoding(true));
            if (File.Exists(datei)) File.Replace(tmp, datei, null, true);
            else File.Move(tmp, datei);
        } catch {
            try { File.WriteAllText(datei, Json().Serialize(daten), new UTF8Encoding(true)); } catch { }
        }
    }

    static string Str(Dictionary<string, object> d, string k) {
        object o;
        return (d != null && d.TryGetValue(k, out o)) ? o as string : null;
    }

    public static Einstellungen LadeEinst() {
        Einstellungen e = new Einstellungen();
        Dictionary<string, object> d = Lade(EinstDatei);
        if (d == null) return e;
        e.Quelle = Str(d, "quelle");
        e.Ziel = Str(d, "ziel");
        if (Str(d, "sortierung") == "datum") e.Sortierung = "datum";
        object z;
        if (d.TryGetValue("zuletzt", out z) && z is System.Collections.IEnumerable && !(z is string))
            foreach (object o in (System.Collections.IEnumerable)z) {
                string s = o as string;
                if (!string.IsNullOrEmpty(s)) e.Zuletzt.Add(s);
            }
        if (e.Zuletzt.Count == 0 && e.Quelle != null) e.Zuletzt.Add(e.Quelle);
        object pl;
        if (d.TryGetValue("profile", out pl) && pl is System.Collections.IEnumerable && !(pl is string))
            foreach (object o in (System.Collections.IEnumerable)pl) {
                Dictionary<string, object> pd = o as Dictionary<string, object>;
                string name = Str(pd, "name");
                if (string.IsNullOrEmpty(name) || e.Finde(name) != null) continue;
                Profil p = new Profil();
                p.Name = name;
                p.Quelle = Str(pd, "quelle");
                p.Ziel = Str(pd, "ziel");
                p.Sortierung = Str(pd, "sortierung") == "datum" ? "datum" : "ordner";
                DateTime t;
                if (DateTime.TryParse(Str(pd, "benutzt"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t)) p.Benutzt = t;
                e.Profile.Add(p);
            }
        Profil aktiv = e.Finde(Str(d, "profil"));
        if (aktiv != null) e.AktivesProfil = aktiv.Name;
        return e;
    }

    // Ist ein Profil aktiv, werden dessen Ordner + Sortierung automatisch mitgespeichert
    public static void SpeichereEinst(Einstellungen e) {
        Profil a = e.Aktiv;
        if (a != null) { a.Quelle = e.Quelle; a.Ziel = e.Ziel; a.Sortierung = e.Sortierung; }
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["quelle"] = e.Quelle;
        d["ziel"] = e.Ziel;
        d["sortierung"] = e.Sortierung;
        d["zuletzt"] = e.Zuletzt;
        d["profil"] = a != null ? a.Name : null;
        List<object> liste = new List<object>();
        foreach (Profil p in e.Profile) {
            Dictionary<string, object> pd = new Dictionary<string, object>();
            pd["name"] = p.Name;
            pd["quelle"] = p.Quelle;
            pd["ziel"] = p.Ziel;
            pd["sortierung"] = p.Sortierung;
            pd["benutzt"] = p.Benutzt.ToString("o", CultureInfo.InvariantCulture);
            liste.Add(pd);
        }
        d["profile"] = liste;
        Schreibe(EinstDatei, d);
    }

    static string Norm(string p) { return p == null ? "" : p.TrimEnd('\\').ToLowerInvariant(); }

    // Fortschritt pro Bilderordner UND Zielordner (zwei Profile mit gleichem Bilderordner stoeren sich nicht)
    static string FortschrittDatei(string quelle, string ziel) {
        string datei = Path.Combine(Ordner, "fortschritt_" + BildTools.Md5Hex(Norm(quelle) + "|" + Norm(ziel)) + ".json");
        if (File.Exists(datei) || !Directory.Exists(Ordner)) return datei;
        // noch keiner da: Stand von frueher fuer denselben Bilderordner uebernehmen (am liebsten mit gleichem Ziel)
        FileInfo best = null;
        bool bestZiel = false;
        try {
            foreach (FileInfo f in new DirectoryInfo(Ordner).GetFiles("fortschritt_*.json")) {
                Dictionary<string, object> d = Lade(f.FullName);
                if (!BildTools.Gleich(Str(d, "quelle"), quelle)) continue;
                bool z = BildTools.Gleich(Str(d, "ziel"), ziel);
                if (best == null || (z && !bestZiel) || (z == bestZiel && f.LastWriteTime > best.LastWriteTime)) { best = f; bestZiel = z; }
            }
            if (best != null) File.Copy(best.FullName, datei);
        } catch { }
        return datei;
    }

    public static Fortschritt LadeFortschritt(string quelle, string ziel) {
        Fortschritt f = new Fortschritt();
        Dictionary<string, object> d = Lade(FortschrittDatei(quelle, ziel));
        if (d == null) return f;
        f.Letztes = Str(d, "letztes");
        object k;
        if (d.TryGetValue("kopiert", out k)) {
            Dictionary<string, object> kd = k as Dictionary<string, object>;
            if (kd != null)
                foreach (KeyValuePair<string, object> p in kd) {
                    string z = p.Value as string;
                    // nur Kopien, die wirklich im aktuellen Zielordner liegen
                    try { if (z != null && BildTools.Gleich(Path.GetDirectoryName(z), ziel) && File.Exists(z)) f.Kopiert[p.Key] = z; } catch { }
                }
        }
        return f;
    }

    public static void SpeichereFortschritt(string quelle, string ziel, string letztes, Dictionary<string, string> kopiert) {
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["quelle"] = quelle;
        d["ziel"] = ziel;
        d["letztes"] = letztes;
        d["kopiert"] = kopiert;
        Schreibe(FortschrittDatei(quelle, ziel), d);
    }
}

// =====================================================================
//  Moderner Windows-Ordnerdialog (wie im Explorer)
// =====================================================================
public static class OrdnerDialog {
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    class FileOpenDialogKlasse { }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog {
        [PreserveSig] int Show(IntPtr hwnd);
        void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
        void SetOptions(uint fos);
        void GetOptions(out uint fos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(); void GetCurrentSelection(); void SetFileName(); void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel();
        void GetResult(out IShellItem item);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem {
        void BindToHandler(); void GetParent();
        void GetDisplayName(uint sigdn, out IntPtr name);
        void GetAttributes(); void Compare();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    public static string Waehlen(IWin32Window owner, string titel, string start) {
        try {
            IFileOpenDialog d = (IFileOpenDialog)new FileOpenDialogKlasse();
            d.SetOptions(0x20 | 0x40 | 0x800);          // Ordner waehlen, nur Dateisystem, muss existieren
            d.SetTitle(titel);
            d.SetOkButtonLabel("Diesen Ordner wählen");
            if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) {
                string eltern = Path.GetDirectoryName(start.TrimEnd('\\'));
                Guid g = typeof(IShellItem).GUID;
                IShellItem si;
                SHCreateItemFromParsingName(string.IsNullOrEmpty(eltern) ? start : eltern, IntPtr.Zero, ref g, out si);
                d.SetFolder(si);
            }
            if (d.Show(owner == null ? IntPtr.Zero : owner.Handle) != 0) return null;
            IShellItem res;
            d.GetResult(out res);
            IntPtr p;
            res.GetDisplayName(0x80058000, out p);
            string s = Marshal.PtrToStringUni(p);
            Marshal.FreeCoTaskMem(p);
            return s;
        } catch {
            using (FolderBrowserDialog f = new FolderBrowserDialog()) {
                f.Description = titel;
                if (start != null && Directory.Exists(start)) f.SelectedPath = start;
                return f.ShowDialog(owner) == DialogResult.OK ? f.SelectedPath : null;
            }
        }
    }
}

// =====================================================================
//  Kleiner Dialog: Namen fuer ein Profil eingeben
// =====================================================================
public class NameDialog : ModernForm {
    TextBox box;
    Label fehler;
    Func<string, string> pruefe;
    string ergebnis;

    // pruefe: liefert eine Fehlermeldung oder null, wenn der Name passt
    public static string Frage(IWin32Window owner, string titel, string text, string vorgabe, Func<string, string> pruefe) {
        using (NameDialog d = new NameDialog(titel, text, vorgabe, pruefe))
            return d.ShowDialog(owner) == DialogResult.OK ? d.ergebnis : null;
    }

    NameDialog(string titel, string text, string vorgabe, Func<string, string> pruefe) {
        this.pruefe = pruefe;
        Text = titel;
        Icon = Program.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(29, 29, 33);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10.5f);
        float S;
        using (Graphics g = CreateGraphics()) S = g.DpiX / 96f;
        int pad = (int)(22 * S), w = (int)(420 * S);

        Label l = new Label();
        l.Text = text; l.AutoSize = false; l.ForeColor = Color.FromArgb(205, 205, 212);
        l.Location = new Point(pad, pad); l.Size = new Size(w, (int)(46 * S));
        box = new TextBox();
        box.Text = vorgabe ?? ""; box.MaxLength = 60; box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = Color.FromArgb(44, 44, 50); box.ForeColor = Color.White; box.Font = new Font("Segoe UI", 12.5f);
        box.Location = new Point(pad, l.Bottom + (int)(4 * S)); box.Width = w;
        box.TextChanged += delegate { fehler.Text = ""; };
        fehler = new Label();
        fehler.AutoSize = false; fehler.ForeColor = Color.FromArgb(240, 115, 100);
        fehler.Location = new Point(pad, box.Bottom + (int)(6 * S)); fehler.Size = new Size(w, (int)(24 * S));

        Button ok = Knopf("Speichern", Stil.Gruen, S);
        Button ab = Knopf("Abbrechen", Color.FromArgb(58, 58, 66), S);
        int by = fehler.Bottom + (int)(8 * S);
        ok.Location = new Point(pad + w - ok.Width, by);
        ab.Location = new Point(ok.Left - (int)(10 * S) - ab.Width, by);
        ok.Click += delegate {
            string n = box.Text.Trim();
            string f = n.Length == 0 ? "Bitte einen Namen eingeben" : (pruefe != null ? pruefe(n) : null);
            if (f != null) { fehler.Text = f; box.Focus(); return; }
            ergebnis = n;
            DialogResult = DialogResult.OK;
        };
        ab.DialogResult = DialogResult.Cancel;
        AcceptButton = ok; CancelButton = ab;
        Controls.AddRange(new Control[] { l, box, fehler, ab, ok });
        ClientSize = new Size(w + 2 * pad, ok.Bottom + pad);
        Shown += delegate { box.Focus(); box.SelectAll(); };
    }

    static Button Knopf(string text, Color farbe, float S) {
        Button b = new Button();
        b.Text = text;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Stil.Heller(farbe, 40);
        b.BackColor = farbe; b.ForeColor = Color.White;
        b.Font = new Font("Segoe UI Semibold", 10.5f);
        b.Size = new Size((int)(120 * S), (int)(36 * S));
        b.Cursor = Cursors.Hand;
        return b;
    }
}

// dunkles Rechtsklick-Menue passend zum Programm
public class DunklesMenue : ContextMenuStrip {
    class Farben : ProfessionalColorTable {
        static readonly Color Grund = Color.FromArgb(40, 40, 46), Hell = Color.FromArgb(64, 64, 72), Rand = Color.FromArgb(72, 72, 80);
        public override Color ToolStripDropDownBackground { get { return Grund; } }
        public override Color MenuBorder { get { return Rand; } }
        public override Color MenuItemBorder { get { return Hell; } }
        public override Color MenuItemSelected { get { return Hell; } }
        public override Color ImageMarginGradientBegin { get { return Grund; } }
        public override Color ImageMarginGradientMiddle { get { return Grund; } }
        public override Color ImageMarginGradientEnd { get { return Grund; } }
        public override Color SeparatorDark { get { return Rand; } }
        public override Color SeparatorLight { get { return Grund; } }
    }

    public DunklesMenue() {
        ShowImageMargin = false;
        BackColor = Color.FromArgb(40, 40, 46);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10f);
        Renderer = new ToolStripProfessionalRenderer(new Farben());
    }

    public ToolStripItem Punkt(string text, EventHandler klick) {
        ToolStripItem i = Items.Add(text, null, klick);
        i.ForeColor = Color.White;
        i.Padding = new Padding(6, 4, 6, 4);
        return i;
    }
}

// =====================================================================
//  Startbildschirm: Ordner waehlen
// =====================================================================
public class StartForm : ModernForm {
    public string Quelle, Ziel;
    public List<FileInfo> Dateien;
    public bool VonVorne;

    List<FileInfo> scanErgebnis;
    List<FileInfo> gefiltert = new List<FileInfo>();
    bool scanFertig;
    int scanAnzahl, ordnerAnzahl, scanId, zielScanId, zielAnzahl = -1;
    string quelleFehler, resumeText;
    bool zielExistiert;
    List<Image> quelleThumbs = new List<Image>(), zielThumbs = new List<Image>();
    Einstellungen einst;

    List<RectangleF> hitR = new List<RectangleF>();
    List<string> hitN = new List<string>();
    string hover, dragZiel;
    List<Profil> profilVersteckt = new List<Profil>();

    static string Kurz(string s) { return s.Length > 28 ? s.Substring(0, 27) + "…" : s; }

    Font fTitel = new Font("Segoe UI Semibold", 22f);
    Font fSub   = new Font("Segoe UI", 11f);
    Font fKlein = new Font("Segoe UI Semibold", 8.5f);
    Font fName  = new Font("Segoe UI Semibold", 16f);
    Font fPfad  = new Font("Segoe UI", 9.5f);
    Font fInfo  = new Font("Segoe UI", 10.5f);
    Font fPill  = new Font("Segoe UI", 9.5f);
    Font fKnopf = new Font("Segoe UI Semibold", 13f);

    static readonly Color Hinter = Color.FromArgb(20, 20, 23);
    static readonly Color Grau = Color.FromArgb(150, 150, 158);

    public StartForm() {
        Text = "Bilder-Kopierer";
        Icon = Program.AppIcon;
        BackColor = Hinter;
        ForeColor = Color.White;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        AllowDrop = true;
        StartPosition = FormStartPosition.CenterScreen;
        float s;
        using (Graphics g = CreateGraphics()) s = g.DpiX / 96f;
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min((int)(1020 * s), wa.Width - 40), Math.Min((int)(680 * s), wa.Height - 40));
        MinimumSize = new Size((int)(860 * s), (int)(600 * s));
        einst = Speicher.LadeEinst();
        // zuletzt benutzte Profile zuerst
        einst.Profile.Sort(delegate(Profil a, Profil b) { return b.Benutzt.CompareTo(a.Benutzt); });
    }

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);
        // auch fehlende Ordner anzeigen (z. B. USB-Platte nicht eingesteckt) -> Karte zeigt "nicht gefunden"
        if (einst.Quelle != null) SetQuelle(einst.Quelle);
        if (einst.Ziel != null) SetZiel(einst.Ziel);
    }

    // ---------- Profile ----------
    static bool Selbe(string a, string b) { return (a == null && b == null) || BildTools.Gleich(a, b); }

    // aktuelle Ordner merken (beim aktiven Profil automatisch mit)
    void EinstSichern() {
        einst.Quelle = Quelle;
        einst.Ziel = Ziel;
        Speicher.SpeichereEinst(einst);
    }

    void ProfilWaehlen(Profil p) {
        einst.AktivesProfil = p.Name;
        einst.Sortierung = p.Sortierung ?? "ordner";
        if (!Selbe(Quelle, p.Quelle)) SetQuelle(p.Quelle);
        if (!Selbe(Ziel, p.Ziel)) SetZiel(p.Ziel);
        einst.Quelle = p.Quelle; einst.Ziel = p.Ziel;
        Speicher.SpeichereEinst(einst);
        BerechneResume();
        Invalidate();
    }

    string NamePruefen(string name, Profil ausser) {
        Profil da = einst.Finde(name);
        return (da != null && da != ausser) ? "Ein Profil mit diesem Namen gibt es schon" : null;
    }

    void NeuesProfil() {
        string name = NameDialog.Frage(this, "Neues Profil",
            "Wie soll das Profil heißen?  z. B. „Hochzeit“ oder „Reise nach Tansania“", "",
            delegate(string n) { return NamePruefen(n, null); });
        if (name == null) return;
        Profil p = new Profil();
        p.Name = name;
        p.Benutzt = DateTime.Now;
        // ohne aktives Profil: die gerade gewaehlten Ordner werden zum neuen Profil.
        // war schon ein Profil aktiv: neues Profil startet leer
        if (einst.Aktiv == null) { p.Quelle = Quelle; p.Ziel = Ziel; p.Sortierung = einst.Sortierung; }
        einst.Profile.Insert(0, p);
        ProfilWaehlen(p);
    }

    void ProfilUmbenennen(Profil p) {
        string name = NameDialog.Frage(this, "Profil umbenennen", "Neuer Name für „" + p.Name + "“:", p.Name,
            delegate(string n) { return NamePruefen(n, p); });
        if (name == null) return;
        bool aktiv = einst.Aktiv == p;
        p.Name = name;
        if (aktiv) einst.AktivesProfil = name;
        Speicher.SpeichereEinst(einst);
        Invalidate();
    }

    void ProfilLoeschen(Profil p) {
        if (MessageBox.Show(this, "Profil „" + p.Name + "“ löschen?\n\nDeine Fotos, Ordner und gespeicherten Kopien bleiben unverändert.",
                "Profil löschen", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (einst.Aktiv == p) einst.AktivesProfil = null;   // Ordner bleiben gewaehlt, nur ohne Profil
        einst.Profile.Remove(p);
        Speicher.SpeichereEinst(einst);
        Invalidate();
    }

    DunklesMenue menue;

    void ZeigeMenue(DunklesMenue m, Point wo) {
        if (menue != null) menue.Dispose();
        menue = m;
        m.Show(this, wo);
    }

    void ProfilMenue(Profil p, Point wo) {
        DunklesMenue m = new DunklesMenue();
        if (einst.Aktiv != p) m.Punkt("Öffnen", delegate { ProfilWaehlen(p); });
        m.Punkt("Umbenennen …", delegate { ProfilUmbenennen(p); });
        m.Punkt("Löschen …", delegate { ProfilLoeschen(p); });
        ZeigeMenue(m, wo);
    }

    void MehrMenue(Point wo) {
        DunklesMenue m = new DunklesMenue();
        foreach (Profil p in profilVersteckt) {
            Profil q = p;
            m.Punkt(q.Name, delegate { ProfilWaehlen(q); });
        }
        ZeigeMenue(m, wo);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) {
        scanId++; zielScanId++;
        Leere(quelleThumbs); Leere(zielThumbs);
        if (menue != null) menue.Dispose();
        base.OnFormClosed(e);
    }

    static void Leere(List<Image> l) { foreach (Image i in l) if (i != null) i.Dispose(); l.Clear(); }

    void UI(MethodInvoker m) {
        try { if (IsHandleCreated && !IsDisposed) BeginInvoke(m); } catch { }
    }

    // ---------- Ordner setzen + im Hintergrund durchsuchen ----------
    public void SetQuelle(string p) {
        Quelle = p;
        scanFertig = false; scanErgebnis = null; gefiltert = new List<FileInfo>();
        scanAnzahl = 0; ordnerAnzahl = 0; quelleFehler = null; resumeText = null; VonVorne = false;
        Leere(quelleThumbs);
        int id = ++scanId;
        if (p == null) { Invalidate(); return; }
        if (!Directory.Exists(p)) { quelleFehler = "Ordner nicht gefunden"; Invalidate(); return; }
        Thread t = new Thread(delegate() {
            int ordner;
            List<FileInfo> liste = BildTools.Suche(p,
                delegate(int n) { UI(delegate { if (id == scanId) { scanAnzahl = n; Invalidate(); } }); },
                delegate { return id != scanId; }, out ordner);
            List<Image> th = new List<Image>();
            for (int i = 0; i < liste.Count && th.Count < 6 && id == scanId; i++) {
                Image im = BildTools.Vorschau(liste[i].FullName, 220, 165);
                if (im != null) th.Add(im);
            }
            UI(delegate {
                if (id != scanId) { foreach (Image im in th) im.Dispose(); return; }
                scanErgebnis = liste; ordnerAnzahl = ordner;
                Leere(quelleThumbs); quelleThumbs.AddRange(th);
                scanFertig = true;
                Filtern();
                Invalidate();
            });
        });
        t.IsBackground = true;
        t.Start();
        Invalidate();
    }

    public void SetZiel(string p) {
        Ziel = p;
        zielAnzahl = -1;
        zielExistiert = p != null && Directory.Exists(p);
        Leere(zielThumbs);
        int id = ++zielScanId;
        Filtern();
        if (!zielExistiert) { Invalidate(); return; }
        Thread t = new Thread(delegate() {
            List<FileInfo> bilder = new List<FileInfo>();
            try {
                foreach (FileInfo f in new DirectoryInfo(p).GetFiles())
                    if ((f.Attributes & FileAttributes.Hidden) == 0 && BildTools.IstBild(f.Name)) bilder.Add(f);
            } catch { }
            bilder.Sort(delegate(FileInfo a, FileInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
            List<Image> th = new List<Image>();
            for (int i = 0; i < bilder.Count && th.Count < 6 && id == zielScanId; i++) {
                Image im = BildTools.Vorschau(bilder[i].FullName, 220, 165);
                if (im != null) th.Add(im);
            }
            int anzahl = bilder.Count;
            UI(delegate {
                if (id != zielScanId) { foreach (Image im in th) im.Dispose(); return; }
                zielAnzahl = anzahl;
                Leere(zielThumbs); zielThumbs.AddRange(th);
                Invalidate();
            });
        });
        t.IsBackground = true;
        t.Start();
        Invalidate();
    }

    // Liegt der Zielordner IM Bilderordner, werden seine Bilder nicht mit angezeigt
    void Filtern() {
        if (scanErgebnis == null) { gefiltert = new List<FileInfo>(); return; }
        if (Ziel != null && BildTools.IstUnter(Ziel, Quelle)) {
            string pre = Ziel.TrimEnd('\\') + "\\";
            gefiltert = scanErgebnis.FindAll(delegate(FileInfo f) { return !f.FullName.StartsWith(pre, StringComparison.OrdinalIgnoreCase); });
        } else gefiltert = scanErgebnis;
        BerechneResume();
    }

    void BerechneResume() {
        resumeText = null;
        if (!scanFertig || Quelle == null || Ziel == null || !zielExistiert) return;
        Fortschritt f = Speicher.LadeFortschritt(Quelle, Ziel);
        if (f.Letztes == null) return;
        string letztes = f.Letztes;
        int idx = gefiltert.FindIndex(delegate(FileInfo x) { return string.Equals(x.FullName, letztes, StringComparison.OrdinalIgnoreCase); });
        if (idx <= 0) return;
        string wo = einst.Sortierung == "datum"
            ? "Weiter bei " + Path.GetFileName(letztes)
            : "Weiter bei Bild " + (idx + 1).ToString("N0") + " von " + gefiltert.Count.ToString("N0");
        resumeText = wo + "     ·     " + f.Kopiert.Count.ToString("N0") + " gespeichert";
    }

    bool Bereit {
        get {
            return Quelle != null && scanFertig && gefiltert.Count > 0 &&
                   Ziel != null && zielExistiert && !BildTools.Gleich(Quelle, Ziel);
        }
    }

    void Starten() {
        if (!Bereit) return;
        einst = Speicher.LadeEinst();
        einst.Quelle = Quelle; einst.Ziel = Ziel;
        einst.Zuletzt.RemoveAll(delegate(string z) { return BildTools.Gleich(z, Quelle); });
        einst.Zuletzt.Insert(0, Quelle);
        if (einst.Zuletzt.Count > 6) einst.Zuletzt.RemoveRange(6, einst.Zuletzt.Count - 6);
        if (einst.Aktiv != null) einst.Aktiv.Benutzt = DateTime.Now;
        Speicher.SpeichereEinst(einst);
        Dateien = gefiltert;
        DialogResult = DialogResult.OK;
        Close();
    }

    // ---------- Zeichnen ----------
    void Hit(RectangleF r, string n) { hitR.Add(r); hitN.Add(n); }

    string HitAt(Point p) {
        for (int i = hitR.Count - 1; i >= 0; i--) if (hitR[i].Contains(p)) return hitN[i];
        return null;
    }

    float Pill(Graphics g, float S, string text, Font font, float x, float y, float h, Color fill, Color textFarbe, string name) {
        SizeF ts = g.MeasureString(text, font);
        float w = ts.Width + 28 * S;
        RectangleF r = new RectangleF(x, y, w, h);
        Color f = (name != null && hover == name) ? Stil.Heller(fill, 40) : fill;
        using (GraphicsPath p = Stil.Rund(r, h / 2f))
        using (SolidBrush b = new SolidBrush(f)) g.FillPath(b, p);
        using (SolidBrush b = new SolidBrush(textFarbe)) g.DrawString(text, font, b, x + 14 * S, y + (h - ts.Height) / 2f);
        if (name != null) Hit(r, name);
        return w;
    }

    static void Ordnersymbol(Graphics g, float x, float y, float s, Color c) {
        using (SolidBrush b = new SolidBrush(c)) {
            using (GraphicsPath p = Stil.Rund(new RectangleF(x, y, s * 0.45f, s * 0.22f), s * 0.06f)) g.FillPath(b, p);
            using (GraphicsPath p = Stil.Rund(new RectangleF(x, y + s * 0.12f, s, s * 0.68f), s * 0.08f)) g.FillPath(b, p);
        }
    }

    void Karte(Graphics g, float S, RectangleF r, int nr, string titel, string pfad, string info, Color infoFarbe,
               List<Image> thumbs, string name, Color akzent) {
        bool hov = hover == name, drag = dragZiel == name;
        using (GraphicsPath p = Stil.Rund(r, 16 * S)) {
            using (SolidBrush b = new SolidBrush((hov || drag) ? Color.FromArgb(37, 37, 42) : Color.FromArgb(29, 29, 33))) g.FillPath(b, p);
            using (Pen pen = new Pen(drag ? Stil.Gelb : hov ? Color.FromArgb(100, 100, 110) : Color.FromArgb(52, 52, 58), drag ? 2.5f * S : 1.3f * S)) {
                if (pfad == null && !drag) pen.DashStyle = DashStyle.Dash;
                g.DrawPath(pen, p);
            }
        }
        float pad = 22 * S;
        // Nummer + Titel
        float d = 26 * S;
        RectangleF kreis = new RectangleF(r.X + pad, r.Y + pad, d, d);
        using (SolidBrush b = new SolidBrush(akzent)) g.FillEllipse(b, kreis);
        StringFormat mitte = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using (SolidBrush b = new SolidBrush(Color.FromArgb(25, 25, 25))) g.DrawString(nr.ToString(), fKlein, b, kreis, mitte);
        SizeF tm = g.MeasureString(titel, fKlein);
        using (SolidBrush b = new SolidBrush(Grau)) g.DrawString(titel, fKlein, b, kreis.Right + 10 * S, kreis.Y + (d - tm.Height) / 2f);

        if (pfad == null) {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            Ordnersymbol(g, cx - 30 * S, cy - 58 * S, 60 * S, Color.FromArgb(hov || drag ? 170 : 110, 255, 255, 255));
            RectangleF t1 = new RectangleF(r.X, cy + 4 * S, r.Width, 34 * S);
            g.DrawString("Ordner wählen", fName, Brushes.White, t1, mitte);
            using (SolidBrush b = new SolidBrush(Grau))
                g.DrawString("klicken  oder  aus dem Explorer hierher ziehen", fPfad, b, new RectangleF(r.X, t1.Bottom, r.Width, 24 * S), mitte);
        } else {
            string aendern = "Ändern";
            SizeF am = g.MeasureString(aendern, fPill);
            using (SolidBrush b = new SolidBrush(hov ? Color.White : Grau))
                g.DrawString(aendern, fPill, b, r.Right - pad - am.Width, kreis.Y + (d - am.Height) / 2f);

            StringFormat ell = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
            float y = kreis.Bottom + 16 * S;
            float nh = g.MeasureString("Ag", fName).Height;
            g.DrawString(BildTools.Anzeigename(pfad), fName, Brushes.White, new RectangleF(r.X + pad, y, r.Width - 2 * pad, nh), ell);
            y += nh;
            StringFormat ellPfad = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisPath };
            float ph = g.MeasureString("Ag", fPfad).Height;
            using (SolidBrush b = new SolidBrush(Grau)) g.DrawString(pfad, fPfad, b, new RectangleF(r.X + pad, y, r.Width - 2 * pad, ph), ellPfad);
            y += ph + 8 * S;
            if (info != null)
                using (SolidBrush b = new SolidBrush(infoFarbe)) g.DrawString(info, fInfo, b, new RectangleF(r.X + pad, y, r.Width - 2 * pad, 30 * S), ell);

            float th = 64 * S, tw = th * 1.35f, tx = r.X + pad, ty = r.Bottom - pad - th;
            foreach (Image im in thumbs) {
                if (tx + tw > r.Right - pad + 1) break;
                RectangleF tr = new RectangleF(tx, ty, tw, th);
                using (GraphicsPath p = Stil.Rund(tr, 8 * S)) {
                    g.SetClip(p);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    Stil.Cover(g, im, tr);
                    g.ResetClip();
                }
                tx += tw + 8 * S;
            }
        }
        Hit(r, name);
    }

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        float S = g.DpiX / 96f;
        int W = ClientSize.Width, H = ClientSize.Height;
        g.Clear(Hinter);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        hitR.Clear(); hitN.Clear();

        float m = 44 * S;
        g.DrawString("Bilder-Kopierer", fTitel, Brushes.White, m, 28 * S);
        float y = 28 * S + g.MeasureString("Ag", fTitel).Height;
        using (SolidBrush b = new SolidBrush(Grau))
            g.DrawString("Fotos durchsehen und die besten mit einem Klick sichern", fSub, b, m + 2 * S, y);
        y += g.MeasureString("Ag", fSub).Height + 20 * S;

        float ph = 32 * S;
        // Beschriftungen buendig, solange beide Zeilen sichtbar sind
        float labW = (einst.Profile.Count == 0 && einst.Zuletzt.Count > 0
            ? Math.Max(g.MeasureString("PROFIL", fKlein).Width, g.MeasureString("ZULETZT BENUTZT", fKlein).Width)
            : g.MeasureString("PROFIL", fKlein).Width) + 14 * S;

        // Profile
        {
            SizeF lm = g.MeasureString("PROFIL", fKlein);
            using (SolidBrush b = new SolidBrush(Grau)) g.DrawString("PROFIL", fKlein, b, m, y + (ph - lm.Height) / 2f);
            float x = m + labW, platz = W - m - x;
            string neuText = "+   Neues Profil";
            float wNeu = g.MeasureString(neuText, fPill).Width + 28 * S + 8 * S;
            float wMehr = g.MeasureString("+" + einst.Profile.Count + " weitere  ▾", fPill).Width + 28 * S + 8 * S;
            List<Profil> sicht = new List<Profil>(einst.Profile);
            Profil aktiv = einst.Aktiv;
            profilVersteckt.Clear();
            // passt nicht alles in die Zeile: Rest kommt ins "weitere"-Menue, das aktive Profil bleibt immer sichtbar
            Func<List<Profil>, float> breite = delegate(List<Profil> l) {
                float sum = 0;
                foreach (Profil p in l) sum += g.MeasureString(Kurz(p.Name), fPill).Width + 28 * S + 8 * S;
                return sum;
            };
            if (breite(sicht) + wNeu > platz) {
                while (sicht.Count > 0 && breite(sicht) + wNeu + wMehr > platz) {
                    int weg = sicht.Count - 1;
                    if (sicht[weg] == aktiv && weg > 0) weg--;
                    profilVersteckt.Insert(0, sicht[weg]);
                    sicht.RemoveAt(weg);
                }
            }
            foreach (Profil p in sicht) {
                bool ist = p == aktiv;
                float w = Pill(g, S, (ist ? "●  " : "") + Kurz(p.Name), fPill, x, y, ph,
                    ist ? Color.FromArgb(85, 245, 200, 50) : Color.FromArgb(38, 255, 255, 255), Color.White, "profil:" + einst.Profile.IndexOf(p));
                x += w + 8 * S;
            }
            if (profilVersteckt.Count > 0)
                x += Pill(g, S, "+" + profilVersteckt.Count + " weitere  ▾", fPill, x, y, ph, Color.FromArgb(38, 255, 255, 255), Color.White, "profilmehr") + 8 * S;
            x += Pill(g, S, neuText, fPill, x, y, ph, Color.FromArgb(18, 255, 255, 255), Color.FromArgb(200, 200, 208), "profilneu") + 14 * S;
            if (einst.Profile.Count == 0) {
                string hint = "Ordner-Paare speichern, z. B. „Hochzeit“ oder „Reise nach Tansania“";
                SizeF hm = g.MeasureString(hint, fPill);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(115, 115, 122)))
                    g.DrawString(hint, fPill, b, new RectangleF(x, y + (ph - hm.Height) / 2f, Math.Max(0, W - m - x), hm.Height),
                        new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter });
            }
            y += ph + 18 * S;
        }

        // Karten
        float gap = 22 * S, cw = (W - 2 * m - gap) / 2f;
        float ch = Math.Max(220 * S, Math.Min(270 * S, H - y - 210 * S));
        string info1 = null; Color f1 = Grau;
        if (Quelle != null) {
            if (quelleFehler != null) { info1 = quelleFehler; f1 = Stil.Rot; }
            else if (!scanFertig) info1 = "Suche Bilder …  " + (scanAnzahl > 0 ? scanAnzahl.ToString("N0") : "");
            else if (gefiltert.Count == 0) { info1 = "Keine Bilder gefunden"; f1 = Stil.Rot; }
            else {
                info1 = gefiltert.Count.ToString("N0") + " Bilder in " + ordnerAnzahl.ToString("N0") + (ordnerAnzahl == 1 ? " Ordner" : " Ordnern");
                f1 = Color.FromArgb(140, 215, 155);
            }
        }
        string info2 = null; Color f2 = Grau;
        if (Ziel != null) {
            if (BildTools.Gleich(Ziel, Quelle)) { info2 = "Darf nicht der Bilderordner selbst sein"; f2 = Stil.Rot; }
            else if (!zielExistiert) { info2 = "Ordner nicht gefunden"; f2 = Stil.Rot; }
            else if (zielAnzahl < 0) info2 = "Lese Ordner …";
            else if (zielAnzahl == 0) { info2 = "Noch leer – bereit für deine Auswahl"; f2 = Color.FromArgb(140, 215, 155); }
            else { info2 = zielAnzahl.ToString("N0") + " Bilder schon drin"; f2 = Color.FromArgb(140, 215, 155); }
        }
        Karte(g, S, new RectangleF(m, y, cw, ch), 1, "BILDER DURCHSEHEN AUS", Quelle, info1, f1, quelleThumbs, "karte1", Stil.Gelb);
        Karte(g, S, new RectangleF(m + cw + gap, y, cw, ch), 2, "KOPIEN SPEICHERN IN", Ziel, info2, f2, zielThumbs, "karte2", Stil.Gruen);
        y += ch + 22 * S;

        // Zuletzt benutzt (nur solange es keine Profile gibt - danach uebernehmen die Profile diese Rolle)
        if (einst.Zuletzt.Count > 0 && einst.Profile.Count == 0) {
            string lab = "ZULETZT BENUTZT";
            SizeF lm = g.MeasureString(lab, fKlein);
            using (SolidBrush b = new SolidBrush(Grau)) g.DrawString(lab, fKlein, b, m, y + (ph - lm.Height) / 2f);
            float x = m + labW;
            for (int i = 0; i < einst.Zuletzt.Count; i++) {
                string n = BildTools.Anzeigename(einst.Zuletzt[i]);
                float w = g.MeasureString(n, fPill).Width + 28 * S;
                if (x + w > W - m) break;
                bool aktiv = BildTools.Gleich(einst.Zuletzt[i], Quelle);
                Pill(g, S, n, fPill, x, y, ph, aktiv ? Color.FromArgb(75, 245, 200, 50) : Color.FromArgb(38, 255, 255, 255), Color.White, "recent:" + i);
                x += w + 8 * S;
            }
            y += ph + 14 * S;
        }

        // Weitermachen
        if (resumeText != null) {
            float w1 = Pill(g, S, VonVorne ? "Startet bei Bild 1" : resumeText, fInfo, m, y, 36 * S, Color.FromArgb(40, 255, 255, 255), Color.White, null);
            Pill(g, S, (VonVorne ? "✓  " : "") + "Von vorne beginnen", fPill, m + w1 + 10 * S, y + 2 * S, 32 * S,
                 VonVorne ? Color.FromArgb(220, 215, 125, 20) : Color.FromArgb(25, 255, 255, 255), VonVorne ? Color.White : Grau, "vonvorne");
        }

        // Fussleiste
        float by = H - 84 * S;
        using (Pen p = new Pen(Color.FromArgb(38, 255, 255, 255), 1f)) g.DrawLine(p, m, by, W - m, by);
        string knopf = "Los geht's     →";
        SizeF km = g.MeasureString(knopf, fKnopf);
        float bw = km.Width + 56 * S, bh = 50 * S;
        RectangleF br = new RectangleF(W - m - bw, by + 17 * S, bw, bh);
        bool bereit = Bereit;
        Color bf = bereit ? (hover == "los" ? Stil.Heller(Stil.Gruen, 40) : Stil.Gruen) : Color.FromArgb(50, 50, 56);
        using (GraphicsPath p = Stil.Rund(br, bh / 2f)) using (SolidBrush b = new SolidBrush(bf)) g.FillPath(b, p);
        using (SolidBrush b = new SolidBrush(bereit ? Color.White : Color.FromArgb(120, 120, 128)))
            g.DrawString(knopf, fKnopf, b, br, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        if (bereit) Hit(br, "los");

        string tipp = einst.Profile.Count > 0
            ? "Rechtsklick auf ein Profil = umbenennen oder löschen     ·     Enter = Start     ·     Esc = Beenden"
            : "Tipp: Ordner einfach aus dem Explorer auf eine Karte ziehen     ·     Enter = Start     ·     Esc = Beenden";
        using (SolidBrush b = new SolidBrush(Color.FromArgb(115, 115, 122)))
            g.DrawString(tipp, fPill, b, new RectangleF(m, by + 17 * S, W - 2 * m - bw - 20 * S, bh),
                new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter });
    }

    // ---------- Eingabe ----------
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        string h = HitAt(e.Location);
        if (h != hover) { hover = h; Invalidate(); }
        Cursor = h != null ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        if (hover != null) { hover = null; Invalidate(); }
    }

    Profil ProfilAus(string h) {
        int i;
        if (h == null || !h.StartsWith("profil:") || !int.TryParse(h.Substring(7), out i) || i < 0 || i >= einst.Profile.Count) return null;
        return einst.Profile[i];
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        string h = HitAt(e.Location);
        if (h == null) return;
        if (e.Button == MouseButtons.Right) {
            Profil rp = ProfilAus(h);
            if (rp != null) ProfilMenue(rp, e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        Profil pp = ProfilAus(h);
        if (pp != null) {
            if (einst.Aktiv != pp) ProfilWaehlen(pp);
        } else if (h == "profilneu") {
            NeuesProfil();
        } else if (h == "profilmehr") {
            MehrMenue(e.Location);
        } else if (h == "karte1") {
            string p = OrdnerDialog.Waehlen(this, "Bilderordner wählen – Unterordner werden mit durchsucht",
                Quelle ?? (einst.Zuletzt.Count > 0 ? einst.Zuletzt[0] : null));
            if (p != null) { SetQuelle(p); EinstSichern(); }
        } else if (h == "karte2") {
            string p = OrdnerDialog.Waehlen(this, "Zielordner für die Kopien wählen", Ziel ?? Quelle);
            if (p != null) { SetZiel(p); EinstSichern(); }
        } else if (h.StartsWith("recent:")) {
            int i = int.Parse(h.Substring(7));
            if (i < einst.Zuletzt.Count) { SetQuelle(einst.Zuletzt[i]); EinstSichern(); }
        } else if (h == "vonvorne") {
            VonVorne = !VonVorne; Invalidate();
        } else if (h == "los") {
            Starten();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if (keyData == Keys.Return) { Starten(); return true; }
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    static string DragPfad(IDataObject d) {
        string[] files = d.GetData(DataFormats.FileDrop) as string[];
        if (files == null || files.Length == 0) return null;
        if (Directory.Exists(files[0])) return files[0];
        if (File.Exists(files[0])) return Path.GetDirectoryName(files[0]);
        return null;
    }

    protected override void OnDragOver(DragEventArgs e) {
        base.OnDragOver(e);
        string ziel = null;
        if (DragPfad(e.Data) != null) {
            string h = HitAt(PointToClient(new Point(e.X, e.Y)));
            if (h == "karte1" || h == "karte2") ziel = h;
        }
        e.Effect = ziel != null ? DragDropEffects.Copy : DragDropEffects.None;
        if (ziel != dragZiel) { dragZiel = ziel; Invalidate(); }
    }

    protected override void OnDragLeave(EventArgs e) {
        base.OnDragLeave(e);
        dragZiel = null; Invalidate();
    }

    protected override void OnDragDrop(DragEventArgs e) {
        base.OnDragDrop(e);
        string p = DragPfad(e.Data);
        string z = dragZiel;
        dragZiel = null;
        if (p != null && z == "karte1") { SetQuelle(p); EinstSichern(); }
        else if (p != null && z == "karte2") { SetZiel(p); EinstSichern(); }
        Invalidate();
    }
}

// =====================================================================
//  Bildflaeche: Zoom, Verschieben, alle Bedienelemente als Overlay
// =====================================================================
public class ZoomBox : Control {
    Image img;
    Bitmap ambient;
    float zoom = 1f, offX = 0f, offY = 0f, startOffX, startOffY;
    Point down;
    bool mouseIsDown, dragging, downOnHit;
    DateTime lastClick = DateTime.MinValue;
    Image[] slotBild = new Image[11];
    int[] slotStatus = new int[11];            // 0 = kein Bild, 1 = normal, 2 = gespeichert
    int[] slotMarke = new int[11];             // Bit 1 = gehoert zur Serie, Bit 2 = Duplikat
    List<RectangleF> hitR = new List<RectangleF>();
    List<string> hitN = new List<string>();
    string hover;
    bool overlays = true;

    public string SerieText, DupText, OrdnerText;
    public Color DupFarbe = Color.SteelBlue;

    Font fTitel = new Font("Segoe UI Semibold", 15f);
    Font fText  = new Font("Segoe UI", 10f);
    Font fPill  = new Font("Segoe UI Semibold", 10f);
    Font fSave  = new Font("Segoe UI Semibold", 12f);
    Font fHilfe = new Font("Segoe UI", 9f);

    public string Nummer, NachNummer, Zeile2, Hinweis, SortText, LetzteAktion, Meldung;
    public string Eingabe;                     // null = keine Nummerneingabe aktiv
    public Color HinweisFarbe = Color.Firebrick;
    public bool Gespeichert;

    public event EventHandler BildKlick;
    public event EventHandler Aktion;

    public ZoomBox() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    public Image Image { get { return img; } set { img = value; BaueAmbient(); ResetZoom(); } }
    public bool OverlaysAn { get { return overlays; } set { overlays = value; Clamp(); Invalidate(); } }
    public bool IstGezoomt { get { return zoom > 1.001f; } }
    public void SetSlot(int i, Image b, int status, int marke) { slotBild[i] = b; slotStatus[i] = status; slotMarke[i] = marke; }

    void BaueAmbient() {
        if (ambient != null) { ambient.Dispose(); ambient = null; }
        if (img == null) return;
        int w = 32, h = Math.Max(1, (int)(32f * img.Height / img.Width));
        ambient = new Bitmap(w, h);
        using (Graphics g = Graphics.FromImage(ambient)) {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(img, 0, 0, w, h);
        }
    }

    float Skala() { using (Graphics g = CreateGraphics()) return g.DpiX / 96f; }

    RectangleF Area() {
        float reserve = overlays ? 150f * Skala() : 0f;
        return new RectangleF(0, 0, ClientSize.Width, Math.Max(50f, ClientSize.Height - reserve));
    }

    float FitScale() {
        RectangleF a = Area();
        if (img == null || a.Width <= 0 || a.Height <= 0) return 1f;
        return Math.Min(a.Width / img.Width, a.Height / img.Height);
    }

    void Clamp() {
        if (img == null) return;
        RectangleF a = Area();
        float s = FitScale() * zoom;
        float mx = Math.Max(0f, (img.Width * s - a.Width) / 2f);
        float my = Math.Max(0f, (img.Height * s - a.Height) / 2f);
        offX = Math.Max(-mx, Math.Min(mx, offX));
        offY = Math.Max(-my, Math.Min(my, offY));
    }

    void Refresh2() { Clamp(); Cursor = IstGezoomt ? Cursors.SizeAll : Cursors.Hand; Invalidate(); }

    public void ZoomAt(float factor, float px, float py) {
        if (img == null) return;
        RectangleF a = Area();
        float cx = a.X + a.Width / 2f, cy = a.Y + a.Height / 2f;
        float sOld = FitScale() * zoom;
        float ix = (px - cx - offX) / sOld, iy = (py - cy - offY) / sOld;
        zoom = Math.Max(1f, Math.Min(30f, zoom * factor));
        float sNew = FitScale() * zoom;
        offX = px - cx - ix * sNew;
        offY = py - cy - iy * sNew;
        Refresh2();
    }

    public void ZoomMitte(float factor) { RectangleF a = Area(); ZoomAt(factor, a.Width / 2f, a.Height / 2f); }
    public void ResetZoom() { zoom = 1f; offX = 0f; offY = 0f; Refresh2(); }
    public void Pan(float dx, float dy) { offX += dx; offY += dy; Refresh2(); }

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Clamp(); }

    void Hit(RectangleF r, string name) { hitR.Add(r); hitN.Add(name); }

    string HitAt(Point p) {
        for (int i = hitR.Count - 1; i >= 0; i--) if (hitR[i].Contains(p)) return hitN[i];
        return null;
    }

    // align: 0 = links, 1 = rechts, 2 = mittig
    float Pill(Graphics g, string text, Font font, float x, float y, Color fill, string name, int align) {
        SizeF ts = g.MeasureString(text, font);
        float w = ts.Width + 30, h = ts.Height + 14;
        if (align == 1) x -= w; else if (align == 2) x -= w / 2f;
        RectangleF r = new RectangleF(x, y, w, h);
        Color f = (name != null && hover == name) ? Stil.Heller(fill, 50) : fill;
        using (GraphicsPath p = Stil.Rund(r, h / 2f)) using (SolidBrush b = new SolidBrush(f)) g.FillPath(b, p);
        g.DrawString(text, font, Brushes.White, x + 15, y + (h - ts.Height) / 2f);
        if (name != null) Hit(r, name);
        return w;
    }

    void Pfeil(Graphics g, float cx, float cy, bool links, string name) {
        float r = 26f;
        RectangleF c = new RectangleF(cx - r, cy - r, 2 * r, 2 * r);
        using (SolidBrush b = new SolidBrush(Color.FromArgb(hover == name ? 170 : 85, 0, 0, 0))) g.FillEllipse(b, c);
        using (Pen p = new Pen(Color.FromArgb(hover == name ? 255 : 210, 255, 255, 255), 3f)) {
            p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            float d = links ? 1f : -1f;
            g.DrawLines(p, new PointF[] { new PointF(cx + 5 * d, cy - 10), new PointF(cx - 5 * d, cy), new PointF(cx + 5 * d, cy + 10) });
        }
        Hit(c, name);
    }

    // Bildnummer oben links - zugleich Eingabefeld zum Springen
    float ZeichneNummer(Graphics g, float x, float y) {
        bool edit = Eingabe != null;
        StringFormat typo = StringFormat.GenericTypographic;
        string anzeige = edit ? Eingabe : (Nummer ?? "");
        float textW = g.MeasureString(anzeige.Length > 0 ? anzeige : (Nummer ?? "0"), fTitel, PointF.Empty, typo).Width;
        if (edit) textW = Math.Max(textW, g.MeasureString("0000", fTitel, PointF.Empty, typo).Width);
        float th = g.MeasureString("Ag", fTitel).Height;
        RectangleF box = new RectangleF(x, y, textW + 20, th + 4);
        Color fill = edit ? Color.FromArgb(245, 255, 255, 255) : Color.FromArgb(hover == "nummer" ? 75 : 30, 255, 255, 255);
        using (GraphicsPath p = Stil.Rund(box, 8)) {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            if (edit) using (Pen pen = new Pen(Stil.Gelb, 2.5f)) g.DrawPath(pen, p);
        }
        float tx = box.X + 10, ty = box.Y + (box.Height - g.MeasureString("Ag", fTitel, PointF.Empty, typo).Height) / 2f;
        if (edit) {
            if (Eingabe.Length == 0) {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(160, 160, 160))) g.DrawString(Nummer ?? "", fTitel, b, tx, ty, typo);
            } else {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(20, 20, 20))) g.DrawString(Eingabe, fTitel, b, tx, ty, typo);
            }
            float cx = tx + (Eingabe.Length > 0 ? g.MeasureString(Eingabe, fTitel, PointF.Empty, typo).Width + 2 : 0);
            using (Pen pen = new Pen(Color.FromArgb(20, 20, 20), 2f)) g.DrawLine(pen, cx, box.Y + 6, cx, box.Bottom - 6);
        } else {
            g.DrawString(anzeige, fTitel, Brushes.White, tx, ty, typo);
        }
        Hit(box, "nummer");
        if (!string.IsNullOrEmpty(NachNummer)) g.DrawString(NachNummer, fTitel, Brushes.White, box.Right + 6, box.Y + (box.Height - th) / 2f);
        return box.Bottom;
    }

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        int W = ClientSize.Width, H = ClientSize.Height;
        float S = g.DpiX / 96f;
        g.Clear(BackColor);

        if (ambient != null) {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            Stil.Cover(g, ambient, new RectangleF(0, 0, W, H));
            using (SolidBrush b = new SolidBrush(Color.FromArgb(165, 0, 0, 0))) g.FillRectangle(b, 0, 0, W, H);
        }

        if (img != null) {
            RectangleF a = Area();
            float s = FitScale() * zoom;
            float dw = img.Width * s, dh = img.Height * s;
            float x = a.X + a.Width / 2f + offX - dw / 2f;
            float y = a.Y + a.Height / 2f + offY - dh / 2f;
            RectangleF dest = new RectangleF(x, y, dw, dh);
            RectangleF vis = RectangleF.Intersect(dest, new RectangleF(0, 0, W, H));
            if (vis.Width > 0 && vis.Height > 0) {
                RectangleF src = new RectangleF((vis.X - x) / s, (vis.Y - y) / s, vis.Width / s, vis.Height / s);
                g.InterpolationMode = mouseIsDown ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(img, vis, src, GraphicsUnit.Pixel);
            }
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Default;
        hitR.Clear(); hitN.Clear();

        if (!string.IsNullOrEmpty(Meldung))
            Pill(g, Meldung, fSave, W / 2f, overlays ? 84 * S : 18, Color.FromArgb(215, 30, 30, 30), null, 2);

        if (!overlays) {
            // Vollbild: nur ein kleines Schild oben links
            string t = Eingabe != null ? "Gehe zu Bild:  " + Eingabe + "_" : (Nummer + NachNummer);
            Pill(g, t + (Gespeichert && Eingabe == null ? "    ✓ Gespeichert" : ""), fPill, 18, 18,
                 Eingabe != null ? Color.FromArgb(230, 120, 95, 10) : Gespeichert ? Color.FromArgb(210, Stil.Gruen) : Color.FromArgb(140, 0, 0, 0), null, 0);
            if (!string.IsNullOrEmpty(Hinweis)) Pill(g, Hinweis, fPill, W - 18, 18, Color.FromArgb(220, HinweisFarbe), null, 1);
            return;
        }

        // --- oben: Verlauf + Infos + Knoepfe ---
        float gTop = 130 * S;
        using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(0, -1, W, gTop + 2),
               Color.FromArgb(190, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
            g.FillRectangle(lg, 0, 0, W, gTop);
        float unten = ZeichneNummer(g, 18, 12);
        string z2 = Eingabe != null ? "Nummer eintippen     ·     Enter = springen     ·     Esc = abbrechen" : Zeile2;
        if (!string.IsNullOrEmpty(z2))
            using (SolidBrush b = new SolidBrush(Eingabe != null ? Stil.Gelb : Color.FromArgb(215, 215, 215))) g.DrawString(z2, fText, b, 22, unten + 6);

        float rx = W - 20;
        rx -= Pill(g, "Vollbild   F", fPill, rx, 20, Stil.Glas, "voll", 1) + 10;
        if (!string.IsNullOrEmpty(SortText)) rx -= Pill(g, SortText, fPill, rx, 20, Stil.Glas, "sort", 1) + 10;
        rx -= Pill(g, OrdnerText ?? "Ordner   O", fPill, rx, 20, Stil.Glas, "ordner", 1) + 10;
        if (!string.IsNullOrEmpty(Hinweis)) rx -= Pill(g, Hinweis, fPill, rx, 20, Color.FromArgb(225, HinweisFarbe), null, 1) + 10;
        if (!string.IsNullOrEmpty(DupText)) Pill(g, DupText, fPill, rx, 20, Color.FromArgb(225, DupFarbe), null, 1);

        // --- unten: Verlauf + Filmstreifen ---
        float gh = 260 * S;
        using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(0, H - gh - 1, W, gh + 2),
               Color.FromArgb(0, 0, 0, 0), Color.FromArgb(220, 0, 0, 0), 90f))
            g.FillRectangle(lg, 0, H - gh, W, gh);

        int n = 11; float gap = 10f * S;
        float sw = Math.Max(24f, Math.Min(118f * S, (W - 140f * S) / n - gap));
        float sh = sw * 0.68f;
        float total = n * sw + (n - 1) * gap;
        float x0 = (W - total) / 2f;
        float sy = H - sh - 44 * S;

        for (int i = 0; i < n; i++) {
            if (slotStatus[i] == 0) continue;
            bool cur = (i == 5);
            RectangleF r = new RectangleF(x0 + i * (sw + gap), sy, sw, sh);
            // Serie: gelbe Klammer unter zusammengehoerenden Bildern
            if ((slotMarke[i] & 1) != 0) {
                bool weiter = i + 1 < n && (slotMarke[i + 1] & 1) != 0 && slotStatus[i + 1] != 0;
                using (Pen sp = new Pen(Color.FromArgb(220, Stil.Gelb), 3f * S))
                    g.DrawLine(sp, r.Left + 4 * S, r.Bottom + 9 * S, r.Right + (weiter ? gap + 4 * S : -4 * S), r.Bottom + 9 * S);
            }
            if (cur) { r.Inflate(7 * S, 7 * S); r.Offset(0, -6 * S); }
            string name = cur ? null : "slot:" + (i - 5);
            using (GraphicsPath p = Stil.Rund(r, 9 * S)) {
                g.SetClip(p);
                if (slotBild[i] != null) Stil.Cover(g, slotBild[i], r);
                else using (SolidBrush b = new SolidBrush(Color.FromArgb(60, 60, 60))) g.FillRectangle(b, r);
                if (!cur && hover != name)
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(95, 0, 0, 0))) g.FillRectangle(b, r);
                g.ResetClip();
                if (cur) using (Pen pn = new Pen(Stil.Gelb, 3f * S)) g.DrawPath(pn, p);
                else using (Pen pn = new Pen(Color.FromArgb(hover == name ? 200 : 55, 255, 255, 255), 1.5f)) g.DrawPath(pn, p);
            }
            if (slotStatus[i] == 2) Stil.Haken(g, r.Right - 13 * S, r.Top + 13 * S, 9 * S);
            if ((slotMarke[i] & 2) != 0) {
                // Duplikat-Abzeichen: zwei kleine Rahmen
                RectangleF dr = new RectangleF(r.Left + 6 * S, r.Bottom - 22 * S, 22 * S, 16 * S);
                using (GraphicsPath dp = Stil.Rund(dr, 4 * S)) using (SolidBrush db = new SolidBrush(Color.FromArgb(230, Color.SteelBlue))) g.FillPath(db, dp);
                using (Pen dpen = new Pen(Color.White, 1.4f * S)) {
                    g.DrawRectangle(dpen, dr.X + 5 * S, dr.Y + 3 * S, 8 * S, 6 * S);
                    g.DrawRectangle(dpen, dr.X + 9 * S, dr.Y + 7 * S, 8 * S, 6 * S);
                }
            }
            if (name != null) Hit(r, name);
        }

        string st = Gespeichert ? "✓  Gespeichert    ·    ↓ rückgängig" : "Speichern   ↵";
        SizeF stm = g.MeasureString(st, fSave);
        float yPill = sy - stm.Height - 14 - 22 * S;
        float saveW = Pill(g, st, fSave, W / 2f, yPill,
             Gespeichert ? Color.FromArgb(200, 25, 105, 50) : Color.FromArgb(235, Stil.Gruen), Gespeichert ? "undo" : "save", 2);
        if (!string.IsNullOrEmpty(SerieText)) {
            float ph = g.MeasureString("Ag", fPill).Height + 14;
            Pill(g, SerieText, fPill, W / 2f - saveW / 2f - 12, yPill + (stm.Height + 14 - ph) / 2f,
                 Color.FromArgb(225, 160, 120, 15), "serie", 1);
        }

        string hilfe = "← →  blättern      ↵ / ↑  speichern      ↓  rückgängig      Zahl tippen  springen      V  Serie vergleichen      F  Vollbild      S  Sortierung      O  Ordner      Zwei Finger spreizen  Zoom      0  Zoom zurück";
        SizeF hs = g.MeasureString(hilfe, fHilfe);
        using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 255, 255, 255))) g.DrawString(hilfe, fHilfe, b, (W - hs.Width) / 2f, H - hs.Height - 6 * S);

        RectangleF ar = Area();
        float my = ar.Y + ar.Height / 2f;
        if (slotStatus[4] != 0) Pfeil(g, 46, my, true, "prev");
        if (slotStatus[6] != 0) Pfeil(g, W - 46, my, false, "next");
    }

    // ---------- Maus / Touchpad ----------
    const int WM_MOUSEWHEEL = 0x020A, WM_MOUSEHWHEEL = 0x020E;

    protected override void WndProc(ref Message m) {
        if (m.Msg == WM_MOUSEWHEEL || m.Msg == WM_MOUSEHWHEEL) {
            long wp = m.WParam.ToInt64();
            int delta = (short)((wp >> 16) & 0xFFFF);
            int keys = (int)(wp & 0xFFFF);
            if (m.Msg == WM_MOUSEHWHEEL) {
                if (IstGezoomt) Pan(-delta, 0);
            } else if ((keys & 0x0008) != 0) {            // Ctrl+Rad = Touchpad-Pinch
                long lp = m.LParam.ToInt64();
                Point p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                ZoomAt((float)Math.Pow(1.0015, delta), p.X, p.Y);
            } else if (IstGezoomt) {
                if ((keys & 0x0004) != 0) Pan(delta, 0); else Pan(0, delta);
            }
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        mouseIsDown = true; dragging = false;
        downOnHit = HitAt(e.Location) != null;
        down = e.Location; startOffX = offX; startOffY = offY;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (!mouseIsDown) {
            string h = HitAt(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
            Cursor = h == "nummer" ? Cursors.IBeam : (h != null || !IstGezoomt) ? Cursors.Hand : Cursors.SizeAll;
            return;
        }
        int dx = e.X - down.X, dy = e.Y - down.Y;
        if (!dragging && (Math.Abs(dx) > 5 || Math.Abs(dy) > 5)) dragging = true;
        if (dragging && !downOnHit && IstGezoomt) { offX = startOffX + dx; offY = startOffY + dy; Refresh2(); }
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        if (hover != null) { hover = null; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !mouseIsDown) return;
        mouseIsDown = false;
        if (!dragging) {
            string h = HitAt(e.Location);
            bool sperre = (DateTime.Now - lastClick).TotalMilliseconds < SystemInformation.DoubleClickTime;
            if (h != null && downOnHit) {
                bool speichernArt = (h == "save" || h == "undo");
                if (!(speichernArt && sperre)) {
                    if (speichernArt) lastClick = DateTime.Now;
                    LetzteAktion = h;
                    if (Aktion != null) Aktion(this, EventArgs.Empty);
                }
            } else if (!downOnHit && !sperre) {
                lastClick = DateTime.Now;          // Doppeltipp speichert nicht zweimal
                if (BildKlick != null) BildKlick(this, EventArgs.Empty);
            }
        }
        dragging = false;
        Invalidate();
    }
}


// =====================================================================
//  Vorlader: dekodiert die naechsten Bilder im Hintergrund (sofortiges Blaettern)
// =====================================================================
public class Vorlader : IDisposable {
    readonly object sperre = new object();
    Dictionary<string, Bitmap> fertig = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, double> schaerfeFertig = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
    List<string> wunsch = new List<string>();
    AutoResetEvent signal = new AutoResetEvent(false);
    volatile bool ende;

    public Vorlader() {
        Thread t = new Thread(Lauf);
        t.IsBackground = true;
        t.Priority = ThreadPriority.BelowNormal;
        t.Start();
    }

    public void Wuensche(List<string> pfade) {
        lock (sperre) wunsch = new List<string>(pfade);
        signal.Set();
    }

    void Lauf() {
        while (!ende) {
            signal.WaitOne();
            while (!ende) {
                string p = null;
                lock (sperre) {
                    foreach (string w in wunsch) if (!fertig.ContainsKey(w)) { p = w; break; }
                }
                if (p == null) break;
                Bitmap b = null;
                double s = -1;
                try { b = BildTools.Dekodiere(p); s = BildTools.Schaerfe(b); } catch { }
                lock (sperre) {
                    if (ende || fertig.ContainsKey(p) || !wunsch.Contains(p)) { if (b != null) b.Dispose(); }
                    else { fertig[p] = b; schaerfeFertig[p] = s; }   // b == null: defekte Datei, nicht endlos neu versuchen
                }
            }
        }
    }

    public Bitmap Hole(string p, out double schaerfe) {
        schaerfe = -1;
        lock (sperre) {
            Bitmap b;
            if (fertig.TryGetValue(p, out b) && b != null) {
                schaerfeFertig.TryGetValue(p, out schaerfe);
                return b;
            }
        }
        return null;
    }

    public void Ablegen(string p, Bitmap b, double s) {
        lock (sperre) {
            Bitmap alt;
            if (fertig.TryGetValue(p, out alt) && alt != null && alt != b) alt.Dispose();
            fertig[p] = b;
            schaerfeFertig[p] = s;
        }
    }

    public void Aufraeumen(ICollection<string> behalten, Image angezeigt) {
        lock (sperre) {
            foreach (string k in new List<string>(fertig.Keys)) {
                if (behalten.Contains(k)) continue;
                Bitmap b = fertig[k];
                if (b != null && b != angezeigt) b.Dispose();
                fertig.Remove(k);
                schaerfeFertig.Remove(k);
            }
        }
    }

    public void Dispose() {
        ende = true;
        signal.Set();
        lock (sperre) {
            foreach (Bitmap b in fertig.Values) if (b != null) b.Dispose();
            fertig.Clear();
        }
    }
}

// =====================================================================
//  Serien-Vergleich: aehnliche Fotos nebeneinander
// =====================================================================
public class VergleichForm : ModernForm {
    ViewerForm viewer;
    List<FileInfo> bilder;
    List<Image> ansicht = new List<Image>();
    double[] werte;
    int bester = -1;
    List<RectangleF> hitR = new List<RectangleF>();
    List<string> hitN = new List<string>();
    string hover;
    public bool WeiterNachSerie;

    Font fTitel = new Font("Segoe UI Semibold", 18f);
    Font fText  = new Font("Segoe UI", 10f);
    Font fPill  = new Font("Segoe UI Semibold", 10.5f);
    Font fNr    = new Font("Segoe UI Semibold", 11f);

    public VergleichForm(ViewerForm viewer, List<FileInfo> bilder) {
        this.viewer = viewer;
        this.bilder = bilder;
        Text = "Serie vergleichen";
        Icon = Program.AppIcon;
        BackColor = Color.FromArgb(16, 16, 18);
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1300, 850);
        WindowState = FormWindowState.Maximized;
        ShowInTaskbar = false;

        Cursor = Cursors.WaitCursor;
        werte = new double[bilder.Count];
        for (int i = 0; i < bilder.Count; i++) {
            Image klein = null;
            werte[i] = -1;
            try {
                using (Image voll = BildTools.LadeVoll(bilder[i].FullName)) {
                    klein = BildTools.Verkleinert(voll, 1800);
                    werte[i] = viewer.SchaerfeVon(bilder[i], voll);
                }
            } catch { }
            ansicht.Add(klein);
            if (werte[i] >= 0 && (bester < 0 || werte[i] > werte[bester])) bester = i;
        }
        Cursor = Cursors.Default;
    }

    protected override void OnFormClosed(FormClosedEventArgs e) {
        foreach (Image i in ansicht) if (i != null) i.Dispose();
        base.OnFormClosed(e);
    }

    void Hit(RectangleF r, string n) { hitR.Add(r); hitN.Add(n); }
    string HitAt(Point p) { for (int i = hitR.Count - 1; i >= 0; i--) if (hitR[i].Contains(p)) return hitN[i]; return null; }

    float Pill(Graphics g, string text, Font font, float xRechts, float y, Color fill, string name) {
        SizeF ts = g.MeasureString(text, font);
        float w = ts.Width + 32, h = ts.Height + 16;
        RectangleF r = new RectangleF(xRechts - w, y, w, h);
        using (GraphicsPath p = Stil.Rund(r, h / 2f)) using (SolidBrush b = new SolidBrush(hover == name ? Stil.Heller(fill, 40) : fill)) g.FillPath(b, p);
        g.DrawString(text, font, Brushes.White, r.X + 16, r.Y + 8);
        if (name != null) Hit(r, name);
        return w;
    }

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        float S = g.DpiX / 96f;
        int W = ClientSize.Width, H = ClientSize.Height;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        hitR.Clear(); hitN.Clear();

        float m = 28 * S;
        g.DrawString("Serie: " + bilder.Count + " ähnliche Fotos", fTitel, Brushes.White, m, 20 * S);
        float ty = 20 * S + g.MeasureString("Ag", fTitel).Height;
        using (SolidBrush b = new SolidBrush(Color.FromArgb(160, 160, 168)))
            g.DrawString("Klick oder Zahl 1–" + bilder.Count + " = speichern / entfernen     ·     B = schärfstes speichern     ·     Enter = weiter nach der Serie     ·     Esc = zurück",
                fText, b, m + 2 * S, ty);
        float rx = W - m;
        rx -= Pill(g, "Weiter nach der Serie   →", fPill, rx, 24 * S, Color.FromArgb(235, Stil.Gruen), "weiter") + 10 * S;
        if (bester >= 0) Pill(g, "★  Schärfstes speichern   B", fPill, rx, 24 * S, Color.FromArgb(70, 255, 255, 255), "bester");

        // Raster
        int n = bilder.Count;
        int cols = n <= 3 ? n : (n == 4 ? 2 : 3);
        int rows = (n + cols - 1) / cols;
        float top = ty + 44 * S, gap = 16 * S;
        float tw = (W - 2 * m - (cols - 1) * gap) / cols;
        float th = (H - top - m - (rows - 1) * gap) / rows;
        for (int i = 0; i < n; i++) {
            RectangleF r = new RectangleF(m + (i % cols) * (tw + gap), top + (i / cols) * (th + gap), tw, th);
            bool gesp = viewer.IstGespeichert(bilder[i]);
            string name = "kachel:" + i;
            using (GraphicsPath p = Stil.Rund(r, 14 * S)) using (SolidBrush b = new SolidBrush(Color.FromArgb(28, 28, 32))) g.FillPath(b, p);
            RectangleF bildR = r;
            Image im = ansicht[i];
            if (im != null) {
                float s = Math.Min((r.Width - 16 * S) / im.Width, (r.Height - 16 * S) / im.Height);
                float w = im.Width * s, h = im.Height * s;
                bildR = new RectangleF(r.X + (r.Width - w) / 2f, r.Y + (r.Height - h) / 2f, w, h);
                using (GraphicsPath p = Stil.Rund(bildR, 10 * S)) { g.SetClip(p); g.DrawImage(im, bildR); g.ResetClip(); }
            }
            // Rahmen
            using (GraphicsPath p = Stil.Rund(r, 14 * S)) {
                if (gesp) using (Pen pen = new Pen(Stil.Gruen, 4 * S)) g.DrawPath(pen, p);
                else if (hover == name) using (Pen pen = new Pen(Color.FromArgb(160, 255, 255, 255), 2 * S)) g.DrawPath(pen, p);
            }
            // Nummer
            RectangleF nr = new RectangleF(bildR.X + 10 * S, bildR.Y + 10 * S, 30 * S, 30 * S);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(230, 255, 255, 255))) g.FillEllipse(b, nr);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(25, 25, 25)))
                g.DrawString((i + 1).ToString(), fNr, b, nr, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            if (gesp) Stil.Haken(g, bildR.Right - 22 * S, bildR.Y + 22 * S, 13 * S);
            // Schaerfe unten
            string st = werte[i] >= 0 ? "Schärfe " + (int)werte[i] : "";
            Color sf = Color.FromArgb(200, 0, 0, 0);
            if (i == bester) { st = "★ Schärfstes   ·   " + st; sf = Color.FromArgb(230, 160, 120, 15); }
            else if (werte[i] >= 0 && werte[i] < 50) { st = "Unscharf   ·   " + st; sf = Color.FromArgb(220, 200, 50, 40); }
            if (st.Length > 0) {
                SizeF sm = g.MeasureString(st, fText);
                RectangleF sr = new RectangleF(bildR.X + 10 * S, bildR.Bottom - sm.Height - 22 * S, sm.Width + 22 * S, sm.Height + 10 * S);
                using (GraphicsPath p = Stil.Rund(sr, sr.Height / 2f)) using (SolidBrush b = new SolidBrush(sf)) g.FillPath(b, p);
                g.DrawString(st, fText, Brushes.White, sr.X + 11 * S, sr.Y + 5 * S);
            }
            Hit(r, name);
        }
    }

    void Umschalten(int i) {
        if (i < 0 || i >= bilder.Count) return;
        viewer.Umschalten(bilder[i]);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        string h = HitAt(e.Location);
        if (h != hover) { hover = h; Invalidate(); }
        Cursor = h != null ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        string h = HitAt(e.Location);
        if (h == null) return;
        if (h.StartsWith("kachel:")) Umschalten(int.Parse(h.Substring(7)));
        else if (h == "bester") { if (!viewer.IstGespeichert(bilder[bester])) Umschalten(bester); }
        else if (h == "weiter") { WeiterNachSerie = true; Close(); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        Keys k = keyData & Keys.KeyCode;
        if (k >= Keys.D1 && k <= Keys.D9) { Umschalten(k - Keys.D1); return true; }
        if (k >= Keys.NumPad1 && k <= Keys.NumPad9) { Umschalten(k - Keys.NumPad1); return true; }
        switch (k) {
            case Keys.B: if (bester >= 0 && !viewer.IstGespeichert(bilder[bester])) Umschalten(bester); return true;
            case Keys.Return:
            case Keys.Right: WeiterNachSerie = true; Close(); return true;
            case Keys.Escape:
            case Keys.V: Close(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

// =====================================================================
//  Hauptfenster: Bilder durchsehen
// =====================================================================
public class ViewerForm : ModernForm {
    const double SCHAERFE_GRENZE = 100;        // darunter: Warnung "unscharf"
    const int NEBEN = 5;                       // Bilder davor / danach im Filmstreifen
    const int MAX_SERIE = 6;

    string quelle, ziel, sortierung, profil;
    bool sortiertGerade;
    Dictionary<string, bool> wirklichGleich = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    List<FileInfo> dateien;
    int index;
    Dictionary<string, string> kopiert = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, Image> thumbs = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, DateTime?> exif = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, double> schaerfe = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, byte[]> signaturen = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, List<string>> duplikate = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    Vorlader vorlader = new Vorlader();
    int serieStart, serieEnde;
    bool vollbild;
    string startMeldung;
    System.Windows.Forms.Timer meldungTimer;
    public ZoomBox Bild;
    public bool ZurueckZumStart;

    protected override Color RahmenFarbe { get { return Color.FromArgb(18, 18, 18); } }

    public ViewerForm(string quelle, string ziel, List<FileInfo> liste, bool vonVorne) {
        this.quelle = quelle;
        this.ziel = ziel;
        dateien = new List<FileInfo>(liste);
        Text = "Bilder-Kopierer";
        Icon = Program.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1300, 900);
        WindowState = FormWindowState.Maximized;
        BackColor = Color.Black;

        Bild = new ZoomBox();
        Bild.Dock = DockStyle.Fill;
        Bild.BackColor = Color.FromArgb(18, 18, 18);
        Controls.Add(Bild);
        Bild.BildKlick += delegate { if (Bild.Eingabe != null) { EingabeAus(); return; } CopyBild(); };
        Bild.Aktion += delegate { Aktion(Bild.LetzteAktion); };

        Einstellungen einst = Speicher.LadeEinst();
        sortierung = einst.Sortierung;
        profil = einst.Aktiv != null ? einst.Aktiv.Name : null;
        Bild.OrdnerText = profil != null ? "Profil: " + (profil.Length > 24 ? profil.Substring(0, 23) + "…" : profil) + "   O" : "Ordner   O";

        // schon gespeicherte Bilder: aus dem Fortschritt + gleicher Name/Groesse im Zielordner
        Fortschritt f = Speicher.LadeFortschritt(quelle, ziel);
        foreach (KeyValuePair<string, string> p in f.Kopiert) kopiert[p.Key] = p.Value;
        Dictionary<string, FileInfo> imZiel = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        try { foreach (FileInfo z in new DirectoryInfo(ziel).GetFiles()) imZiel[z.Name] = z; } catch { }
        foreach (FileInfo d in dateien) {
            if (kopiert.ContainsKey(d.FullName)) continue;
            FileInfo t;
            if (imZiel.TryGetValue(d.Name, out t) && t.Length == d.Length) kopiert[d.FullName] = t.FullName;
        }

        if (!vonVorne && f.Letztes != null) {
            int i = dateien.FindIndex(delegate(FileInfo x) { return string.Equals(x.FullName, f.Letztes, StringComparison.OrdinalIgnoreCase); });
            if (i > 0) { index = i; startMeldung = "Weiter bei Bild " + (index + 1); }
        }

        Shown += delegate {
            if (sortierung == "datum") SetSortierung("datum"); else ShowBild();
            if (IsDisposed || !Visible) return;
            if (startMeldung != null) ZeigeMeldung(startMeldung + "     ·     Zahl tippen = springen");
            StarteDuplikatSuche();
        };
        FormClosing += delegate { Speichern(); };
        FormClosed += delegate {
            Bild.Image = null;
            vorlader.Dispose();
            foreach (Image t in thumbs.Values) if (t != null) t.Dispose();
            thumbs.Clear();
            if (meldungTimer != null) meldungTimer.Dispose();
        };
    }

    // ---------- Duplikate (im Hintergrund) ----------
    void StarteDuplikatSuche() {
        List<FileInfo> alle = new List<FileInfo>(dateien);
        Thread t = new Thread(delegate() {
          try {
            Dictionary<long, List<FileInfo>> nachGroesse = new Dictionary<long, List<FileInfo>>();
            foreach (FileInfo fi in alle) {
                List<FileInfo> l;
                if (!nachGroesse.TryGetValue(fi.Length, out l)) { l = new List<FileInfo>(); nachGroesse[fi.Length] = l; }
                l.Add(fi);
            }
            Dictionary<string, List<string>> nachHash = new Dictionary<string, List<string>>();
            foreach (List<FileInfo> gruppe in nachGroesse.Values) {
                if (gruppe.Count < 2) continue;
                foreach (FileInfo fi in gruppe) {
                    if (IsDisposed) return;
                    string h = BildTools.SchnellHash(fi);
                    if (h == null) continue;
                    List<string> l;
                    if (!nachHash.TryGetValue(h, out l)) { l = new List<string>(); nachHash[h] = l; }
                    l.Add(fi.FullName);
                }
            }
            Dictionary<string, List<string>> ergebnis = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (List<string> l in nachHash.Values)
                if (l.Count > 1) foreach (string p in l) ergebnis[p] = l;
            BeginInvoke(new MethodInvoker(delegate {
                if (IsDisposed) return;
                duplikate = ergebnis;
                if (dateien.Count > 0) { UpdateStreifen(); UpdateInfo(); }
            }));
          } catch { }   // Hintergrundsuche darf das Programm nie abstuerzen lassen
        });
        t.IsBackground = true;
        t.Priority = ThreadPriority.BelowNormal;
        t.Start();
    }

    // gespeicherte Kopie eines identischen Fotos (aus anderem Ordner)?
    string KopieVonDuplikat(FileInfo f) {
        List<string> gruppe;
        if (!duplikate.TryGetValue(f.FullName, out gruppe)) return null;
        foreach (string p in gruppe) {
            string d;
            if (string.Equals(p, f.FullName, StringComparison.OrdinalIgnoreCase) || !kopiert.TryGetValue(p, out d)) continue;
            if (File.Exists(d) && WirklichGleich(f.FullName, p)) return d;
        }
        return null;
    }

    // der Schnell-Fingerabdruck liest nur Anfang + Ende - bevor wir aufs Kopieren verzichten, Byte fuer Byte pruefen
    bool WirklichGleich(string a, string b) {
        string key = string.Compare(a, b, StringComparison.OrdinalIgnoreCase) < 0 ? a + "|" + b : b + "|" + a;
        bool r;
        if (!wirklichGleich.TryGetValue(key, out r)) { r = BildTools.DateienGleich(a, b); wirklichGleich[key] = r; }
        return r;
    }

    // ---------- Serien ----------
    DateTime? ExifVon(FileInfo f) {
        DateTime? d;
        if (!exif.TryGetValue(f.FullName, out d)) { d = BildTools.ExifDatum(f.FullName); exif[f.FullName] = d; }
        return d;
    }

    byte[] SignaturVon(FileInfo f) {
        byte[] s;
        if (!signaturen.TryGetValue(f.FullName, out s)) {
            try { s = BildTools.Signatur(GetThumb(f.FullName)); } catch { s = null; }
            signaturen[f.FullName] = s;
        }
        return s;
    }

    bool Aehnlich(FileInfo a, FileInfo b) {
        if (!string.Equals(a.DirectoryName, b.DirectoryName, StringComparison.OrdinalIgnoreCase)) return false;
        DateTime? da = ExifVon(a), db = ExifVon(b);
        if (da.HasValue && db.HasValue) {
            double sek = Math.Abs((da.Value - db.Value).TotalSeconds);
            if (sek <= 3) return true;               // Serienaufnahme
            if (sek > 120) return false;             // zu weit auseinander
        }
        return BildTools.SignaturAbstand(SignaturVon(a), SignaturVon(b)) < 12;
    }

    void BerechneSerie() {
        serieStart = serieEnde = index;
        int min = Math.Max(0, index - NEBEN), max = Math.Min(dateien.Count - 1, index + NEBEN);
        while (serieStart > min && Aehnlich(dateien[serieStart - 1], dateien[serieStart])) serieStart--;
        while (serieEnde < max && Aehnlich(dateien[serieEnde], dateien[serieEnde + 1])) serieEnde++;
        while (serieEnde - serieStart + 1 > MAX_SERIE) {
            if (index - serieStart > serieEnde - index) serieStart++; else serieEnde--;
        }
    }

    int SerieGroesse { get { return serieEnde - serieStart + 1; } }

    void ZeigeVergleich() {
        if (SerieGroesse < 2) { ZeigeMeldung("Kein Serienbild – keine ähnlichen Fotos direkt davor oder danach"); return; }
        List<FileInfo> serie = dateien.GetRange(serieStart, SerieGroesse);
        int ende = serieEnde;
        using (VergleichForm v = new VergleichForm(this, serie)) {
            v.ShowDialog(this);
            if (v.WeiterNachSerie && ende + 1 < dateien.Count) index = ende + 1;
        }
        ShowBild();
        Speichern();
    }

    public bool IstGespeichert(FileInfo f) { return kopiert.ContainsKey(f.FullName); }

    public void Umschalten(FileInfo f) {
        if (kopiert.ContainsKey(f.FullName)) EntferneKopie(f); else KopiereDatei(f);
        UpdateStreifen(); UpdateInfo(); Speichern();
    }

    public double SchaerfeVon(FileInfo f, Image geladen) {
        double s;
        if (schaerfe.TryGetValue(f.FullName, out s)) return s;
        try { s = BildTools.Schaerfe(geladen); schaerfe[f.FullName] = s; return s; } catch { return -1; }
    }

    // ---------- Tastatur ----------
    static int Ziffer(Keys k) {
        if (k >= Keys.D0 && k <= Keys.D9) return k - Keys.D0;
        if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return k - Keys.NumPad0;
        return -1;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if ((keyData & (Keys.Control | Keys.Alt)) != 0) return base.ProcessCmdKey(ref msg, keyData);
        Keys k = keyData & Keys.KeyCode;
        int ziffer = (keyData & Keys.Shift) != 0 ? -1 : Ziffer(k);

        if (Bild.Eingabe != null) {
            if (ziffer >= 0) {
                if (Bild.Eingabe.Length < dateien.Count.ToString().Length) Bild.Eingabe += ziffer;
                Bild.Invalidate();
                return true;
            }
            if (k == Keys.Back) {
                if (Bild.Eingabe.Length > 0) Bild.Eingabe = Bild.Eingabe.Substring(0, Bild.Eingabe.Length - 1);
                Bild.Invalidate();
                return true;
            }
            if (k == Keys.Return) { Springen(); return true; }
            if (k == Keys.Escape) { EingabeAus(); return true; }
            EingabeAus();
        }

        if (ziffer >= 1) { Bild.Eingabe = ziffer.ToString(); Bild.Invalidate(); return true; }

        switch (k) {
            case Keys.Right: MoveBild(1); return true;
            case Keys.Left: MoveBild(-1); return true;
            case Keys.Up:
            case Keys.Return: CopyBild(); return true;
            case Keys.Down: UndoBild(); return true;
            case Keys.G: Bild.Eingabe = ""; Bild.Invalidate(); return true;
            case Keys.V: ZeigeVergleich(); return true;
            case Keys.F:
            case Keys.F11: SwitchVollbild(); return true;
            case Keys.S: SetSortierung(sortierung == "datum" ? "ordner" : "datum"); return true;
            case Keys.O: ZurueckZumStart = true; Close(); return true;
            case Keys.D0:
            case Keys.NumPad0: Bild.ResetZoom(); return true;
            case Keys.Oemplus:
            case Keys.Add: Bild.ZoomMitte(1.25f); return true;
            case Keys.OemMinus:
            case Keys.Subtract: Bild.ZoomMitte(0.8f); return true;
            case Keys.Escape: if (vollbild) SwitchVollbild(); else Close(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void EingabeAus() { Bild.Eingabe = null; Bild.Invalidate(); }

    void Springen() {
        string s = Bild.Eingabe;
        EingabeAus();
        int nr;
        if (!int.TryParse(s, out nr)) return;
        nr = Math.Max(1, Math.Min(dateien.Count, nr));
        if (nr - 1 != index) MoveBild(nr - 1 - index);
    }

    public void Aktion(string a) {
        if (a != "nummer" && Bild.Eingabe != null) EingabeAus();
        if (a == null) return;
        if (a.StartsWith("slot:")) { MoveBild(int.Parse(a.Substring(5))); return; }
        switch (a) {
            case "save": CopyBild(); break;
            case "undo": UndoBild(); break;
            case "prev": MoveBild(-1); break;
            case "next": MoveBild(1); break;
            case "sort": SetSortierung(sortierung == "datum" ? "ordner" : "datum"); break;
            case "voll": SwitchVollbild(); break;
            case "serie": ZeigeVergleich(); break;
            case "ordner": ZurueckZumStart = true; Close(); break;
            case "nummer": Bild.Eingabe = ""; Bild.Invalidate(); break;
        }
    }

    // ---------- Anzeige ----------
    DateTime GetDatum(FileInfo f) {
        DateTime? d = ExifVon(f);
        return d.HasValue ? d.Value : f.LastWriteTime;
    }

    Image GetThumb(string pfad) {
        Image t;
        if (!thumbs.TryGetValue(pfad, out t)) { t = BildTools.Vorschau(pfad, 240, 160); thumbs[pfad] = t; }
        return t;
    }

    void ClearAlteThumbs() {
        HashSet<string> behalten = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = Math.Max(0, index - 20); i <= Math.Min(dateien.Count - 1, index + 20); i++) behalten.Add(dateien[i].FullName);
        foreach (string k in new List<string>(thumbs.Keys)) {
            if (behalten.Contains(k)) continue;
            if (thumbs[k] != null) thumbs[k].Dispose();
            thumbs.Remove(k);
        }
    }

    public void ShowBild() {
        FileInfo f = dateien[index];
        double s;
        Bitmap b = vorlader.Hole(f.FullName, out s);
        if (b == null) {
            try { b = BildTools.Dekodiere(f.FullName); } catch { b = null; }
            s = -1;
            if (b != null) {
                try { s = BildTools.Schaerfe(b); } catch { }
                vorlader.Ablegen(f.FullName, b, s);
            }
        }
        Bild.Image = b;
        if (s >= 0) schaerfe[f.FullName] = s;

        // naechste Bilder im Hintergrund vorbereiten, alte freigeben
        List<string> wunsch = new List<string>();
        HashSet<string> behalten = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        behalten.Add(f.FullName);
        foreach (int d in new int[] { 1, 2, -1 }) {
            int i = index + d;
            if (i < 0 || i >= dateien.Count) continue;
            wunsch.Add(dateien[i].FullName);
            behalten.Add(dateien[i].FullName);
        }
        vorlader.Aufraeumen(behalten, b);
        vorlader.Wuensche(wunsch);

        BerechneSerie();
        UpdateStreifen();
        UpdateInfo();
    }

    void UpdateStreifen() {
        for (int k = 0; k <= 2 * NEBEN; k++) {
            int i = index + k - NEBEN;
            if (i < 0 || i >= dateien.Count) { Bild.SetSlot(k, null, 0, 0); continue; }
            string p = dateien[i].FullName;
            int marke = 0;
            if (SerieGroesse >= 2 && i >= serieStart && i <= serieEnde) marke |= 1;
            if (duplikate.ContainsKey(p)) marke |= 2;
            Bild.SetSlot(k, GetThumb(p), kopiert.ContainsKey(p) ? 2 : 1, marke);
        }
        ClearAlteThumbs();
        Bild.Invalidate();
    }

    void UpdateInfo() {
        FileInfo f = dateien[index];
        string rel = f.FullName.Substring(Math.Min(f.FullName.Length, quelle.TrimEnd('\\').Length)).TrimStart('\\');
        bool gespeichert = kopiert.ContainsKey(f.FullName);
        string schaerfeText = "";
        Bild.Hinweis = null;
        double s;
        if (schaerfe.TryGetValue(f.FullName, out s)) {
            int si = (int)s;
            schaerfeText = "Schärfe " + si;
            if (s < SCHAERFE_GRENZE / 2) { Bild.Hinweis = "Unscharf  (" + si + ")"; Bild.HinweisFarbe = Color.FromArgb(205, 50, 40); }
            else if (s < SCHAERFE_GRENZE) { Bild.Hinweis = "Evtl. unscharf  (" + si + ")"; Bild.HinweisFarbe = Stil.Orange; }
        }
        // Duplikat-Hinweis
        Bild.DupText = null;
        List<string> gruppe;
        if (duplikate.TryGetValue(f.FullName, out gruppe)) {
            if (!gespeichert && KopieVonDuplikat(f) != null) {
                Bild.DupText = "Identisches Foto schon gespeichert";
                Bild.DupFarbe = Color.FromArgb(30, 120, 60);
            } else {
                Bild.DupText = "Duplikat  ·  " + gruppe.Count + "× vorhanden";
                Bild.DupFarbe = Color.SteelBlue;
            }
        }
        Bild.SerieText = SerieGroesse >= 2 ? "Serie vergleichen (" + SerieGroesse + ")   V" : null;
        Bild.Nummer = (index + 1).ToString();
        Bild.NachNummer = "/ " + dateien.Count + "     ·     " + GetDatum(f).ToString("dd.MM.yyyy  HH:mm");
        Bild.Zeile2 = schaerfeText.Length > 0 ? rel + "     ·     " + schaerfeText : rel;
        Bild.Gespeichert = gespeichert;
        Bild.SortText = sortierung == "datum" ? "Sortiert: Datum   S" : "Sortiert: Ordner   S";
        Bild.Invalidate();
        Text = "Bilder-Kopierer" + (profil != null ? "  ·  " + profil : "") + "  |  " + kopiert.Count + " gespeichert in " + ziel;
    }

    void ZeigeMeldung(string text) {
        Bild.Meldung = text;
        Bild.Invalidate();
        if (meldungTimer == null) {
            meldungTimer = new System.Windows.Forms.Timer();
            meldungTimer.Interval = 4000;
            meldungTimer.Tick += delegate { meldungTimer.Stop(); Bild.Meldung = null; Bild.Invalidate(); };
        }
        meldungTimer.Stop();
        meldungTimer.Start();
    }

    // ---------- Aktionen ----------
    void Speichern() {
        if (dateien.Count > 0) Speicher.SpeichereFortschritt(quelle, ziel, dateien[index].FullName, kopiert);
    }

    public void MoveBild(int schritt) {
        int neu = index + schritt;
        if (neu < 0) return;
        if (neu >= dateien.Count) {
            Speichern();
            MessageBox.Show(this, "Fertig! Das war das letzte Bild.\n" + kopiert.Count + " Bilder gespeichert.", "Bilder-Kopierer");
            return;
        }
        index = neu;
        ShowBild();
        Speichern();
    }

    // kopiert ein Bild in den Zielordner; identische Fotos werden nicht doppelt kopiert
    bool KopiereDatei(FileInfo f) {
        if (kopiert.ContainsKey(f.FullName)) return true;
        string vorhanden = KopieVonDuplikat(f);
        if (vorhanden != null) {
            kopiert[f.FullName] = vorhanden;
            ZeigeMeldung("Identisches Foto war schon gespeichert – nicht doppelt kopiert");
            return true;
        }
        string basis = Path.GetFileNameWithoutExtension(f.Name);
        string dest = Path.Combine(ziel, f.Name);
        int n = 1;
        while (File.Exists(dest)) { dest = Path.Combine(ziel, basis + "_" + n + f.Extension); n++; }
        try {
            File.Copy(f.FullName, dest, false);
            kopiert[f.FullName] = dest;
            return true;
        } catch (Exception ex) {
            MessageBox.Show(this, "Fehler beim Kopieren:\n" + ex.Message, "Bilder-Kopierer");
            return false;
        }
    }

    // entfernt nur die KOPIE im Zielordner - das Original bleibt immer unangetastet.
    // Teilen sich identische Fotos eine Kopie, bleibt die Datei, solange ein anderes sie noch braucht.
    void EntferneKopie(FileInfo f) {
        string dest;
        if (!kopiert.TryGetValue(f.FullName, out dest)) return;
        kopiert.Remove(f.FullName);
        foreach (string k in kopiert.Values)
            if (string.Equals(k, dest, StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(dest); } catch { }
    }

    public void CopyBild() {
        if (KopiereDatei(dateien[index])) MoveBild(1);
    }

    void UndoBild() {
        if (!kopiert.ContainsKey(dateien[index].FullName)) return;
        EntferneKopie(dateien[index]);
        UpdateStreifen();
        UpdateInfo();
        Speichern();
    }

    public void SetSortierung(string modus) {
        if (sortiertGerade) return;              // waehrend des Einlesens nicht nochmal starten (S doppelt gedrueckt)
        sortiertGerade = true;
        try { Sortiere(modus); } finally { sortiertGerade = false; }
    }

    void Sortiere(string modus) {
        if (modus == "datum") {
            Cursor = Cursors.WaitCursor;
            int n = 0;
            // ueber eine Kopie laufen: waehrend DoEvents darf nichts die Liste veraendern
            foreach (FileInfo f in new List<FileInfo>(dateien)) {
                ExifVon(f);
                if (++n % 25 == 0) {
                    Bild.Zeile2 = "Lese Aufnahmedaten … " + n + " von " + dateien.Count;
                    Bild.Refresh();
                    Application.DoEvents();
                    if (IsDisposed || !Visible) return;     // Fenster wurde inzwischen geschlossen
                }
            }
            Cursor = Cursors.Default;
        }
        string akt = dateien[index].FullName;           // erst jetzt: man darf waehrend des Einlesens weiterblaettern
        if (modus == "datum") {
            dateien.Sort(delegate(FileInfo a, FileInfo b) {
                int c = GetDatum(a).CompareTo(GetDatum(b));
                return c != 0 ? c : StringComparer.CurrentCultureIgnoreCase.Compare(a.FullName, b.FullName);
            });
        } else {
            dateien.Sort(delegate(FileInfo a, FileInfo b) { return StringComparer.CurrentCultureIgnoreCase.Compare(a.FullName, b.FullName); });
        }
        sortierung = modus;
        index = Math.Max(0, dateien.FindIndex(delegate(FileInfo x) { return x.FullName == akt; }));
        Einstellungen e = Speicher.LadeEinst();
        e.Sortierung = modus;
        Speicher.SpeichereEinst(e);
        ShowBild();
    }

    public void SwitchVollbild() {
        vollbild = !vollbild;
        WindowState = FormWindowState.Normal;
        FormBorderStyle = vollbild ? FormBorderStyle.None : FormBorderStyle.Sizable;
        WindowState = FormWindowState.Maximized;
        Bild.OverlaysAn = !vollbild;
        UpdateInfo();
    }
}
