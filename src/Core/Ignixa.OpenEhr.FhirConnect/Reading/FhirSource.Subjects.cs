// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>The one-subject check of a source (D4, design §1).</summary>
internal sealed partial class FhirSource
{
    internal FhirSubjectIdentity? EstablishedSubject { get; private set; }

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
        var canNamePatient = true;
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
                var rejected = _rejections.Reached(resource.Json, name) is not null;
                var key = element.JsonKey("Reference");
                if (!rejected && !resource.Json.ContainsKey(key))
                {
                    continue;
                }

                if (Protection?.Protecting(resource) is not null)
                {
                    return SubjectCheck.Withheld; // Do not open the supplied subject position.
                }

                if (rejected)
                {
                    return SubjectCheck.Unreadable;
                }

                canNamePatient &= R4Schema.AllowsTarget(element.TypeRef("Reference"), "Patient");
                // Every repetition of a repeating member (Account.subject, Contract.subject) is a subject of its own.
                var member = resource.Json[key];
                IEnumerable<JsonNode?> references = element.IsCollection ? (member as JsonArray)?.AsEnumerable() ?? [] : new[] { member };
                foreach (var reference in references.OfType<JsonObject>())
                {
                    if (!_rejections.IsWhole(reference))
                    {
                        return SubjectCheck.Unreadable;
                    }

                    if (table.Of(resource, reference) is not { } facts || !_work.TrySpend(facts.Length))
                    {
                        return table.Failure;
                    }

                    namesUnread |= table.NamesUnread;
                    canNamePatient &= facts.Length > 0 && (reference["type"] is not JsonValue declared
                        || declared.GetValue<string>() is "Patient" or R4Schema.CoreDefinitions + "Patient");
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
        var check = table.CheckMergedIdentifiers();
        if (check == SubjectCheck.One && canNamePatient && !namesUnread)
        {
            EstablishedSubject = table.PatientAddress(subjects, byFact);
        }

        return check;
    }

    // NotFound is a supported name with no claim; its literal still supplies identity. Every other failure
    // leaves the subject unknown. NoLiteral, WrongType and Cycle occur in traversal, not today's literal lookup.
    // Omit a default so adding a named outcome requires an explicit D4 decision (CS8509).
#pragma warning disable CS8524 // ReferenceFailure is internal and only named values are constructed.
    internal static bool NamesUnreadSubject(ReferenceFailure failure) => failure switch
    {
        ReferenceFailure.None or ReferenceFailure.NotFound => false,
        ReferenceFailure.UnsupportedForm or ReferenceFailure.Ambiguous or ReferenceFailure.NotRead
            or ReferenceFailure.WrongVersion or ReferenceFailure.IdentityUnknown or ReferenceFailure.IncompleteOrigin or ReferenceFailure.Withheld => true,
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
        private readonly Dictionary<(object? Scope, string? Base, bool UnusableBase, bool IncompleteOrigin, string Text), (int[]? Facts, bool NamesUnread, int TargetFacts)> _literals = [];
        private int _valueOnly;
        private bool _hasNonPatientSearch;

        public int Count => _kindOf.Count;

        /// <summary>Why a fact set could not be built: the budget unless the evidence was specifically unavailable.</summary>
        public SubjectCheck Failure { get; private set; } = SubjectCheck.TooMuchWork;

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

        // Project only facts the successful preflight already interned; do not resolve a second time or
        // reinterpret the wire spelling. Identifier-only assertions must corroborate a named assertion,
        // but an identifier is never the witness that makes two distinct literal addresses one.
        public FhirSubjectIdentity? PatientAddress(List<int[]> subjects, List<int>[] byFact)
        {
            if (_hasNonPatientSearch || subjects.Count == 0)
            {
                return null;
            }

            var kinds = new string[_kinds.Count];
            foreach (var (name, number) in _kinds)
            {
                kinds[number] = name;
            }

            // A literal contributes a URI, local name or resource; a search or logical Reference
            // alone contributes only identifier facts. They do not all have to carry a literal.
            var named = subjects.Count(set => System.Array.Exists(set, fact => !kinds[KindOf(fact)].StartsWith("identifier", StringComparison.Ordinal)));
            if (named == 0)
            {
                return null;
            }

            // A base-less receipt has no nested namespace component; only the real or virtual root's
            // Type/id can be interpreted there. Nested names still participate in the D4 comparison.
            var rootText = "text:" + source.Root.Owner.Ordinal.ToString(CultureInfo.InvariantCulture);
            foreach (var ((kind, key), fact) in _facts)
            {
                if (byFact[fact].Count != named || (kinds[kind] != "uri" && kinds[kind] != rootText))
                {
                    continue;
                }

                // Split the already versionless name, never normalize a second URI. A fragment or URN
                // isn't a Patient/id; a target reached by URN can still have a proven Bundle-local alias.
                var slash = key.LastIndexOf('/');
                if (slash < 1 || !SubjectLiteral.IsId(key.AsSpan(slash + 1)))
                {
                    continue;
                }

                var start = key.LastIndexOf('/', slash - 1) + 1;
                if (key.AsSpan(start, slash - start) is not "Patient")
                {
                    continue;
                }

                if (named != subjects.Count)
                {
                    var corroborated = byFact[fact].SelectMany(index => subjects[index]).ToHashSet();
                    if (subjects.Exists(set => !System.Array.Exists(set, corroborated.Contains)))
                    {
                        return null;
                    }
                }

                return new("Patient", key[(slash + 1)..], start == 0 ? null : key[..start]);
            }

            return null;
        }

        // The sorted facts of a subject Reference, or null when the work budget or the reference resolutions are spent,
        // or the target's evidence is unavailable (Failure).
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
                var key = (text.StartsWith('#') ? (object?)resource : resource.Namespace, resource.ServiceBase, resource.SubjectOrigin.Unusable, resource.IncompleteOrigin, text);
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
        // resolutions are spent, or the target's evidence is unavailable (Failure).
        private (int[]? Facts, bool NamesUnread, int TargetFacts)? LiteralFacts(SourceResource resource, string text)
        {
            // Do not let URI normalization turn an unidentifiable written name into a hit or global identity.
            if (!SubjectLiteral.TryIdentify(text, out var conditional)
                || (resource.SubjectOrigin.Unusable && conditional is null && !text.StartsWith('#') && !UriIdentity.HasScheme(text)))
            {
                return (null, true, 0);
            }

            // A literal the call can no longer look up could name anyone: treating it as unresolved would keep only
            // its literal fact, which a subject that resolves is not comparable with, and hide a second person.
            if (source.Locate(resource, text, chargeNewSubjectLookup: true) is not { } lookup)
            {
                return null;
            }

            if (lookup.WithheldBy is not null || source.Protection?.Protecting(lookup.Target) is not null)
            {
                Failure = SubjectCheck.Withheld;
                return null; // No alias, type or identifier of the target may influence this decision.
            }

            HashSet<int> facts = [];
            var namesUnread = NamesUnreadSubject(lookup.Failure);
            // A plain conditional supplies its own identifier even though local resolution doesn't implement
            // searches. Only that UnsupportedForm verdict is expected here; do not discard an IdentityUnknown.
            if (conditional is not null)
            {
                _hasNonPatientSearch |= conditional.Groups["type"].ValueSpan is not "Patient";
                return Add(facts, "identifier:" + conditional.Groups["system"].Value, conditional.Groups["value"].Value)
                    ? ([.. facts], namesUnread && lookup.Failure != ReferenceFailure.UnsupportedForm, 0) : null;
            }

            // A fullUrl hit also relies on the target's written base. An absolute spelling answered by the
            // no-base fallback relies on the origin base to select that alias. Neither can launder a rejected base.
            if ((lookup.UriKey is not null && lookup.Target is { } target && target.SubjectOrigin.Unusable)
                || (lookup.BundleAlias is not null && resource.SubjectOrigin.Unusable))
            {
                return (null, true, 0);
            }

            if (lookup.Failure == ReferenceFailure.UnsupportedForm || (namesUnread && lookup.BundleAlias is null))
            {
                // Unsupported syntax, or no scoped name from an uncertain lookup: neither establishes a URI
                // or a base-less text identity. Use the actual origin's opaque scope, including on cache hits.
                return (null, true, 0);
            }

            if (lookup is { Failure: ReferenceFailure.NotFound, UriKey: { } missing } && resource.Namespace?.HasRootedHostClaim(missing) == true)
            {
                // The inverse spelling mismatch: a valid undotted literal missed a dotted claim in this Bundle.
                // Do not merge it globally, or resolve it by treating the two host spellings as interchangeable.
                return (null, true, 0);
            }

            // Use the very key the index queried. Stripping the written history and then canonicalizing again
            // could describe a different resource. Local references have no Bundle index key.
            var added = lookup.BundleAlias is { } alias ? Add(facts, "text:" + NamespaceOf(resource), alias)
                : lookup.UriKey is { } uriKey ? Add(facts, "uri", uriKey)
                : text.StartsWith('#') && AddLocal(facts, resource, text);
            if (!added)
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
        private bool AddOpaque(HashSet<int> facts, SourceResource origin, string text)
        {
            if (text.StartsWith('#'))
            {
                return AddLocal(facts, origin, text);
            }

            var scope = "text:" + NamespaceOf(origin);
            if (origin.SubjectOrigin.Scope is { } baseScope)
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
                if (!subject.SubjectOrigin.Unusable && subject.FullUrl is { } fullUrl)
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
                Failure = SubjectCheck.Unreadable;
                return null;
            }

            // A resource's identifier repeats, or is one (a Composition's, a Bundle's): each is held to the same rule.
            var member = subject.Json["identifier"];
            IEnumerable<JsonNode?> identifiers = member is JsonArray repeated ? repeated : member is JsonObject single ? new[] { single } : [];
            foreach (var identifier in identifiers)
            {
                if (!source._rejections.IsWhole(identifier))
                {
                    Failure = SubjectCheck.Unreadable;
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
