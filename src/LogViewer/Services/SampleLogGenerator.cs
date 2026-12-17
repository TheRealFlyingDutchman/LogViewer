using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using LogViewer.Configuration;

namespace LogViewer.Services;

/// <summary>
/// Erzeugt Beispiel-Logs zum Ausprobieren (<c>LogViewer.exe --generate-samples [Ordner]</c>):
/// 5 PCs, zwei Formate (UTF-8 und windows-1252), mehrzeilige Stacktraces, Dateien je ca. 10 MB und eine Datei ohne passendes Format.
/// </summary>
public static class SampleLogGenerator
{
    private static readonly string[] Machines = { "PC101", "PC102", "PC117", "PC123", "PC140" };
    private static readonly string[] Sources = { "Api", "Db", "Auth", "Scheduler", "Printer", "Sync" };
    private static readonly string[] Messages =
    {
        "Request GET /api/orders/{0} beantwortet in {1} ms",
        "Auftrag {0} gespeichert",
        "Verbindung zur Datenbank geöffnet (Pool {1})",
        "Benutzer anmeldung{0} erfolgreich",
        "Druckauftrag {0} an Etikettendrucker gesendet",
        "Synchronisation abgeschlossen: {1} Datensätze",
        "Cache aktualisiert, {1} Einträge",
        "Job 'Nachtlauf' gestartet | Parameter: full={0}",
    };

    private const string Config = """
        {
          // Beispielkonfiguration für SampleLogs – Beschreibung: docs/LogFormats.md
          "formats": [
            {
              "name": "App-Log",
              "type": "Delimited",
              "filePatterns": [ "*_app_*.log" ],
              "encoding": "utf-8",
              "delimiter": "|",
              "columns": [ "Timestamp", "Level", "Thread", "Source", "Message" ],
              "timestampFormat": "yyyy-MM-dd HH:mm:ss.fff",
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
        """;

    /// <summary>Zielgröße je Logdatei: ca. 10 MB (wie die echten Logs).</summary>
    private static long TargetSize(Random random) => 10L * 1024 * 1024 + random.Next(-200_000, 200_000);

    public static void Generate(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, LogFormatsLoader.FileName), Config, new UTF8Encoding(false));
        var random = new Random(4711);
        var today = DateTime.Today;
        foreach (var machine in Machines)
        {
            for (var day = 2; day >= 0; day--)
            {
                var date = today.AddDays(-day);
                var end = day == 0 ? DateTime.Now : date.AddDays(1).AddSeconds(-1);
                WriteAppLog(Path.Combine(folder, $"{machine}_app_{date:yyyy-MM-dd}.log"), date.AddHours(6), end, TargetSize(random), random);
            }
        }
        WriteScannerLog(Path.Combine(folder, $"{Machines[0]}_scanner_{today:yyyy-MM-dd}.log"), today.AddHours(6), TargetSize(random), random);
        WriteScannerLog(Path.Combine(folder, $"{Machines[2]}_scanner_{today:yyyy-MM-dd}.log"), today.AddHours(7), TargetSize(random), random);
        File.WriteAllText(Path.Combine(folder, $"{Machines[2]}_notizen.txt"), "Diese Datei passt zu keinem Format und wird nur mit Hinweis gelistet.\n");
    }

    /// <summary>
    /// Erst die Einträge (ohne Zeitstempel) erzeugen, bis die Zielgröße erreicht ist, dann die Zeitstempel
    /// gleichmäßig (mit etwas Streuung) über den Zeitraum verteilen und schreiben.
    /// </summary>
    private static void WriteAppLog(string path, DateTime start, DateTime end, long targetBytes, Random random)
    {
        const int timestampLength = 23;   // yyyy-MM-dd HH:mm:ss.fff
        var bodies = new List<string>();
        long size = 0;
        while (size < targetBytes)
        {
            var roll = random.Next(1000);
            var level = roll < 150 ? "DBG" : roll < 900 ? "INF" : roll < 970 ? "WRN" : roll < 997 ? "ERR" : "FTL";
            var head = $"|{level}|{random.Next(1, 24)}|{Sources[random.Next(Sources.Length)]}|";
            var body = level is "ERR" or "FTL"
                ? head + "Unbehandelter Fehler bei Verarbeitung von Auftrag " + random.Next(10000, 99999) + "\n"
                  + "System.InvalidOperationException: Sequence contains no elements\n"
                  + "   at System.Linq.ThrowHelper.ThrowNoElementsException()\n"
                  + @"   at Shop.Orders.OrderService.Process(Int32 id) in C:\src\Shop\OrderService.cs:line 87" + "\n"
                  + @"   at Shop.Api.OrdersController.Post(OrderDto dto) in C:\src\Shop\OrdersController.cs:line 42"
                : head + string.Format(CultureInfo.InvariantCulture, Messages[random.Next(Messages.Length)], random.Next(10000, 99999), random.Next(1, 900));
            bodies.Add(body);
            size += timestampLength + body.Length + 1;
        }

        if (end <= start) end = start.AddHours(1);
        var step = (end - start).Ticks / (double)bodies.Count;
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        for (var i = 0; i < bodies.Count; i++)
        {
            // Gleichmäßig verteilt, je Eintrag bis zu ±40 % Streuung – bleibt aufsteigend sortiert.
            var time = start.AddTicks((long)(step * (i + 0.5 + (random.NextDouble() - 0.5) * 0.8)));
            writer.Write(time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            writer.WriteLine(bodies[i]);
        }
    }

    private static void WriteScannerLog(string path, DateTime start, long targetBytes, Random random)
    {
        string[] texts = { "Etikett gelesen", "Größe geprüft: OK", "Gewicht außerhalb Toleranz", "Lesefehler – Barcode unvollständig", "Palette übergeben" };
        const int timestampLength = 19;   // dd.MM.yyyy HH:mm:ss
        var bodies = new List<string>();
        long size = 0;
        while (size < targetBytes)
        {
            var text = texts[random.Next(texts.Length)];
            var level = text.StartsWith("Lesefehler", StringComparison.Ordinal) ? "F" : text.StartsWith("Gewicht", StringComparison.Ordinal) ? "W" : "I";
            var body = $" | {level} | Station {random.Next(1, 5)} | 40{random.Next(10000000, 99999999)} | {text}";
            if (level == "F") body += "\n    Rohdaten: 0x02 0x34 0x30 ?? ?? 0x03";
            bodies.Add(body);
            size += timestampLength + body.Length + 1;
        }

        var end = DateTime.Now > start ? DateTime.Now : start.AddHours(1);
        var step = (end - start).Ticks / (double)bodies.Count;
        using var writer = new StreamWriter(path, false, Encodings.Get("windows-1252"));
        for (var i = 0; i < bodies.Count; i++)
        {
            var time = start.AddTicks((long)(step * i));
            writer.Write(time.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture));
            writer.WriteLine(bodies[i]);
        }
    }
}
