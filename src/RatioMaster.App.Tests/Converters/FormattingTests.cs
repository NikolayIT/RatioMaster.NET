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
        public void LongLinesLeaveRoomForTheOthers()
        {
            var name = new string('n', 200);
            Assert.Equal($"{name}: bad", Formatting.FirstLines([$"{name}: bad"]));

            var lines = Formatting.FirstLines([$"{name}: bad", "short: bad", $"A{name}: also bad", "4", "5"]).Split(Environment.NewLine);

            Assert.Equal([$"{name[..80]}…{name[..74]}: bad", "short: bad", $"A{name[..79]}…{name[..69]}: also bad", "... (+2)"], lines);
            Assert.Equal((160, 160), (lines[0].Length, lines[2].Length));

            Assert.Equal($"one two: bad{Environment.NewLine}2", Formatting.FirstLines(["one\ntwo: bad", "2"]));
        }

        /// <summary>A symbol of two parts stays whole or goes.</summary>
        [Theory]
        [InlineData(79, "")]
        [InlineData(80, "")]
        [InlineData(81, "")]
        [InlineData(100, "n")]
        public void ALongLineIsNotCutInsideASymbol(int before, string more)
        {
            var symbols = string.Concat(Enumerable.Repeat("\U0001F600", 100));
            var line = Formatting.FirstLines([new string('n', before) + symbols + more, "2"]).Split(Environment.NewLine)[0];

            Assert.InRange(line.Length, 158, 160);
            Assert.DoesNotContain('\uFFFD', System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(line)));
        }

        [Fact]
        public void WhatWasNotTodayHasItsDate()
        {
            var noon = new DateTimeOffset(DateTime.Today.AddHours(12));
            Assert.Equal("12:00:00", Formatting.Moment(noon, force24Hour: true));
            Assert.Equal(noon.AddDays(-1).ToString("d", CultureInfo.CurrentCulture) + " 12:00:00", Formatting.Moment(noon.AddDays(-1), force24Hour: true));
        }
    }
}
