namespace RatioMaster.App.Views.Controls
{
    using System.Globalization;

    using Avalonia.Controls;

    using RatioMaster.App.Resources;

    public partial class TrackerHistoryView : UserControl
    {
        public TrackerHistoryView()
        {
            this.InitializeComponent();
            var columnWidths = new ColumnWidths(this.ExchangesGrid, this.WidthOfValues);
            this.Loaded += (_, _) => columnWidths.Fit();
        }

        /// <summary>Gets what a column needs for the longest values it shows, if that can be more than its declared least width.</summary>
        private double WidthOfValues(DataGridColumn column)
        {
            string[] values = column.Tag switch
            {
                "Seeds" or "Leechers" => ["888888"],

                // A tracker is waited for for a minute.
                "Latency" => [string.Format(CultureInfo.CurrentCulture, Strings.MillisecondsFormat, 88_888)],
                _ => [],
            };
            return ColumnWidths.WidthOf(this.ExchangesGrid, fontSize: 12, spaceBefore: 8, values);
        }
    }
}
