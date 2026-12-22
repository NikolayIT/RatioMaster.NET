namespace RatioMaster.App.Tests.Views
{
    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Controls.Presenters;
    using Avalonia.Media;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.Views;

    /// <summary>The toolbar of the main window.</summary>
    public sealed class ToolbarTests
    {
        [Fact]
        public Task EverythingOnItIsInReachInANarrowWindow() => UiThread.Run(() =>
        {
            using var app = new TestApp();
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();

            Resize(window, 2400);
            Assert.All(Texts(window), text => Assert.True(text.IsVisible));

            Resize(window, window.MinWidth);
            Assert.All(Texts(window), text => Assert.False(text.IsVisible));
            Assert.Equal([], OutOfReach(window));

            Resize(window, 2400);
            Assert.All(Texts(window), text => Assert.True(text.IsVisible));
            Assert.Equal([], OutOfReach(window));
            window.Close();
        });

        [Fact]
        public Task AButtonThatCannotBeUsedDoesNotLookPressed() => UiThread.Run(() =>
        {
            using var app = new TestApp();
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // The list is empty, so there is nothing to start, stop, update or remove.
            var disabled = window.ToolbarButtons.Children.OfType<Button>().Where(button => !button.IsEffectivelyEnabled).ToList();
            Assert.Equal(6, disabled.Count);
            Assert.All(disabled, button => Assert.Equal(0, ((ISolidColorBrush)button.GetVisualDescendants().OfType<ContentPresenter>().First().Background!).Color.A));
            window.Close();
        });

        private static void Resize(MainWindow window, double width)
        {
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
        }

        private static List<TextBlock> Texts(MainWindow window) =>
            window.ToolbarButtons.GetVisualDescendants().OfType<TextBlock>().ToList();

        private static IEnumerable<string> OutOfReach(MainWindow window) =>
            from control in window.Toolbar.GetVisualDescendants().OfType<Control>()
            where control is Button or ComboBox or TextBox && control.TemplatedParent is null
            let right = control.TranslatePoint(new Point(control.Bounds.Width, 0), window)!.Value.X
            where right > window.ClientSize.Width || control.Bounds.Width < 30
            select $"{control.GetType().Name} {control.Name} ends at {right:0} and is {control.Bounds.Width:0} wide";
    }
}
