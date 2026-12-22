namespace RatioMaster.Core.Clients
{
    using System.Globalization;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    using RatioMaster.Core.Resources;

    /// <summary>
    /// The set of client emulation profiles. Loads the built-in clients.json and, optionally, a
    /// user clients.json that adds or overrides profiles by name.
    /// </summary>
    public sealed partial class ClientProfileCatalog
    {
        private const string EmbeddedResourceName = "RatioMaster.Core.Clients.clients.json";

        private readonly Dictionary<string, ClientProfile> byName;
        private readonly List<ClientProfile> profiles;

        private ClientProfileCatalog(List<ClientProfile> profiles, string defaultName)
        {
            this.profiles = profiles;
            this.byName = profiles.ToDictionary(p => p.Name, StringComparer.Ordinal);
            this.DefaultName = defaultName;
            this.Families = profiles.Select(p => p.Family).Distinct(StringComparer.Ordinal).ToArray();
        }

        /// <summary>Gets all profiles in catalog order (family order, newest version first per family).</summary>
        public IReadOnlyList<ClientProfile> Profiles => this.profiles;

        /// <summary>Gets the distinct family names in catalog order.</summary>
        public IReadOnlyList<string> Families { get; }

        /// <summary>Gets the name of the default profile.</summary>
        public string DefaultName { get; }

        public ClientProfile Default => this.byName[this.DefaultName];

        /// <summary>Loads the built-in catalog, then merges a user file when present. Throws when the user file is unusable.</summary>
        public static ClientProfileCatalog Load(string? userFilePath = null)
        {
            var document = ReadEmbedded();
            if (userFilePath is not null && File.Exists(userFilePath))
            {
                var userDocument = ReadFile(userFilePath);
                document = Merge(document, userDocument);
            }

            return FromDocument(document);
        }

        /// <summary>
        /// Like <see cref="Load(string?)"/>, but a broken user file never prevents the catalog from loading: the
        /// built-in profiles are returned and <paramref name="userFileError"/> says what was wrong with the file.
        /// </summary>
        public static ClientProfileCatalog Load(string? userFilePath, out string? userFileError)
        {
            try
            {
                userFileError = null;
                return Load(userFilePath);
            }
            catch (Exception ex) when (userFilePath is not null && ex is InvalidOperationException or JsonException)
            {
                userFileError = ex.Message;
                return Load();
            }
        }

        /// <summary>Parses a catalog from JSON text (used by tests and the user-file loader).</summary>
        public static ClientProfileCatalog Parse(string json)
        {
            var document = Deserialize(json) ?? throw new InvalidOperationException(Strings.CatalogEmpty);
            return FromDocument(document);
        }

        public bool Contains(string name) => this.byName.ContainsKey(name);

        /// <summary>
        /// Gets a profile by its name. For a version that is not there any more it is the newest one of the same client, and
        /// for a client that is not there at all the default one.
        /// </summary>
        public ClientProfile GetByName(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            if (this.byName.TryGetValue(name, out var profile))
            {
                return profile;
            }

            // The longest that fits: "BitTorrent Web 1.0" is not a version of BitTorrent when there is a BitTorrent Web.
            var client = this.Families.Where(family => (name + " ").StartsWith(family + " ", StringComparison.Ordinal)).MaxBy(family => family.Length);
            return this.profiles.Find(p => p.Family == client) ?? this.Default;
        }

        public bool TryGet(string name, out ClientProfile profile) => this.byName.TryGetValue(name, out profile!);

        /// <summary>Gets the profile of one version of a family. A user file can give it a name that is not made of the two.</summary>
        public ClientProfile? Find(string family, string version) => this.profiles.Find(p => p.Family == family && p.Version == version);

        /// <summary>Versions available for a family, in catalog order.</summary>
        public IReadOnlyList<string> VersionsOf(string family) =>
            this.profiles.Where(p => string.Equals(p.Family, family, StringComparison.Ordinal)).Select(p => p.Version).ToArray();

        private static ClientProfileCatalog FromDocument(ClientCatalogDocument document)
        {
            if (document.Clients is not { Count: > 0 } entries)
            {
                throw new InvalidOperationException(Strings.CatalogNoClients);
            }

            var profiles = entries.Select(c => (c ?? new ClientProfileEntry()).ToProfile()).ToList();
            var names = new HashSet<string>(StringComparer.Ordinal);
            var versions = new HashSet<(string, string)>();
            for (var i = 0; i < profiles.Count; i++)
            {
                var profile = profiles[i];
                if (!names.Add(profile.Name))
                {
                    throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, Strings.CatalogDuplicateName, profile.Name));
                }

                if (!versions.Add((profile.Family, profile.Version)))
                {
                    // A copy of another one with only the name changed: the lists of families and versions tell them apart by it.
                    var version = profile.Name;
                    for (var number = 2; !versions.Add((profile.Family, version)); number++)
                    {
                        version = $"{profile.Name} ({number})";
                    }

                    profiles[i] = profile with { Version = version };
                }
            }

            var defaultName = document.Default is { Length: > 0 } d && names.Contains(d) ? d : profiles[0].Name;
            return new ClientProfileCatalog(profiles, defaultName);
        }

        private static ClientCatalogDocument Merge(ClientCatalogDocument builtIn, ClientCatalogDocument user)
        {
            var merged = new List<ClientProfileEntry?>(builtIn.Clients ?? []);
            foreach (var entry in user.Clients ?? [])
            {
                var index = merged.FindIndex(c => string.Equals(c?.Name, entry?.Name, StringComparison.Ordinal));
                if (index >= 0)
                {
                    merged[index] = entry;
                }
                else
                {
                    merged.Insert(PlaceOf(entry, merged), entry);
                }
            }

            return new ClientCatalogDocument
            {
                Default = user.Default ?? builtIn.Default,
                Clients = merged,
            };
        }

        /// <summary>
        /// Gets where a client that is not built in belongs: before the older versions of it, as the first one is taken for the
        /// newest, and at the end when there are none.
        /// </summary>
        private static int PlaceOf(ClientProfileEntry? entry, List<ClientProfileEntry?> clients)
        {
            var numbers = NumbersOf(entry?.Version);
            var older = clients.FindIndex(client => client?.Family == entry?.Family && NumbersOf(client?.Version).AsSpan().SequenceCompareTo(numbers) < 0);
            return older >= 0 ? older : clients.Count;
        }

        /// <summary>
        /// Reads the numbers of a version that are compared one after another: 7, 11, 0 and 47255 of "7.11.0 (47255)". The one of
        /// "5.2.4 beta 2" is not among them, as that is no newer than 5.2.4.
        /// </summary>
        private static int[] NumbersOf(string? version) =>
            [.. NumberRegex().Matches(version ?? string.Empty).Select(number => int.Parse(number.Value, CultureInfo.InvariantCulture))];

        [GeneratedRegex(@"(?<=^[^0-9]*[0-9.]*)[0-9]{1,9}|(?<=\()[0-9]{1,9}(?=\))")]
        private static partial Regex NumberRegex();

        private static ClientCatalogDocument ReadEmbedded()
        {
            using var stream = typeof(ClientProfileCatalog).Assembly.GetManifestResourceStream(EmbeddedResourceName)
                ?? throw new InvalidOperationException($"Embedded resource '{EmbeddedResourceName}' is missing.");
            using var reader = new StreamReader(stream);
            return Deserialize(reader.ReadToEnd()) ?? throw new InvalidOperationException("The built-in client catalog is empty.");
        }

        private static ClientCatalogDocument ReadFile(string path)
        {
            try
            {
                return Deserialize(File.ReadAllText(path)) ?? throw new InvalidOperationException(Strings.CatalogUserEmpty);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, Strings.CatalogUserCannotRead, path, ex.Message), ex);
            }
        }

        private static ClientCatalogDocument? Deserialize(string json) =>
            JsonSerializer.Deserialize(json, ClientCatalogJsonContext.Default.ClientCatalogDocument);
    }
}
