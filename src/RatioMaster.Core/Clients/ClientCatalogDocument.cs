namespace RatioMaster.Core.Clients
{
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>The on-disk shape of clients.json.</summary>
    internal sealed record ClientCatalogDocument
    {
        public string? Default { get; set; }

        /// <summary>Gets or sets the profiles. A file written by hand can have a null anywhere.</summary>
        public List<ClientProfileEntry?>? Clients { get; set; }
    }
}
