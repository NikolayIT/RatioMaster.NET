namespace RatioMaster.App.Tests.Views
{
    using Avalonia.Controls;
    using Avalonia.Headless;
    using Avalonia.Input;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views.Controls;
    using RatioMaster.Core.Logging;

    public sealed class LogViewTests
    {
        [Fact]
        public Task TheNewestLineIsInViewWheneverTheLogIsShown() => UiThread.Run(() =>
        {
            var log = new LogViewModel("one", new FakeFileDialogService(), new FakeClipboardService(), new FakeNotificationService());
            Add(log, 300);
            var view = new LogView { DataContext = log };
            var window = new Window { Width = 600, Height = 300, Content = view };
            window.Show();
            Assert.True(IsAtTheEnd(view));

            // Another tab for a while, and back.
            window.Content = null;
            Add(log, 300);
            window.Content = view;
            Assert.True(IsAtTheEnd(view));
            Add(log, 100);
            Assert.True(IsAtTheEnd(view));

            log.AutoScroll = false;
            Add(log, 100);
            Assert.False(IsAtTheEnd(view));
            log.AutoScroll = true;
            Assert.True(IsAtTheEnd(view));

            // Another torrent.
            var other = new LogViewModel("two", new FakeFileDialogService(), new FakeClipboardService(), new FakeNotificationService());
            Add(other, 200);
            view.DataContext = other;
            Assert.True(IsAtTheEnd(view));
            other.FilterText = "1";
            Assert.True(IsAtTheEnd(view));
            window.Close();
        });

        [Fact]
        public Task TheSelectedLinesCanBeCopied() => UiThread.Run(() =>
        {
            var clipboard = new FakeClipboardService();
            var log = new LogViewModel("one", new FakeFileDialogService(), clipboard, new FakeNotificationService());
            Add(log, 6);
            var view = new LogView { DataContext = log };
            var window = new Window { Width = 600, Height = 300, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var lines = view.GetVisualDescendants().OfType<ListBox>().Single();
            lines.Selection.Select(4);
            lines.Selection.Select(1);
            lines.ContainerFromIndex(1)!.Focus();
            window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);
            Assert.Equal(["[1970-01-01 00:00:00] line 1", "[1970-01-01 00:00:00] line 4"], clipboard.Text!.TrimEnd().Split(Environment.NewLine));

            log.CopyAllCommand.Execute(null);
            Assert.Equal(6, clipboard.Text!.TrimEnd().Split(Environment.NewLine).Length);
            window.Close();
        });

        private static void Add(LogViewModel log, int count)
        {
            for (var i = 0; i < count; i++)
            {
                log.Enqueue(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Info, $"line {i}"));
            }

            log.Drain();
        }

        private static bool IsAtTheEnd(LogView view)
        {
            Dispatcher.UIThread.RunJobs();
            var scroller = view.GetVisualDescendants().OfType<ListBox>().Single().GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height);

            // Less than half a line from it, which is the padding of the list.
            return scroller.Offset.Y + scroller.Viewport.Height > scroller.Extent.Height - 8;
        }
    }
}
