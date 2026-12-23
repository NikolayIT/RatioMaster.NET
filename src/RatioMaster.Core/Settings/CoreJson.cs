namespace RatioMaster.Core.Settings
{
    using System.Text.Json;
    using System.Text.Json.Serialization.Metadata;

    using RatioMaster.Core.Sessions;

    /// <summary>
    /// Reads the settings and session files, which people also edit by hand: a null where a value belongs ("window": null)
    /// leaves the default in place instead of bringing the program down when the value is used.
    /// </summary>
    internal static class CoreJson
    {
        private static readonly JsonSerializerOptions Lenient = new(CoreJsonContext.Default.Options)
        {
            TypeInfoResolver = CoreJsonContext.Default.WithAddedModifier(IgnoreNullsWhereValuesBelong),
            Converters = { new FiniteNumberConverter() },
        };

        public static AppSettings ReadSettings(string json)
        {
            var settings = Read<AppSettings>(json) ?? new AppSettings();
            return settings with { Columns = [.. settings.Columns.Where(column => column?.Name is not null)] };
        }

        public static SessionDocument ReadSession(string json)
        {
            var document = Read<SessionDocument>(json) ?? new SessionDocument();
            document.Torrents.RemoveAll(entry => entry is null);
            return document;
        }

        private static T? Read<T>(string json) => JsonSerializer.Deserialize(json, (JsonTypeInfo<T>)Lenient.GetTypeInfo(typeof(T)));

        private static void IgnoreNullsWhereValuesBelong(JsonTypeInfo type)
        {
            foreach (var property in type.Properties)
            {
                if (!property.IsSetNullable && !property.PropertyType.IsValueType && property.Set is { } set)
                {
                    property.Set = (target, value) =>
                    {
                        if (value is not null)
                        {
                            set(target, value);
                        }
                    };
                }
            }
        }
    }
}
