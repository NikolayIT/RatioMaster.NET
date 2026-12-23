namespace RatioMaster.App.Views.Controls
{
    using Avalonia.Controls;

    public partial class TrackerHistoryView : UserControl
    {
        public TrackerHistoryView()
        {
            this.InitializeComponent();
            var columnWidths = new ColumnWidths(this.ExchangesGrid);
            this.Loaded += (_, _) => columnWidths.Fit();
        }
    }
}
