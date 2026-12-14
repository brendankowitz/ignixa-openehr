// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public class SourceSubjectInvariantTests(ITestOutputHelper output)
{
    private enum Layout { Flat, SiblingBundles, RootAndNested }

    private enum Bases { None, Shared, Separate }

    private enum Lookup
    {
        RelativeHit, AbsoluteHit, AliasHit, HistoryHit, AmbiguousAlias, AmbiguousFullUrl, AmbiguousAbsolute,
        AmbiguousHistory, NotReadAlias, NotReadFullUrl, NotReadAbsolute, IdentityUnknown, UnknownAbsolute, WrongVersion, PlainSearch, EscapedSearch,
        TokenAlternatives, EscapedRelative, EscapedLocal, LocalHit,
    }

    [Fact]
    public void GivenGeneratedPairsOfSubjects_WhenRead_ThenConflictsNeverPassAndEstablishedAgreementDoes()
    {
        var read = 0;
        var refused = 0;
        List<string> violations = [];
        var cases = from layout in Enum.GetValues<Layout>()
                    from bases in Enum.GetValues<Bases>()
                    from lookup in Enum.GetValues<Lookup>()
                    from conflict in (bool[])[false, true]
                    from referenceMrn in (bool[])[false, true]
                    from identifierPeer in (bool[])[false, true]
                    select (layout, bases, lookup, conflict, referenceMrn, identifierPeer);

        foreach (var (layout, bases, lookup, conflict, referenceMrn, identifierPeer) in cases)
        {
            bool alias = lookup is Lookup.AliasHit or Lookup.AmbiguousAlias or Lookup.NotReadAlias or Lookup.IdentityUnknown;
            bool local = lookup is Lookup.EscapedLocal or Lookup.LocalHit;
            bool versioned = lookup is Lookup.HistoryHit or Lookup.AmbiguousHistory;
            bool onePool = !identifierPeer && layout == Layout.Flat && !local && (alias || bases != Bases.Separate);
            // A wrong version does not carry the target's MRN. Nor can we assign two different MRNs to *one*
            // shared candidate. Exercise these conflicts on the References instead of fabricating target evidence.
            if (!referenceMrn && (lookup == Lookup.WrongVersion || (conflict && onePool && !versioned)))
            {
                continue;
            }

            var first = Side(lookup, Base(bases, false), false, "A", referenceMrn, addTargets: true);
            var otherMrn = conflict ? "B" : "A";
            List<JsonObject> second = identifierPeer
                ? [Entry(new JsonObject { ["resourceType"] = "Observation", ["id"] = "o2", ["subject"] = new JsonObject { ["identifier"] = Identifier(otherMrn) } })]
                : Side(lookup, Base(bases, true), true, otherMrn, referenceMrn, !onePool || versioned);
            JsonObject bundle = layout switch
            {
                Layout.Flat => Bundle([.. first, .. second]),
                Layout.SiblingBundles => Bundle([Entry(Bundle(first)), Entry(Bundle(second))]),
                _ => Bundle([.. first, Entry(Bundle(second))]),
            };
            var source = FhirSourceReader.Read(JsonSerializer.SerializeToUtf8Bytes(bundle), FhirVersion.R4, CancellationToken.None);
            string?[] observationIds = [.. ObservationIds(source.Entries)];
            bool admitted = observationIds is ["o1", "o2"];

            // Opaque or failed lookups may stand alone (the exact same scoped name repeated), but cannot establish
            // agreement across scopes, even when the fixture author knows both hidden MRNs are A.
            bool uncertain = lookup is Lookup.AmbiguousAlias or Lookup.AmbiguousFullUrl or Lookup.AmbiguousAbsolute or Lookup.AmbiguousHistory or Lookup.NotReadAlias
                or Lookup.NotReadFullUrl or Lookup.NotReadAbsolute or Lookup.IdentityUnknown or Lookup.UnknownAbsolute or Lookup.WrongVersion or Lookup.EscapedSearch or Lookup.TokenAlternatives
                or Lookup.EscapedRelative or Lookup.EscapedLocal;
            bool sameScopedName = !identifierPeer && layout == Layout.Flat && !local && !versioned && (bases != Bases.Separate || lookup is Lookup.AmbiguousAlias or Lookup.NotReadAlias);
            bool shouldRead = !conflict && (!uncertain || sameScopedName);
            bool d4Refusal = source.Entries.Count == 0 && source.Codes().LastOrDefault() == (FhirConnectIssueCodes.InvalidValue, "Bundle.entry")
                && source.Issues[^1].Severity == FhirConnectIssueSeverity.Error;
            if (shouldRead ? !admitted : !d4Refusal)
            {
                violations.Add($"{layout}/{bases}/{lookup}, conflict={conflict}, referenceMrn={referenceMrn}, identifierPeer={identifierPeer}: expected {(shouldRead ? "both" : "D4")}, read [{string.Join(',', observationIds)}]");
            }

            if (admitted)
            {
                read++;
            }
            else if (d4Refusal)
            {
                refused++;
            }
        }

        output.WriteLine($"{read} read, {refused} refused");
        violations.ShouldBeEmpty();
    }

    private static string? Base(Bases bases, bool second) =>
        bases == Bases.None ? null : bases == Bases.Separate && second ? "http://b.example/fhir/" : "http://a.example/fhir/";

    private static List<JsonObject> Side(Lookup lookup, string? rest, bool second, string mrn, bool referenceMrn, bool addTargets)
    {
        var id = second ? "o2" : "o1";
        var version = second ? "2" : "1";
        string? patientUrl = lookup switch
        {
            Lookup.AliasHit or Lookup.AmbiguousAlias or Lookup.NotReadAlias or Lookup.IdentityUnknown => null,
            Lookup.AbsoluteHit or Lookup.HistoryHit or Lookup.AmbiguousAbsolute or Lookup.NotReadAbsolute or Lookup.UnknownAbsolute
                => (rest ?? "http://x.example/fhir/") + "Patient/p",
            _ => rest is null ? null : rest + "Patient/p",
        };
        var literal = lookup switch
        {
            Lookup.AbsoluteHit or Lookup.AmbiguousAbsolute or Lookup.NotReadAbsolute or Lookup.UnknownAbsolute => patientUrl!,
            Lookup.HistoryHit => patientUrl + "/_history/" + version,
            Lookup.AmbiguousHistory => "Patient/p/_history/" + version,
            Lookup.WrongVersion => "Patient/p/_history/missing",
            Lookup.PlainSearch => "Patient?identifier=urn:mrn|" + mrn,
            Lookup.EscapedSearch => "Patient?identifier=urn:mrn%7C" + mrn,
            Lookup.TokenAlternatives => "Patient?identifier=urn:mrn|" + mrn + ",C",
            Lookup.EscapedRelative => "Patient/%70",
            Lookup.EscapedLocal => "#%70",
            Lookup.LocalHit => "#p",
            _ => "Patient/p",
        };
        var subject = new JsonObject { ["reference"] = literal };
        if (referenceMrn)
        {
            subject["identifier"] = Identifier(mrn);
        }

        var observation = new JsonObject { ["resourceType"] = "Observation", ["id"] = id, ["status"] = "final", ["subject"] = subject };
        var patient = new JsonObject { ["resourceType"] = "Patient", ["id"] = "p", ["identifier"] = new JsonArray(Identifier(mrn)) };
        List<JsonObject> entries = [];
        if (lookup is Lookup.EscapedLocal or Lookup.LocalHit)
        {
            observation["contained"] = new JsonArray(patient);
        }
        else if (addTargets)
        {
            if (lookup is Lookup.NotReadAlias or Lookup.NotReadFullUrl or Lookup.NotReadAbsolute)
            {
                patient["meta"] = new JsonObject { ["versionId"] = 5 };
            }
            else if (lookup is Lookup.HistoryHit or Lookup.AmbiguousHistory)
            {
                patient["meta"] = new JsonObject { ["versionId"] = version };
            }

            var candidate = Entry(patient, patientUrl);
            entries.Add(candidate);
            if (lookup is Lookup.AmbiguousAlias or Lookup.AmbiguousFullUrl or Lookup.AmbiguousAbsolute or Lookup.AmbiguousHistory)
            {
                entries.Add(candidate.DeepClone().AsObject());
            }
            else if (lookup is Lookup.IdentityUnknown or Lookup.UnknownAbsolute)
            {
                entries.Add(Entry(new JsonObject { ["resourceType"] = "Basic", ["id"] = 5 }));
            }
        }

        entries.Add(Entry(observation, rest is null ? null : rest + "Observation/" + id));
        return entries;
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

    private static IEnumerable<string?> ObservationIds(IReadOnlyList<SourceResource> entries) =>
        entries.SelectMany(entry => entry.ResourceType == "Observation" ? [entry.Id] : ObservationIds(entry.Entries));
}
