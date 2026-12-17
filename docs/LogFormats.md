# LogFormats.json

Beschreibt, wie der LogViewer die Logdateien eines Ordners liest. Die Logdateien und die Programme, die sie schreiben, bleiben unverändert.

## Wo wird gesucht?

1. `LogFormats.json` im geöffneten Log-Ordner
2. sonst die mitgelieferte `LogFormats.json` neben `LogViewer.exe`

Nach einer Änderung: **F5** (Ordner neu laden).

## Beispiel

```jsonc
{
  // Kommentare (// und /* */) und Kommas am Listenende sind erlaubt.
  "formats": [
    {
      "name": "App-Log",
      "type": "Delimited",
      "filePatterns": [ "*_app_*.log" ],
      "encoding": "utf-8",
      "delimiter": "|",
      "columns": [ "Timestamp", "Level", "Thread", "Source", "Message" ],
      "timestampFormat": "yyyy-MM-dd HH:mm:ss.fff",
      "levels": { "INF": "Information", "WRN": "Warning", "ERR": "Error", "FTL": "Critical" },
      "multiline": "AppendToException",
      "machinePattern": "^(?<machine>[^_]+)_"
    },
    {
      "name": "Scanner",
      "type": "Delimited",
      "filePatterns": [ "*_scanner_*.log" ],
      "encoding": "windows-1252",
      "delimiter": " | ",
      "columns": [ "Timestamp", "Level", "Station", "Barcode", "Message" ],
      "timestampFormat": "dd.MM.yyyy HH:mm:ss",
      "levels": { "I": "Information", "W": "Warning", "F": "Error" },
      "multiline": "AppendToMessage"
    }
  ]
}
```

## Felder

| Feld | Pflicht | Default | Bedeutung |
|---|---|---|---|
| `name` | ja | – | Anzeigename, eindeutig |
| `type` | nein | `Delimited` | `Delimited` (Trennzeichen). `JsonLines` ist vorgesehen, aber noch nicht umgesetzt |
| `filePatterns` | ja | – | Dateinamensmuster mit `*` und `?`, Groß-/Kleinschreibung egal. **Das erste passende Format in der Liste gewinnt.** Spezielle Formate gehören deshalb nach oben, ein allgemeines `*.log` nach unten |
| `encoding` | nein | `utf-8` | z. B. `utf-8`, `windows-1252`, `iso-8859-1`. Ein BOM in der Datei hat Vorrang |
| `delimiter` | nein | `\|` | Trennzeichen, auch mehrere Zeichen (z. B. `" \| "`) |
| `columns` | ja | – | Spalten in der Reihenfolge der Datei, siehe unten |
| `timestampFormat` | ja | – | .NET-Datumsformat, z. B. `yyyy-MM-dd HH:mm:ss.fff` |
| `levels` | nein | – | Rohwert → Level. Ergänzt die eingebauten Zuordnungen |
| `multiline` | nein | `AppendToMessage` | Umgang mit Folgezeilen, siehe unten |
| `machinePattern` | nein | Teil vor dem ersten `_` | Regex auf den Dateinamen mit Gruppe `machine` |

### Spalten

Feste Namen werden typisierte Felder des Eintrags:

`Timestamp` (Pflicht), `Message` (Pflicht), `Level`, `Source`, `Thread`, `Logger`, `Exception`

- Alle anderen Namen (z. B. `Station`, `Barcode`, `User`) werden **Zusatzspalten** und erscheinen automatisch als eigene Tabellenspalten.
- `_` überspringt eine Spalte.
- Die **letzte Spalte erhält den Rest der Zeile**, deshalb darf die Nachricht selbst `|` enthalten.
- Hat eine Zeile weniger Felder, bleiben die fehlenden leer.

### Level

Eingebaut (ohne Groß-/Kleinschreibung):

| Level | Rohwerte |
|---|---|
| Trace | `TRC`, `TRACE`, `VRB`, `VERBOSE` |
| Debug | `DBG`, `DEBUG` |
| Information | `INF`, `INFO`, `INFORMATION` |
| Warning | `WRN`, `WARN`, `WARNING` |
| Error | `ERR`, `ERROR` |
| Critical | `FTL`, `FATAL`, `CRT`, `CRIT`, `CRITICAL` |

Alles andere wird `Unknown` (Filter „?“). Erlaubte Zielwerte in `levels`: `Unknown, Trace, Debug, Information, Warning, Error, Critical`.

### Mehrzeilige Einträge

Eine Zeile beginnt einen neuen Eintrag, wenn ihre `Timestamp`-Spalte ein gültiges Datum enthält. Alle anderen Zeilen (Stacktraces, Rohdaten, Leerzeilen dazwischen) sind Folgezeilen:

| Wert | Wirkung |
|---|---|
| `AppendToMessage` | Folgezeilen werden an die Nachricht angehängt |
| `AppendToException` | Folgezeilen landen im Feld Exception (Tab „Exception“) |
| `Ignore` | Folgezeilen werden verworfen |

Text vor dem ersten Eintrag einer Datei geht nicht verloren, sondern erscheint als eigener Eintrag mit Level `Unknown`.

### PC-Name

Standardmäßig der Teil des Dateinamens vor dem ersten `_`:
`PC101_app_2026-12-17.log` → `PC101`. Für andere Namensschemata `machinePattern` setzen, z. B. für `app-2026-12-17-PC7.log`:

```json
"machinePattern": "-(?<machine>[A-Z0-9]+)\\.log$"
```

## Fehlermeldungen

Die Datei wird beim Öffnen geprüft. Alle Fehler werden gesammelt und oben im Fenster angezeigt. Solange Fehler bestehen, werden keine Dateien gelesen. Beispiele:

```
Zeile 14, Spalte 9: Ungültiges JSON – ...
Format "App-Log" (Nr. 1): Unbekanntes Feld "colums" – Tippfehler? Erlaubt: ...
Format "App-Log" (Nr. 1): "columns" muss "Timestamp" enthalten.
Format "App-Log" (Nr. 1): Spalte "Level" kommt doppelt vor.
Format "Scanner" (Nr. 2): Encoding "utf8x" ist unbekannt (z. B. "utf-8", "windows-1252").
Format "App-Log" (Nr. 1): Level-Zuordnung "FTL" → "Fatale" ist ungültig. Erlaubt: ...
Format "X" (Nr. 3): Typ "JsonLines" wird noch nicht unterstützt. Erlaubt ist derzeit nur "Delimited".
```

Dateien, auf die kein Format passt, stehen in der Dateiliste mit dem Hinweis „kein Format“. Die globale Suche durchsucht sie trotzdem.

## Neuen Formattyp ergänzen (z. B. JsonLines)

1. Klasse `Parsing/JsonLinesLogParser.cs` : `ILogParser` schreiben, die `LogEntry`s erzeugt
2. In `LogParserFactory.Create` den `case LogFormatType.JsonLines` darauf zeigen lassen
3. In `LogFormatValidator` die Meldung „wird noch nicht unterstützt“ entfernen und typ-spezifische Prüfungen ergänzen
