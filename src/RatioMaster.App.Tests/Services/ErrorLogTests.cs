namespace RatioMaster.App.Tests.Services
{
    using RatioMaster.App.Services;
    using RatioMaster.Core.Updates;

    public sealed class ErrorLogTests : IDisposable
    {
        private readonly string directory = Directory.CreateTempSubdirectory("rm-errors-").FullName;

        public void Dispose() => Directory.Delete(this.directory, recursive: true);

        [Fact]
        public void ErrorsAreAddedWithTheVersionAndTheLogStaysSmall()
        {
            var path = Path.Combine(this.directory, "new", "errors.log");
            ErrorLog.Write(path, new InvalidOperationException("first"));
            ErrorLog.Write(path, new InvalidOperationException("second"));

            var text = File.ReadAllText(path);
            Assert.Contains("RatioMaster.NET " + AppVersion.Public, text, StringComparison.Ordinal);
            Assert.True(text.IndexOf("first", StringComparison.Ordinal) < text.IndexOf("second", StringComparison.Ordinal));

            File.WriteAllText(path, new string('x', 1_100_000));
            ErrorLog.Write(path, new InvalidOperationException("third"));
            Assert.InRange(new FileInfo(path).Length, 1, 10_000);

            // An error log that cannot be written is no reason for another error.
            ErrorLog.Write(this.directory, new InvalidOperationException("fourth"));
        }
    }
}
