namespace RatioMaster.Core.Tracker
{
    /// <summary>Thrown when a tracker request cannot be completed.</summary>
    public sealed class TrackerException : Exception
    {
        public TrackerException(string message)
            : base(message)
        {
        }

        public TrackerException(string message, Exception innerException)
            : base(message, innerException)
        {
        }

        /// <summary>Gets the round-trip that failed, for the Tracker tab, or null when there was none.</summary>
        public TrackerExchange? Exchange { get; init; }
    }
}
