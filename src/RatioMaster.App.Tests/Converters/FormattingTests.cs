namespace RatioMaster.App.Tests.Converters
{
    using System.Globalization;

    using RatioMaster.App.Converters;

    public sealed class FormattingTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(12.34, 12.3)]
        [InlineData(12.36, 12.4)]
        [InlineData(99.94, 99.9)]
        [InlineData(99.96, 99.9)]
        [InlineData(99.9999999, 99.9)]
        [InlineData(100, 100)]
        public void OnlyWhatIsCompleteHasAHundredPercent(double value, double shown) =>
            Assert.Equal((shown / 100).ToString("P1", CultureInfo.CurrentCulture), Formatting.Percent(value));
    }
}
