using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using LogViewer.Infrastructure;
using LogViewer.Services;
using LogViewer.ViewModels;
using Forms = System.Windows.Forms;

namespace LogViewer;

/// <summary>
/// Tray-Anwendung: läuft im Hintergrund weiter, wenn das Fenster geschlossen wird. Eine Instanz pro Benutzer.
/// Argumente: <c>--tray</c> (ohne Fenster starten – z. B. für eine Verknüpfung im Autostart-Ordner), <c>--generate-samples [Ordner]</c>, oder ein Ordnerpfad zum Öffnen.
/// </summary>
public partial class App : Application
{
    private SingleInstance? instance;
    private Forms.NotifyIcon? tray;
    private Forms.ToolStripMenuItem? liveItem;
    private Forms.ToolStripMenuItem? recentItem;
    private AppSettings settings = new();
    private MainViewModel? viewModel;
    private MainWindow? window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // WPF formatiert Bindings sonst immer als en-US (1,234 statt 1.234).
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentCulture.IetfLanguageTag)));

        if (e.Args.Length > 0 && e.Args[0] == "--generate-samples")
        {
            var folder = e.Args.Length > 1 ? e.Args[1] : Path.Combine(Environment.CurrentDirectory, "SampleLogs");
            SampleLogGenerator.Generate(Path.GetFullPath(folder));
            Shutdown();
            return;
        }

        instance = SingleInstance.TryAcquire();
        if (instance == null)
        {
            // Läuft schon im Tray: Argumente übergeben (holt das Fenster nach vorn) und beenden.
            if (!SingleInstance.Send(e.Args))
                MessageBox.Show("Der LogViewer läuft bereits, reagiert aber nicht.", "LogViewer", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }
        instance.Listen(args => Dispatcher.BeginInvoke(() => HandleArguments(args, startup: false)));

        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show("Unerwarteter Fehler:\n\n" + ex.Exception.Message + "\n\nVersion " + AppInfo.FullVersion, "LogViewer", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        settings = AppSettings.Load();
        viewModel = new MainViewModel(settings);
        window = new MainWindow(viewModel, settings);
        CreateTray();
        HandleArguments(e.Args, startup: true);
    }

    private void HandleArguments(string[] args, bool startup)
    {
        var folder = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        var hidden = startup && args.Contains("--tray");
        if (folder != null && Directory.Exists(folder)) viewModel!.OpenFolder(Path.GetFullPath(folder), null);
        else if (startup && settings.LastFolder != null && Directory.Exists(settings.LastFolder)) viewModel!.OpenFolder(settings.LastFolder, null);
        if (!hidden) ShowWindow();
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("LogViewer öffnen", null, (_, _) => ShowWindow()).Font = new Font(menu.Font, System.Drawing.FontStyle.Bold);
        recentItem = new Forms.ToolStripMenuItem("Zuletzt geöffnet");
        menu.Items.Add(recentItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        liveItem = new Forms.ToolStripMenuItem("Live aktualisieren", null, (_, _) => viewModel!.Live = !viewModel.Live);
        menu.Items.Add(liveItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Beenden", null, (_, _) => Quit());
        menu.Opening += (_, _) => UpdateTrayMenu();

        using var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
        tray = new Forms.NotifyIcon
        {
            Icon = new Icon(iconStream, Forms.SystemInformation.SmallIconSize),
            Text = "LogViewer " + AppInfo.Version,
            ContextMenuStrip = menu,
            Visible = true,
        };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };
    }

    private void UpdateTrayMenu()
    {
        liveItem!.Checked = viewModel!.Live;
        recentItem!.DropDownItems.Clear();
        foreach (var folder in settings.RecentFolders)
        {
            var path = folder;
            recentItem.DropDownItems.Add(path, null, (_, _) => { viewModel.OpenFolder(path, null); ShowWindow(); });
        }
        recentItem.Enabled = settings.RecentFolders.Count > 0;
    }

    private void ShowWindow()
    {
        if (window != null) Foreground.BringToFront(window);
    }

    private void Quit()
    {
        if (window != null)
        {
            window.SaveState();
            window.AllowClose = true;
            window.Close();
        }
        viewModel?.Dispose();
        settings.Save();
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        instance?.Dispose();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        window?.SaveState();
        base.OnSessionEnding(e);
    }
}
