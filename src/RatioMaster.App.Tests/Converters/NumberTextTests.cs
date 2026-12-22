namespace RatioMaster.App.Tests.Converters
{
    using System.Globalization;

    using RatioMaster.App.Converters;

    public sealed class NumberTextTests
    {
        [Theory]
        [InlineData("60", 60)]
        [InlineData(" 60 ", 60)]
        [InlineData("1.5", 1.5)]
        [InlineData("1,5", 1.5)]
        [InlineData("-2,25", -2.25)]
        [InlineData("\u22123", -3)]
        [InlineData("\u0661\u0662\u066B\u0665", 12.5)]
        [InlineData("\u200E60\u200F", 60)]
        public void ReadsBothDecimalSeparatorsAndEveryKindOfDigit(string text, double expected)
        {
            Assert.True(NumberText.TryParse(text, out var value));
            Assert.Equal((decimal)expected, value);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("1.500,5")]
        [InlineData("1e5")]
        [InlineData("-")]
        [InlineData("6 0")]
        [InlineData("NaN")]
        public void RefusesWhatIsNotANumber(string? text) => Assert.False(NumberText.TryParse(text, out _));

        [Fact]
        public void AWholeNumberHasNoFraction()
        {
            Assert.Equal(12m, NumberText.Whole.Convert("12", typeof(decimal?), null, CultureInfo.InvariantCulture));
            Assert.Throws<FormatException>(() => NumberText.Whole.Convert("12.5", typeof(decimal?), null, CultureInfo.InvariantCulture));
            Assert.Throws<FormatException>(() => NumberText.Whole.Convert("12.", typeof(decimal?), null, CultureInfo.InvariantCulture));
        }

        [Theory]
        [InlineData("en-US", "1.5")]
        [InlineData("de-DE", "1,5")]
        [InlineData("bg-BG", "1,5")]
        public void ShowsTheNumberInTheRegionalFormat(string culture, string expected)
        {
            var regional = CultureInfo.GetCultureInfo(culture);
            var text = NumberText.Fraction.ConvertBack(1.5m, typeof(string), null, regional);

            Assert.Equal(expected, text);
            Assert.Equal(1.5m, NumberText.Fraction.Convert(text, typeof(decimal?), null, regional));
        }

        [Theory]
        [InlineData("99.9999999", "99.999999")]
        [InlineData("100", "100")]
        [InlineData("0.29", "0.29")]
        [InlineData("-0.0000009", "0")]
        public void ATorrentThatIsNotCompleteDoesNotShowAsComplete(string value, string expected) =>
            Assert.Equal(expected, NumberText.Fraction.ConvertBack(decimal.Parse(value, CultureInfo.InvariantCulture), typeof(string), null, CultureInfo.InvariantCulture));

        [Fact]
        public void AnEmptyBoxHasNoText() => Assert.Null(NumberText.Fraction.ConvertBack(null, typeof(string), null, CultureInfo.InvariantCulture));
    }
}
