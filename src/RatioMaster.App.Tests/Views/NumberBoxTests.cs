namespace RatioMaster.App.Tests.Views
{
    using System.Globalization;

    using Avalonia.Controls;
    using Avalonia.Headless;
    using Avalonia.Input;
    using Avalonia.VisualTree;

    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views.Controls;
    using RatioMaster.Core.Clients;

    /// <summary>The number boxes of the settings editor, typed into as a user would.</summary>
    public sealed class NumberBoxTests
    {
        [Theory]
        [InlineData("en-US", "12.5", 12.5)]
        [InlineData("en-US", "12,5", 12.5)]
        [InlineData("de-DE", "12.5", 12.5)]
        [InlineData("de-DE", "12,5", 12.5)]
        [InlineData("bg-BG", "12.5", 12.5)]
        public Task ASpeedIsReadTheSameInEveryRegion(string culture, string typed, double expected) => UiThread.Run(() =>
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var (window, editor) = Show();

            Type(window, nameof(editor.UploadKb), typed);

            Assert.Equal((decimal)expected, editor.UploadKb);
        });

        [Fact]
        public Task WhatIsNotANumberIsNotTaken() => UiThread.Run(() =>
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var (window, editor) = Show();

            var box = Type(window, nameof(editor.UploadKb), "abc");
            Assert.Equal(60, editor.UploadKb);
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.Equal("60", box.Text);

            box = Type(window, nameof(editor.FinishedPercent), "150");
            Assert.Equal(100, editor.FinishedPercent);
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.Equal("100", box.Text);

            Type(window, nameof(editor.IntervalSeconds), "7");
            Assert.Equal(60, editor.IntervalSeconds);

            Type(window, nameof(editor.UploadRandomMinKb), "-5");
            Assert.Equal(-5, editor.UploadRandomMinKb);
            Type(window, nameof(editor.UploadRandomMinKb), "1.5");
            Assert.NotEqual(1.5m, editor.UploadRandomMinKb);
        });

        [Fact]
        public Task AnEmptiedBoxIsMarked() => UiThread.Run(() =>
        {
            var (window, editor) = Show();

            var box = Type(window, nameof(editor.DownloadKb), string.Empty);

            Assert.Null(editor.DownloadKb);
            Assert.Contains("missing", box.Classes);
            Assert.Equal("Download (kB/s): enter a value.", editor.ValidationMessage);

            Type(window, nameof(editor.DownloadKb), "30");
            Assert.DoesNotContain("missing", box.Classes);
            Assert.True(editor.IsValid);
        });

        private static (Window Window, TorrentSettingsViewModel Editor) Show()
        {
            var editor = new TorrentSettingsViewModel(ClientProfileCatalog.Load());
            var window = new Window { Width = 800, Height = 900, Content = new TorrentSettingsView { DataContext = editor } };
            window.Show();
            return (window, editor);
        }

        /// <summary>Selects what the box bound to the property has and types over it.</summary>
        private static NumericUpDown Type(Window window, string property, string text)
        {
            var editor = (TorrentSettingsViewModel)((Control)window.Content!).DataContext!;
            var info = typeof(TorrentSettingsViewModel).GetProperty(property)!;
            var before = info.GetValue(editor);
            info.SetValue(editor, 71m);
            var candidates = window.GetVisualDescendants().OfType<NumericUpDown>().Where(b => b.Value == 71m).ToList();
            info.SetValue(editor, 72m);
            var box = Assert.Single(candidates, b => b.Value == 72m);
            info.SetValue(editor, before);

            var input = box.GetVisualDescendants().OfType<TextBox>().Single();
            input.Focus();
            input.SelectAll();
            if (text.Length == 0)
            {
                window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            }
            else
            {
                window.KeyTextInput(text);
            }

            return box;
        }
    }
}
