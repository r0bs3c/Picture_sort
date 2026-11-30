# Picture_sort – Bilder-Kopierer

Ein kleines Programm, um viele Bilder zu sortieren, z. B. um die besten danach auszudrucken.

Du gehst deine Fotos einzeln und groß durch, auch aus allen Unterordnern. Mit einem Tastendruck kopierst du die guten in einen Zielordner. Die Originale werden dabei nie verändert oder verschoben.

## Download & Start

1. [`exe/BilderKopierer.exe`](exe/BilderKopierer.exe) herunterladen
2. Doppelklick, fertig. Es braucht keine Installation, nur Windows 10 oder 11.

> Windows SmartScreen meldet sich eventuell beim ersten Start, weil die exe nicht signiert ist. Klicke dann auf **Weitere Informationen → Trotzdem ausführen**.

## So funktioniert's

1. **Startbildschirm:** Wähle den **Quellordner** mit deinen Fotos und den **Zielordner** für die ausgewählten Bilder. Du kannst die Ordner auch einfach ins Fenster ziehen. Zuletzt benutzte Ordner stehen als Schnellauswahl bereit.
2. **Durchsehen:** Ein Bild nach dem anderen, groß angezeigt. Unten siehst du einen Filmstreifen mit den 5 vorherigen und den 5 nächsten Bildern.
3. **Speichern:** Gefällt dir ein Bild, drückst du **Enter** oder **↑**. Es wird in den Zielordner kopiert und bekommt einen grünen Haken.

Der Fortschritt wird automatisch gespeichert. Öffnest du denselben Quellordner später wieder, geht es genau dort weiter, wo du aufgehört hast.

## Profile

Für verschiedene Projekte (z. B. **Hochzeit**, **Reise nach Tansania**, **Bahamas**) kannst du Profile anlegen. Jedes Profil merkt sich seinen Quellordner, seinen Zielordner, die Sortierung und wie weit du gekommen bist.

- **+ Neues Profil** auf dem Startbildschirm: Name eingeben, dann die zwei Ordner wählen. Sind noch keine Profile da, werden die gerade gewählten Ordner zum ersten Profil.
- **Klick auf ein Profil** wechselt sofort dorthin.
- **Rechtsklick auf ein Profil**: umbenennen oder löschen. Beim Löschen bleiben deine Fotos und Kopien unverändert.
- Gibt es mehr Profile, als in die Zeile passen, findest du den Rest unter **„+N weitere ▾“**.
- Im Hauptfenster steht oben rechts, welches Profil gerade aktiv ist. **O** führt zurück zur Profilauswahl.

## Tastenkürzel

| Taste | Funktion |
|---|---|
| **←** / **→** | Vorheriges / nächstes Bild |
| **Enter** / **↑** | Bild speichern (in den Zielordner kopieren) |
| **↓** | Speichern rückgängig machen |
| **Zahl tippen** + Enter | Zu Bild Nr. X springen (oder auf die Bildnummer klicken) |
| **V** | Serie vergleichen |
| **F** / **F11** | Vollbild an/aus |
| **S** | Sortierung wechseln: nach Ordner ↔ nach Aufnahmedatum |
| **O** | Zurück zur Ordnerauswahl |
| **+** / **−** | Zoom |
| **0** | Zoom zurücksetzen |
| **Esc** | Vollbild verlassen bzw. Programm schließen |
| Touchpad: zwei Finger spreizen | Zoom |
| Touchpad: zwei Finger schieben | Im gezoomten Bild bewegen |

## Funktionen

- **Unterordner:** Alle Bilder in allen Unterordnern werden gefunden. Dateitypen: JPG, PNG, BMP, GIF, TIFF.
- **Richtige Drehung:** Hochkantfotos vom Handy werden anhand der EXIF-Daten richtig herum angezeigt.
- **Unschärfe-Warnung:** Verwackelte oder unscharfe Bilder werden markiert.
- **Serienvergleich:** Fast gleiche Fotos hintereinander, z. B. Serienaufnahmen, werden erkannt und im Filmstreifen mit einer gelben Linie verbunden. Mit **V** siehst du die ganze Serie nebeneinander, mit Schärfewert und ★ beim schärfsten Bild.
  - **1–9** oder Klick: Bild speichern bzw. wieder entfernen
  - **B**: das schärfste Bild speichern
  - **Enter**: weiter zum ersten Bild nach der Serie
- **Duplikate:** Identische Fotos in verschiedenen Ordnern werden erkannt, z. B. dasselbe Bild vom Handy und aus der Cloud. Ein bereits gespeichertes Duplikat wird nicht noch einmal kopiert.
- **Sofortiges Blättern:** Die nächsten Bilder werden im Hintergrund vorgeladen.
- **Gleiche Dateinamen:** Gibt es im Zielordner schon eine Datei mit demselben Namen, wird automatisch ein neuer Name vergeben. Es wird nie etwas überschrieben.
- **Dark/Light Mode:** Der Fensterrahmen folgt der Windows-Einstellung.

## Selbst bauen

Es wird nichts extra benötigt. Das Skript nutzt den C#-Compiler, der in Windows (.NET Framework 4.x) schon eingebaut ist:

```powershell
powershell -ExecutionPolicy Bypass -File exe\build.ps1
```

Das erzeugt `exe\app.ico` und `exe\BilderKopierer.exe` aus [`exe/BilderKopierer.cs`](exe/BilderKopierer.cs).

## Wo wird was gespeichert?

Einstellungen und Fortschritt liegen in `%APPDATA%\BilderKopierer`. Wer neu anfangen will, kann diesen Ordner einfach löschen.
