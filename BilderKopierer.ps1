Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

# Ab diesem Schaerfe-Wert gilt ein Bild als scharf. Bei zu vielen/zu wenigen Warnungen anpassen.
$SCHAERFE_GRENZE = 100

# ---------------------------------------------------------------------------
#  Eigene Bausteine (C#):
#   KeyForm   = Fenster, das Pfeiltasten/Enter immer abfaengt
#   BildTools = Aufnahmedatum lesen, Schaerfe messen
#   ZoomBox   = Bildflaeche mit Touchpad-Zoom; zeichnet ALLE Bedienelemente
#               (Filmstreifen, Knoepfe, Infos) halbtransparent direkt ins Bild
# ---------------------------------------------------------------------------
if (-not ('ZoomBox' -as [type])) {
    Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

public class KeyForm : Form {
    public event KeyEventHandler HotKey;
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if (HotKey != null) {
            KeyEventArgs e = new KeyEventArgs(keyData);
            HotKey(this, e);
            if (e.Handled) return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

public static class BildTools {
    public static DateTime Aufnahmedatum(string pfad, DateTime fallback) {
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
        return fallback;
    }

    public static double Schaerfe(Image img) {
        int lang = 1000;
        double f = Math.Min(1.0, (double)lang / Math.Max(img.Width, img.Height));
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
}

public class ZoomBox : Control {
    Image img;
    Bitmap ambient;
    float zoom = 1f, offX = 0f, offY = 0f, startOffX, startOffY;
    Point down;
    bool mouseIsDown, dragging, downOnHit;
    DateTime lastClick = DateTime.MinValue;
    Image[] slotBild = new Image[11];
    int[] slotStatus = new int[11];            // 0 = kein Bild, 1 = normal, 2 = gespeichert
    List<RectangleF> hitR = new List<RectangleF>();
    List<string> hitN = new List<string>();
    string hover;
    bool overlays = true;

    Font fTitel = new Font("Segoe UI Semibold", 15f);
    Font fText  = new Font("Segoe UI", 10f);
    Font fPill  = new Font("Segoe UI Semibold", 10f);
    Font fSave  = new Font("Segoe UI Semibold", 12f);
    Font fHilfe = new Font("Segoe UI", 9f);

    static readonly Color Gelb  = Color.FromArgb(245, 200, 50);
    static readonly Color Gruen = Color.FromArgb(40, 165, 80);
    static readonly Color Glas  = Color.FromArgb(70, 255, 255, 255);

    public string Zeile1, Zeile2, Hinweis, SortText, LetzteAktion, Meldung;
    public Color HinweisFarbe = Color.Firebrick;
    public bool Gespeichert;

    public event EventHandler BildKlick;
    public event EventHandler Aktion;

    public ZoomBox() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    public Image Image {
        get { return img; }
        set { img = value; BaueAmbient(); ResetZoom(); }
    }

    public bool OverlaysAn { get { return overlays; } set { overlays = value; Clamp(); Invalidate(); } }
    public bool IstGezoomt { get { return zoom > 1.001f; } }

    public void SetSlot(int i, Image b, int status) { slotBild[i] = b; slotStatus[i] = status; }

    // Unscharfer, abgedunkelter Hintergrund aus dem Bild selbst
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

    // Bereich, in den das Bild eingepasst wird (unten Platz fuer den Filmstreifen)
    RectangleF Area() {
        float reserve = overlays ? 150f : 0f;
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

    void Refresh2() {
        Clamp();
        Cursor = IstGezoomt ? Cursors.SizeAll : Cursors.Hand;
        Invalidate();
    }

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

    // ---------------- Zeichnen ----------------
    static GraphicsPath Rund(RectangleF r, float rad) {
        GraphicsPath p = new GraphicsPath();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void Cover(Graphics g, Image im, RectangleF r) {
        float s = Math.Max(r.Width / im.Width, r.Height / im.Height);
        float w = im.Width * s, h = im.Height * s;
        g.DrawImage(im, r.X + (r.Width - w) / 2f, r.Y + (r.Height - h) / 2f, w, h);
    }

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
        Color f = fill;
        if (name != null && hover == name)
            f = Color.FromArgb(Math.Min(255, fill.A + 50), Math.Min(255, fill.R + 25), Math.Min(255, fill.G + 25), Math.Min(255, fill.B + 25));
        using (GraphicsPath p = Rund(r, h / 2f))
        using (SolidBrush b = new SolidBrush(f)) g.FillPath(b, p);
        g.DrawString(text, font, Brushes.White, x + 15, y + (h - ts.Height) / 2f);
        if (name != null) Hit(r, name);
        return w;
    }

    void Haken(Graphics g, float cx, float cy, float r) {
        using (SolidBrush b = new SolidBrush(Gruen)) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
        using (Pen p = new Pen(Color.White, 2f)) {
            p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            g.DrawLines(p, new PointF[] { new PointF(cx - r * 0.45f, cy), new PointF(cx - r * 0.1f, cy + r * 0.38f), new PointF(cx + r * 0.48f, cy - r * 0.35f) });
        }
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

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        int W = ClientSize.Width, H = ClientSize.Height;
        g.Clear(BackColor);

        if (ambient != null) {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            Cover(g, ambient, new RectangleF(0, 0, W, H));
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
        hitR.Clear(); hitN.Clear();

        // kurze Meldung oben in der Mitte (z.B. "Weiter bei Bild 143")
        if (!string.IsNullOrEmpty(Meldung))
            Pill(g, Meldung, fSave, W / 2f, overlays ? 74 : 18, Color.FromArgb(215, 30, 30, 30), null, 2);

        if (!overlays) {
            // Vollbild: nur ein kleines Schild oben links
            if (!string.IsNullOrEmpty(Zeile1))
                Pill(g, Zeile1 + (Gespeichert ? "    ✓ Gespeichert" : ""), fPill, 18, 18,
                     Gespeichert ? Color.FromArgb(210, Gruen) : Color.FromArgb(140, 0, 0, 0), null, 0);
            if (!string.IsNullOrEmpty(Hinweis)) Pill(g, Hinweis, fPill, W - 18, 18, Color.FromArgb(220, HinweisFarbe), null, 1);
            return;
        }

        // --- oben: Verlauf + Infos + Knoepfe ---
        using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(0, -1, W, 122),
               Color.FromArgb(185, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
            g.FillRectangle(lg, 0, 0, W, 120);
        if (!string.IsNullOrEmpty(Zeile1)) {
            // Nummer anklicken = zu Nummer springen
            SizeF z1 = g.MeasureString(Zeile1, fTitel);
            using (SolidBrush b = new SolidBrush(hover == "goto" ? Gelb : Color.White)) g.DrawString(Zeile1, fTitel, b, 24, 16);
            Hit(new RectangleF(18, 12, z1.Width + 12, z1.Height + 8), "goto");
        }
        if (!string.IsNullOrEmpty(Zeile2))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(215, 215, 215))) g.DrawString(Zeile2, fText, b, 26, 48);

        float rx = W - 20;
        rx -= Pill(g, "Vollbild   F", fPill, rx, 20, Glas, "voll", 1) + 10;
        if (!string.IsNullOrEmpty(SortText)) rx -= Pill(g, SortText, fPill, rx, 20, Glas, "sort", 1) + 10;
        rx -= Pill(g, "Springen   G", fPill, rx, 20, Glas, "goto", 1) + 10;
        if (!string.IsNullOrEmpty(Hinweis)) Pill(g, Hinweis, fPill, rx, 20, Color.FromArgb(225, HinweisFarbe), null, 1);

        // --- unten: Verlauf + Filmstreifen ---
        float gh = 260;
        using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(0, H - gh - 1, W, gh + 2),
               Color.FromArgb(0, 0, 0, 0), Color.FromArgb(220, 0, 0, 0), 90f))
            g.FillRectangle(lg, 0, H - gh, W, gh);

        int n = 11; float gap = 10f;
        float sw = Math.Max(24f, Math.Min(118f, (W - 140f) / n - gap));
        float sh = sw * 0.68f;
        float total = n * sw + (n - 1) * gap;
        float x0 = (W - total) / 2f;
        float sy = H - sh - 34;

        for (int i = 0; i < n; i++) {
            if (slotStatus[i] == 0) continue;
            bool cur = (i == 5);
            RectangleF r = new RectangleF(x0 + i * (sw + gap), sy, sw, sh);
            if (cur) { r.Inflate(7, 7); r.Offset(0, -6); }
            string name = cur ? null : "slot:" + (i - 5);
            using (GraphicsPath p = Rund(r, 9)) {
                g.SetClip(p);
                if (slotBild[i] != null) Cover(g, slotBild[i], r);
                else using (SolidBrush b = new SolidBrush(Color.FromArgb(60, 60, 60))) g.FillRectangle(b, r);
                if (!cur && hover != name)
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(95, 0, 0, 0))) g.FillRectangle(b, r);
                g.ResetClip();
                if (cur) using (Pen pn = new Pen(Gelb, 3f)) g.DrawPath(pn, p);
                else using (Pen pn = new Pen(Color.FromArgb(hover == name ? 200 : 55, 255, 255, 255), 1.5f)) g.DrawPath(pn, p);
            }
            if (slotStatus[i] == 2) Haken(g, r.Right - 13, r.Top + 13, 9);
            if (name != null) Hit(r, name);
        }

        // Speichern-Knopf ueber dem Streifen
        string st = Gespeichert ? "✓  Gespeichert    ·    ↓ rückgängig" : "Speichern   ↵";
        Pill(g, st, fSave, W / 2f, sy - 64, Gespeichert ? Color.FromArgb(200, 25, 105, 50) : Color.FromArgb(235, Gruen),
             Gespeichert ? "undo" : "save", 2);

        string hilfe = "← →  blättern      ↵ / ↑  speichern      ↓  rückgängig      G  Springen      F  Vollbild      S  Sortierung      Zwei Finger spreizen  Zoom      0  Zoom zurück";
        SizeF hs = g.MeasureString(hilfe, fHilfe);
        using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 255, 255, 255))) g.DrawString(hilfe, fHilfe, b, (W - hs.Width) / 2f, H - 24);

        // Pfeile links/rechts in der Bildmitte
        RectangleF ar = Area();
        float my = ar.Y + ar.Height / 2f;
        if (slotStatus[4] != 0) Pfeil(g, 46, my, true, "prev");
        if (slotStatus[6] != 0) Pfeil(g, W - 46, my, false, "next");
    }

    // ---------------- Eingabe ----------------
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
            Cursor = (h != null || !IstGezoomt) ? Cursors.Hand : Cursors.SizeAll;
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
                // Doppeltipp speichert nicht zweimal
                lastClick = DateTime.Now;
                if (BildKlick != null) BildKlick(this, EventArgs.Empty);
            }
        }
        dragging = false;
        Invalidate();
    }
}
"@
}

# ---------------------------------------------------------------------------
#  Einstellungen / Fortschritt  (liegen in %APPDATA%\BilderKopierer)
# ---------------------------------------------------------------------------
$appOrdner = Join-Path $env:APPDATA 'BilderKopierer'
New-Item -ItemType Directory -Force -Path $appOrdner | Out-Null
$einstDatei = Join-Path $appOrdner 'einstellungen.json'
$einst = $null
if (Test-Path -LiteralPath $einstDatei) {
    try { $einst = Get-Content -LiteralPath $einstDatei -Raw -Encoding UTF8 | ConvertFrom-Json } catch { }
}
$script:sortierung = if ($einst.sortierung -eq 'datum') { 'datum' } else { 'ordner' }

function Select-Folder($text, $vorschlag) {
    $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
    $dlg.Description = $text
    if ($vorschlag -and (Test-Path -LiteralPath $vorschlag)) { $dlg.SelectedPath = $vorschlag }
    if ($dlg.ShowDialog() -eq 'OK') { return $dlg.SelectedPath }
    return $null
}

$quelle = Select-Folder "Ordner mit den Bildern auswaehlen (Unterordner werden mit durchsucht)" $einst.quelle
if (-not $quelle) { exit }
$ziel = Select-Folder "Zielordner fuer die Kopien auswaehlen" $einst.ziel
if (-not $ziel) { exit }

function Save-Einstellungen {
    try {
        @{ quelle = $quelle; ziel = $ziel; sortierung = $script:sortierung } |
            ConvertTo-Json | Set-Content -LiteralPath $einstDatei -Encoding UTF8
    } catch { }
}
Save-Einstellungen

# Fortschritt haengt nur am Bilderordner (nicht am Zielordner)
$md5 = [System.Security.Cryptography.MD5]::Create()
function Get-Schluessel($text) { -join ($md5.ComputeHash([Text.Encoding]::UTF8.GetBytes($text.TrimEnd('\').ToLower())) | ForEach-Object { $_.ToString('x2') }) }
$fortschrittDatei = Join-Path $appOrdner "fortschritt_$(Get-Schluessel $quelle).json"
# Aeltere Versionen speicherten pro Quelle+Ziel -> uebernehmen, falls vorhanden
if (-not (Test-Path -LiteralPath $fortschrittDatei)) {
    $alt = Get-ChildItem -LiteralPath $appOrdner -Filter 'fortschritt_*.json' -ErrorAction SilentlyContinue |
        Where-Object { try { ((Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json).quelle).TrimEnd('\') -eq $quelle.TrimEnd('\') } catch { $false } } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($alt) { Copy-Item -LiteralPath $alt.FullName -Destination $fortschrittDatei }
}

$endungen = @('.jpg', '.jpeg', '.png', '.bmp', '.gif', '.tif', '.tiff')
$script:dateien = @(Get-ChildItem -LiteralPath $quelle -File -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $endungen -contains $_.Extension.ToLower() -and -not $_.FullName.StartsWith($ziel) } |
    Sort-Object FullName)

if ($script:dateien.Count -eq 0) {
    [System.Windows.Forms.MessageBox]::Show("Keine Bilder gefunden in:`n$quelle") | Out-Null
    exit
}

# Achtung: PowerShell unterscheidet bei Variablen NICHT zwischen Gross/Klein -> eindeutige Namen!
$script:index = 0
$script:kopiert = @{}       # Quellpfad -> Zielpfad
$script:thumbs = @{}        # Quellpfad -> kleines Vorschaubild
$script:datum = @{}         # Quellpfad -> Aufnahmedatum
$script:schaerfe = @{}      # Quellpfad -> Schaerfewert
$script:aktuellesBild = $null
$script:vollbild = $false
$ANZAHL_NEBEN = 5           # Bilder davor / danach im Filmstreifen
$PUNKT = [char]0x00B7
$AE = [char]0x00E4

# --- Bereits gespeicherte Bilder erkennen ---
$letztes = $null
if (Test-Path -LiteralPath $fortschrittDatei) {
    try {
        $fd = Get-Content -LiteralPath $fortschrittDatei -Raw -Encoding UTF8 | ConvertFrom-Json
        $letztes = $fd.letztes
        if ($fd.kopiert) {
            foreach ($p in $fd.kopiert.PSObject.Properties) {
                if (Test-Path -LiteralPath $p.Value) { $script:kopiert[$p.Name] = $p.Value }
            }
        }
    } catch { }
}
$imZiel = @{}
Get-ChildItem -LiteralPath $ziel -File -ErrorAction SilentlyContinue | ForEach-Object { $imZiel[$_.Name.ToLower()] = $_ }
foreach ($f in $script:dateien) {
    if ($script:kopiert.ContainsKey($f.FullName)) { continue }
    $t = $imZiel[$f.Name.ToLower()]
    if ($t -and $t.Length -eq $f.Length) { $script:kopiert[$f.FullName] = $t.FullName }
}

# --- Automatisch dort weitermachen, wo du aufgehoert hast ---
$script:startMeldung = $null
if ($letztes) {
    for ($i = 0; $i -lt $script:dateien.Count; $i++) {
        if ($script:dateien[$i].FullName -eq $letztes) { $script:index = $i; break }
    }
    if ($script:index -gt 0) {
        $script:startMeldung = "Weiter bei Bild $($script:index + 1)    $([char]0x00B7)    G = zu Nummer springen"
    }
}

function Save-Fortschritt {
    try {
        @{
            quelle  = $quelle
            ziel    = $ziel
            letztes = $script:dateien[$script:index].FullName
            kopiert = $script:kopiert
        } | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $fortschrittDatei -Encoding UTF8
    } catch { }
}

$farbeRot    = [System.Drawing.Color]::FromArgb(205, 50, 40)
$farbeOrange = [System.Drawing.Color]::FromArgb(220, 125, 20)

# ---------- Bilder laden ----------
function Set-Ausrichtung($img, $orig) {
    if ($orig.PropertyIdList -contains 0x0112) {
        switch ($orig.GetPropertyItem(0x0112).Value[0]) {
            3 { $img.RotateFlip('Rotate180FlipNone') }
            6 { $img.RotateFlip('Rotate90FlipNone') }
            8 { $img.RotateFlip('Rotate270FlipNone') }
        }
    }
}

function Get-Datum($f) {
    if (-not $script:datum.ContainsKey($f.FullName)) {
        $script:datum[$f.FullName] = [BildTools]::Aufnahmedatum($f.FullName, $f.LastWriteTime)
    }
    return $script:datum[$f.FullName]
}

function Get-Thumb($pfad) {
    if ($script:thumbs.ContainsKey($pfad)) { return $script:thumbs[$pfad] }
    $thumb = $null
    try {
        $fs = [System.IO.File]::OpenRead($pfad)
        $img = [System.Drawing.Image]::FromStream($fs, $false, $false)
        $r = [Math]::Min(240 / $img.Width, 160 / $img.Height)
        $w = [Math]::Max(1, [int]($img.Width * $r)); $h = [Math]::Max(1, [int]($img.Height * $r))
        $thumb = $img.GetThumbnailImage($w, $h, $null, [IntPtr]::Zero)
        Set-Ausrichtung $thumb $img
        $img.Dispose(); $fs.Dispose()
    } catch { }
    $script:thumbs[$pfad] = $thumb
    return $thumb
}

function Clear-AlteThumbs {
    $behalten = @{}
    $von = [Math]::Max(0, $script:index - 20)
    $bis = [Math]::Min($script:dateien.Count - 1, $script:index + 20)
    for ($i = $von; $i -le $bis; $i++) { $behalten[$script:dateien[$i].FullName] = $true }
    foreach ($k in @($script:thumbs.Keys)) {
        if (-not $behalten.ContainsKey($k)) {
            if ($script:thumbs[$k]) { $script:thumbs[$k].Dispose() }
            $script:thumbs.Remove($k)
        }
    }
}

# ---------- Fenster ----------
$form = New-Object KeyForm
$form.Text = "Bilder-Kopierer"
$form.Size = New-Object System.Drawing.Size(1300, 900)
$form.StartPosition = 'CenterScreen'
$form.WindowState = 'Maximized'
$form.BackColor = [System.Drawing.Color]::Black

$bild = New-Object ZoomBox
$bild.Dock = 'Fill'
$bild.BackColor = [System.Drawing.Color]::FromArgb(18, 18, 18)
$form.Controls.Add($bild)

# ---------- Logik ----------
function Show-Bild {
    $f = $script:dateien[$script:index]
    $bild.Image = $null
    if ($script:aktuellesBild) { $script:aktuellesBild.Dispose(); $script:aktuellesBild = $null }
    try {
        $bytes = [System.IO.File]::ReadAllBytes($f.FullName)
        $ms = New-Object System.IO.MemoryStream(,$bytes)
        $img = [System.Drawing.Image]::FromStream($ms)
        Set-Ausrichtung $img $img
        $script:aktuellesBild = $img
        $bild.Image = $img
        if (-not $script:schaerfe.ContainsKey($f.FullName)) {
            try { $script:schaerfe[$f.FullName] = [BildTools]::Schaerfe($img) } catch { }
        }
    } catch { }
    Update-Streifen
    Update-Info
}

function Update-Streifen {
    for ($k = 0; $k -le 2 * $ANZAHL_NEBEN; $k++) {
        $i = $script:index + $k - $ANZAHL_NEBEN
        if ($i -lt 0 -or $i -ge $script:dateien.Count) { $bild.SetSlot($k, $null, 0); continue }
        $pfad = $script:dateien[$i].FullName
        $status = if ($script:kopiert.ContainsKey($pfad)) { 2 } else { 1 }
        $bild.SetSlot($k, (Get-Thumb $pfad), $status)
    }
    Clear-AlteThumbs
    $bild.Invalidate()
}

function Update-Info {
    $f = $script:dateien[$script:index]
    $rel = $f.FullName.Substring($quelle.Length).TrimStart('\')
    $datumText = (Get-Datum $f).ToString('dd.MM.yyyy  HH:mm')
    $gespeichert = $script:kopiert.ContainsKey($f.FullName)

    $schaerfeText = ""
    $bild.Hinweis = $null
    if ($script:schaerfe.ContainsKey($f.FullName)) {
        $s = [int]$script:schaerfe[$f.FullName]
        $schaerfeText = "Sch$($AE)rfe $s"
        if ($s -lt $SCHAERFE_GRENZE / 2) { $bild.Hinweis = "Unscharf  ($s)";        $bild.HinweisFarbe = $farbeRot }
        elseif ($s -lt $SCHAERFE_GRENZE) { $bild.Hinweis = "Evtl. unscharf  ($s)";  $bild.HinweisFarbe = $farbeOrange }
    }

    $bild.Zeile1 = "$($script:index + 1) / $($script:dateien.Count)    $PUNKT    $datumText"
    $bild.Zeile2 = if ($schaerfeText) { "$rel    $PUNKT    $schaerfeText" } else { $rel }
    $bild.Gespeichert = $gespeichert
    $bild.SortText = if ($script:sortierung -eq 'datum') { "Sortiert: Datum   S" } else { "Sortiert: Ordner   S" }
    $bild.Invalidate()
    $form.Text = "Bilder-Kopierer  |  $($script:kopiert.Count) gespeichert in $ziel"
}

function Move-Bild($schritt) {
    $neu = $script:index + $schritt
    if ($neu -lt 0) { return }
    if ($neu -ge $script:dateien.Count) {
        Save-Fortschritt
        [System.Windows.Forms.MessageBox]::Show("Fertig! Das war das letzte Bild.`n$($script:kopiert.Count) Bilder gespeichert.") | Out-Null
        return
    }
    $script:index = $neu
    Show-Bild
    Save-Fortschritt
}

function Copy-Bild {
    $f = $script:dateien[$script:index]
    if (-not $script:kopiert.ContainsKey($f.FullName)) {
        $basis = [System.IO.Path]::GetFileNameWithoutExtension($f.Name)
        $dest = Join-Path $ziel $f.Name
        $n = 1
        while (Test-Path -LiteralPath $dest) {
            $dest = Join-Path $ziel ("{0}_{1}{2}" -f $basis, $n, $f.Extension)
            $n++
        }
        try {
            Copy-Item -LiteralPath $f.FullName -Destination $dest
            $script:kopiert[$f.FullName] = $dest
        } catch {
            [System.Windows.Forms.MessageBox]::Show("Fehler beim Kopieren:`n$($_.Exception.Message)") | Out-Null
            return
        }
    }
    Move-Bild 1
}

function Undo-Bild {
    # Entfernt nur die KOPIE im Zielordner - das Original bleibt immer unangetastet
    $f = $script:dateien[$script:index]
    if ($script:kopiert.ContainsKey($f.FullName)) {
        Remove-Item -LiteralPath $script:kopiert[$f.FullName] -ErrorAction SilentlyContinue
        $script:kopiert.Remove($f.FullName)
        Update-Streifen
        Update-Info
        Save-Fortschritt
    }
}

function Set-Sortierung($modus) {
    $aktuell = $script:dateien[$script:index].FullName
    if ($modus -eq 'datum') {
        $form.Cursor = 'WaitCursor'
        $n = 0
        foreach ($f in $script:dateien) {
            [void](Get-Datum $f)
            $n++
            if ($n % 25 -eq 0) {
                $bild.Zeile2 = "Lese Aufnahmedaten ... $n von $($script:dateien.Count)"
                $bild.Refresh()
                [System.Windows.Forms.Application]::DoEvents()
            }
        }
        $form.Cursor = 'Default'
        $script:dateien = @($script:dateien | Sort-Object @{ Expression = { $script:datum[$_.FullName] } }, FullName)
    } else {
        $script:dateien = @($script:dateien | Sort-Object FullName)
    }
    $script:sortierung = $modus
    for ($i = 0; $i -lt $script:dateien.Count; $i++) {
        if ($script:dateien[$i].FullName -eq $aktuell) { $script:index = $i; break }
    }
    Save-Einstellungen
    Show-Bild
}

function Show-Sprung {
    # Kleines Fenster: Bildnummer eingeben -> dorthin springen
    $anzahl = $script:dateien.Count
    $d = New-Object System.Windows.Forms.Form
    $d.Text = "Zu Bild springen"
    $d.FormBorderStyle = 'FixedDialog'
    $d.MaximizeBox = $false; $d.MinimizeBox = $false; $d.ShowInTaskbar = $false
    $d.StartPosition = 'CenterParent'
    $d.ClientSize = New-Object System.Drawing.Size(330, 120)
    $d.Font = New-Object System.Drawing.Font("Segoe UI", 11)

    $l = New-Object System.Windows.Forms.Label
    $l.Text = "Bildnummer (1 - $anzahl):"
    $l.Location = New-Object System.Drawing.Point(16, 16); $l.AutoSize = $true
    $tb = New-Object System.Windows.Forms.TextBox
    $tb.Location = New-Object System.Drawing.Point(18, 46); $tb.Width = 120
    $tb.Text = [string]($script:index + 1)
    $ok = New-Object System.Windows.Forms.Button
    $ok.Text = "Springen"; $ok.DialogResult = 'OK'
    $ok.Location = New-Object System.Drawing.Point(150, 44); $ok.Size = New-Object System.Drawing.Size(80, 32)
    $ab = New-Object System.Windows.Forms.Button
    $ab.Text = "Abbrechen"; $ab.DialogResult = 'Cancel'
    $ab.Location = New-Object System.Drawing.Point(236, 44); $ab.Size = New-Object System.Drawing.Size(80, 32)
    $hinweis = New-Object System.Windows.Forms.Label
    $hinweis.Text = "Jetzt bei Bild $($script:index + 1)"
    $hinweis.ForeColor = [System.Drawing.Color]::Gray
    $hinweis.Location = New-Object System.Drawing.Point(16, 86); $hinweis.AutoSize = $true
    $d.Controls.AddRange(@($l, $tb, $ok, $ab, $hinweis))
    $d.AcceptButton = $ok; $d.CancelButton = $ab
    $d.Add_Shown({ $tb.SelectAll(); $tb.Focus() })

    if ($d.ShowDialog($form) -eq 'OK') {
        $nr = 0
        if ([int]::TryParse($tb.Text.Trim(), [ref]$nr)) {
            $nr = [Math]::Max(1, [Math]::Min($anzahl, $nr))
            if ($nr - 1 -ne $script:index) { Move-Bild ($nr - 1 - $script:index) }
        }
    }
    $d.Dispose()
}

function Switch-Sortierung {
    if ($script:sortierung -eq 'datum') { Set-Sortierung 'ordner' } else { Set-Sortierung 'datum' }
}

function Switch-Vollbild {
    $script:vollbild = -not $script:vollbild
    if ($script:vollbild) {
        $form.WindowState = 'Normal'
        $form.FormBorderStyle = 'None'
        $form.WindowState = 'Maximized'
    } else {
        $form.FormBorderStyle = 'Sizable'
        $form.WindowState = 'Normal'
        $form.WindowState = 'Maximized'
    }
    $bild.OverlaysAn = -not $script:vollbild
    Update-Info
}

$bild.Add_BildKlick({ Copy-Bild })
$bild.Add_Aktion({
    param($s, $e)
    $a = $s.LetzteAktion
    if ($a -like 'slot:*') { Move-Bild ([int]$a.Substring(5)); return }
    switch ($a) {
        'save' { Copy-Bild }
        'undo' { Undo-Bild }
        'prev' { Move-Bild -1 }
        'next' { Move-Bild 1 }
        'sort' { Switch-Sortierung }
        'voll' { Switch-Vollbild }
        'goto' { Show-Sprung }
    }
})

$form.Add_HotKey({
    param($s, $e)
    switch ($e.KeyCode) {
        'Right'    { Move-Bild 1;  $e.Handled = $true }
        'Left'     { Move-Bild -1; $e.Handled = $true }
        'Up'       { Copy-Bild;    $e.Handled = $true }
        'Return'   { Copy-Bild;    $e.Handled = $true }
        'Down'     { Undo-Bild;    $e.Handled = $true }
        'F'        { Switch-Vollbild;   $e.Handled = $true }
        'F11'      { Switch-Vollbild;   $e.Handled = $true }
        'S'        { Switch-Sortierung; $e.Handled = $true }
        'G'        { Show-Sprung;       $e.Handled = $true }
        'D0'       { $bild.ResetZoom(); $e.Handled = $true }
        'NumPad0'  { $bild.ResetZoom(); $e.Handled = $true }
        'Oemplus'  { $bild.ZoomMitte(1.25); $e.Handled = $true }
        'Add'      { $bild.ZoomMitte(1.25); $e.Handled = $true }
        'OemMinus' { $bild.ZoomMitte(0.8);  $e.Handled = $true }
        'Subtract' { $bild.ZoomMitte(0.8);  $e.Handled = $true }
        'Escape'   { if ($script:vollbild) { Switch-Vollbild } else { $form.Close() }; $e.Handled = $true }
    }
})

$form.Add_FormClosing({ Save-Fortschritt })
$form.Add_Shown({
    if ($script:sortierung -eq 'datum') { Set-Sortierung 'datum' } else { Show-Bild }
    if ($script:startMeldung) {
        # "Weiter bei Bild X" fuer 5 Sekunden einblenden
        $bild.Meldung = $script:startMeldung
        $bild.Invalidate()
        $script:meldungTimer = New-Object System.Windows.Forms.Timer
        $script:meldungTimer.Interval = 5000
        $script:meldungTimer.Add_Tick({ $script:meldungTimer.Stop(); $bild.Meldung = $null; $bild.Invalidate() })
        $script:meldungTimer.Start()
    }
})
[void]$form.ShowDialog()
