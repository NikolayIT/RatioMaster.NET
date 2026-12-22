namespace RatioMaster.App
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Controls.ApplicationLifetimes;
    using Avalonia.Markup.Xaml;
    using Avalonia.Platform.Storage;
    using Avalonia.Threading;
    using Microsoft.Extensions.DependencyInjection;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services;
    using RatioMaster.App.Services.Abstractions;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.MemoryScan;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;
    using RatioMaster.Core.Tracker;
    using RatioMaster.Core.Updates;

    public partial class App : Application
    {
        /// <summary>
        /// How many unexpected errors within ten seconds are too many to go on: more than a timer that fails every time makes.
        /// </summary>
        private const int MaxRecentErrors = 50;

        /// <summary>How long the torrents have to say goodbye when the user quits.</summary>
        private static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(5);

        /// <summary>The same for when the system ends the program, which it waits only a few seconds for.</summary>
        private static readonly TimeSpan EndTimeout = TimeSpan.FromSeconds(3);

        /// <summary>The files that wait for the window to be free for the dialog that adds them.</summary>
        private readonly List<string> filesToOpen = [];

        /// <summary>When the last unexpected errors happened, in milliseconds.</summary>
        private readonly Queue<long> recentErrors = new();

        private ServiceProvider? services;
        private MainWindowViewModel? mainViewModel;
        private DispatcherTimer? requestTimer;
        private EndSignals? endSignals;
        private string? lastError;
        private long lastErrorTime;
        private bool takingRequests;
        private bool openingFiles;
        private bool shuttingDown;

        /// <summary>Gets what other starts of the program leave their requests with.</summary>
        internal SingleInstance? Instance { get; init; }

        /// <summary>Gets the files given on the command line.</summary>
        internal IReadOnlyList<string> Files { get; init; } = [];

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);

            // The theme's own texts: the Cut/Copy/Paste menu of every text box.
            this.Resources["StringTextFlyoutCutText"] = Strings.TextCut;
            this.Resources["StringTextFlyoutCopyText"] = Strings.TextCopy;
            this.Resources["StringTextFlyoutPasteText"] = Strings.TextPaste;
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                Dispatcher.UIThread.UnhandledException += this.OnUnhandledException;

                // Hiding the last window must not quit the app (close-to-tray).
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                this.services = BuildServices(this.Instance, out var catalogWarning);
                var settingsStore = this.services.GetRequiredService<ISettingsStore>();
                ImportLegacySettingsOnce(settingsStore);

                var viewModel = this.services.GetRequiredService<MainWindowViewModel>();
                this.mainViewModel = viewModel;
                this.DataContext = viewModel;
                ThemeApplier.Apply(viewModel.Settings.Theme);

                var window = new MainWindow { DataContext = viewModel };
                this.services.GetRequiredService<IMainWindowProvider>().Window = window;
                var notifications = (NotificationService)this.services.GetRequiredService<INotificationService>();
                notifications.Attach(window);
                if (catalogWarning is not null)
                {
                    // A broken user clients.json must not stop the app.
                    notifications.ShowWarning(Strings.CustomClientsIgnored, catalogWarning);
                }

                viewModel.ExitRequested += async (_, _) => await this.ShutdownAsync(desktop, QuitTimeout);
                viewModel.RestoreRequested += (_, _) => this.Restore(window);
                desktop.ShutdownRequested += (_, e) => this.OnShutdownRequested(desktop, e);
                if (!OperatingSystem.IsWindows())
                {
                    this.endSignals = new EndSignals(() => Dispatcher.UIThread.Post(async () => await this.ShutdownAsync(desktop, EndTimeout)));
                }

                // macOS: clicking the Dock icon while the window is hidden in the menu bar brings it back, and files come
                // this way instead of on the command line.
                if (this.TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
                {
                    activatable.Activated += (_, e) =>
                    {
                        if (e is FileActivatedEventArgs opened)
                        {
                            this.filesToOpen.AddRange(opened.Files.Select(file => file.TryGetLocalPath()).OfType<string>());
                            this.Restore(window);
                        }
                        else if (e.Kind == ActivationKind.Reopen)
                        {
                            this.Restore(window);
                        }
                    };
                }

                // Minimized means to the tray when that is where the window goes when it is minimized; there it is not even
                // shown. Files to open need it on the screen, though.
                var startMinimized = viewModel.Settings.StartMinimized && this.Files.Count == 0;
                if (!startMinimized || !viewModel.Settings.MinimizeToTray)
                {
                    desktop.MainWindow = window;
                    if (startMinimized)
                    {
                        window.StartMinimized();
                    }
                }

                // The torrents of the last session are in the list when this returns, so that a file opened next is found
                // there when it was already added. An error in the rest of it is reported like any other.
                var initialized = viewModel.InitializeAsync();
                Dispatcher.UIThread.Post(async () => await initialized);

                this.filesToOpen.AddRange(this.Files);
                this.requestTimer = new DispatcherTimer(
                    TimeSpan.FromMilliseconds(500),
                    DispatcherPriority.Background,
                    async (_, _) => await this.ServeRequestsAsync(window, viewModel));
                this.requestTimer.Start();
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>On the first run, carry over the settings RatioMaster.NET 0.43 kept in the registry.</summary>
        private static void ImportLegacySettingsOnce(ISettingsStore store)
        {
            if (!OperatingSystem.IsWindows() || System.IO.File.Exists(store.FilePath))
            {
                return;
            }

            try
            {
                using var reader = new WindowsLegacyRegistryReader();
                if (LegacyRegistrySettingsImporter.TryImport(reader, store.Load()) is { } imported)
                {
                    store.Save(imported);
                }
            }
            catch (Exception)
            {
                // A failed import must never stop the app from starting.
            }
        }

        private static ServiceProvider BuildServices(SingleInstance? instance, out string? catalogWarning)
        {
            var services = new ServiceCollection();

            var catalog = ClientProfileCatalog.Load(AppPaths.UserClientsFile, out catalogWarning);

            services.AddSingleton(catalog);
            services.AddSingleton<ISettingsStore>(_ => new SettingsStore
            {
                BeforeWriting = instance is null ? null : instance.Hold,
                IsFolderTaken = instance is { IsFolderTaken: true },
            });
            services.AddSingleton<ILocalIpProvider>(LocalIpProvider.Instance);
            services.AddSingleton<ITrackerClient>(_ => new TrackerClient());
            services.AddSingleton(_ => new ClientValueScanner());
            services.AddSingleton(sp => new TorrentSessionFactory(
                sp.GetRequiredService<ClientProfileCatalog>(),
                sp.GetRequiredService<ITrackerClient>(),
                sp.GetRequiredService<ClientValueScanner>(),
                sp.GetRequiredService<ILocalIpProvider>()));
            services.AddSingleton(_ => new UpdateChecker());

            services.AddSingleton<IMainWindowProvider, MainWindowProvider>();
            services.AddSingleton<IUiDispatcher, AvaloniaDispatcher>();
            services.AddSingleton<IFileDialogService, FileDialogService>();
            services.AddSingleton<IClipboardService, ClipboardService>();
            services.AddSingleton<IUrlLauncher, UrlLauncher>();
            services.AddSingleton<INotificationService, NotificationService>();
            services.AddSingleton<IDialogService, DialogService>();

            services.AddSingleton<MainWindowViewModel>();

            return services.BuildServiceProvider();
        }

        /// <summary>
        /// The computer shuts down or the user signs out. The system waits a few seconds for the answer to this, and ends the
        /// program right after it, so there is no time to answer first and stop the torrents after. Refusing, as the program
        /// used to, kept the computer on (issue #58).
        /// </summary>
        private void OnShutdownRequested(IClassicDesktopStyleApplicationLifetime desktop, ShutdownRequestedEventArgs e)
        {
            // Quit in the menu of the program or of its icon in the Dock on macOS, or Command+Q: that is File > Exit, and
            // there is no hurry.
            if (OperatingSystem.IsMacOS() && !ShutdownOrigin.IsSystem(e))
            {
                e.Cancel = true;
                Dispatcher.UIThread.Post(async () => await this.ShutdownAsync(desktop, QuitTimeout));
                return;
            }

            this.shuttingDown = true;
            this.mainViewModel?.ShutdownNow(EndTimeout);
        }

        private void Restore(MainWindow window)
        {
            // The tray icon is there until the last torrent has said goodbye.
            if (!this.shuttingDown)
            {
                window.RestoreFromTray();
            }
        }

        /// <summary>Brings up the window when the program is started again, and opens the files it was started with.</summary>
        private async Task ServeRequestsAsync(MainWindow window, MainWindowViewModel viewModel)
        {
            // A program that is quitting takes no more requests: the other start waits for it to end and then goes on itself.
            if (this.shuttingDown || this.takingRequests)
            {
                return;
            }

            if (this.Instance is { } instance)
            {
                this.takingRequests = true;
                try
                {
                    // Not on this thread: the folder may be on a network drive, and that may not answer.
                    var requests = await Task.Run(instance.FindRequests);
                    if (requests.Count > 0 && !this.shuttingDown)
                    {
                        this.Restore(window);
                        this.filesToOpen.AddRange(requests.SelectMany(request => request.Files));
                        await Task.Run(() => instance.Take(requests));
                    }
                }
                finally
                {
                    this.takingRequests = false;
                }
            }

            if (this.filesToOpen.Count > 0 && !this.openingFiles && this.services?.GetRequiredService<IDialogService>().CanInterrupt == true)
            {
                var paths = this.filesToOpen.ToArray();
                this.filesToOpen.Clear();
                this.openingFiles = true;
                try
                {
                    await viewModel.OpenFilesAsync(paths);
                }
                finally
                {
                    this.openingFiles = false;
                }
            }
        }

        /// <summary>
        /// Keeps the program, and with it the torrents, running after an error in one of the things it does on the UI thread.
        /// When errors keep coming, it is better to end than to go on like that.
        /// </summary>
        private void OnUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
        {
            var now = Environment.TickCount64;
            while (this.recentErrors.TryPeek(out var time) && now - time > 10_000)
            {
                this.recentErrors.Dequeue();
            }

            this.recentErrors.Enqueue(now);
            e.Handled = this.recentErrors.Count <= MaxRecentErrors;

            // The same one every second, from the refresh of the list, is worth telling about once a minute. One that ends
            // the program is written down as it does, see Program.Main.
            var error = e.Exception.ToString();
            if (e.Handled && (error != this.lastError || now - this.lastErrorTime > 60_000))
            {
                this.lastError = error;
                this.lastErrorTime = now;
                ErrorLog.Write(error);
                this.services?.GetRequiredService<INotificationService>().ShowWarning(
                    Strings.UnexpectedProblem,
                    string.Format(CultureInfo.CurrentCulture, Strings.UnexpectedProblemDetails, e.Exception.Message, ErrorLog.FilePath));
            }
        }

        private async Task ShutdownAsync(IClassicDesktopStyleApplicationLifetime desktop, TimeSpan timeout)
        {
            // The window's close button, File > Exit and the tray menu can all ask, also while the torrents are still
            // stopping.
            if (this.shuttingDown)
            {
                return;
            }

            this.shuttingDown = true;
            if (this.mainViewModel is { } viewModel)
            {
                // The torrents may need a few seconds to say goodbye; nobody has to look at that.
                viewModel.BeginEnding();
                this.services?.GetRequiredService<IMainWindowProvider>().Window?.Hide();
                try
                {
                    await viewModel.ShutdownAsync(timeout);
                }
                catch (Exception)
                {
                    // Quitting must not be blocked by a slow tracker.
                }
            }

            this.endSignals?.Dispose();
            desktop.Shutdown();
        }
    }
}
