// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>The one-subject check of a source (D4, design §1).</summary>
internal sealed partial class FhirSource
{
    /// <summary>
    /// Returns whether the resources of the source positively name more than one subject. Each <c>subject</c> or
    /// <c>patient</c> Reference, every repetition of a repeating one included, is known by facts: the canonical identity its literal names (a relative one in the
    /// origin's REST base, or its text without one), whether or not it resolves; the resource it resolves to, the aliases
    /// that resource is resolved by and its identifiers; an identifier, also from a conditional
    /// <c>Patient?identifier=system|value</c>. An identifier is a fact only with both a system and a value. Two subjects conflict when they share no fact but have a fact of the same
    /// kind (the same identifier system): that proves two people. Subjects with nothing comparable are not a proven conflict.
    /// </summary>
    /// <remarks>
    /// Each lookup of a distinct subject literal in its lookup scope, a miss included, is a reference resolution of the call
    /// (<see cref="SourceLimits.MaxDereferences"/>); past that budget a subject cannot be known, so
    /// <see cref="SubjectCheck.TooMuchWork"/> is returned. Every
    /// distinct fact text is built and hashed once and then handled as a number, and a target's facts are built once
    /// however many subjects name it. Only subjects that share a kind are compared, and a subject that shares a fact
    /// with every other subject of that kind needs no pairwise comparison, so the usual source (every reference names
    /// one patient) costs linear work. All of it is charged to the call's <see cref="SourceWork"/> before it is done
    /// (a fact one step per started KiB of its text); when the check would spend it, one subject is not established and
    /// <see cref="SubjectCheck.TooMuchWork"/> is returned. A subject admission dropped, wholly or in part (a repetition,
    /// or a member of its Reference), a resource the source supplied that a subject names but admission did not read,
    /// or a subject that names several read resources (each beside another subject), an identifier admission dropped from the resource a subject resolves to, wholly or in
    /// part, or any position past the retained ones, could name another person or hide one, so
    /// <see cref="SubjectCheck.Unreadable"/> is returned.
    /// </remarks>
    internal SubjectCheck CheckSubjects()
    {
        if (_rejections.Overflowed)
        {
            return SubjectCheck.Unreadable; // Any subject may be among the positions not retained.
        }

        var table = new SubjectFacts(this);
        List<int[]> subjects = [];
        HashSet<int[]> distinct = new(FactSetComparer.Instance);
        var namesUnread = false;
        foreach (var resource in _resources)
        {
            foreach (var name in (string[])["subject", "patient"])
            {
                if (R4Schema.Element(resource.ResourceType, name) is not { } element
                    || !element.Types.Contains("Reference", StringComparer.Ordinal))
                {
                    continue;
                }

                // A subject admission dropped (the member, a repetition, or a member of a Reference) would name someone
                // the check cannot see: one bad repetition would hide every subject of its array.
                if (_rejections.Reached(resource.Json, name) is not null)
                {
                    return SubjectCheck.Unreadable;
                }

                // Every repetition of a repeating member (Account.subject, Contract.subject) is a subject of its own.
                var member = resource.Json[name];
                IEnumerable<JsonNode?> references = element.IsCollection ? (member as JsonArray)?.AsEnumerable() ?? [] : new[] { member };
                foreach (var reference in references.OfType<JsonObject>())
                {
                    if (!_rejections.IsWhole(reference))
                    {
                        return SubjectCheck.Unreadable;
                    }

                    if (table.Of(resource, reference) is not { } facts || !_work.TrySpend(facts.Length))
                    {
                        return table.Unreadable ? SubjectCheck.Unreadable : SubjectCheck.TooMuchWork;
                    }

                    namesUnread |= table.NamesUnread;
                    if (facts.Length > 0 && distinct.Add(facts))
                    {
                        subjects.Add(facts);
                    }
                }
            }
        }

        // A subject naming a resource admission did not read, or several, could be anyone: beside any other subject, one subject is
        // not established. Alone, or beside only the same literal, it names one person.
        if (namesUnread && distinct.Count > 1)
        {
            return SubjectCheck.Unreadable;
        }

        List<int>[] byFact = new List<int>[table.Count];
        Dictionary<int, List<int>> byKind = [];
        for (var subject = 0; subject < subjects.Count; subject++)
        {
            foreach (var fact in subjects[subject])
            {
                (byFact[fact] ??= []).Add(subject);
                if (!byKind.TryGetValue(table.KindOf(fact), out var kind))
                {
                    byKind[table.KindOf(fact)] = kind = [];
                }

                if (kind.Count == 0 || kind[^1] != subject)
                {
                    kind.Add(subject);
                }
            }
        }

        var group = new int[subjects.Count];
        var seen = new int[subjects.Count];
        var shared = new int[table.Count];
        var stamp = 0;
        foreach (var (_, members) in byKind.OrderBy(pair => pair.Key))
        {
            if (members.Count < 2)
            {
                continue;
            }

            var groupStamp = ++stamp;
            foreach (var member in members)
            {
                group[member] = groupStamp;
            }

            // How many subjects of the kind hold each fact (reset after the group).
            foreach (var member in members)
            {
                foreach (var fact in subjects[member])
                {
                    shared[fact]++;
                }
            }

            try
            {
                foreach (var member in members)
                {
                    if (!_work.TrySpend(subjects[member].Length))
                    {
                        return SubjectCheck.TooMuchWork;
                    }

                    if (System.Array.Exists(subjects[member], fact => shared[fact] == members.Count))
                    {
                        continue; // It shares that fact with every subject of the kind.
                    }

                    // The subjects of the kind it shares a fact with; one it does not is a different person.
                    var mark = ++stamp;
                    var met = 0;
                    foreach (var fact in subjects[member])
                    {
                        var holders = byFact[fact];
                        if (!_work.TrySpend(holders.Count))
                        {
                            return SubjectCheck.TooMuchWork;
                        }

                        foreach (var holder in holders)
                        {
                            if (group[holder] == groupStamp && seen[holder] != mark)
                            {
                                seen[holder] = mark;
                                met++;
                            }
                        }
                    }

                    if (met < members.Count)
                    {
                        return SubjectCheck.Several;
                    }
                }
            }
            finally
            {
                foreach (var member in members)
                {
                    foreach (var fact in subjects[member])
                    {
                        shared[fact] = 0;
                    }
                }
            }
        }

        // All subjects carrying a given system have now shared a fact pairwise (otherwise Several above), so they
        // belong to one merged group. Check its values even if the shared fact was an alias, not an identifier.
        // This checks every group's systems without constructing a second graph or depending on the kind of alias.
        return table.CheckMergedIdentifiers();
    }

    // NotFound is a supported name with no claim; its literal still supplies identity. Every other failure
    // leaves the subject unknown. NoLiteral, WrongType and Cycle occur in traversal, not today's literal lookup.
    // Omit a default so adding a named outcome requires an explicit D4 decision (CS8509).
#pragma warning disable CS8524 // ReferenceFailure is internal and only named values are constructed.
    internal static bool NamesUnreadSubject(ReferenceFailure failure) => failure switch
    {
        ReferenceFailure.None or ReferenceFailure.NotFound => false,
        ReferenceFailure.UnsupportedForm or ReferenceFailure.Ambiguous or ReferenceFailure.NotRead
            or ReferenceFailure.WrongVersion or ReferenceFailure.IdentityUnknown => true,
        ReferenceFailure.NoLiteral or ReferenceFailure.WrongType or ReferenceFailure.Cycle => true,
    };
#pragma warning restore CS8524

    // Charges one reference resolution for a subject lookup; false once the call's resolutions are spent. Resolve
    // reports the limit when a mapping's reference meets it.
    private bool TryDereference()
    {
        if (_dereferences >= SourceLimits.MaxDereferences)
        {
            return false;
        }

        _dereferences++;
        return true;
    }

    [GeneratedRegex(@"\A/?[A-Z][A-Za-z]+\?identifier=(?<system>[^|&?#%,+]+)\|(?<value>[^|&?#%,+]+)\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ConditionalIdentifier();

    // Compares fact sets (sorted, distinct fact numbers) by their members.
    private sealed class FactSetComparer : IEqualityComparer<int[]>
    {
        public static FactSetComparer Instance { get; } = new();

        public bool Equals(int[]? x, int[]? y) => x.AsSpan().SequenceEqual(y);

        public int GetHashCode(int[] facts)
        {
            var hash = default(HashCode);
            hash.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(facts.AsSpan()));
            return hash.ToHashCode();
        }
    }

    // The facts of one check: each distinct (kind, value) pair (never published) gets a number the first time it is
    // built, and its kind another; a target's facts are built once. Every build is charged before it is done.
    private sealed class SubjectFacts(FhirSource source)
    {
        private readonly Dictionary<(int Kind, string Value), int> _facts = [];
        private readonly Dictionary<string, int> _kinds = new(StringComparer.Ordinal);
        private readonly List<int> _kindOf = [];
        private readonly List<int> _identifierSystems = []; // One kind per distinct whole (system, value) fact.
        private readonly Dictionary<SourceResource, int[]> _targets = new(ReferenceEqualityComparer.Instance);
        // A null fact set means the literal is opaque. Cache that verdict, not an origin-specific fact, since
        // identical canonical lookup keys can have different written REST bases.
        private readonly Dictionary<(object? Scope, string? Base, string Text), (int[]? Facts, bool NamesUnread, int TargetFacts)> _literals = [];
        private int _valueOnly;

        public int Count => _kindOf.Count;

        /// <summary>Gets whether a target's identifier was dropped by admission, wholly or in part, so one subject is not established.</summary>
        public bool Unreadable { get; private set; }

        /// <summary>
        /// Gets whether the subject <see cref="Of"/> last built names a resource the source supplied that admission did
        /// not read, or several read resources at once: someone whose facts are unknown, so it is known by its literal
        /// alone and is the same as no other subject.
        /// </summary>
        public bool NamesUnread { get; private set; }

        public int KindOf(int fact) => _kindOf[fact];

        public SubjectCheck CheckMergedIdentifiers()
        {
            if (!source._work.TrySpend(_identifierSystems.Count))
            {
                return SubjectCheck.TooMuchWork;
            }

            HashSet<int> seen = [];
            return _identifierSystems.Exists(system => !seen.Add(system)) ? SubjectCheck.Several : SubjectCheck.One;
        }

        // The sorted facts of a subject Reference, or null when the work budget or the reference resolutions are spent,
        // or a target is unreadable (Unreadable).
        public int[]? Of(SourceResource resource, JsonObject reference)
        {
            NamesUnread = false;
            HashSet<int> facts = [];
            if (!AddIdentifier(facts, reference["identifier"]))
            {
                return null;
            }

            if (reference["reference"] is JsonValue literal)
            {
                var text = literal.GetValue<string>();
                if (!source._work.TrySpend(1 + ((text.Length + (resource.ServiceBase?.Length ?? 0)) / 1024)))
                {
                    return null; // Charge before lookup, hashing or normalization, the REST base it is looked up in included.
                }

                // One literal in one lookup scope (the one the reference index caches by) always names the same thing, so
                // it is looked up once however many subjects repeat it: a single patient named thousands of times does not
                // spend the call's reference resolutions. Distinct literals are each looked up.
                var key = (text.StartsWith('#') ? (object?)resource : resource.Namespace, resource.ServiceBase, text);
                if (!_literals.TryGetValue(key, out var named))
                {
                    if (LiteralFacts(resource, text) is not { } built)
                    {
                        return null;
                    }

                    _literals[key] = named = built;
                }
                else if (!source._work.TrySpend(named.TargetFacts))
                {
                    return null; // Merging a known target's facts costs the same work however its literal was found.
                }

                NamesUnread = named.NamesUnread;
                if (named.Facts is { } known)
                {
                    facts.UnionWith(known);
                }
                else if (!AddOpaque(facts, resource, text))
                {
                    return null;
                }
            }

            // A subject known only by an identifier without a system is someone, but no other subject can be shown to be
            // the same person: it gets a fact of its own, of a kind every such subject shares, so two of them conflict
            // (even with one value) and are never merged. A subject known by anything else keeps only those facts.
            if (facts.Count == 0 && reference["identifier"] is JsonObject identifier && identifier["value"] is JsonValue && identifier["system"] is null
                && !Add(facts, "identifier-without-system", (_valueOnly++).ToString(CultureInfo.InvariantCulture)))
            {
                return null;
            }

            int[] sorted = [.. facts];
            System.Array.Sort(sorted);
            return sorted;
        }

        // What a subject literal names, looked up once per lookup scope: its literal fact and what its target is known by,
        // whether it names someone the check cannot establish, and how many facts its target added (charged again on each
        // repetition, so deduplicating lookups saves reference resolutions, not work). Null when the work budget or the reference
        // resolutions are spent, or a target is unreadable (Unreadable).
        private (int[]? Facts, bool NamesUnread, int TargetFacts)? LiteralFacts(SourceResource resource, string text)
        {
            // A literal the check cannot identify without decoding it, or a search form other than the one it reads, is
            // known by its own text in its namespace and names someone the check cannot establish (DECISION p11 R11e (o)).
            if (Unidentifiable(text))
            {
                return (null, true, 0);
            }

            // A literal the call can no longer look up could name anyone: treating it as unresolved would keep only
            // its literal fact, which a subject that resolves is not comparable with, and hide a second person.
            if (!source.TryDereference())
            {
                return null;
            }

            HashSet<int> facts = [];
            var lookup = source.Locate(resource, text);
            var namesUnread = NamesUnreadSubject(lookup.Failure);
            // A plain conditional supplies its own identifier even though local resolution doesn't implement
            // searches. Only that UnsupportedForm verdict is expected here; do not discard an IdentityUnknown.
            if (ConditionalIdentifier().Match(text) is { Success: true } conditional)
            {
                return Add(facts, "identifier:" + conditional.Groups["system"].Value, conditional.Groups["value"].Value)
                    ? ([.. facts], namesUnread && lookup.Failure != ReferenceFailure.UnsupportedForm, 0) : null;
            }

            if (lookup.Failure == ReferenceFailure.UnsupportedForm || (namesUnread && lookup.BundleAlias is null))
            {
                // Unsupported syntax, or no scoped name from an uncertain lookup: neither establishes a URI
                // or a base-less text identity. Use the actual origin's opaque scope, including on cache hits.
                return (null, true, 0);
            }

            if (!AddLiteral(facts, resource, text, lookup.BundleAlias))
            {
                return null;
            }

            var targetFacts = 0;
            if (lookup.Target is { } subject)
            {
                if (Target(subject) is not { } known || !source._work.TrySpend(known.Length))
                {
                    return null;
                }

                facts.UnionWith(known);
                targetFacts = known.Length;
            }

            return ([.. facts], namesUnread, targetFacts);
        }
        // Whether a literal cannot be identified without decoding it (DECISION p11 R11e (o)): a search form with a
        // percent-escape anywhere or other than exactly Type?identifier=system|value, or another literal whose type, id
        // or history segment is escaped (the last two path segments, and the two before a _history segment).
        private static bool Unidentifiable(string text)
        {
            if (text.StartsWith('#'))
            {
                return text.Contains('%', StringComparison.Ordinal);
            }

            if (text.Contains('?', StringComparison.Ordinal))
            {
                return text.Contains('%', StringComparison.Ordinal) || !ConditionalIdentifier().IsMatch(text);
            }

            if (!text.Contains('%', StringComparison.Ordinal))
            {
                return false;
            }

            var hash = text.IndexOf('#', StringComparison.Ordinal);
            var segments = (hash < 0 ? text : text[..hash]).Split('/');
            var n = segments.Length;
            bool Escaped(int i) => i >= 0 && segments[i].Contains('%', StringComparison.Ordinal);
            return Escaped(n - 1) || Escaped(n - 2) || (n >= 4 && segments[n - 2] == "_history" && (Escaped(n - 3) || Escaped(n - 4)));
        }

        // The identity the literal names is a fact whether or not it resolves: a lookup that finds a target adds what the
        // target is known by, and never hides a literal that another subject's literal contradicts.
        private bool AddLiteral(HashSet<int> facts, SourceResource resource, string text, string? bundleAlias)
        {
            if (bundleAlias is not null)
            {
                return Add(facts, "text:" + NamespaceOf(resource), bundleAlias);
            }

            var versionless = ReferenceIdentity.WithoutHistory(text);
            return text.StartsWith('#') ? AddLocal(facts, resource, text)
                : UriIdentity.HasScheme(versionless) ? Add(facts, "uri", ReferenceIdentity.Key(versionless))
                : BundleSourceIndex.RelativeType(versionless) is not null && resource.ServiceBase is { } serviceBase && resource.Namespace is { } index ? Add(facts, "uri", index.KeyInBase(serviceBase, versionless))
                : Add(facts, "text:" + NamespaceOf(resource), versionless);
        }

        private bool AddOpaque(HashSet<int> facts, SourceResource origin, string text)
        {
            if (text.StartsWith('#'))
            {
                return AddLocal(facts, origin, text);
            }

            var scope = "text:" + NamespaceOf(origin);
            if (!UriIdentity.HasScheme(text) && origin.OpaqueBaseScope is { } baseScope)
            {
                scope += "|" + baseScope;
            }

            return Add(facts, scope, text);
        }

        private bool AddLocal(HashSet<int> facts, SourceResource origin, string text) =>
            Add(facts, "local", $"{(origin.Container ?? origin).Ordinal}{text}");

        // What a target is known by, built once: the resource, only the aliases it can be resolved by (a contained resource
        // #id in its own container, an entry its fullUrl and its Type/id, an embedded resource none) and its identifiers.
        private int[]? Target(SourceResource subject)
        {
            if (_targets.TryGetValue(subject, out var known))
            {
                return known;
            }

            HashSet<int> facts = [];
            var built = Add(facts, "resource", subject.Ordinal.ToString(CultureInfo.InvariantCulture));
            if (subject.Container is { } container)
            {
                if (subject.Id is { } containedId && container.CountContained(containedId).Only == subject)
                {
                    built &= Add(facts, "local", $"{container.Ordinal}#{containedId}");
                }
            }
            else if (subject.IsEntry && subject.Namespace is { } index)
            {
                if (subject.FullUrl is { } fullUrl)
                {
                    var key = ReferenceIdentity.Key(fullUrl);
                    built &= !index.UniquelyClaims(subject, key) || Add(facts, "uri", key);
                }

                // In a REST base the qualified Type/id is the fullUrl already considered above.
                if (subject.ServiceBase is null && subject.Id is { } id)
                {
                    var relative = $"{subject.ResourceType}/{id}";
                    built &= !index.UniquelyClaims(subject, relative) || Add(facts, "text:" + NamespaceOf(subject), relative);
                }
            }

            // An identifier admission dropped, or took a member from (a misspelt or malformed system), could tell this
            // target apart from another subject's or show it to be the same: what it says is unknown, so one subject is
            // not established (as for a subject Reference admission dropped from). Dropping its fact instead could hide
            // a conflict that only it would show.
            if (source._rejections.Reached(subject.Json, "identifier") is not null)
            {
                Unreadable = true;
                return null;
            }

            // A resource's identifier repeats, or is one (a Composition's, a Bundle's): each is held to the same rule.
            var member = subject.Json["identifier"];
            IEnumerable<JsonNode?> identifiers = member is JsonArray repeated ? repeated : member is JsonObject single ? new[] { single } : [];
            foreach (var identifier in identifiers)
            {
                if (!source._rejections.IsWhole(identifier))
                {
                    Unreadable = true;
                    return null;
                }

                built = built && AddIdentifier(facts, identifier);
            }

            return built ? _targets[subject] = [.. facts] : null;
        }

        // The Bundle whose entries a no-base relative identity names, by its ordinal: a relative literal resolves in the
        // namespace of the resource that holds it, and an entry's Type/id is known only in its own Bundle. It is part of the
        // fact's kind, so two nested Bundles' Patient/p are neither the same identity nor comparable as identities.
        private static string NamespaceOf(SourceResource resource) =>
            resource.NamespaceOwner?.Ordinal.ToString(CultureInfo.InvariantCulture) ?? "none";

        // An identifier is a fact only with both its system and its value: a value alone is unique within no namespace,
        // so two people who share one would be merged into one subject (parent decision R11c (i)). A subject known by
        // nothing else gets a conflict-only fact instead (see Of).
        private bool AddIdentifier(HashSet<int> facts, JsonNode? identifier) =>
            identifier?["value"] is not JsonValue value
            || identifier["system"] is not JsonValue system
            || Add(facts, "identifier:" + system.GetValue<string>(), value.GetValue<string>());

        // Charges a fact by the started KiB of its text before building and hashing it.
        private bool Add(HashSet<int> facts, string kind, string value)
        {
            if (!source._work.TrySpend(1 + ((kind.Length + value.Length) / 1024)))
            {
                return false;
            }

            if (!_kinds.TryGetValue(kind, out var kindNumber))
            {
                _kinds[kind] = kindNumber = _kinds.Count;
            }

            if (!_facts.TryGetValue((kindNumber, value), out var fact))
            {
                _facts[(kindNumber, value)] = fact = _kindOf.Count;
                _kindOf.Add(kindNumber);
                if (kind.StartsWith("identifier:", StringComparison.Ordinal))
                {
                    _identifierSystems.Add(kindNumber);
                }
            }

            facts.Add(fact);
            return true;
        }
    }
}
