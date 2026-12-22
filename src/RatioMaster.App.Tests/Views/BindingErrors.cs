namespace RatioMaster.App.Tests.Views
{
    using System.Globalization;

    using Avalonia.Logging;

    /// <summary>Collects what Avalonia only writes to its log: bindings that do not work.</summary>
    internal sealed class BindingErrors : ILogSink, IDisposable
    {
        private readonly ILogSink? previous = Logger.Sink;

        public BindingErrors() => Logger.Sink = this;

        public List<string> Messages { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area == LogArea.Binding;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            this.Log(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
        {
            if (this.IsEnabled(level, area))
            {
                var values = string.Join(" | ", propertyValues.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)));
                this.Messages.Add($"{source}: {messageTemplate} ({values})");
            }
        }

        public void Dispose() => Logger.Sink = this.previous;
    }
}
