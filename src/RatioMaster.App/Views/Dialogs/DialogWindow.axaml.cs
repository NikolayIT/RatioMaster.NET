namespace RatioMaster.App.Views.Dialogs
{
    using System;

    using Avalonia.Controls;
    using Avalonia.Input;
    using Avalonia.Media;
    using RatioMaster.App.Services;

    public partial class DialogWindow : Window
    {
        public DialogWindow()
        {
            this.InitializeComponent();
            if (Localization.IsRightToLeft)
            {
                this.FlowDirection = FlowDirection.RightToLeft;
                this.Classes.Add("rtl");
            }

            this.DataContextChanged += (_, _) => this.Host.Content = this.DataContext;
        }

        /// <summary>Lets the dialog grow no larger than the screen its owner is on, so that its buttons stay in reach.</summary>
        public void FitToScreenOf(Window owner)
        {
            if (ScreenFit.LargestSize(owner, owner.Position + new Avalonia.PixelPoint(80, 30)) is { } largest)
            {
                this.MaxWidth = Math.Min(this.MaxWidth, largest.Width);
                this.MaxHeight = Math.Min(this.MaxHeight, largest.Height);
                this.MinWidth = Math.Min(this.MinWidth, this.MaxWidth);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // As in the main window: what every Mac program has.
            if (OperatingSystem.IsMacOS() && e is { Key: Key.W, KeyModifiers: KeyModifiers.Meta, Handled: false })
            {
                this.Close();
                e.Handled = true;
                return;
            }

            base.OnKeyDown(e);
        }
    }
}
