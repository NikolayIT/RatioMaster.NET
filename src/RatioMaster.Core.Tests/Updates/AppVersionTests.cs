namespace RatioMaster.Core.Tests.Updates
{
    using System.Globalization;
    using System.Xml;
    using System.Xml.Linq;

    using RatioMaster.Core.Updates;

    /// <summary>The version is written down in several files, and a release that misses one of them offers itself as an update.</summary>
    public sealed class AppVersionTests
    {
        [Fact]
        public void TheVersionIsTheSameInAllFiles()
        {
            // The one in src/Directory.Build.props.
            var version = typeof(AppVersion).Assembly.GetName().Version!;

            Assert.Equal(AppVersion.Public, version.ToString(3));
            Assert.Equal(AppVersion.CheckId, string.Create(CultureInfo.InvariantCulture, $"{version.Major}{version.Minor}{version.Build:00}"));
            Assert.Equal([AppVersion.Public, AppVersion.Public], VersionsOfTheMacBundle());
            Assert.True(DateOnly.TryParseExact(AppVersion.ReleaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
        }

        private static IEnumerable<string> VersionsOfTheMacBundle()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                var file = Path.Combine(directory.FullName, "build", "packaging", "Info.plist");
                if (File.Exists(file))
                {
                    using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
                    return XDocument.Load(reader).Descendants("key")
                        .Where(key => key.Value is "CFBundleVersion" or "CFBundleShortVersionString")
                        .Select(key => ((XElement)key.NextNode!).Value)
                        .ToList();
                }
            }

            throw new FileNotFoundException("build/packaging/Info.plist not found above " + AppContext.BaseDirectory);
        }
    }
}
