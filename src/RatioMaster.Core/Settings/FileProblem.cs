namespace RatioMaster.Core.Settings
{
    /// <summary>Why a file in the configuration folder could not be read.</summary>
    /// <param name="Message">What is wrong with it.</param>
    /// <param name="Copy">The copy that was made of it, or null when that failed as well.</param>
    public sealed record FileProblem(string Message, string? Copy);
}
