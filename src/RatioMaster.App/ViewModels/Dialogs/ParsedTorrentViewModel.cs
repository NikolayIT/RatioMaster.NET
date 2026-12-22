namespace RatioMaster.App.ViewModels.Dialogs
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;

    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using RatioMaster.App.Converters;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services.Abstractions;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Torrents;

    /// <summary>A parsed .torrent shown in the Add dialog.</summary>
    public sealed class ParsedTorrentViewModel(TorrentFile file)
    {
        public TorrentFile File { get; } = file;

        /// <summary>Gets or sets its name in the list: the one in the file, unless the user types in another one.</summary>
        public string Name { get; set; } = file.Name;

        /// <summary>Gets or sets the tracker to announce to: the one in the file, unless the user picks another one.</summary>
        public string TrackerUrl { get; set; } = file.PreferredAnnounce;

        public string InfoHash => this.File.InfoHashHex;

        public string Size => Formatting.Bytes(this.File.TotalLength);

        public string FileCount => this.File.Files.Count == 1
            ? Strings.FileCountOne
            : string.Format(CultureInfo.CurrentCulture, Strings.FileCountMany, this.File.Files.Count);

        public string Path => this.File.Path ?? string.Empty;
    }
}
