// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Reading;

public partial class SourceSubjectInvariantTests
{
    private sealed record Wire(string Literal, string Id = "p", string? FullUrl = null, string Version = "1");

    private static IEnumerable<Example> SpellingExamples()
    {
        foreach (var mode in (Mode[])[Mode.Absolute, Mode.History])
        {
            foreach (var (wire, allowed) in FixedSpellings(mode))
            {
                foreach (var other in Enum.GetValues<Person>())
                {
                    yield return SpellingPair(mode, wire, allowed, other);
                }
            }

            var random = new Random(mode == Mode.Absolute ? 11901 : 11902);
            for (var i = 0; i < 200; i++)
            {
                var (wire, allowed) = MutateSpelling(random, mode);
                yield return SpellingPair(mode, wire, allowed, (i & 1) == 0 ? Person.Alice : Person.Bob);
            }

            // Same external chart, same legal literal twice, no fullUrls to index or target facts to build.
            // The one canonicalization at lookup is the entire key budget. This witnesses reuse even with the
            // grammar gate active: the dot-dot version below must never reach the index under that gate.
            var external = new Wire("https://x.example:443/fhir/Patient/p" + (mode == Mode.History ? "/_history/1" : ""));
            yield return new Example(Layout.Flat, Address.WithoutBase, false, new("o1", Person.Alice, mode, 0, Wire: external),
                new("o2", Person.Alice, mode, 0, Wire: external)) { ExternalChart = true, MustRead = true };
        }

        foreach (var example in SeededHostAndEscapeExamples())
        {
            yield return example;
        }

        // A case-variant host stays opaque even when its lowercase spelling names the same chart (F150).
        yield return new Example(Layout.Flat, Address.Shared, true,
            new("o1", Person.Alice, Mode.Absolute, 0, Wire: new("http://H.EXAMPLE/fhir/Patient/p")),
            new("o2", Person.Alice, Mode.Absolute, 0, Wire: new(Rest + "Patient/p"))) { MustRefuse = true };

        // Kite's two identifier-free charts. The first entry really is at /p/, not /p. If the spelling gate
        // is removed, canonicalizing the full history spelling before removing history still tells them apart.
        yield return new(Layout.Siblings, Address.Shared, false,
            new("o1", Person.Alice, Mode.History, 0, Wire: new(Rest + "Patient/p/_history/..", FullUrl: Rest + "Patient/p/")),
            new("o2", Person.Bob, Mode.Absolute, 1, Wire: new(Rest + "Patient/p")));

        // Changing the case of an id is legal but names a different logical id, unlike folding a host.
        yield return new(Layout.Flat, Address.Shared, false,
            new("o1", Person.Alice, Mode.Absolute, 0, Wire: new(Rest + "Patient/p")),
            new("o2", Person.Bob, Mode.History, 0, Wire: new(Rest + "Patient/P/_history/1", "P")));

        foreach (var (spelling, allowed) in new[]
        {
            ("/Patient?identifier=urn:mrn|chart-A", true),
            ("//Patient?identifier=urn:mrn|chart-A", false),
            ("/Patient/p", false),
        })
        {
            yield return new Example(Layout.Siblings, Address.Shared, true,
                new("o1", Person.Alice, Mode.Search, 0, Wire: new(spelling)),
                new("o2", Person.Alice, Mode.Identifier, 1)) { MustRead = allowed, MustRefuse = !allowed };
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "Fixed-seed chart and spelling fixtures must be reproducible.")]
    private static IEnumerable<Example> SeededHostAndEscapeExamples()
    {
        var random = new Random(12010);
        for (var i = 0; i < 32; i++)
        {
            var label = random.GetString("abcdefghijklmnopqrstuvwxyz", random.Next(2, 13));
            var id = random.GetString("abcdefghijklmnopqrstuvwxyz0123456789", random.Next(2, 10));
            var port = (i & 1) == 0 ? "" : ":8443";
            var path = port + "/fhir/Patient/" + id;
            var plain = "https://" + label + ".example" + path;
            var rooted = "https://" + label + ".example." + path;
            var mode = (i & 2) == 0 ? Mode.Absolute : Mode.History;
            var tail = mode == Mode.History ? "/_history/1" : "";
            yield return SpellingPair(mode, new(rooted + tail, id, plain), false, Person.Bob);
            yield return SpellingPair(mode, new(plain + tail, id, rooted), false, Person.Bob);

            // Both charts and their actual identifiers are known before serialization. The search for Alice's
            // single backslash contains two; Bob's plain Identifier has two and does not denote Alice.
            var mrns = (Alice: label + @"\" + id, Bob: label + @"\\" + id);
            var search = new Wire(((i & 1) == 0 ? "" : "/") + "Patient?identifier=urn:mrn|" + mrns.Bob);
            var first = new Visit("o1", Person.Alice, Mode.Search, 0, Wire: search);
            yield return new Example(Layout.Siblings, Address.Shared, true, first, new("o2", Person.Bob, Mode.Identifier, 1))
            { ChartMrns = mrns, MustRefuse = true };
            yield return new Example(Layout.Flat, Address.Shared, true, first, first with { Id = "o2" })
            { ChartMrns = mrns, MustRead = true };
        }
    }

    private static Example SpellingPair(Mode mode, Wire wire, bool allowed, Person other) =>
        new(Layout.Siblings, Address.Shared, true,
            new("o1", Person.Alice, mode, 0, Wire: wire), new("o2", other, mode, 1, Wire: wire))
        {
            MustRead = allowed && other == Person.Alice,
            MustRefuse = !allowed,
        };

    private static IEnumerable<(Wire Wire, bool Allowed)> FixedSpellings(Mode mode)
    {
        var tail = mode == Mode.History ? "/_history/1" : "";
        var literal = Rest + "Patient/p" + tail;
        yield return (new(literal), true);
        yield return (new(literal + "/"), false);
        yield return (new(Rest + "Patient//p" + tail), false);
        yield return (new(literal + ";param"), false);
        yield return (new(literal + "#fragment"), false);
        yield return (new(Rest + "Patient/p/_history/.."), false);
        yield return (new(literal.Replace("http:", "Http:", StringComparison.Ordinal)), false);
        yield return (new(literal.Replace("h.example", "H.example", StringComparison.Ordinal)), false);
        yield return (new(literal.Replace("Patient", "patient", StringComparison.Ordinal)), false);
        yield return (new(Rest + "Patient/P" + tail, "P"), true);
    }

    // Generate labeled edits, not random labels inferred from the reader. A lawful id/version edit also changes
    // the supplied target. A forbidden delimiter, escape or case edit leaves the intended chart unchanged.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "Fixed-seed spelling fixtures must be reproducible; no secret is generated.")]
    private static (Wire Wire, bool Allowed) MutateSpelling(Random random, Mode mode)
    {
        const string IdChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-.";
        var id = "p" + random.GetString(IdChars, random.Next(1, 16));
        var version = "v" + random.GetString(IdChars, random.Next(1, 8));
        var tail = mode == Mode.History ? "/_history/" + version : "";
        var original = Rest + "Patient/" + id + tail;
        var at = random.Next(original.Length);
        switch (random.Next(10))
        {
            case 0 or 1:
                // Inserting an id character produces a real (possibly case-distinct) resource id.
                id = id.Insert(random.Next(id.Length + 1), IdChars[random.Next(IdChars.Length)].ToString());
                return (new(Rest + "Patient/" + id + tail, id, Version: version), true);
            case 2:
                // Change a base segment on both claim and literal: base paths are case sensitive.
                var claim = Rest + "site-" + random.Next(100) + "/Patient/" + id;
                return (new(claim + tail, id, claim, version), true);
            case 3:
                return (new(original.Insert(at, "%2E"), id, Version: version), false);
            case 4:
                return (new(original.Insert(at, ";x"), id, Version: version), false);
            case 5:
                return (new(original[..at] + "#" + original[(at + 1)..], id, Version: version), false);
            case 6:
                return (new(original.Insert(at, "?"), id, Version: version), false);
            case 7:
                return (new(Rest + (random.Next(2) == 0 ? "./" : "../") + "Patient/" + id + tail, id, Version: version), false);
            case 8:
                return (new(original.Insert(Rest.Length, "/"), id, Version: version), false);
            default:
                var letter = random.Next("Patient".Length);
                var type = "Patient".ToCharArray();
                type[letter] = letter == 0 ? 'p' : char.ToUpperInvariant(type[letter]);
                return (new(Rest + new string(type) + "/" + id + tail, id, Version: version), false);
        }
    }
}
