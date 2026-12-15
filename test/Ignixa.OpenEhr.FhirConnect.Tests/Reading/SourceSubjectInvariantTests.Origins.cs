// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public partial class SourceSubjectInvariantTests
{
    private enum OriginEdit
    {
        RootedHost, EmptyLabel, InvalidFullUrl, WrongResource, UppercaseHost, UserInfo, Escape,
        DotSegment, Semicolon, Query, Fragment, NoncanonicalUuid, OtherUrn,
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "Fixed-seed chart and origin fixtures must be reproducible.")]
    private static IEnumerable<Example> OriginExamples()
    {
        foreach (var metadata in new[] { """{"id":5}""", """{"unknown":true}""", """{"extension":false}""" })
        {
            // Same chart and same service; agreement still cannot be established from two incomplete origins.
            var first = new Visit("o1", Person.Alice, Mode.Relative, 0) { OriginMetadata = metadata };
            foreach (var patient in Enum.GetValues<Person>())
            {
                yield return new Example(Layout.Flat, Address.Shared, true, first,
                    new Visit("o2", patient, Mode.Relative, 0) { OriginMetadata = metadata }) { MustRefuse = true };
            }

            // A direct absolute hit needs no evidence from the visit's origin.
            yield return new Example(Layout.Flat, Address.Shared, true, first with { Form = Mode.Absolute },
                new("o2", Person.Alice, Mode.Identifier, 0)) { MustRead = true };

            // Same absolute spelling, but the only Patient/p claim is a no-base candidate, not a fullUrl.
            var fallback = first with { Form = Mode.Alias, Wire = new Wire(Rest + "Patient/p", "p") };
            foreach (var patient in Enum.GetValues<Person>())
            {
                yield return new Example(Layout.Flat, Address.Shared, true, fallback,
                    new("o2", patient, Mode.Identifier, 0)) { MustRefuse = true };
            }

            // An intact non-REST origin and an incomplete one have the same raw lookup key and both
            // fail the strict base grammar. Only the incomplete one makes this absolute miss opaque.
            var intact = fallback with { Id = "o2", OriginFullUrl = "urn:fixture:o2", OriginMetadata = null };
            yield return new Example(Layout.Flat, Address.Shared, true, intact, fallback) { MustRefuse = true };
            yield return new Example(Layout.Flat, Address.Shared, true, fallback, intact) { MustRefuse = true };

            // Reverse the provenance: an intact absolute reference, but incomplete metadata on its target alias.
            foreach (var patient in Enum.GetValues<Person>())
            {
                yield return new Example(Layout.Siblings, Address.Shared, true,
                    new Visit("o1", Person.Alice, Mode.Absolute, 0) { TargetMetadata = metadata },
                    new("o2", patient, Mode.Identifier, 1)) { MustRefuse = true };
            }
        }

        var random = new Random(12011);
        for (var i = 0; i < 16; i++)
        {
            var host = "h" + random.GetString("abcdefghijklmnopqrstuvwxyz", random.Next(2, 13)) + ".example";
            var port = (i & 1) == 0 ? "" : ":80";
            var rest = "http://" + host + port + "/fhir/";
            var id = random.GetString("abcdefghijklmnopqrstuvwxyz0123456789", random.Next(2, 12));
            var version = "v" + random.Next(100);
            var suffix = (i & 2) == 0 ? "" : "/_history/" + version;
            Wire Chart(string key) => new("Patient/" + key + suffix, key, rest + "Patient/" + key, version);
            var patient = Chart(id);

            foreach (var example in SameWrittenBaseExamples(host, port, patient))
            {
                yield return example;
            }

            foreach (var edit in Enum.GetValues<OriginEdit>())
            {
                var first = new Visit("o1", Person.Alice, Mode.Relative, 0, Wire: patient, OriginFullUrl: OriginUrl(edit, host, port, "o1"));
                var second = new Visit("o2", Person.Bob, Mode.Relative, 1, Wire: patient, OriginFullUrl: OriginUrl(edit, host, port, "o2"));

                // Only the Observation bases are mutated. Each publisher's Patient/p has a strict fullUrl
                // and its own MRN. An invalid or rejected base must not identify both charts as one patient.
                yield return new Example(Layout.Siblings, Address.Shared, true, first, second) { MustRefuse = true };
                yield return new Example(Layout.Flat, Address.Shared, true, first,
                    second with { Wire = Chart("q" + id), OriginFullUrl = rest + "Observation/o2" }) { MustRefuse = true };

                // Same chart, but one relative visit uses an opaque base. Reverse the order to exercise the
                // evidence cache when the two canonical lookup keys coincide. An independent absolute hit,
                // in contrast, must read from either origin.
                var valid = second with { Patient = Person.Alice, OriginFullUrl = rest + "Observation/o2" };
                Visit[] visits = (i & 4) == 0 ? [first, valid] : [valid, first];
                yield return new Example(Layout.Flat, Address.Shared, true, visits) { MustRefuse = true };
                var absolute = patient with { Literal = patient.FullUrl + suffix };
                yield return new Example(Layout.Siblings, Address.Shared, true,
                    first with { Form = Mode.Absolute, Wire = absolute },
                    second with { Patient = Person.Alice, Form = Mode.Absolute, Wire = absolute }) { MustRead = true };
            }

            // Reverse the provenance: clean origins and nonstrict target fullUrls that the ordinary index
            // normalizes to the requested key. It is the claimed alias, not the Observation, that is opaque.
            foreach (var aliasBase in new[] { rest.Replace(host, host.ToUpperInvariant(), StringComparison.Ordinal), rest.Replace("fhir/", "%66hir/", StringComparison.Ordinal) })
            {
                var alias = patient with { Literal = patient.FullUrl + suffix, FullUrl = aliasBase + "Patient/" + id };
                yield return new Example(Layout.Siblings, Address.Shared, true,
                    new("o1", Person.Alice, Mode.Absolute, 0, Wire: alias, OriginFullUrl: rest + "Observation/o1"),
                    new("o2", Person.Alice, Mode.Identifier, 1)) { MustRefuse = true };
            }

            // Two independent Type/id hits must not acquire a common URI fact from an unusable fullUrl.
            var local = new Wire("Patient/" + id, id, "urn:fixture:" + id);
            yield return new Example(Layout.Siblings, Address.Shared, false,
                new("o1", Person.Alice, Mode.Relative, 0, Wire: local), new("o2", Person.Bob, Mode.Relative, 1, Wire: local))
            { MustRefuse = true };

            // A valid absolute name can use a no-base target alias only if the origin honestly supplies its
            // base. The independently obtained logical identifier does not repair that fallback.
            yield return new Example(Layout.Siblings, Address.Shared, true,
                new("o1", Person.Alice, Mode.Alias, 0, Wire: patient with { Literal = patient.FullUrl + suffix },
                    OriginFullUrl: OriginUrl(OriginEdit.UppercaseHost, host, port, "o1")),
                new("o2", Person.Alice, Mode.Identifier, 1)) { MustRefuse = true };

            // Absence and canonical URNs really are Bundle-local origins, unlike invalid supplied fullUrls.
            foreach (var allowed in new[] { null, $"urn:uuid:10000000-0000-4000-8000-{i:D12}", $"urn:oid:2.5.{i}" })
            {
                yield return new Example(Layout.Siblings, Address.WithoutBase, true,
                    new("o1", Person.Alice, Mode.Alias, 0, Wire: patient, OriginFullUrl: allowed),
                    new("o2", Person.Alice, Mode.Identifier, 1)) { MustRead = true };
            }
        }
    }

    private static IEnumerable<Example> SameWrittenBaseExamples(string host, string port, Wire patient)
    {
        var plain = "http://" + host + port + "/fhir/";
        var rooted = "http://" + host + "." + port + "/fhir/";
        var userInfo = "http://user@" + host + port + "/fhir/";
        // The resolver's REST claim is supplied explicitly, independently of the D4 origin verdict. The
        // admitted entry names the REST Patient (Alice); the rejected entry has no lookup base and names
        // the Bundle-local Patient (Bob). Both candidates and both Observations are in ONE Bundle.
        foreach (var (written, effective) in new[]
        {
            (plain, plain),
            (plain.Replace(host, host.ToUpperInvariant(), StringComparison.Ordinal), plain),
            (plain.Replace("/fhir/", "/%66hir/", StringComparison.Ordinal), plain),
            (plain.Replace("/fhir/", "/site/../fhir/", StringComparison.Ordinal), plain),
            (rooted, rooted),
            (userInfo, userInfo),
        })
        {
            var admitted = new Visit("o1", Person.Alice, Mode.Relative, 0,
                Wire: patient with { FullUrl = effective + "Patient/" + patient.Id }, OriginFullUrl: written + "Observation/o1");
            var rejected = new Visit("o2", Person.Bob, Mode.Alias, 1,
                Wire: patient with { FullUrl = null }, OriginFullUrl: written + "Observation/wrong");
            yield return new Example(Layout.Flat, Address.Shared, true, admitted, rejected) { MustRefuse = true };
            yield return new Example(Layout.Flat, Address.Shared, true, rejected, admitted) { MustRefuse = true };

            // Same origins, but this agreement is a direct absolute hit on a strict claim. Isolating
            // opaque facts must not isolate evidence that never needed the origin in the first place.
            var absolute = patient with { Literal = plain + patient.Literal };
            yield return new Example(Layout.Flat, Address.Shared, true, admitted with { Form = Mode.Absolute, Wire = absolute },
                rejected with { Patient = Person.Alice, Form = Mode.Absolute, Wire = absolute }) { MustRead = true };
        }
    }

    private static string OriginUrl(OriginEdit edit, string host, string port, string observationId)
    {
        var tail = "/fhir/Observation/" + observationId;
        var origin = "http://" + host + port;
        return edit switch
        {
            OriginEdit.RootedHost => "http://" + host + "." + port + tail,
            OriginEdit.EmptyLabel => "http://" + host.Replace(".example", "..example", StringComparison.Ordinal) + port + tail,
            OriginEdit.InvalidFullUrl => "relative" + tail,
            OriginEdit.WrongResource => origin + tail + "-wrong",
            OriginEdit.UppercaseHost => "http://" + host.ToUpperInvariant() + port + tail,
            OriginEdit.UserInfo => "http://user@" + host + port + tail,
            OriginEdit.Escape => origin + tail.Replace("fhir/", "%66hir/", StringComparison.Ordinal),
            OriginEdit.DotSegment => origin + "/x/.." + tail,
            OriginEdit.Semicolon => origin + "/a;b" + tail,
            OriginEdit.Query => origin + tail + "?view=1",
            OriginEdit.Fragment => origin + tail + "#entry",
            OriginEdit.NoncanonicalUuid => "URN:UUID:10000000-0000-4000-8000-000000000001",
            OriginEdit.OtherUrn => "urn:fixture:" + host + ":" + observationId,
            _ => throw new ArgumentOutOfRangeException(nameof(edit)),
        };
    }
}
