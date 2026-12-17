# Architektur

```
src/LogViewer/
├─ Models/          LogEntry, LogLevel, LogFileInfo         – reines Datenmodell, keine Abhängigkeiten
├─ Configuration/   LogFormatDefinition, LogFormatsLoader,  – LogFormats.json lesen und validieren
│                   LogFormatValidator, Encodings, MachineName
├─ Parsing/         ILogParser, DelimitedLogParser,         – Text → LogEntry, ein Parser pro Formattyp
│                   LevelMap, LogParserFactory
├─ Services/        LogRepository, LogFilter,               – Ordner, Cache, Live-Nachlesen, Filter, Suche,
│                   GlobalSearchService, TimeRange,           Zeitraum, Einstellungen, Beispieldaten
│                   AppSettings, SampleLogGenerator
├─ ViewModels/      MainViewModel, TimeFilterViewModel,       – Zustand der Oberfläche
│                   ColumnFilterEditor, SidebarItems, MachineColors
├─ Views/           TimeFilterPanel, ColumnFilterPanel,      – Popup-Inhalte, Spaltenkopf-Objekt, Konverter
│                   ColumnHeaderInfo, Converters
├─ Infrastructure/  ObservableObject, RelayCommand,         – kleine Eigenbauten statt MVVM-Toolkit
│                   EntryCollection, SingleInstance, Foreground, ClipboardHelper, AppInfo
├─ Themes/          Colors.xaml, Controls.xaml, LogGrid.xaml
└─ MainWindow.xaml, App.xaml
tests/LogViewer.Tests/   xUnit: Konfiguration, Parser, Repository, Filter, Suche
docs/                    diese Dokumente
```

Abhängigkeiten gehen nur nach unten: `Models` ← `Configuration` ← `Parsing` ← `Services` ← `ViewModels` ← Views. Parser und Konfiguration kennen keine UI und sind vollständig getestet.

## Datenfluss

1. **Ordner öffnen**: `LogRepository.Open` lädt die `LogFormats.json`, listet die Dateien und ordnet jeder Datei ein Format und einen PC zu. Geparst wird dabei noch nichts.
2. **Dateien anhaken**: `LoadAsync` parst die noch nicht geladenen Dateien parallel (Cache pro Datei). `Merge` führt die zeitlich sortierten Dateien per k-Wege-Merge zusammen.
3. **Filtern**: `LogFilter.Apply` läuft im Hintergrund parallel in Blöcken und liefert eine neue Liste plus Zähler je Level. Die Tabelle bekommt sie über `EntryCollection.ReplaceAll` mit einem einzigen Reset-Event.
4. **Live**: Ein `FileSystemWatcher` markiert Änderungen, ein Timer liest alle 0,7 s nur die angehängten Bytes (`ReadAppended`, gemerkter Offset). Neue Einträge werden gefiltert und einzeln angehängt, sodass Auswahl und Scrollposition erhalten bleiben. Wird eine Datei kleiner (Rotation), wird sie neu gelesen.
5. **Globale Suche**: `GlobalSearchService` liest alle Dateien des Ordners zeilenweise, ohne zu parsen, und meldet Treffer paketweise. Ein Doppelklick lädt die Datei und springt zum Eintrag, der die Zeile enthält.

## Performance-Entscheidungen

- Kein Regex beim Parsen: Span-basiertes Splitten am Trennzeichen
- Wiederkehrende Werte (Quelle, Thread, Zusatzspalten) werden über einen String-Pool geteilt
- Namen der Zusatzspalten liegen einmal pro Datei (`LogFileInfo.PropertyNames`), nicht pro Eintrag
- Kein `ICollectionView.Filter`; das DataGrid arbeitet virtualisiert (Recycling, feste Zeilenhöhe) und ohne Sortierung oder Gruppierung
- Rohzeilen als UTF-8-Bytes statt .NET-String (1 statt 2 Byte je Zeichen); der Textfilter sucht direkt in den Bytes (`Utf8TextMatcher`)
- Nachricht einzeiliger Einträge = Ausschnitt der Rohzeile (kein zweiter Speicher)
- Nur angehakte Dateien bleiben geparst im Speicher; nach dem Laden gibt ein kompaktierender GC-Lauf freien Speicher zurück, `System.GC.ConserveMemory=7`
- Gemessen: 7 Dateien à 10 MB (~850.000 Einträge) laden in 2–3 s; Log-Daten ~230 MB (davon Rohzeilen 89 MB), Prozess ~430 MB (Debug-Build)
