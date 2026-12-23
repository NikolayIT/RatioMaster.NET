namespace RatioMaster.Core.Settings
{
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Takes a number that is too large for the program (1e999) for a mistake in the file, as it is with the whole numbers. It
    /// would be read as infinite otherwise, which is no size for a window, and which cannot be written again.
    /// </summary>
    internal sealed class FiniteNumberConverter : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var value = reader.GetDouble();
            return double.IsFinite(value) ? value : throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
}
