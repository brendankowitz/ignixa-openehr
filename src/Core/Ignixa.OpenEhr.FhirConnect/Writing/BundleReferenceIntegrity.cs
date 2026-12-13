// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One Bundle's reference namespace. Omitted entries keep their identities but never their payloads in the output.</summary>
internal sealed class BundleReferenceIntegrity(ICollection<FhirConnectIssue> issues, BundleReferenceIntegrity.Entry? enclosing = null)
{
    private readonly List<Entry> _entries = [];
    private const int ClaimLimit = 64;
    // Withholding the whole Bundle loses every entry, so it is reported as a withholding (fidelity Unmapped), not a schema problem.
    internal static FhirConnectIssue ExcessClaimsIssue(FhirWriteOrigin origin) =>
        new WriteFailure(FhirConnectIssueCodes.ResourceWithheld, "the entry has too many ambiguous identity claims; the Bundle is withheld")
            .ToIssue(FhirConnectIssueSeverity.Error, origin, "Bundle.entry");
    private BundleReferenceIntegrity Root => enclosing?.Root ?? this;
    public bool CanPublish { get; private set; } = true;
    private readonly List<Edge>? _unresolved = enclosing?.AttachNestedScope();
    private readonly HashSet<(Key Identity, string? Version)> _admitted = [];

    /// <summary>
    /// The most entries (members, wrappers, headers and cleanup claims) the outer Bundle and every Bundle nested in it may
    /// register together. Pruning is repeated until no more entries are withheld, so its work grows with this count.
    /// </summary>
    internal const int MaxEntries = 10_000;

    private int _entryCount;

    // One account for collection, resolution (including rechecks), removal and array compaction
    // across all namespaces. A later wave of omissions does not get a fresh allowance.
    private const int MaxReferenceWork = 100_000;
    private int _edgeWork;
    internal int ArraySlotsVisited { get; private set; }

    internal bool TryChargeReference(FhirWriteOrigin origin, string path)
    {
        if (!FitsReferenceBudget(origin, path, 1))
        {
            return false;
        }

        Root._edgeWork++;
        return true;
    }

    internal bool FitsReferenceBudget(FhirWriteOrigin origin, string path, int units)
    {
        if (Exhausted)
        {
            return false;
        }

        if (units > MaxReferenceWork - Root._edgeWork - Root.ArraySlotsVisited)
        {
            issues.Add(new WriteFailure(FhirConnectIssueCodes.ResourceWithheld,
                    $"Reference cleanup exceeds the {MaxReferenceWork}-unit work budget; the Bundle is withheld")
                .ToIssue(FhirConnectIssueSeverity.Error, origin, path));
            Root.CanPublish = false;
            return false;
        }

        return true;
    }

    // The entire scan fits before the first slot is touched. Account for the visits in the compaction loop.
    internal void VisitArraySlot() => Root.ArraySlotsVisited++;

    internal bool TryChargeContainedIndex(int slots, FhirWriteOrigin origin, string path)
    {
        if (!FitsReferenceBudget(origin, path, slots))
        {
            return false;
        }

        Root.ArraySlotsVisited += slots;
        return true;
    }

    // Register the identity for a slot already reserved by TryCharge. An ambiguous wrapper may use its slot
    // without registering any identity; its cleanup claims reserve their own slots.
    public Entry Register(string? type, string? id, BundleFullUrl? fullUrl) =>
        Track(new Entry(type, id, fullUrl, _admitted, issues, Root));

    /// <summary>
    /// Gets whether the whole Bundle is already withheld (an integrity budget or the claim limit was reached). Callers stop
    /// registering, admitting and traversing: nothing more can be published, and the index is known to be partial.
    /// </summary>
    public bool Exhausted => !Root.CanPublish;

    // Charged on the root, across every namespace, before the entry is registered. Past the budget the Bundle is
    // withheld: an index that stopped registering entries would prune against a partial set of identities, so it is
    // never consulted, and nothing is added to it any more.
    public bool TryCharge(FhirWriteOrigin origin)
    {
        if (Exhausted)
        {
            return false;
        }

        if (Root._entryCount == MaxEntries)
        {
            issues.Add(new WriteFailure(FhirConnectIssueCodes.ResourceWithheld,
                    $"the Bundle and the Bundles nested in it register more than {MaxEntries} entries and identity claims; the Bundle is withheld")
                .ToIssue(FhirConnectIssueSeverity.Error, origin, "Bundle.entry"));
            Root.CanPublish = false;
            return false;
        }

        Root._entryCount++;
        return true;
    }

    private Entry Track(Entry entry)
    {
        _entries.Add(entry);
        return entry;
    }

    // A duplicate property prevents JsonObject lookup. Enumerate the wire claims for cleanup only;
    // never select one of several spellings as the published identity.
    public static (string? Type, string? Id, string? FullUrl)[]? OmittedClaims(JsonElement resource, string? overrideId, string? fullUrl) =>
        Bounded(ResourceClaims(resource, overrideId, [fullUrl]));

    private static IEnumerable<(string? Type, string? Id, string? FullUrl)> ResourceClaims(JsonElement resource, string? overrideId, string?[] urls)
    {
        var types = StringClaims(resource, "resourceType");
        var ids = overrideId is null ? StringClaims(resource, "id") : [overrideId];
        return from type in types from id in ids from url in urls select (type, id, url);
    }

    public void AddOmittedWrapper(JsonElement wrapper, FhirWriteOrigin origin)
    {
        // Only an entry resource has an identity to retire. A wrapper without one (a response-only entry) may still
        // name a fullUrl, but no resource was ever published under it, so it must not prune an unrelated Reference.
        var resources = wrapper.EnumerateObject().Where(p => p.NameEquals("resource") && p.Value.ValueKind == JsonValueKind.Object)
            .Select(p => p.Value).ToArray();
        if (resources.Length == 0)
        {
            return;
        }

        var urls = StringClaims(wrapper, "fullUrl");
        var claims = Bounded(resources.SelectMany(resource => ResourceClaims(resource, null, urls)));
        if (claims is null)
        {
            if (Root.CanPublish)
            {
                issues.Add(ExcessClaimsIssue(origin));
                Root.CanPublish = false;
            }

            return;
        }

        foreach (var (type, id, fullUrl) in claims)
        {
            if (!TryCharge(origin))
            {
                return;
            }

            RegisterOmitted(type, id, fullUrl);
        }
    }

    // Limit enumeration before deduplication: repeating a resource property cannot restart an
    // unbounded product. Never prune with a truncated claim set.
    private static T[]? Bounded<T>(IEnumerable<T> claims)
    {
        var sample = claims.Take(ClaimLimit + 1).ToArray();
        return sample.Length <= ClaimLimit ? sample : null;
    }

    public void RegisterOmitted(string? type, string? id, string? fullUrl) =>
        Register(type, id is not null && PrimitiveText.IsValidId(id) ? id : null, BundleFullUrl.CleanupOnly(fullUrl));

    private static string?[] StringClaims(JsonElement obj, string name) => obj.ValueKind == JsonValueKind.Object
        ? [.. obj.EnumerateObject().Where(p => p.NameEquals(name) && p.Value.ValueKind == JsonValueKind.String)
            .Select(p => p.Value.GetString()).Distinct(StringComparer.Ordinal).Take(ClaimLimit + 1).DefaultIfEmpty()]
        : [null];

    // The Bundle header and resource-less wrappers own edges, but never a publication identity.
    public Entry RegisterUnidentifiedSource(JsonObject bundle) =>
        Track(new Entry(null, null, null, _admitted, issues, Root, bundle) { Recheck = static () => true });

    public void Prune()
    {
        if (!Root.CanPublish)
        {
            return; // Nothing is published, so nothing is pruned, and no work is spent on an index known to be partial.
        }

        bool withheld;
        do
        {
            while (PruneUntilNamespaceChanges())
            {
                // Rebuild the edge lookup after losing a base or introducing a cleanup claim.
            }

            if (Exhausted)
            {
                return;
            }

            // A commitment can belong to a descendant rather than to the source of a dropped
            // edge. No surviving source is released on the strength of its pre-prune check.
            withheld = false;
            foreach (var entry in _entries)
            {
                if (entry.Resource is not null && !entry.Recheck!())
                {
                    if (Exhausted)
                    {
                        return;
                    }

                    entry.Withhold();
                    withheld = true;
                }
            }
        }
        while (withheld);
    }

    private bool PruneUntilNamespaceChanges()
    {
        var lost = _entries.Where(entry => entry.Resource is null).ToList();
        if (lost.Count == 0 && _unresolved is null)
        {
            return false;
        }

        var bases = _entries.Where(e => e.Resource is not null).Select(e => e.ServiceBase).OfType<string>().CountBy(b => b).ToDictionary();
        var uniqueBase = bases.Count == 1 ? bases.Keys.First() : null;
        var known = _entries.SelectMany(entry => entry.Keys()).ToHashSet();
        var surviving = _entries.Where(entry => entry.Resource is not null).SelectMany(entry => entry.Keys())
            .CountBy(key => key).ToDictionary();

        // Differently spelled claims that normalize alike are distinct identities. A spelling that
        // matches neither exactly cannot choose between them, so losing any one of them removes it.
        var ambiguous = known.Where(key => key.Scope == Namespace.Claim).CountBy(key => Entry.Normalized(key.Text))
            .Where(group => group.Value > 1).Select(group => group.Key).ToHashSet();
        _unresolved?.Clear();
        var incoming = ResolveEdges(known, uniqueBase).ToLookup(x => x.Key, x => (entry: x.Source, edge: x.Edge));
        if (Exhausted)
        {
            return false; // ResolveEdges stopped early; do not use the incomplete lookup.
        }

        // A dropped Reference may also be part of a source's committed label. Propagate newly withheld
        // identities until no more entries are lost; nothing is reinstated and sources need not precede targets.
        HashSet<Key> processed = [];
        while (lost.Count != 0)
        {
            var affected = lost.SelectMany(entry => entry.Keys())
                .Where(key => (surviving.GetValueOrDefault(key) == 0 || ambiguous.Contains(key)) && processed.Add(key))
                .SelectMany(key => incoming[key]).Distinct().ToLookup(x => x.entry, x => x.edge);
            lost.Clear();
            foreach (var group in affected)
            {
                var entry = group.Key;
                if (entry.Resource is not { } resource)
                {
                    continue;
                }

                // Position all matching References before removing any enclosing Reference.
                var drops = new ReferenceRemovalBatch(Root, issues, new WriteFailure(FhirConnectIssueCodes.UnresolvedReference,
                    "Reference to a withheld Bundle entry was omitted"));
                foreach (var edge in group)
                {
                    if (entry.Locate(edge.Reference, resource) is { } location
                        && !drops.TryAdd(edge.Reference, location.Root, edge.Origin, location.Path))
                    {
                        return false;
                    }
                }

                if (!drops.Apply())
                {
                    return false;
                }

                if (drops.Any && !entry.Recheck!())
                {
                    if (Exhausted)
                    {
                        return false;
                    }

                    foreach (var key in entry.Keys())
                    {
                        surviving[key]--;
                    }

                    entry.Withhold();
                    if (entry.HasRejectedClaim || (entry.ServiceBase is { } service && --bases[service] == 0))
                    {
                        return true;
                    }

                    lost.Add(entry);
                }
            }
        }

        return false;
    }

    private IEnumerable<(Key Key, Entry Source, Edge Edge)> ResolveEdges(HashSet<Key> known, string? uniqueBase)
    {
        foreach (var entry in _entries.Where(e => e.Resource is not null))
        {
            foreach (var edge in entry.References)
            {
                if (!TryChargeReference(edge.Origin, "Reference.reference"))
                {
                    yield break;
                }

                var serviceBase = edge.ServiceBase ?? entry.ServiceBase ?? uniqueBase;
                if (Entry.Resolve(edge.Text, serviceBase, known) is { } key && known.Contains(key))
                {
                    yield return (key, entry, edge);
                }
                else if (_unresolved is not null && UriIdentity.HasScheme(edge.Text))
                {
                    // Only an absolute reference not claimed in this namespace can resolve outside it. Recognize
                    // it by its scheme, as a fullUrl is: System.Uri refuses some valid ones, such as file:/path.
                    _unresolved.Add(edge with { ServiceBase = serviceBase });
                }
            }
        }
    }

    // Claim: a fullUrl exactly as written, which decides a Reference spelled the same way. Admission keeps its
    // normalized identity unique per version, so differently spelled claims coexist only with distinct versions.
    // Exact: a normalized absolute identity, consulted only when no claim matches the text exactly.
    internal enum Namespace { Exact, NoBase, AnyBase, Claim }

    internal readonly record struct Key(string Text, Namespace Scope = Namespace.Exact);

    internal readonly record struct Edge(JsonObject Reference, string Text, FhirWriteOrigin Origin, string? ServiceBase = null);

    internal sealed class Entry(string? type, string? id, BundleFullUrl? fullUrl, HashSet<(Key Identity, string? Version)> admitted,
        ICollection<FhirConnectIssue> issues, BundleReferenceIntegrity root, JsonObject? header = null)
    {
        private readonly string? _full = fullUrl is null ? null : Normalize(fullUrl.Claim);
        private readonly (string Base, string Relative)? _rest = BundleFullUrl.RestParts(HttpUri(fullUrl?.Claim));

        // A withheld claim retires the REST identity its path names even behind a query or fragment.
        private readonly (string Base, string Relative)? _claimedPath = BundleFullUrl.RestPathParts(HttpUri(fullUrl?.Claim));
        private readonly string? _relative = !string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(id) ? type + "/" + id : null;
        private readonly List<Edge> _direct = [];
        private List<List<Edge>>? _nested;
        public string? PublishedFullUrl { get; private set; }
        public BundleReferenceIntegrity Root { get; } = root;
        public string? ServiceBase => PublishedFullUrl is null ? null : _rest?.Base;
        public bool HasRejectedClaim => fullUrl is not null && PublishedFullUrl is null;
        public JsonObject? WrapperRoot { get; set; }
        public JsonObject? Resource { get; private set; } = header;
        public Func<bool>? Recheck { get; set; }
        public IEnumerable<Edge> References => _nested is null ? _direct : _direct.Concat(_nested.SelectMany(edges => edges));

        internal (JsonObject Root, string Path)? Locate(JsonObject reference, JsonObject resource) =>
            LocalReferenceIntegrity.PathOf(reference, resource, out _) is { } path ? (resource, path) :
            WrapperRoot is { } root && LocalReferenceIntegrity.PathOf(reference, root, out _) is { } wrapperPath ? (root, wrapperPath) : null;

        public void Record(JsonObject reference, string text, FhirWriteOrigin origin)
        {
            if (Root.TryChargeReference(origin, "Reference.reference"))
            {
                _direct.Add(new(reference, text, origin));
            }
        }

        public List<Edge> AttachNestedScope()
        {
            List<Edge> unresolved = [];
            (_nested ??= []).Add(unresolved);
            return unresolved;
        }

        public void Withhold() => Resource = null;

        public void Publish(MemberAdmission member, FhirWriteOrigin origin)
        {
            if (AdmitFullUrl(member.Version) is { } problem)
            {
                issues.Add(WriteFailure.Conflict(problem).ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry.fullUrl"));
            }

            Resource = member.Resource;
        }

        private string? AdmitFullUrl(string? version)
        {
            if (fullUrl?.Candidate is not { } candidate)
            {
                return null;
            }

            if (BundleFullUrl.NamesAnotherResource(candidate, _relative))
            {
                return "the RESTful fullUrl does not name the entry's resource type and id, so the entry gets no fullUrl";
            }

            // Admission is canonical: the first spelling of an identity and version wins, and a later spelling
            // with the same UriIdentity canonical form is refused rather than published as distinct.
            if (!admitted.Add((Normalized(candidate), version)))
            {
                return "another entry already has this fullUrl, or an equivalent spelling of it, and version, and fullUrls must be unique per version, so this entry gets no fullUrl";
            }

            PublishedFullUrl = candidate;
            return null;
        }

        public IEnumerable<Key> Keys()
        {
            // A withheld entry retains its original claim for cleanup, never for inferring a service base.
            var omitted = Resource is null;
            var full = omitted || PublishedFullUrl is not null ? _full : null;
            var service = omitted ? _claimedPath?.Base : ServiceBase;
            if (full is not null)
            {
                yield return ClaimKey(fullUrl!.Claim);
                yield return new(full);
            }

            var relative = _relative ?? (omitted ? _claimedPath?.Relative : null);
            if (relative is not null)
            {
                yield return new(relative, Namespace.AnyBase);
                if (service is null)
                {
                    yield return new(relative, Namespace.NoBase);
                }
                else if (service + relative != full)
                {
                    yield return new(service + relative);
                }
            }

            if (omitted && _claimedPath is { } claim && claim.Relative != relative)
            {
                // Resolve first recognizes a relative spelling, then checks the referring base.
                // A withheld Patient/p claiming A/Patient/wrong has both identities at A, not at B.
                yield return new(claim.Relative, Namespace.AnyBase);
                var scoped = claim.Base + claim.Relative;
                if (scoped != full)
                {
                    yield return new(scoped);
                }
            }
        }

        public static Key? Resolve(string text, string? serviceBase, HashSet<Key> known)
        {
            // An exact claim, withheld or not, takes priority over every spelling that merely normalizes to it:
            // first as written, then without a terminal history suffix but with its spelling preserved.
            if (known.Contains(ClaimKey(text)))
            {
                return ClaimKey(text);
            }

            var versionless = ClaimKey(WithoutHistory(text));
            if (known.Contains(versionless))
            {
                return versionless;
            }

            text = Normalize(text);
            var exact = new Key(text);
            if (known.Contains(exact))
            {
                return exact;
            }

            if (known.Contains(new Key(text, Namespace.AnyBase)))
            {
                // This is a relative Type/id. Never match a different named service just because the
                // suffix agrees. A target with a URN can be inferred only when no scoped identity matches.
                var scoped = new Key(serviceBase + text);
                return serviceBase is null ? new(text, Namespace.AnyBase) :
                    known.Contains(scoped) ? scoped : new(text, Namespace.NoBase);
            }

            return BundleFullUrl.RestParts(HttpUri(text)) is { } parts && text.IndexOfAny(['?', '#']) < 0 && parts.Base == serviceBase
                ? new(parts.Relative, Namespace.NoBase) : null;
        }

        // Reference resolution consults this identity first: a fullUrl exactly as written.
        private static Key ClaimKey(string claim) => new(claim, Namespace.Claim);

        public static Key Normalized(string claim) => new(Normalize(claim));

        private static string Normalize(string text) => ReferenceIdentity.Key(text);

        // A version is not a separate disclosure identity. Strip only a terminal path suffix,
        // never a base segment or text in a query/fragment; the emitted Reference remains untouched.
        private static string WithoutHistory(string text) => ReferenceIdentity.WithoutHistory(text);

        private static Uri? HttpUri(string? text) => Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? uri : null;
    }
}
