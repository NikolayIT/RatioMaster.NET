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

        [Theory]
        [InlineData(-1, "—")]
        [InlineData(0, "0 bytes")]
        [InlineData(1536, "1.50 KB")]
        [InlineData(1536 * 1024, "1.50 MB")]
        [InlineData(1536L * 1024 * 1024, "1.50 GB")]
        [InlineData(1536L * 1024 * 1024 * 1024, "1.50 TB")]
        public void SizesHaveTheirUnit(long value, string expected) =>
            Assert.Equal(expected.Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal), Formatting.Bytes(value));

        [Fact]
        public void WhatWasNotTodayHasItsDate()
        {
            var noon = new DateTimeOffset(DateTime.Today.AddHours(12));
            Assert.Equal("12:00:00", Formatting.Moment(noon, force24Hour: true));
            Assert.Equal(noon.AddDays(-1).ToString("d", CultureInfo.CurrentCulture) + " 12:00:00", Formatting.Moment(noon.AddDays(-1), force24Hour: true));
        }
    }
}
