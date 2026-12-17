# LogViewer

<img src="docs/icon.png" width="64" align="right" />

WPF-Logviewer (.NET 10) für einen Ordner mit Logdateien mehrerer PCs. Er läuft im Infobereich (Tray) weiter, wenn das Fenster geschlossen wird.

- Mehrere Dateien und PCs gleichzeitig, nach Zeit zusammengeführt, PCs farbig markiert
- Logformate frei konfigurierbar über [`LogFormats.json`](docs/LogFormats.md), ohne die Logs oder die schreibenden Programme zu ändern
- Spaltenfilter wie in Excel: Trichter-Button in jedem Spaltenkopf, Werte anhaken oder „enthält …“, aktive Filter als Chips
- Filter nach Level, Text (optional Regex) und Zeitraum: Schnellauswahl oder eigener Bereich mit Kalender und Uhrzeit, „Ab hier / Bis hier“ per Rechtsklick
- Zeilen nach PC einfärben (spart die PC-Spalte) oder klassisch nach Level
- Globale Suche über **alle** Dateien im Ordner, auch nicht geladene
- Kopieren: Zeilen (Rohtext), Tabelle für Excel, Nachricht, einzelne Zellen und Detailwerte
- Live-Nachladen neuer Zeilen, Auto-Scroll
- Schnell auch bei Dateien mit 10 MB und mehr (Hintergrund-Parsing, Cache, virtualisierte Tabelle)

## Starten

```powershell
dotnet build LogViewer.slnx
dotnet test LogViewer.slnx

# Beispiel-Logs erzeugen (5 PCs, 2 Formate, je Datei ca. 10 MB – zusammen ~170 MB)
src\LogViewer\bin\Debug\net10.0-windows\LogViewer.exe --generate-samples src\LogViewer\SampleLogs

# Mit Ordner starten
src\LogViewer\bin\Debug\net10.0-windows\LogViewer.exe src\LogViewer\SampleLogs
```

| Argument | Wirkung |
|---|---|
| *(Ordnerpfad)* | Ordner öffnen. Läuft der LogViewer schon, übernimmt die laufende Instanz |
| `--tray` | Ohne Fenster im Tray starten |
| `--generate-samples [Ordner]` | Beispiel-Logs erzeugen und beenden |

Fenster schließen → der LogViewer läuft im Tray weiter, **Beenden** im Tray-Menü.

**Autostart:** Verknüpfung auf `LogViewer.exe` in den Autostart-Ordner legen (`Win+R` → `shell:startup`), als Ziel `"…\LogViewer.exe" --tray` – optional mit Ordnerpfad dahinter.

## Tastenkürzel

| Taste | Aktion |
|---|---|
| Strg+O | Ordner öffnen |
| F5 | Ordner und LogFormats.json neu laden |
| Strg+F | Angezeigte Logs filtern |
| Strg+Umschalt+F | In allen Logs suchen (Enter startet) |
| Esc | Suche leeren |
| Strg+C | Markierte Zeilen als Rohtext kopieren |
| Strg+Umschalt+C | Markierte Zeilen als Tabelle (für Excel) |
| F6 / Strg+B | Details / Dateiliste ein-/ausblenden |
| Strg+Mausrad, Strg +/−/0 | Schriftgröße |
| Leertaste (Dateiliste) | Markierte Dateien an-/abhaken |

Rechtsklick auf die Tabelle: Kopieroptionen und **Spalten …** (ein-/ausblenden). Spaltenbreiten und -reihenfolge werden gespeichert.

## Versionierung

[Nerdbank.GitVersioning](https://github.com/dotnet/Nerdbank.GitVersioning) (eingebunden in `Directory.Build.props`) bildet die Version aus `version.json` und der Git-Historie:
`version.json` legt Major/Minor fest (`"1.0"`), die dritte Stelle zählt jeder Commit hoch (z. B. `1.0.14`), die Commit-Kennung steht in der Informationsversion (`1.0.14+3f2a1b9c`).
Angezeigt wird sie unten rechts in der Statusleiste, im Tray-Tooltip und in Fehlermeldungen.

- Neue Minor-/Major-Version: `"version"` in `version.json` anpassen (oder `nbgv prepare-release`)
- Öffentliche Versionen (ohne `-g<commit>`-Suffix im Paketnamen) entstehen auf `main`/`master` und auf Tags `v1.2`
- Ohne Git-Repository bzw. ohne Commit gibt es nur `1.0.0`

## Dokumentation

- [LogFormats.json – Formate konfigurieren](docs/LogFormats.md)
- [Architektur](docs/Architecture.md)

Einstellungen: `%LocalAppData%\LogViewer\settings.json`
