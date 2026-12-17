using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LogViewer.Infrastructure;

/// <summary>
/// Eine Instanz pro Benutzer: ein Mutex entscheidet, eine Named Pipe (nur aktueller Benutzer) reicht die
/// Kommandozeile späterer Starts an die laufende Tray-Instanz weiter. Vorlage: GitProjectMonitor.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private static readonly string Id = "LogViewer-" + (WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);
    private readonly Mutex mutex;
    private readonly CancellationTokenSource stop = new();

    private SingleInstance(Mutex mutex) => this.mutex = mutex;

    /// <summary>Null, wenn bereits eine Instanz läuft.</summary>
    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(true, @"Local\" + Id, out var created);
        if (created) return new SingleInstance(mutex);
        mutex.Dispose();
        return null;
    }

    public void Listen(Action<string[]> onArguments) => _ = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(Id, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(stop.Token);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var text = await reader.ReadToEndAsync(stop.Token);
                onArguments(JsonSerializer.Deserialize<string[]>(text) ?? Array.Empty<string>());
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
    });

    /// <summary>Schickt die Argumente an die laufende Instanz und erlaubt ihr, ihr Fenster nach vorn zu holen.</summary>
    public static bool Send(string[] arguments)
    {
        AllowSetForegroundWindow(AsfwAny);
        try
        {
            using var client = new NamedPipeClientStream(".", Id, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(5000);
            client.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(arguments)));
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { return false; }
    }

    public void Dispose()
    {
        stop.Cancel();
        try { mutex.ReleaseMutex(); } catch (ApplicationException) { }
        mutex.Dispose();
    }

    private const int AsfwAny = -1;
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
}
