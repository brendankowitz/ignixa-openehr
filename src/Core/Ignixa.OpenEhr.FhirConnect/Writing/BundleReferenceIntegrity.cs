// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One Bundle's reference namespace. Omitted entries keep their identities but never their payloads in the output.</summary>
internal sealed class BundleReferenceIntegrity(ICollection<FhirConnectIssue> issues)
{
    private readonly List<Entry> _entries = [];

    public Entry Add(string? type, string? id, string? fullUrl, Entry? enclosing = null)
    {
        var entry = new Entry(type, id, fullUrl, enclosing);
        _entries.Add(entry);
        return entry;
    }

    public void Prune()
    {
        var lost = _entries.Where(entry => entry.Resource is null).ToList();
        if (lost.Count == 0)
        {
            return;
        }

        var bases = _entries.Select(e => e.ServiceBase).OfType<string>().Distinct(StringComparer.Ordinal).Take(2).ToArray();
        var uniqueBase = bases is [var single] ? single : null;
        var incoming = (from entry in _entries
                        where entry.Resource is not null
                        from edge in entry.References
                        from key in entry.ReferenceKeys(edge.Text, uniqueBase)
                        select (key, entry, edge)).ToLookup(x => x.key, x => (x.entry, x.edge));

        // A dropped Reference may also be part of a source's committed label. Propagate newly withheld
        // identities until no more entries are lost; nothing is reinstated and sources need not precede targets.
        HashSet<(string Text, bool NeedsBase)> processed = [];
        while (lost.Count != 0)
        {
            var affected = lost.SelectMany(entry => entry.Keys()).Where(processed.Add).SelectMany(key => incoming[key]).Distinct().ToLookup(x => x.entry, x => x.edge);
            lost.Clear();
            foreach (var group in affected)
            {
                var entry = group.Key;
                if (entry.Resource is not { } resource)
                {
                    continue;
                }

                // Position all matching References before removing any enclosing Reference.
                var drops = group.Select(edge => (edge, location: entry.Locate(edge.Reference, resource)))
                    .Where(x => x.location.HasValue).ToList();
                foreach (var (edge, location) in drops)
                {
                    var (root, path) = location!.Value;
                    issues.Add(new WriteFailure(FhirConnectIssueCodes.UnresolvedReference, "Reference to a withheld Bundle entry was omitted")
                        .ToIssue(FhirConnectIssueSeverity.Warning, edge.Origin, path));
                    LocalReferenceIntegrity.Remove(edge.Reference, root);
                }

                if (drops.Count > 0 && !entry.Recheck!())
                {
                    entry.Resource = null;
                    lost.Add(entry);
                }
            }
        }
    }

    internal sealed class Entry(string? type, string? id, string? fullUrl, Entry? enclosing)
    {
        private readonly string? _full = fullUrl is null ? null : Normalize(fullUrl);
        private readonly (string Base, string Relative)? _rest = RestParts(fullUrl is null ? null : Normalize(fullUrl));
        public string? ServiceBase => _rest?.Base;
        public JsonObject? WrapperRoot { get; set; }
        public JsonObject? Resource { get; set; }
        public Func<bool>? Recheck { get; set; }
        public List<(JsonObject Reference, string Text, FhirWriteOrigin Origin)> References { get; } = [];

        internal (JsonObject Root, string Path)? Locate(JsonObject reference, JsonObject resource) =>
            LocalReferenceIntegrity.PathOf(reference, resource, out _) is { } path ? (resource, path) :
            WrapperRoot is { } root && LocalReferenceIntegrity.PathOf(reference, root, out _) is { } wrapperPath ? (root, wrapperPath) : null;

        public void Record(JsonObject reference, string text, FhirWriteOrigin origin)
        {
            References.Add((reference, text, origin));
            // Nested Bundles have their own relative namespace. An absolute identity is still identifiable
            // in the enclosing Bundle, without equating unrelated entries merely by a common id suffix.
            if (enclosing is not null && Uri.TryCreate(text, UriKind.Absolute, out _))
            {
                enclosing.Record(reference, text, origin);
            }
        }

        public IEnumerable<(string Text, bool NeedsBase)> Keys()
        {
            if (_full is not null)
            {
                yield return (_full, false);
            }

            var relative = !string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(id) ? type + "/" + id : _rest?.Relative;
            if (relative is not null)
            {
                yield return (relative, false);
                yield return (ServiceBase + relative, ServiceBase is null);
            }
        }

        public IEnumerable<(string Text, bool NeedsBase)> ReferenceKeys(string text, string? uniqueBase)
        {
            text = Normalize(text);
            yield return (text, false);
            if (RestParts(text) is { } parts && text.IndexOfAny(['?', '#']) < 0 && parts.Base == (ServiceBase ?? uniqueBase))
            {
                // A URN (or an entry without a fullUrl) provides no REST base of its own.
                yield return (parts.Relative, true);
            }
        }

        private static string Normalize(string text)
        {
            const string Uuid = "urn:uuid:";
            if (text.StartsWith(Uuid, StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(text.AsSpan(Uuid.Length), "D", out var guid))
            {
                return Uuid + guid.ToString("D");
            }

            return WithoutHistory(HttpUri(text) is { } uri ? uri.AbsoluteUri : text);
        }

        // A version is not a separate disclosure identity. Strip only a terminal path suffix,
        // never a base segment or text in a query/fragment; the emitted Reference remains untouched.
        private static string WithoutHistory(string text)
        {
            const string History = "/_history/";
            var end = text.IndexOfAny(['?', '#']);
            var path = text.AsSpan(0, end < 0 ? text.Length : end);
            var at = path.LastIndexOf(History, StringComparison.Ordinal);
            return at >= 0 && path[(at + History.Length)..] is { IsEmpty: false } version && !version.Contains('/')
                ? text.Remove(at, path.Length - at) : text;
        }

        private static (string Base, string Relative)? RestParts(string? text)
        {
            if (HttpUri(text) is not { } uri)
            {
                return null;
            }

            var path = uri.AbsolutePath;
            var last = path.LastIndexOf('/');
            var prefix = last > 0 ? path.LastIndexOf('/', last - 1) : -1;
            if (prefix < 0 || last == path.Length - 1 || !R4Schema.IsConcreteResource(path[(prefix + 1)..last]))
            {
                return null;
            }

            return (uri.GetLeftPart(UriPartial.Authority) + path[..(prefix + 1)], path[(prefix + 1)..]);
        }

        private static Uri? HttpUri(string? text) => Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? uri : null;
    }
}
