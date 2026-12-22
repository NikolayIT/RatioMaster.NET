namespace RatioMaster.App.Tests.Views
{
    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.App.Views.Dialogs;

    /// <summary>The buttons at the bottom of the dialogs.</summary>
    public sealed class DialogButtonTests
    {
        [Fact]
        public Task TheirTextsAreInTheMiddle() => UiThread.Run(() =>
        {
            Check(new InputDialogViewModel("Rename torrent", "Name shown in the list:", "ubuntu.iso"));
            Check(new MessageDialogViewModel("Remove torrent", "Remove ubuntu.iso from the list?", [new DialogButton("OK", "ok", IsDefault: true)]));

            static void Check(object viewModel)
            {
                var window = new DialogWindow { DataContext = viewModel };
                window.Show();
                Dispatcher.UIThread.RunJobs();

                var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "OK");
                var text = button.GetVisualDescendants().OfType<TextBlock>().Single();
                var middle = text.TranslatePoint(new Point(text.Bounds.Width / 2, 0), button)!.Value.X;
                Assert.True(button.Bounds.Width >= 96, $"The button is {button.Bounds.Width} wide.");
                Assert.InRange(middle, (button.Bounds.Width / 2) - 1, (button.Bounds.Width / 2) + 1);
                window.Close();
            }
        });
    }
}
