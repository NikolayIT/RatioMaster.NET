namespace RatioMaster.App.Views.Dialogs
{
    using System.Linq;

    using Avalonia.Controls;
    using Avalonia.VisualTree;

    public partial class NumberDialogView : UserControl
    {
        public NumberDialogView()
        {
            this.InitializeComponent();
            this.Loaded += (_, _) =>
            {
                var box = this.ValueBox.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
                box?.Focus();
                box?.SelectAll();
            };
        }
    }
}
