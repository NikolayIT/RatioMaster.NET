namespace RatioMaster.Core.Settings
{
    using System.Text.Json.Serialization;

    using RatioMaster.Core.Sessions;

    /// <summary>One column of the torrent list, as the user arranged it.</summary>
    public sealed record ColumnLayout
    {
        [JsonConstructor]
        public ColumnLayout()
        {
        }

        public required string Name { get; set; }

        public bool IsVisible { get; set; } = true;

        public double Width { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether somebody has set the width. Up to 1.3.1 it was not saved, and the width could be
        /// one the program had made for the header.
        /// </summary>
        public bool? IsWidthChosen { get; set; }

        public int DisplayIndex { get; set; }
    }
}
