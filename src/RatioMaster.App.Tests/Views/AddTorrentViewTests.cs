namespace RatioMaster.App.Tests.Views
{
    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Controls.Presenters;
    using Avalonia.Headless;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.App.Views.Controls;
    using RatioMaster.App.Views.Dialogs;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;

    /// <summary>The dialog a torrent is added with.</summary>
    public sealed class AddTorrentViewTests
    {
        /// <summary>The address of the tracker was two pixels higher in its box than the name in the one above it.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(1.75)]
        public Task TheTextsAreAtTheSameHeightInTheirBoxes(double scaling) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = await ShowAsync(app, scaling);
            var name = MiddleOfText(window.GetVisualDescendants().OfType<TextBox>().First());
            var address = MiddleOfText(window.GetVisualDescendants().OfType<ComboBox>().First(box => box.IsEditable));
            Assert.InRange(address, name - 1, name + 1);
            window.Close();

            static double MiddleOfText(Control box)
            {
                var text = box.GetVisualDescendants().OfType<TextPresenter>().Single();
                Assert.False(string.IsNullOrEmpty(text.Text));
                return text.TranslatePoint(new Point(0, text.TextLayout.Height / 2), box)!.Value.Y;
            }
        });

        /// <summary>It stood right on it, and its letters touched the line.</summary>
        [Fact]
        public Task TheHeadingOfTheSettingsHasRoomAboveTheirBox() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = await ShowAsync(app, 1);
            var heading = window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Classes.Contains("section"));
            var box = window.GetVisualDescendants().OfType<TorrentSettingsView>().Single().FindAncestorOfType<Border>()!;
            Assert.InRange(box.TranslatePoint(default, window)!.Value.Y - heading.TranslatePoint(new Point(0, heading.Bounds.Height), window)!.Value.Y, 4, 10);
            window.Close();
        });

        private static async Task<DialogWindow> ShowAsync(TestApp app, double scaling)
        {
            var add = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: true);
            await add.AddFilesAsync([app.WriteTorrent()]);
            var window = new DialogWindow { DataContext = add };
            window.SetRenderScaling(scaling);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            return window;
        }
    }
}
