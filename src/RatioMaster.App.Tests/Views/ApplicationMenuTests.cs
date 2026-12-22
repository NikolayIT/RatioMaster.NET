namespace RatioMaster.App.Tests.Views
{
    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Input;

    using RatioMaster.App.Tests.Fakes;

    /// <summary>What macOS has in the menu bar next to the apple.</summary>
    public sealed class ApplicationMenuTests
    {
        [Fact]
        public Task TheMenuBarSaysRatioMasterAndNotAvalonia() => UiThread.Run(() =>
        {
            using var errors = new BindingErrors();
            using var app = new TestApp();
            var program = Application.Current!;
            program.DataContext = app.ViewModel;
            Assert.Equal("RatioMaster.NET", program.Name);

            var items = NativeMenu.GetMenu(program)!.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator).ToArray();
            Assert.Equal(["About RatioMaster.NET", "Settings..."], items.Select(item => item.Header));
            Assert.Equal([app.ViewModel.ShowAboutCommand, app.ViewModel.OpenSettingsCommand], items.Select(item => item.Command));
            Assert.Equal(new KeyGesture(Key.OemComma, KeyModifiers.Meta), items[1].Gesture);
            Assert.Empty(errors.Messages);
        });
    }
}
