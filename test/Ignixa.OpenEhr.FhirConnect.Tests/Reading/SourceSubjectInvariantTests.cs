// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public partial class SourceSubjectInvariantTests(ITestOutputHelper output)
{
    private const string Rest = "http://h.example/fhir/";
    private const int UnsupportedForms = 7;

    private enum Layout { Flat, Siblings, RootAndNested }

    private enum Address { Shared, Separate, DotTail, EscapedBase, CaseVariant, WithoutBase }

    private enum Mode
    {
        Relative, Absolute, Alias, History, MissingRelativeVersion, MissingAbsoluteVersion,
        Ambiguous, AmbiguousAlias, AmbiguousAbsolute, AmbiguousHistory, NotRead, NotReadAlias, NotReadAbsolute,
        Unknown, UnknownAbsolute, Search, EscapedSearch, Alternatives, EscapedRelative, Local, EscapedLocal, Identifier,
        UnsupportedRelative, AbsoluteSearch, NameSearch, ExtraParameter, EscapedHistory,
    }

    // Chart ownership is assigned before choosing wire ids, aliases or MRNs. In particular two publishers can
    // reuse the same REST id for different charts; distinct people NEVER share a business identifier in this world.
    private enum Person { Alice, Bob }

    private sealed record Visit(string Id, Person Patient, Mode Form, int Publisher, bool GiveReferenceMrn = false, int Spelling = 0, Wire? Wire = null, string? OriginFullUrl = null, bool ChoiceSubject = false)
    {
        public string? OriginMetadata { get; init; }
        public string? TargetMetadata { get; init; }
    }

    private sealed record Example(Layout Layout, Address Address, bool HasMrns, params Visit[] Visits)
    {
        public bool MustRead { get; init; }
        public bool MustRefuse { get; init; }
        public bool RepeatingAccount { get; init; }
        public bool ExternalChart { get; init; }
        public (string Alice, string Bob) ChartMrns { get; init; } = ("chart-A", "chart-B");

        public string MrnOf(Person chart) => chart == Person.Alice ? ChartMrns.Alice : ChartMrns.Bob;
    }

    [Fact]
    public void GivenGeneratedPatientCharts_WhenVisitsAreRead_ThenAllBelongToOneTruePatient()
    {
        List<string> failures = [];
        var clock = Stopwatch.StartNew();
        int read = 0, refused = 0, same = 0, sameRead = 0, chains = 0, chainsRead = 0, accounts = 0, accountsRead = 0, positiveControls = 0, mixedReads = 0, duplicateKeys = 0;
        foreach (var example in Examples())
        {
            var owners = example.Visits.ToDictionary(visit => visit.Id, visit => visit.Patient, StringComparer.Ordinal);
            var singlePerson = owners.Values.Distinct().Count() == 1;
            var chain = owners.Count == 3;
            same += singlePerson ? 1 : 0;
            chains += chain ? 1 : 0;
            accounts += example.RepeatingAccount ? 1 : 0;
            positiveControls += example.MustRead ? 1 : 0;

            var json = Serialize(example);
            var before = UriIdentity.CanonicalizedChars;
            var source = FhirSourceReader.Read(json, FhirVersion.R4, CancellationToken.None);
            if (example.ExternalChart && UriIdentity.CanonicalizedChars - before > example.Visits[0].Wire!.Literal.Length)
            {
                duplicateKeys++;
                failures.Add("External chart: subject facts canonicalized a second key for " + example.Visits[0].Wire!.Literal);
            }

            string[] ids = [.. VisitIds(source, source.Entries)];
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
                // Inspect the admitted visits (Observation ids or Account.subject element ids), not outer Bundle
                // counts. No production identity or resolution helper supplies chart ownership to the oracle.
                mixedReads += ids.Where(owners.ContainsKey).Select(id => owners[id]).Distinct().Skip(1).Any() ? 1 : 0;
                if (!example.MustRefuse && ids.Order(StringComparer.Ordinal).SequenceEqual(owners.Keys.Order(StringComparer.Ordinal))
                    && ids.Select(id => owners[id]).Distinct().Count() == 1)
                {
                    sameRead++;
                    chainsRead += chain ? 1 : 0;
                    accountsRead += example.RepeatingAccount ? 1 : 0;
                    continue;
                }
            }

            failures.Add($"{example.Layout}/{example.Address}, Account={example.RepeatingAccount}, MRNs={example.HasMrns}: {string.Join("; ", example.Visits.AsEnumerable())} => [{string.Join(',', ids)}]");
        }

        output.WriteLine($"{read} read, {refused} refused in {clock.ElapsedMilliseconds} ms; {sameRead}/{same} same-person read ({positiveControls} required reads); {chainsRead}/{chains} three-subject inputs read; {accountsRead}/{accounts} Accounts read; {mixedReads} mixed reads, {duplicateKeys} duplicate key derivations, {failures.Count} violations");
        failures.Take(8).ShouldBeEmpty();
        sameRead.ShouldBeGreaterThan(same / 5); // Refusing everything (or nearly everything) is not a solution.
        chainsRead.ShouldBeGreaterThan(0);
        accountsRead.ShouldBeGreaterThan(0);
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
                            bool agreementControl = layout != Layout.Flat && mrns && patient == Person.Alice && NamesChart(first) && NamesChart(second);
                            bool opaqueBase = UsesNonstrictBase(first, address, false) || UsesNonstrictBase(second, address, true);
                            yield return new Example(layout, address, mrns, new("o1", Person.Alice, first, 0, mrns && (index & 1) != 0, index),
                                new("o2", patient, second, 1, mrns && (index & 2) != 0, index + 1))
                            {
                                // Each publisher supplies one chart. A strict hit can use its MRN; a hit
                                // that needs an ineligible origin or fullUrl alias cannot establish that agreement.
                                MustRead = agreementControl && !opaqueBase,
                                MustRefuse = agreementControl && opaqueBase,
                            };
                        }
                    }

                    index++;
                }
            }

            // Same-publisher controls: the two Observations are separate entries. Repeating the same
            // opaque name establishes agreement only if its scope really is shared.
            foreach (var mode in modes.Where(mode => mode != Mode.EscapedLocal && (mode != Mode.Local || mrns)))
            {
                foreach (var address in Enum.GetValues<Address>())
                {
                    // Publisher zero's dot-tail and escaped-base entries have private opaque scopes. Logical
                    // identifiers and successful local hits are independent of them. For the dot-tail fixture
                    // only the Observation URL is nonstrict, so direct absolute/history hits are independent too.
                    bool isolated = address is Address.DotTail or Address.EscapedBase
                        && mode is not (Mode.Identifier or Mode.Search or Mode.Local)
                        && !(address == Address.DotTail && mode is Mode.Absolute or Mode.History);
                    int spellings = mode switch { Mode.UnsupportedRelative => UnsupportedForms, Mode.AbsoluteSearch or Mode.EscapedHistory => 2, _ => 1 };
                    for (var spelling = 0; spelling < spellings; spelling++)
                    {
                        yield return new Example(Layout.Flat, address, mrns,
                            new("o1", Person.Alice, mode, 0, Spelling: spelling), new("o2", Person.Alice, mode, 0, Spelling: spelling))
                        { MustRead = !isolated, MustRefuse = isolated };
                    }
                }
            }
        }

        foreach (var patient in Enum.GetValues<Person>())
        {
            yield return new Example(Layout.Flat, Address.WithoutBase, true, new("o1", Person.Alice, Mode.Identifier, 0),
                new("d1", patient, Mode.Identifier, 0, ChoiceSubject: true)) { MustRead = patient == Person.Alice };
        }

        foreach (var example in AccountExamples())
        {
            yield return example;
        }

        foreach (var example in SpellingExamples())
        {
            yield return example;
        }

        foreach (var example in OriginExamples())
        {
            yield return example;
        }

        foreach (var address in Enum.GetValues<Address>())
        {
            if (address != Address.WithoutBase)
            {
                bool opaqueBase = UsesNonstrictBase(Mode.Relative, address, false);
                yield return new Example(Layout.Flat, address, false, new("o1", Person.Alice, Mode.Relative, 0),
                    new("o2", Person.Alice, Mode.History, 0), new("o3", Person.Alice, Mode.Absolute, 0)) { MustRead = !opaqueBase, MustRefuse = opaqueBase };
            }

            // Same unsupported spelling in two origin scopes, including both hosts and the dot-tail collision.
            for (var spelling = 0; spelling < UnsupportedForms; spelling++)
            {
                yield return new(Layout.Flat, address, false, new("o1", Person.Alice, Mode.UnsupportedRelative, 0, Spelling: spelling),
                    new("o2", Person.Bob, Mode.UnsupportedRelative, 1, Spelling: spelling));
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

    private static IEnumerable<Example> AccountExamples()
    {
        // One Account and one origin: the two visits belong to two actual subject repetitions.
        foreach (var mrns in (bool[])[false, true])
        {
            Mode[] readable = mrns ? [Mode.Relative, Mode.Absolute, Mode.History, Mode.Search, Mode.Identifier] : [Mode.Relative, Mode.Absolute, Mode.History];
            foreach (var first in readable)
            {
                foreach (var second in readable)
                {
                    foreach (var patient in Enum.GetValues<Person>())
                    {
                        yield return new Example(Layout.Flat, Address.Shared, mrns, new("v1", Person.Alice, first, 0), new("v2", patient, second, 0))
                        { RepeatingAccount = true, MustRead = patient == Person.Alice };
                    }
                }
            }
        }

        for (var spelling = 0; spelling < UnsupportedForms; spelling++)
        {
            foreach (var patient in Enum.GetValues<Person>())
            {
                yield return new Example(Layout.Flat, Address.Shared, false, new("v1", Person.Alice, Mode.UnsupportedRelative, 0, Spelling: spelling),
                    new("v2", patient, Mode.UnsupportedRelative, 0, Spelling: spelling)) { RepeatingAccount = true, MustRead = patient == Person.Alice };
                yield return new Example(Layout.Flat, Address.Shared, false, new("v1", Person.Alice, Mode.Absolute, 0),
                    new("v2", patient, Mode.UnsupportedRelative, 0, Spelling: spelling)) { RepeatingAccount = true };
            }
        }
    }

    private static Example Pair(Layout layout, Address address, bool mrns, Mode first, Mode second, Person other) =>
        new(layout, address, mrns, new("o1", Person.Alice, first, 0), new("o2", other, second, 1));

    private static bool UsesIdentifier(Mode mode) => mode is Mode.Search or Mode.EscapedSearch or Mode.Alternatives or Mode.Identifier or Mode.AbsoluteSearch or Mode.ExtraParameter;

    private static bool NamesChart(Mode mode) => mode is Mode.Relative or Mode.Absolute or Mode.History or Mode.Alias or Mode.Local or Mode.Identifier or Mode.Search;

    // Independent fixture facts for the agreement controls. The dot tail is on the first Observation only;
    // the escaped/uppercase bases are shared by the Observation AND the REST Patient claim at that publisher.
    private static bool UsesNonstrictBase(Mode mode, Address address, bool second) =>
        (!second && address == Address.DotTail && mode is Mode.Relative or Mode.Alias)
        || (((!second && address == Address.EscapedBase) || (second && address == Address.CaseVariant))
            && mode is Mode.Relative or Mode.Alias or Mode.Absolute or Mode.History);

    private static byte[] Serialize(Example example)
    {
        if (example.RepeatingAccount)
        {
            return SerializeAccount(example);
        }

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

    private static byte[] SerializeAccount(Example example)
    {
        var subjects = new JsonArray();
        List<JsonObject> entries = [];
        foreach (var chart in example.Visits.Select(visit => visit.Patient).Distinct())
        {
            var id = ChartId(chart);
            entries.Add(Entry(Patient(id, "1", example.HasMrns ? example.MrnOf(chart) : null), Rest + "Patient/" + id));
        }

        foreach (var visit in example.Visits)
        {
            var subject = Subject(visit, ChartId(visit.Patient), Rest, "1", example.MrnOf(visit.Patient));
            subject["id"] = visit.Id;
            subjects.Add(subject);
        }

        entries.Add(Entry(new JsonObject { ["resourceType"] = "Account", ["id"] = "account", ["status"] = "active", ["subject"] = subjects }, Rest + "Account/account"));
        return JsonSerializer.SerializeToUtf8Bytes(Bundle(entries));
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
            var origin = visit.OriginFullUrl ?? (written is null ? null : example.Address == Address.DotTail && !second
                ? Rest + "Observation/x/../" + visit.Id : written + "Observation/" + visit.Id);
            bool alias = visit.Form is Mode.Alias or Mode.AmbiguousAlias or Mode.NotReadAlias or Mode.AmbiguousHistory;

            // Separate REST services can really have different Patient/p. In separate namespaces, additionally
            // model a reused fullUrl with contradictory MRNs. Never assign two identifier-free charts to the very
            // same global URI: there would be no distinction to encode. Within one alias pool keep ids independent.
            var separateRest = !alias && example.Address is Address.Separate or Address.DotTail;
            var reused = separateRest || visit.Form == Mode.AmbiguousHistory || (example.Layout != Layout.Flat && (alias || example.HasMrns));
            var id = visit.Wire?.Id ?? (reused ? "p" : ChartId(visit.Patient));
            var uri = visit.Wire?.FullUrl ?? (written ?? Rest) + "Patient/" + id;
            var version = visit.Wire?.Version ?? (visit.Form == Mode.AmbiguousHistory && second ? "2" : "1");
            var mrn = example.MrnOf(visit.Patient);
            var patient = Patient(id, version, example.HasMrns ? mrn : null);
            if (visit.Form == Mode.NameSearch)
            {
                patient["name"] = new JsonArray(new JsonObject { ["family"] = visit.Patient.ToString() });
            }

            // This axis varies the entry's written fullUrl, not the subject literal. Publish the subject
            // with the known effective base so ordinary same-person hit controls remain identifiable.
            var literalBase = example.Address switch
            {
                Address.EscapedBase => Rest + "~/",
                Address.CaseVariant => Rest,
                _ => written ?? Rest,
            };
            var subject = Subject(visit, id, literalBase, version, mrn);
            var observation = visit.ChoiceSubject
                ? new JsonObject { ["resourceType"] = "ActivityDefinition", ["id"] = visit.Id, ["status"] = "active", ["subjectReference"] = subject }
                : new JsonObject { ["resourceType"] = "Observation", ["id"] = visit.Id, ["status"] = "final", ["subject"] = subject };
            if (visit.Form is Mode.Local or Mode.EscapedLocal)
            {
                observation["contained"] = new JsonArray(patient);
            }
            else if (!example.ExternalChart)
            {
                var absolute = visit.Form is Mode.Absolute or Mode.History or Mode.MissingAbsoluteVersion or Mode.AmbiguousAbsolute or Mode.NotReadAbsolute or Mode.UnknownAbsolute;
                var url = alias || (written is null && !absolute) ? null : uri;
                if (visit.Form is Mode.NotRead or Mode.NotReadAlias or Mode.NotReadAbsolute)
                {
                    patient["meta"]!["versionId"] = 5;
                }

                var entry = Entry(patient, url);
                if (visit.TargetMetadata is { } targetMetadata)
                {
                    entry["_fullUrl"] = JsonNode.Parse(targetMetadata);
                }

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

            var visitEntry = Entry(observation, origin);
            if (visit.OriginMetadata is { } metadata)
            {
                visitEntry["_fullUrl"] = JsonNode.Parse(metadata);
            }

            Entries.Add(visitEntry);
        }

        private void AddCandidate(JsonObject entry, bool duplicate = false)
        {
            if (_candidates.Add((duplicate ? "duplicate:" : string.Empty) + entry.ToJsonString()))
            {
                Entries.Add(entry);
            }
        }
    }

    private static string ChartId(Person chart) => chart == Person.Alice ? "pa" : "pb";

    private static JsonObject Patient(string id, string version, string? mrn)
    {
        var patient = new JsonObject { ["resourceType"] = "Patient", ["id"] = id, ["meta"] = new JsonObject { ["versionId"] = version } };
        if (mrn is not null)
        {
            patient["identifier"] = new JsonArray(Identifier(mrn));
        }

        return patient;
    }

    private static JsonObject Subject(Visit visit, string id, string rest, string version, string mrn)
    {
        var relative = "Patient/" + id;
        var uri = rest + relative;
        var search = "Patient?identifier=urn:mrn|" + mrn;
        var literal = visit.Wire?.Literal ?? visit.Form switch
        {
            Mode.Absolute or Mode.AmbiguousAbsolute or Mode.NotReadAbsolute or Mode.UnknownAbsolute => uri,
            Mode.History => uri + "/_history/1",
            Mode.AmbiguousHistory => relative + "/_history/" + version,
            Mode.MissingAbsoluteVersion => uri + "/_history/2",
            Mode.MissingRelativeVersion => relative + "/_history/2",
            Mode.EscapedRelative => "Patient/%70" + id[1..],
            Mode.UnsupportedRelative => UnsupportedRelative(id, visit.Spelling),
            Mode.EscapedHistory => ((visit.Spelling & 1) == 0 ? relative : uri) + "/%5Fhistory/1",
            Mode.Local => "#" + id,
            Mode.EscapedLocal => "#%70" + id[1..],
            Mode.Search => search,
            Mode.EscapedSearch => "Patient?identifier=urn:mrn%7C" + mrn,
            Mode.Alternatives => search + ",unused",
            Mode.AbsoluteSearch => rest + ((visit.Spelling & 1) == 0 ? search : "Patient?identifier=urn:mrn%7C" + mrn),
            Mode.NameSearch => "Patient?name=" + visit.Patient,
            Mode.ExtraParameter => search + "&x=1",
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

        return subject;
    }

    private static string UnsupportedRelative(string id, int spelling) => (spelling % UnsupportedForms) switch
    {
        0 => "./Patient/" + id,
        1 => "../fhir/Patient/" + id,
        2 => "Patient/" + id + "/",
        3 => "patient/" + id,
        4 => "Patient//" + id,
        5 => "Patient/" + id + ";x",
        _ => "Patient/" + id + "/_history/",
    };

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

    private static IEnumerable<string> VisitIds(FhirSource source, IReadOnlyList<SourceResource> entries) =>
        entries.SelectMany(entry => entry.ResourceType switch
        {
            "Observation" or "ActivityDefinition" => [entry.Id!],
            "Account" => source.Select("subject.id", entry.Element).Values().Select(id => id!),
            _ => VisitIds(source, entry.Entries),
        });
}
