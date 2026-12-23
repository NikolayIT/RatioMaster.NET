namespace RatioMaster.App.Pictures
{
    /// <summary>What is cut off, by language: the same text is often cut off in several views.</summary>
    internal sealed class CutReport
    {
        private readonly Dictionary<(string Language, string Text), List<string>> views = [];

        public bool IsEmpty => this.views.Count == 0;

        public void Add(string language, string view, string text)
        {
            if (!this.views.TryGetValue((language, text), out var known))
            {
                this.views[(language, text)] = known = [];
            }

            if (!known.Contains(view))
            {
                known.Add(view);
            }
        }

        public void Write(TextWriter output)
        {
            foreach (var language in this.views.GroupBy(entry => entry.Key.Language))
            {
                output.WriteLine($"{language.Key}:");
                foreach (var ((_, text), known) in language)
                {
                    output.WriteLine($"  {text} [{string.Join(", ", known)}]");
                }
            }
        }
    }
}
