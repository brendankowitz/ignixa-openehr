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
    /// <c>patient</c> Reference is known by facts: the canonical identity its literal names (a relative one in the
    /// origin's REST base, or its text without one), whether or not it resolves; the resource it resolves to and that
    /// resource's identity and identifiers; an identifier, also from a conditional <c>Patient?identifier=system|value</c>.
    /// Two subjects conflict when they share no fact but have a fact of the same kind (the same identifier system):
    /// that proves two people. Subjects with nothing comparable are not a proven conflict.
    /// </summary>
    /// <remarks>
    /// Each lookup of a subject, a miss included, is a reference resolution of the call
    /// (<see cref="SourceLimits.MaxDereferences"/>); past that budget a subject is known only by its own facts. Only
    /// subjects that share a kind are compared, and a subject that shares a fact with every other subject of that kind
    /// needs no pairwise comparison, so the usual source (every reference names one patient) costs linear work. The
    /// work is charged to the call's <see cref="SourceWork"/>; when the comparison would spend it, one subject is not
    /// established and <see cref="SubjectCheck.TooMuchWork"/> is returned.
    /// </remarks>
    internal SubjectCheck CheckSubjects()
    {
        List<string[]> subjects = [];
        HashSet<string> distinct = new(StringComparer.Ordinal);
        foreach (var resource in _resources)
        {
            foreach (var name in (string[])["subject", "patient"])
            {
                if (R4Schema.Element(resource.ResourceType, name) is { IsCollection: false } element
                    && element.Types.Contains("Reference", StringComparer.Ordinal)
                    && resource.Json[name] is JsonObject reference
                    && SubjectFacts(resource, reference) is { Count: > 0 } facts)
                {
                    string[] sorted = [.. facts.Order(StringComparer.Ordinal)];
                    if (!_work.TrySpend(sorted.Length))
                    {
                        return SubjectCheck.TooMuchWork;
                    }

                    if (distinct.Add(string.Join('\0', sorted)))
                    {
                        subjects.Add(sorted);
                    }
                }
            }
        }

        Dictionary<string, List<int>> byFact = new(StringComparer.Ordinal);
        Dictionary<string, List<int>> byKind = new(StringComparer.Ordinal);
        for (var subject = 0; subject < subjects.Count; subject++)
        {
            foreach (var fact in subjects[subject])
            {
                Members(byFact, fact).Add(subject);
                var kind = Members(byKind, Kind(fact));
                if (kind.Count == 0 || kind[^1] != subject)
                {
                    kind.Add(subject);
                }
            }
        }

        var group = new int[subjects.Count];
        var seen = new int[subjects.Count];
        var stamp = 0;
        foreach (var (kind, members) in byKind.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (members.Count < 2)
            {
                continue;
            }

            var groupStamp = ++stamp;
            Dictionary<string, int> shared = new(StringComparer.Ordinal);
            foreach (var member in members)
            {
                group[member] = groupStamp;
                foreach (var fact in subjects[member])
                {
                    shared[fact] = shared.GetValueOrDefault(fact) + 1;
                }
            }

            foreach (var member in members)
            {
                if (!_work.TrySpend(subjects[member].Length))
                {
                    return SubjectCheck.TooMuchWork;
                }

                if (subjects[member].Any(fact => shared[fact] == members.Count))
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

        return SubjectCheck.One;

        static string Kind(string fact) => fact[..fact.IndexOf('\n', StringComparison.Ordinal)];

        static List<int> Members(Dictionary<string, List<int>> index, string key)
        {
            if (!index.TryGetValue(key, out var members))
            {
                index[key] = members = [];
            }

            return members;
        }
    }

    // What a subject Reference is known by, as "kind\nvalue" facts (never published).
    private HashSet<string> SubjectFacts(SourceResource resource, JsonObject reference)
    {
        HashSet<string> facts = new(StringComparer.Ordinal);
        AddIdentifier(facts, reference["identifier"]);
        if (reference["reference"] is not JsonValue literal)
        {
            return facts;
        }

        var text = literal.GetValue<string>();

        // The identity the literal names is a fact whether or not it resolves: a lookup that finds a target adds what
        // the target is known by, and never hides a literal that another subject's literal contradicts.
        var versionless = ReferenceIdentity.WithoutHistory(text);
        if (ConditionalIdentifier().Match(text) is { Success: true } conditional)
        {
            facts.Add($"identifier:{Uri.UnescapeDataString(conditional.Groups["system"].Value)}\n{Uri.UnescapeDataString(conditional.Groups["value"].Value)}");
        }
        else
        {
            facts.Add(text.StartsWith('#') ? $"local\n{(resource.Container ?? resource).Ordinal}{text}"
                : UriIdentity.HasScheme(versionless) ? "uri\n" + ReferenceIdentity.Key(versionless)
                : BundleSourceIndex.RelativeType(versionless) is not null && resource.ServiceBase is { } serviceBase ? "uri\n" + ReferenceIdentity.Key(serviceBase + versionless)
                : "text\n" + versionless);
        }

        if (TryDereference() && Locate(resource, text).Target is { } subject)
        {
            facts.Add("resource\n" + subject.Ordinal.ToString(CultureInfo.InvariantCulture));

            // Only the aliases the target can be resolved by: a contained resource is known only as #id in its own
            // container, an entry by its fullUrl and its Type/id (in its REST base, or without one), an embedded
            // resource by nothing else.
            if (subject.Container is { } container)
            {
                if (subject.Id is { } containedId)
                {
                    facts.Add($"local\n{container.Ordinal}#{containedId}");
                }
            }
            else if (subject.IsEntry)
            {
                if (subject.FullUrl is { } fullUrl)
                {
                    facts.Add("uri\n" + ReferenceIdentity.Key(fullUrl));
                }

                if (subject.Id is { } id)
                {
                    facts.Add(subject.ServiceBase is { } subjectBase ? "uri\n" + ReferenceIdentity.Key($"{subjectBase}{subject.ResourceType}/{id}") : $"text\n{subject.ResourceType}/{id}");
                }
            }

            foreach (var identifier in subject.Json["identifier"] as JsonArray ?? [])
            {
                AddIdentifier(facts, identifier);
            }
        }

        return facts;

        static void AddIdentifier(HashSet<string> facts, JsonNode? identifier)
        {
            if (identifier?["value"] is JsonValue value)
            {
                facts.Add($"identifier:{(identifier["system"] is JsonValue system ? system.GetValue<string>() : string.Empty)}\n{value.GetValue<string>()}");
            }
        }
    }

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

    [GeneratedRegex(@"\A/?[A-Z][A-Za-z]+\?identifier=(?<system>[^|&]+)\|(?<value>[^&]+)\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ConditionalIdentifier();
}
