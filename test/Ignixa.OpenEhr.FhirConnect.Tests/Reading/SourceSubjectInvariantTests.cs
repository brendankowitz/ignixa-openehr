// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public class SourceSubjectInvariantTests(ITestOutputHelper output)
{
    private const string Rest = "http://h.example/fhir/";

    private enum Layout { Flat, Siblings, RootAndNested }

    private enum Address { Shared, Separate, DotTail, EscapedBase, CaseVariant, WithoutBase }

    private enum Mode
    {
        Relative, Absolute, Alias, History, MissingRelativeVersion, MissingAbsoluteVersion,
        Ambiguous, AmbiguousAlias, AmbiguousAbsolute, AmbiguousHistory, NotRead, NotReadAlias, NotReadAbsolute,
        Unknown, UnknownAbsolute, Search, EscapedSearch, Alternatives, EscapedRelative, Local, EscapedLocal, Identifier,
    }

    // Chart ownership is assigned before choosing wire ids, aliases or MRNs. In particular two publishers can
    // reuse the same REST id for different charts; distinct people NEVER share a business identifier in this world.
    private enum Person { Alice, Bob }

    private sealed record Visit(string Id, Person Patient, Mode Form, int Publisher, bool GiveReferenceMrn = false);

    private sealed record Example(Layout Layout, Address Address, bool HasMrns, params Visit[] Visits)
    {
        public bool MustRead { get; init; }
    }

    [Fact]
    public void GivenGeneratedPatientCharts_WhenObservationsAreRead_ThenAllBelongToOneTruePatient()
    {
        List<string> failures = [];
        var clock = Stopwatch.StartNew();
        int read = 0, refused = 0, same = 0, sameRead = 0, chains = 0, chainsRead = 0, positiveControls = 0;
        foreach (var example in Examples())
        {
            var owners = example.Visits.ToDictionary(visit => visit.Id, visit => visit.Patient, StringComparer.Ordinal);
            var singlePerson = owners.Values.Distinct().Count() == 1;
            var chain = owners.Count == 3;
            same += singlePerson ? 1 : 0;
            chains += chain ? 1 : 0;
            positiveControls += example.MustRead ? 1 : 0;

            var source = FhirSourceReader.Read(Serialize(example), FhirVersion.R4, CancellationToken.None);
            string[] ids = [.. ObservationIds(source.Entries)];
            if (source.IsRefused)
            {
                refused++;
                if (!example.MustRead && ids.Length == 0 && source.Codes().LastOrDefault() == (FhirConnectIssueCodes.InvalidValue, "Bundle.entry")
                    && source.Issues[^1].Severity == FhirConnectIssueSeverity.Error)
                {
                    continue;
                }
            }
            else
            {
                read++;
                // These well-formed Observations are all admitted or all refused. Check the actual nested
                // entries, not just outer Bundle counts. No production identity or resolution helper is the oracle.
                if (ids.Order(StringComparer.Ordinal).SequenceEqual(owners.Keys.Order(StringComparer.Ordinal))
                    && ids.Select(id => owners[id]).Distinct().Count() == 1)
                {
                    sameRead++;
                    chainsRead += chain ? 1 : 0;
                    continue;
                }
            }

            failures.Add($"{example.Layout}/{example.Address}, MRNs={example.HasMrns}: {string.Join("; ", example.Visits.AsEnumerable())} => [{string.Join(',', ids)}]");
        }

        output.WriteLine($"{read} read, {refused} refused in {clock.ElapsedMilliseconds} ms; {sameRead}/{same} same-person read ({positiveControls} required reads); {chainsRead}/{chains} three-subject inputs read; {failures.Count} violations");
        failures.Take(8).ShouldBeEmpty();
        sameRead.ShouldBeGreaterThan(same / 5); // Refusing everything (or nearly everything) is not a solution.
        chainsRead.ShouldBeGreaterThan(0);
    }

    private static IEnumerable<Example> Examples()
    {
        var index = 0;
        foreach (var mrns in (bool[])[false, true])
        {
            // A chart that never had an MRN cannot truthfully be named via an MRN search or logical identifier.
            Mode[] modes = [.. Enum.GetValues<Mode>().Where(mode => mrns || !UsesIdentifier(mode))];
            foreach (var first in modes)
            {
                foreach (var second in modes)
                {
                    // Cover every ordered mode pair in flat and nested inputs. Rotate address spellings across
                    // pairs to bound runtime; below we exhaust the addresses for the collision-prone mode pairs.
                    foreach (var layout in (Layout[])[Layout.Flat, (index & 1) == 0 ? Layout.Siblings : Layout.RootAndNested])
                    {
                        var address = (Address)((index + (int)layout) % Enum.GetValues<Address>().Length);
                        foreach (var patient in Enum.GetValues<Person>())
                        {
                            yield return new Example(layout, address, mrns, new("o1", Person.Alice, first, 0, mrns && (index & 1) != 0),
                                new("o2", patient, second, 1, mrns && (index & 2) != 0))
                            {
                                // Each publisher supplies a single matching chart. Both forms carry its MRN,
                                // either directly or via the local target. Agreement must survive a change of spelling.
                                MustRead = layout != Layout.Flat && mrns && patient == Person.Alice && NamesChart(first) && NamesChart(second),
                            };
                        }
                    }

                    index++;
                }
            }

            // Genuine positive controls, not just an aggregate pass rate. Repeating the same scoped name,
            // even an unknown one, must not refuse. Local fragments on two Observations have different containers;
            // only successful local hits with a common MRN establish agreement in that case.
            foreach (var mode in modes.Where(mode => mode != Mode.EscapedLocal && (mode != Mode.Local || mrns)))
            {
                foreach (var address in Enum.GetValues<Address>())
                {
                    yield return new Example(Layout.Flat, address, mrns,
                        new("o1", Person.Alice, mode, 0), new("o2", Person.Alice, mode, 0)) { MustRead = true };
                }
            }
        }

        foreach (var address in Enum.GetValues<Address>())
        {
            if (address != Address.WithoutBase)
            {
                yield return new Example(Layout.Flat, address, false, new("o1", Person.Alice, Mode.Relative, 0),
                    new("o2", Person.Alice, Mode.History, 0), new("o3", Person.Alice, Mode.Absolute, 0)) { MustRead = true };
            }

            foreach (var layout in Enum.GetValues<Layout>())
            {
                foreach (var patient in Enum.GetValues<Person>())
                {
                    yield return Pair(layout, address, false, Mode.EscapedRelative, Mode.EscapedRelative, patient);
                    yield return Pair(layout, address, false, Mode.MissingAbsoluteVersion, Mode.Absolute, patient);
                    yield return Pair(layout, address, true, Mode.History, Mode.Absolute, patient);
                    yield return Pair(layout, address, false, Mode.AmbiguousHistory, Mode.AmbiguousHistory, patient);

                    // The middle Observation bridges a REST identity and an MRN. Vary which end of the chain
                    // belongs to the second chart, including a third subject that contradicts an agreeing pair.
                    foreach (var last in Enum.GetValues<Person>())
                    {
                        yield return new(layout, address, true, new("o1", Person.Alice, Mode.Absolute, 0),
                            new("o2", patient, Mode.History, 1, GiveReferenceMrn: true), new("o3", last, Mode.Identifier, 1));
                        yield return new(layout, address, false, new("o1", Person.Alice, Mode.Relative, 0),
                            new("o2", patient, Mode.Absolute, 1), new("o3", last, Mode.Local, 1));
                    }
                }
            }
        }
    }

    private static Example Pair(Layout layout, Address address, bool mrns, Mode first, Mode second, Person other) =>
        new(layout, address, mrns, new("o1", Person.Alice, first, 0), new("o2", other, second, 1));

    private static bool UsesIdentifier(Mode mode) => mode is Mode.Search or Mode.EscapedSearch or Mode.Alternatives or Mode.Identifier;

    private static bool NamesChart(Mode mode) => mode is Mode.Relative or Mode.Absolute or Mode.History or Mode.Alias or Mode.Local or Mode.Identifier or Mode.Search;

    private static byte[] Serialize(Example example)
    {
        var first = new Publisher();
        var second = example.Layout == Layout.Flat ? first : new Publisher();
        foreach (var visit in example.Visits)
        {
            (visit.Publisher == 0 ? first : second).AddVisit(example, visit);
        }

        var root = example.Layout switch
        {
            Layout.Flat => first.Bundle(),
            Layout.Siblings => Bundle([Entry(first.Bundle()), Entry(second.Bundle())]),
            _ => Bundle([.. first.Entries, Entry(second.Bundle())]),
        };
        return JsonSerializer.SerializeToUtf8Bytes(root);
    }

    private sealed class Publisher
    {
        public List<JsonObject> Entries { get; } = [];
        private readonly HashSet<string> _candidates = new(StringComparer.Ordinal);

        public JsonObject Bundle() => SourceSubjectInvariantTests.Bundle(Entries);

        public void AddVisit(Example example, Visit visit)
        {
            var second = visit.Publisher == 1;
            var written = example.Address switch
            {
                Address.WithoutBase => null,
                Address.Separate when second => "http://other.example/fhir/",
                Address.DotTail when second => Rest + "Observation/x/",
                Address.EscapedBase => second ? Rest + "~/" : Rest + "%7E/",
                Address.CaseVariant when second => "HTTP://H.EXAMPLE/fhir/",
                _ => Rest,
            };
            var origin = written is null ? null : example.Address == Address.DotTail && !second
                ? Rest + "Observation/x/../" + visit.Id : written + "Observation/" + visit.Id;
            bool alias = visit.Form is Mode.Alias or Mode.AmbiguousAlias or Mode.NotReadAlias or Mode.AmbiguousHistory;

            // Separate REST services can really have different Patient/p. In separate namespaces, additionally
            // model a reused fullUrl with contradictory MRNs. Never assign two identifier-free charts to the very
            // same global URI: there would be no distinction to encode. Within one alias pool keep ids independent.
            var separateRest = !alias && example.Address is Address.Separate or Address.DotTail;
            var reused = separateRest || visit.Form == Mode.AmbiguousHistory || (example.Layout != Layout.Flat && (alias || example.HasMrns));
            var id = reused ? "p" : visit.Patient == Person.Alice ? "pa" : "pb";
            var uri = (written ?? Rest) + "Patient/" + id;
            var relative = "Patient/" + id;
            var mrn = visit.Patient == Person.Alice ? "chart-A" : "chart-B";
            var version = visit.Form == Mode.AmbiguousHistory && second ? "2" : "1";
            var patient = new JsonObject { ["resourceType"] = "Patient", ["id"] = id, ["meta"] = new JsonObject { ["versionId"] = version } };
            if (example.HasMrns)
            {
                patient["identifier"] = new JsonArray(Identifier(mrn));
            }

            var literal = visit.Form switch
            {
                Mode.Absolute or Mode.AmbiguousAbsolute or Mode.NotReadAbsolute or Mode.UnknownAbsolute => uri,
                Mode.History => uri + "/_history/1",
                Mode.AmbiguousHistory => relative + "/_history/" + version,
                Mode.MissingAbsoluteVersion => uri + "/_history/2",
                Mode.MissingRelativeVersion => relative + "/_history/2",
                Mode.EscapedRelative => "Patient/%70" + id[1..],
                Mode.Local => "#" + id,
                Mode.EscapedLocal => "#%70" + id[1..],
                Mode.Search => "Patient?identifier=urn:mrn|" + mrn,
                Mode.EscapedSearch => "Patient?identifier=urn:mrn%7C" + mrn,
                Mode.Alternatives => "Patient?identifier=urn:mrn|" + mrn + ",unused",
                Mode.Identifier => null,
                _ => relative,
            };
            var subject = new JsonObject();
            if (literal is not null)
            {
                subject["reference"] = literal;
            }

            if (visit.Form == Mode.Identifier || visit.GiveReferenceMrn)
            {
                subject["identifier"] = Identifier(mrn);
            }

            var observation = new JsonObject { ["resourceType"] = "Observation", ["id"] = visit.Id, ["status"] = "final", ["subject"] = subject };
            if (visit.Form is Mode.Local or Mode.EscapedLocal)
            {
                observation["contained"] = new JsonArray(patient);
            }
            else
            {
                var absolute = visit.Form is Mode.Absolute or Mode.History or Mode.MissingAbsoluteVersion or Mode.AmbiguousAbsolute or Mode.NotReadAbsolute or Mode.UnknownAbsolute;
                var url = alias || (written is null && !absolute) ? null : uri;
                if (visit.Form is Mode.NotRead or Mode.NotReadAlias or Mode.NotReadAbsolute)
                {
                    patient["meta"]!["versionId"] = 5;
                }

                var entry = Entry(patient, url);
                AddCandidate(entry);
                if (visit.Form is Mode.Ambiguous or Mode.AmbiguousAlias or Mode.AmbiguousAbsolute or Mode.AmbiguousHistory)
                {
                    AddCandidate(entry.DeepClone().AsObject(), duplicate: true);
                }
                else if (visit.Form is Mode.Unknown or Mode.UnknownAbsolute)
                {
                    AddCandidate(Entry(new JsonObject { ["resourceType"] = "Basic", ["id"] = 5 }));
                }
            }

            Entries.Add(Entry(observation, origin));
        }

        private void AddCandidate(JsonObject entry, bool duplicate = false)
        {
            if (_candidates.Add((duplicate ? "duplicate:" : string.Empty) + entry.ToJsonString()))
            {
                Entries.Add(entry);
            }
        }
    }

    private static JsonObject Identifier(string mrn) => new() { ["system"] = "urn:mrn", ["value"] = mrn };

    private static JsonObject Entry(JsonObject resource, string? url = null)
    {
        var entry = new JsonObject { ["resource"] = resource };
        if (url is not null)
        {
            entry["fullUrl"] = url;
        }

        return entry;
    }

    private static JsonObject Bundle(List<JsonObject> entries) =>
        new() { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray([.. entries]) };

    private static IEnumerable<string> ObservationIds(IReadOnlyList<SourceResource> entries) =>
        entries.SelectMany(entry => entry.ResourceType == "Observation" ? [entry.Id!] : ObservationIds(entry.Entries));
}
