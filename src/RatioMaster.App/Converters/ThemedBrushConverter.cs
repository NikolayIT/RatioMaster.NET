namespace RatioMaster.App.Converters
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    using Avalonia;
    using Avalonia.Data.Converters;
    using Avalonia.Styling;

    /// <summary>Turns a value and the theme variant it is shown in into a brush of that theme.</summary>
    /// <typeparam name="TValue">The type of the value.</typeparam>
    public sealed class ThemedBrushConverter<TValue>(Func<TValue, string> resourceKey) : IMultiValueConverter
    {
        public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
            values is [TValue value, ThemeVariant theme] ? Converters.Resource(resourceKey(value), theme) : AvaloniaProperty.UnsetValue;
    }
}
