namespace RatioMaster.Core.Tests.Settings
{
    using RatioMaster.Core.Settings;

    public class AppPathsTests
    {
        [Fact]
        public void TheConfigurationFolderCanBeChosen()
        {
            var folder = Path.GetFullPath("portable");
            Assert.Equal(folder, AppPaths.ResolveConfigDirectory(" " + folder + " "));
            Assert.Equal(folder, AppPaths.ResolveConfigDirectory("portable"));

            var usual = AppPaths.ResolveConfigDirectory(null);
            Assert.Equal(usual, AppPaths.ResolveConfigDirectory("  "));
            Assert.Equal(AppPaths.FolderName, Path.GetFileName(usual));
        }
    }
}
