namespace RatioMaster.App.Services
{
    using System.Collections.Generic;

    /// <summary>What another start of the program leaves for the one that runs: to come up, and to open some files.</summary>
    /// <param name="Path">The file the request is in.</param>
    /// <param name="Files">The files to open, none when the program was started without any.</param>
    internal sealed record InstanceRequest(string Path, IReadOnlyList<string> Files);
}
