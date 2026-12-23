namespace RatioMaster.App.Pictures
{
    using System.Globalization;

    using Avalonia.Controls;
    using Avalonia.Media;
    using Avalonia.Threading;
    using Avalonia.VisualTree;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.App.Views.Controls;
    using RatioMaster.App.Views.Dialogs;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Sessions;

    using CoreStrings = RatioMaster.Core.Resources.Strings;

    /// <summary>The dialogs: as they open, with everything unfolded, and with something in them that is not right.</summary>
    internal static class DialogViews
    {
        private const string Name = "debian-13.2.0-amd64-DVD-1.iso";
        private const long Length = 3_900_000_000;

        public static IReadOnlyList<string> Names { get; } =
        [
            "dialog-add", "dialog-add-unfolded", "dialog-add-many", "dialog-add-invalid", "dialog-add-emptied", "dialog-add-custom",
            "dialog-add-generated", "dialog-add-stop", "dialog-settings-general", "dialog-settings-tray", "dialog-settings-defaults",
            "dialog-settings-clients", "dialog-settings-invalid", "dialog-about", "dialog-new-version", "dialog-rename", "dialog-speed",
            "dialog-remove", "dialog-load", "dialog-message", "dialog-editor",
        ];

        public static async Task TakeAsync(Stage stage, Camera camera)
        {
            await TakeAddAsync(stage, camera);
            await TakeSettingsAsync(stage, camera);
            await TakeSmallAsync(stage, camera);
            await TakeEditorAsync(stage, camera);
        }

        /// <summary>Opens a dialog, does something with its window, and takes a picture of it.</summary>
        public static async Task TakeAsync(Camera camera, string view, Func<Task<object>> create, Action<Window>? prepare = null)
        {
            if (!camera.Wants(view))
            {
                return;
            }

            var window = new DialogWindow { DataContext = await create() };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            prepare?.Invoke(window);
            await camera.TakeAsync(window, view);
            window.Close();
        }

        private static async Task TakeAddAsync(Stage stage, Camera camera)
        {
            async Task<object> Add(Action<AddTorrentViewModel>? change = null)
            {
                var dialog = await stage.CreateAddDialogAsync(stage.WriteTorrent(Name, Length));
                change?.Invoke(dialog);
                return dialog;
            }

            async Task<object> AddMany()
            {
                var second = stage.WriteTorrent("ubuntu-26.04.1-desktop-amd64.iso", 5_900_000_000, "udp://tracker.example.org:6969");
                return await stage.CreateAddDialogAsync(stage.WriteTorrent(Name, Length), second, stage.PathOf("missing.torrent"));
            }

            await TakeAsync(camera, "dialog-add", () => Add());
            await TakeAsync(camera, "dialog-add-unfolded", () => Add(), Unfold);
            await TakeAsync(camera, "dialog-add-many", AddMany);
            await TakeAsync(camera, "dialog-add-invalid", () => Add(LeaveBoxesEmpty));
            await TakeAsync(camera, "dialog-add-emptied", () => Add(EmptyTheNames));
            await TakeAsync(camera, "dialog-add-custom", () => Add(dialog => UseEverything(dialog.Settings)), Unfold);
            await TakeAsync(camera, "dialog-add-generated", () => Add(dialog => GenerateValues(dialog.Settings)), Unfold);
            await TakeAsync(camera, "dialog-add-stop", () => Add(dialog => dialog.Settings.StopType = StopConditionType.AfterSeconds), Unfold);
        }

        private static async Task TakeSettingsAsync(Stage stage, Camera camera)
        {
            Task<object> Settings() => Task.FromResult<object>(stage.CreateSettings());

            Task<object> Invalid()
            {
                var dialog = stage.CreateSettings();
                dialog.Defaults.UploadKb = null;
                return Task.FromResult<object>(dialog);
            }

            await TakeAsync(camera, "dialog-settings-general", Settings);
            await TakeAsync(camera, "dialog-settings-tray", Settings, window => ShowTab(window, 1));
            await TakeAsync(camera, "dialog-settings-defaults", Settings, window => ShowTab(window, 2));
            await TakeAsync(camera, "dialog-settings-clients", Settings, window => ShowTab(window, 3));
            await TakeAsync(camera, "dialog-settings-invalid", Invalid);
        }

        private static async Task TakeSmallAsync(Stage stage, Camera camera)
        {
            static Func<Task<object>> Of(Func<object> create) => () => Task.FromResult(create());

            await TakeAsync(camera, "dialog-about", Of(() => new AboutViewModel(stage.Launcher) { Title = Strings.AboutRatioMaster }));
            await TakeAsync(camera, "dialog-new-version", Of(() => new NewVersionViewModel("9999", stage.Launcher)));
            await TakeAsync(camera, "dialog-rename", Of(() => new InputDialogViewModel(Strings.RenameTitle, Strings.RenameLabel, Name)));
            await TakeAsync(camera, "dialog-speed", Of(() => new NumberDialogViewModel(Strings.SetUploadSpeedTitle, Strings.SetUploadSpeedLabel, 60)));
            await TakeAsync(camera, "dialog-remove", Of(AskToRemove));
            await TakeAsync(camera, "dialog-load", Of(AskHowToLoad));
            await TakeAsync(camera, "dialog-message", Of(TellAboutFailure));
        }

        /// <summary>The editor for the settings of a torrent, with everything unfolded and as high as it is.</summary>
        private static async Task TakeEditorAsync(Stage stage, Camera camera)
        {
            if (!camera.Wants("dialog-editor"))
            {
                return;
            }

            var editor = new TorrentSettingsViewModel(stage.Catalog, new TorrentSessionFactory(stage.Catalog, stage.Tracker));
            UseEverything(editor);
            GenerateValues(editor);
            var window = new Window { Width = 720, Content = new TorrentSettingsView { DataContext = editor } };
            if (Localization.IsRightToLeft)
            {
                window.FlowDirection = FlowDirection.RightToLeft;
                window.Classes.Add("rtl");
            }

            window.Show();
            Dispatcher.UIThread.RunJobs();
            Unfold(window);
            Dispatcher.UIThread.RunJobs();
            window.Height = window.GetVisualDescendants().OfType<ScrollViewer>().First().Extent.Height;
            await camera.TakeAsync(window, "dialog-editor");
            window.Close();
        }

        private static MessageDialogViewModel AskToRemove()
        {
            var question = string.Format(CultureInfo.CurrentCulture, Strings.RemoveManyQuestion, 12);
            var running = string.Format(CultureInfo.CurrentCulture, Strings.RemoveManySomeRunning, 5);
            return new MessageDialogViewModel(
                Strings.RemoveTorrentsTitle,
                $"{question} {running}",
                [new DialogButton(Strings.CommandRemove, "ok", IsDefault: true), new DialogButton(Strings.ButtonCancel, "cancel", IsCancel: true)]);
        }

        private static MessageDialogViewModel AskHowToLoad() => new(
            Strings.LoadSession,
            string.Format(CultureInfo.CurrentCulture, Strings.LoadSessionQuestion, "my torrents.session"),
            [
                new DialogButton(Strings.ButtonLoad, "load", IsDefault: true),
                new DialogButton(Strings.ButtonLoadAndStart, "start"),
                new DialogButton(Strings.ButtonCancel, "cancel", IsCancel: true),
            ]);

        private static MessageDialogViewModel TellAboutFailure() => new(
            Strings.CheckForUpdates,
            string.Format(CultureInfo.CurrentCulture, Strings.UpdateCheckFailed, "No such host is known. (ratiomaster.net:443)"),
            [new DialogButton(Strings.ButtonOk, "ok", IsDefault: true, IsCancel: true)]);

        private static void LeaveBoxesEmpty(AddTorrentViewModel dialog)
        {
            dialog.Settings.DownloadKb = null;
            dialog.Settings.UploadRandomMinKb = 20;
        }

        private static void EmptyTheNames(AddTorrentViewModel dialog)
        {
            dialog.DisplayName = string.Empty;
            dialog.TrackerUrl = string.Empty;
        }

        /// <summary>Settings that show boxes which are not there otherwise, and a peer id of the wrong length.</summary>
        private static void UseEverything(TorrentSettingsViewModel settings)
        {
            settings.UseAutomaticIdentity = false;
            settings.PeerId = "-qB5240-short";
            settings.StopType = StopConditionType.UploadDownloadRatioAtLeast;
            settings.ProxyType = ProxyType.Socks5;
            settings.NextUpdateRandomUpload = true;
        }

        /// <summary>What the editor says when it was to read the values of a client that does not run.</summary>
        private static void GenerateValues(TorrentSettingsViewModel settings)
        {
            settings.UseAutomaticIdentity = false;
            var problem = string.Format(CultureInfo.CurrentCulture, CoreStrings.ScanFailed, "uTorrent 3.6.0");
            settings.IdentityStatus = $"{Strings.IdentityGenerated} {problem}";
        }

        private static void ShowTab(Window window, int index) =>
            window.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = index;

        private static void Unfold(Window window)
        {
            foreach (var part in window.GetVisualDescendants().OfType<Expander>().ToList())
            {
                part.IsExpanded = true;
            }
        }
    }
}
