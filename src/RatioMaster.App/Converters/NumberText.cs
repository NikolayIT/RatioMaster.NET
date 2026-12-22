namespace RatioMaster.App.Converters
{
    using System;
    using System.Globalization;
    using System.Text;

    using Avalonia.Data.Converters;

    /// <summary>
    /// How the number boxes read and show their numbers. The number is shown in the user's regional format, and both a
    /// point and a comma are read as the decimal separator: left to itself, .NET takes the one that is not the user's for
    /// a thousands separator, so "1.5" would become 15 in German.
    /// </summary>
    public sealed class NumberText : IValueConverter
    {
        private const NumberStyles WholeStyle = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign;

        /// <summary>As many decimal places as the boxes show.</summary>
        private const int Places = 6;

        private readonly NumberStyles style;
        private readonly string format;

        private NumberText(NumberStyles style, string format)
        {
            this.style = style;
            this.format = format;
        }

        /// <summary>Gets the texts of whole numbers.</summary>
        public static NumberText Whole { get; } = new(WholeStyle, "0");

        /// <summary>Gets the texts of numbers that may have a fraction.</summary>
        public static NumberText Fraction { get; } = new(WholeStyle | NumberStyles.AllowDecimalPoint, "0.######");

        /// <summary>Reads a number that may have a fraction; false when the text is not one.</summary>
        public static bool TryParse(string? text, out decimal value) => TryParse(text, Fraction.style, out value);

        /// <summary>Shows a number that may have a fraction.</summary>
        public static string Format(decimal value) => Fraction.TextOf(value, CultureInfo.CurrentCulture);

        /// <summary>Text to number. The box keeps the number it has while the text is not one.</summary>
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            TryParse(value as string, this.style, out var number) ? number : throw new FormatException();

        /// <summary>Number to text.</summary>
        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is decimal number ? this.TextOf(number, culture) : null;

        private static bool TryParse(string? text, NumberStyles style, out decimal value) =>
            decimal.TryParse(Normalize(text), style, CultureInfo.InvariantCulture, out value);

        /// <summary>Puts the digits (Arabic keyboards type their own), the decimal separator and the sign into the form .NET reads.</summary>
        private static string Normalize(string? text)
        {
            var normalized = new StringBuilder();
            foreach (var c in text ?? string.Empty)
            {
                if (CharUnicodeInfo.GetDecimalDigitValue(c) is >= 0 and var digit)
                {
                    normalized.Append((char)('0' + digit));
                }
                else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format)
                {
                    normalized.Append(c switch
                    {
                        ',' or '\u066B' => '.',
                        '\u2212' => '-',
                        _ => c,
                    });
                }
            }

            return normalized.ToString();
        }

        /// <summary>
        /// Never rounds up: a torrent that is 99.9999999 percent finished would show 100, and as the box reads its text again
        /// when it is left, become a complete one.
        /// </summary>
        private string TextOf(decimal value, CultureInfo culture) => decimal.Round(value, Places, MidpointRounding.ToZero).ToString(this.format, culture);
    }
}
