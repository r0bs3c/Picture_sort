# Baut BilderKopierer.exe mit dem in Windows eingebauten C#-Compiler (.NET Framework 4.x)
$ErrorActionPreference = 'Stop'
$hier = Split-Path -Parent $MyInvocation.MyCommand.Path
Add-Type -AssemblyName System.Drawing

# ---------- Icon zeichnen (mehrere Groessen, PNG-komprimiert in einer .ico) ----------
function New-IconPng([int]$s) {
    $b = New-Object System.Drawing.Bitmap($s, $s)
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'
    $r = New-Object System.Drawing.RectangleF(($s * 0.04), ($s * 0.04), ($s * 0.92), ($s * 0.92))
    $rad = $s * 0.22
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $rad * 2
    $p.AddArc($r.X, $r.Y, $d, $d, 180, 90); $p.AddArc($r.Right - $d, $r.Y, $d, $d, 270, 90)
    $p.AddArc($r.Right - $d, $r.Bottom - $d, $d, $d, 0, 90); $p.AddArc($r.X, $r.Bottom - $d, $d, $d, 90, 90); $p.CloseFigure()
    $lg = New-Object System.Drawing.Drawing2D.LinearGradientBrush($r, [System.Drawing.Color]::FromArgb(255, 70, 110, 230), [System.Drawing.Color]::FromArgb(255, 140, 70, 210), 60)
    $g.FillPath($lg, $p)
    $g.SetClip($p)
    # Berge + Sonne
    $weiss = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(235, 255, 255, 255))
    $hell  = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(150, 255, 255, 255))
    $g.FillEllipse((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 250, 205, 60))), ($s * 0.58), ($s * 0.18), ($s * 0.2), ($s * 0.2))
    $g.FillPolygon($hell, [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF(($s*0.35), ($s*0.96))), (New-Object System.Drawing.PointF(($s*0.68), ($s*0.42))), (New-Object System.Drawing.PointF(($s*1.05), ($s*0.96)))))
    $g.FillPolygon($weiss, [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF(($s*-0.05), ($s*0.96))), (New-Object System.Drawing.PointF(($s*0.33), ($s*0.36))), (New-Object System.Drawing.PointF(($s*0.75), ($s*0.96)))))
    $g.ResetClip()
    # gruener Haken-Kreis
    $k = $s * 0.40; $kx = $s * 0.56; $ky = $s * 0.56
    $g.FillEllipse((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))), ($kx - $s*0.03), ($ky - $s*0.03), ($k + $s*0.06), ($k + $s*0.06))
    $g.FillEllipse((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 40, 165, 80))), $kx, $ky, $k, $k)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [Math]::Max(1.5, $s * 0.055))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $cx = $kx + $k / 2; $cy = $ky + $k / 2; $rr = $k / 2
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF(($cx - $rr*0.45), $cy)), (New-Object System.Drawing.PointF(($cx - $rr*0.1), ($cy + $rr*0.38))), (New-Object System.Drawing.PointF(($cx + $rr*0.48), ($cy - $rr*0.35)))))
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
    return ,$ms.ToArray()
}

$groessen = @(256, 64, 48, 32, 16)
$pngs = @(); foreach ($s in $groessen) { $pngs += ,(New-IconPng $s) }
$ico = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ico)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$groessen.Count)
$offset = 6 + 16 * $groessen.Count
for ($i = 0; $i -lt $groessen.Count; $i++) {
    $s = $groessen[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $hier 'app.ico'), $ico.ToArray())

# ---------- kompilieren ----------
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /platform:anycpu `
    "/win32icon:$(Join-Path $hier 'app.ico')" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll `
    "/out:$(Join-Path $hier 'BilderKopierer.exe')" (Join-Path $hier 'BilderKopierer.cs')
if ($LASTEXITCODE -ne 0) { throw "Kompilieren fehlgeschlagen" }
"Fertig: $(Join-Path $hier 'BilderKopierer.exe')"
