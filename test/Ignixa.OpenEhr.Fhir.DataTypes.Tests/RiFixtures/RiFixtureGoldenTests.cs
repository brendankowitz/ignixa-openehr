// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Shouldly;
using Xunit;

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>
/// Golden tests over the vendored HL7 openEHR data-type mapping RI fixtures (RI 048cb61, IG f2e891a). Each
/// direction of each pair asserts, independently:
/// <list type="bullet">
/// <item>the fidelity (the RI's, or an <see cref="IgSupersession"/>'s), and its issue shape: none when lossless,
/// only warnings when lossy, a fatal when unmapped. Exact issue paths are asserted only where a supersession
/// names them and where an <see cref="RiExpectedDifference"/> ties a difference to the drop it reports;</item>
/// <item>the whole produced value against the whole partner fixture (or the supersession's value). Nothing is
/// masked: every difference must be declared exactly, per case, in <see cref="RiCatalog.ExpectedDifferences"/>
/// with its ledger basis, and every declaration must occur. The one equivalence admitted is an explicit
/// <c>"_type":"TERMINOLOGY_ID"</c> written where the fixture leaves it implied. A direction the pairing sidecar
/// does not claim must still differ from its partner, as the RI pair gate requires.</item>
/// </list>
/// </summary>
public sealed class RiFixtureGoldenTests
{
    private static readonly ConversionOptions Options = ConversionOptions.Default with { FhirVersion = RiFixtureFiles.Version };

    /// <summary>The (FHIR type, RM type) an out-of-scope folder would map between, used to show the converter declines it.</summary>
    private static readonly IReadOnlyDictionary<string, (string FhirType, string RmType)> OutOfScopeTargets =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["dv-state-to-codeable-concept"] = ("CodeableConcept", "DV_STATE"),
            ["integer64-to-integer64"] = ("integer64", "Integer64"),
            ["link-to-reference"] = ("Reference", "LINK"),
            ["real-to-decimal"] = ("decimal", "Real"),
        };

    private readonly DataTypeConverter _converter = new();

    public static TheoryData<string, string, RiDirection> InScopeCases() => Cases(RiCatalog.InScope.Keys);

    public static TheoryData<string, string, RiDirection> OutOfScopeCases() => Cases(RiCatalog.OutOfScope.Keys);

    [Fact]
    public void GivenVendoredRiFixtures_WhenInventoried_ThenEveryFolderPairAndSidecarIsAccountedFor()
    {
        var folders = RiFixtureFiles.MappingFolders().ToList();
        var files = folders.SelectMany(f => Directory.EnumerateFiles(Path.Combine(RiFixtureFiles.Root, f))).ToList();
        var stems = folders.SelectMany(f => RiFixtureFiles.Stems(f).Select(s => $"{f}/{s}")).ToList();
        var sidecars = files.Where(f => f.EndsWith(RiFixtureFiles.PairingSuffix, StringComparison.Ordinal)).ToList();

        folders.Count.ShouldBe(RiCatalog.MappingFolders);
        files.Count.ShouldBe(RiCatalog.FixtureFiles);
        stems.Count.ShouldBe(RiCatalog.Pairs);
        sidecars.Count.ShouldBe(RiCatalog.PairingSidecars);
        files.ShouldAllBe(f => f.EndsWith(RiFixtureFiles.OpenEhrSuffix, StringComparison.Ordinal)
            || f.EndsWith(RiFixtureFiles.FhirSuffix, StringComparison.Ordinal)
            || f.EndsWith(RiFixtureFiles.PairingSuffix, StringComparison.Ordinal));

        // A missing counterpart is recorded here as an inventory failure rather than invented as a case.
        stems.Where(s => !File.Exists(Path.Combine(RiFixtureFiles.Root, s + RiFixtureFiles.FhirSuffix))).ShouldBeEmpty("pairs without a FHIR side");
        sidecars.Select(f => Path.GetFileName(f)[..^RiFixtureFiles.PairingSuffix.Length])
            .Where(s => !files.Any(f => Path.GetFileName(f) == s + RiFixtureFiles.OpenEhrSuffix))
            .ShouldBeEmpty("sidecars without a pair");

        RiCatalog.InScope.Keys.Intersect(RiCatalog.OutOfScope.Keys).ShouldBeEmpty();
        folders.ShouldBe(RiCatalog.InScope.Keys.Concat(RiCatalog.OutOfScope.Keys).Order(StringComparer.Ordinal), ignoreOrder: false);
        RiCatalog.RiFidelity.Keys.Order(StringComparer.Ordinal).ShouldBe(stems.Order(StringComparer.Ordinal));
        RiCatalog.IgSupersessions.Keys.ShouldAllBe(k => stems.Any(s => k.StartsWith(s + "/", StringComparison.Ordinal)));
        RiCatalog.ReaderRejections.Keys.ShouldAllBe(k => k.EndsWith("/" + nameof(RiDirection.ToFhir), StringComparison.Ordinal)
            && stems.Any(s => k.StartsWith(s + "/", StringComparison.Ordinal)));
        RiCatalog.ReaderRejections.Keys.Intersect(RiCatalog.IgSupersessions.Keys).ShouldBeEmpty();
        RiCatalog.ExpectedDifferences.Keys.ShouldAllBe(k => RiCatalog.InScope.Keys.Any(m => k.StartsWith(m + "/", StringComparison.Ordinal))
            && stems.Any(s => k.StartsWith(s + "/", StringComparison.Ordinal)));
        RiCatalog.ExpectedDifferences.Keys.Intersect(RiCatalog.ReaderRejections.Keys).ShouldBeEmpty();

        // No unclaimed direction is let off with "differs somehow": each that yields a value pins its exact expectation.
        var unclaimed = UnclaimedValueDirections().ToList();
        unclaimed.Count.ShouldBe(RiCatalog.UnclaimedValueDirections);
        unclaimed.Where(k => RiCatalog.ExpectedDifferences.GetValueOrDefault(k) is not { Count: > 0 } && RiCatalog.IgSupersessions.GetValueOrDefault(k)?.ExpectedJson is null)
            .ShouldBeEmpty("unclaimed directions that yield a value without an exact declared difference set or expected value");

        foreach (var stem in stems)
        {
            var (mapping, name) = Split(stem);
            if (RiFixtureFiles.ReadPairing(mapping, name) is { } pairing)
            {
                pairing["reason"]?.GetValue<string>().ShouldNotBeNullOrWhiteSpace($"{stem} sidecar reason");
                RiFixtureFiles.Claimed(mapping, name).ShouldBeUnique($"{stem} sidecar directions");
            }
        }
    }

    [Theory]
    [MemberData(nameof(InScopeCases))]
    public void GivenRiFixturePair_WhenConvertedInDirection_ThenValueAndFidelityMatchTheReference(string mapping, string stem, RiDirection direction)
    {
        var definition = RiCatalog.InScope[mapping];
        var key = RiCatalog.Key(mapping, stem, direction);
        var supersession = RiCatalog.IgSupersessions.GetValueOrDefault(key);
        var expectedFidelity = ExpectedFidelity(mapping, stem, direction);

        var openEhr = RiFixtureFiles.Read(mapping, stem, RiFixtureFiles.OpenEhrSuffix);
        var fhir = RiFixtureFiles.Read(mapping, stem, RiFixtureFiles.FhirSuffix);
        if (RiCatalog.ReaderRejections.TryGetValue(key, out var rejection))
        {
            // A known gap, asserted rather than skipped: if the reader starts accepting the fixture this fails
            // and the case must be converted and compared like any other.
            Should.Throw<OpenEhrJsonException>(() => RiFixtureFiles.ReadOpenEhr(mapping, definition.RmType, openEhr), rejection);
            return;
        }

        var (fidelity, issues, produced) = Convert(definition, direction, openEhr, fhir);
        var partner = ExpectedPartner(mapping, stem, direction);

        var report = $"{key}: fidelity {fidelity}, issues [{string.Join("; ", issues.Select(i => $"{i.Severity} {i.Path}: {i.Message}"))}], produced {RiJson.Show(produced)}";

        fidelity.ShouldBe(expectedFidelity, report);
        switch (expectedFidelity)
        {
            case Fidelity.Lossless:
                produced.ShouldNotBeNull(report);
                issues.ShouldBeEmpty(report);
                break;
            case Fidelity.Lossy:
                produced.ShouldNotBeNull(report);
                issues.ShouldNotBeEmpty(report);
                issues.ShouldAllBe(i => i.Severity == ConversionIssueSeverity.Warning, report);
                break;
            default:
                produced.ShouldBeNull(report);
                issues.ShouldContain(i => i.Severity == ConversionIssueSeverity.Fatal, report);
                break;
        }

        foreach (var path in supersession?.IssuePaths ?? [])
        {
            issues.ShouldContain(i => i.Path == path, $"{report}; IG requires an issue at {path}");
        }

        var declared = RiCatalog.ExpectedDifferences.GetValueOrDefault(key) ?? [];
        if (produced is null)
        {
            declared.ShouldBeEmpty($"{key} produces nothing, so it cannot declare value differences");
            return;
        }

        ValueFailures(direction, partner, produced, issues, declared)
            .ShouldBeEmpty($"{report}; partner {RiJson.Show(partner)}");
    }

    [Fact]
    public void GivenLosslessCaseOutputWithAnUnexpectedMember_WhenCompared_ThenTheAdditionIsAFailure()
    {
        var (_, issues, produced) = ConvertCase("code-phrase-to-coding", "01-snomed-concept", RiDirection.ToFhir);
        var partner = RiFixtureFiles.Read("code-phrase-to-coding", "01-snomed-concept", RiFixtureFiles.FhirSuffix);
        ValueFailures(RiDirection.ToFhir, partner, produced!, issues, []).ShouldBeEmpty();

        produced!["userSelected"] = true;

        ValueFailures(RiDirection.ToFhir, partner, produced, issues, [])
            .ShouldBe(["undeclared difference: $.userSelected added (true)"]);
    }

    [Fact]
    public void GivenLosslessCaseOutputWithAnAlteredMappedValue_WhenCompared_ThenTheChangeIsAFailure()
    {
        var (_, issues, produced) = ConvertCase("dv-quantity-to-quantity", "01-body-weight", RiDirection.ToOpenEhr);
        var partner = RiFixtureFiles.Read("dv-quantity-to-quantity", "01-body-weight", RiFixtureFiles.OpenEhrSuffix);
        ValueFailures(RiDirection.ToOpenEhr, partner, produced!, issues, []).ShouldBeEmpty();
        var original = produced!["magnitude"]!.DeepClone();

        produced["magnitude"] = 1234.5;

        ValueFailures(RiDirection.ToOpenEhr, partner, produced, issues, [])
            .ShouldBe([$"undeclared difference: $.magnitude changed (fixture {RiJson.Show(original)}, produced 1234.5)"]);
    }

    [Fact]
    public void GivenUnclaimedDirectionOutputWithAWrongDesignator_WhenCompared_ThenTheChangeIsAFailure()
    {
        // 18 mo must read back as P18M (sidecar: "reads back as P18M rather than P1Y6M"); P18D still differs from
        // the partner, so only an exact expectation for the unclaimed direction catches it.
        const string mapping = "dv-duration-to-duration", stem = "02-multi-component";
        var (_, issues, produced) = ConvertCase(mapping, stem, RiDirection.ToOpenEhr);
        CaseValueFailures(mapping, stem, RiDirection.ToOpenEhr, produced!, issues).ShouldBeEmpty();

        produced!["value"] = "P18D";

        CaseValueFailures(mapping, stem, RiDirection.ToOpenEhr, produced, issues).ShouldBe(
        [
            $"declared difference did not occur: {RiCatalog.ExpectedDifferences[RiCatalog.Key(mapping, stem, RiDirection.ToOpenEhr)].ShouldHaveSingleItem()}",
            "undeclared difference: $.value changed (fixture \"P1Y6M\", produced \"P18D\")",
        ]);
    }

    [Fact]
    public void GivenADeclaredDifferenceThatDoesNotOccur_WhenCompared_ThenTheStaleDeclarationIsAFailure()
    {
        var (_, issues, produced) = ConvertCase("code-phrase-to-coding", "01-snomed-concept", RiDirection.ToFhir);
        var partner = RiFixtureFiles.Read("code-phrase-to-coding", "01-snomed-concept", RiFixtureFiles.FhirSuffix);
        RiExpectedDifference stale = new("$.version", JsonDifferenceKind.Missing, "\"1\"", null, "Coding.version", "meta-test");

        var failures = ValueFailures(RiDirection.ToFhir, partner, produced!, issues, [stale]);

        failures.ShouldContain($"declared difference did not occur: {stale}");
        failures.ShouldContain("declared difference $.version needs an issue at Coding.version");
    }

    [Fact]
    public void GivenTheReaderRejectedAccuracyFixtureBuiltAsTypedRm_WhenConvertedToFhir_ThenItMatchesTheRiCase()
    {
        // The reader rejects this fixture because accuracy is the string "PT5M" where the RM requires a DV_DURATION
        // object. That string is exactly a DV_DURATION.value, so building the DV_DURATION from it neither drops nor
        // invents anything, and the case can be held to the RI's fidelity, issue and whole partner value.
        const string mapping = "dv-date-time-to-date-time", stem = "02-with-accuracy";
        var openEhr = RiFixtureFiles.Read(mapping, stem, RiFixtureFiles.OpenEhrSuffix).AsObject();
        openEhr.Select(member => member.Key).ShouldBe(["_type", "value", "accuracy"], ignoreOrder: true);
        var source = new DvDateTime
        {
            Value = openEhr["value"]!.GetValue<string>(),
            Accuracy = new DvDuration { Value = openEhr["accuracy"]!.GetValue<string>() },
        };

        var result = _converter.ToFhir(source, RiCatalog.InScope[mapping].FhirType, Options);

        result.Fidelity.ShouldBe(RiCatalog.RiFidelity[$"{mapping}/{stem}"].ToFhir);
        result.Issues.Select(i => (i.Path, i.Severity)).ShouldBe([("DV_DATE_TIME.accuracy", ConversionIssueSeverity.Warning)]);
        var produced = RiFixtureFiles.WriteFhir(result.Value!, RiCatalog.InScope[mapping].PrimitiveEnvelope);
        var partner = RiFixtureFiles.Read(mapping, stem, RiFixtureFiles.FhirSuffix);
        ValueFailures(RiDirection.ToFhir, partner, produced, result.Issues, []).ShouldBeEmpty();
    }

    private static List<string> CaseValueFailures(string mapping, string stem, RiDirection direction, JsonNode produced, IReadOnlyList<ConversionIssue> issues) =>
        ValueFailures(direction, ExpectedPartner(mapping, stem, direction), produced, issues, RiCatalog.ExpectedDifferences.GetValueOrDefault(RiCatalog.Key(mapping, stem, direction)) ?? []);

    /// <summary>The value a case is compared against: its supersession's value when it states one, else the partner fixture.</summary>
    private static JsonNode ExpectedPartner(string mapping, string stem, RiDirection direction) =>
        RiCatalog.IgSupersessions.GetValueOrDefault(RiCatalog.Key(mapping, stem, direction))?.ExpectedJson is { } igJson
            ? JsonNode.Parse(igJson)!
            : RiFixtureFiles.Read(mapping, stem, direction == RiDirection.ToFhir ? RiFixtureFiles.FhirSuffix : RiFixtureFiles.OpenEhrSuffix);

    private static Fidelity ExpectedFidelity(string mapping, string stem, RiDirection direction) =>
        RiCatalog.IgSupersessions.GetValueOrDefault(RiCatalog.Key(mapping, stem, direction))?.Fidelity
        ?? (direction == RiDirection.ToFhir ? RiCatalog.RiFidelity[$"{mapping}/{stem}"].ToFhir : RiCatalog.RiFidelity[$"{mapping}/{stem}"].ToOpenEhr);

    /// <summary>
    /// The in-scope directions the pairing sidecar does not claim but that are expected to produce a value (not
    /// unmapped, not a reader rejection), as <c>mapping/stem/direction</c> keys. Each is compared as exactly as a
    /// claimed one, so each must pin its expected value through declared differences or a supersession's value.
    /// </summary>
    private static IEnumerable<string> UnclaimedValueDirections() =>
        from mapping in RiCatalog.InScope.Keys.Order(StringComparer.Ordinal)
        from stem in RiFixtureFiles.Stems(mapping)
        from direction in new[] { RiDirection.ToFhir, RiDirection.ToOpenEhr }
        let key = RiCatalog.Key(mapping, stem, direction)
        where !RiFixtureFiles.Claimed(mapping, stem).Contains(direction)
            && !RiCatalog.ReaderRejections.ContainsKey(key)
            && ExpectedFidelity(mapping, stem, direction) != Fidelity.Unmapped
        select key;

    /// <summary>
    /// The value half of a case: every difference between <paramref name="partner"/> and <paramref name="produced"/>
    /// must match a declaration exactly, and every declaration must occur and have its issue reported. A claimed
    /// direction and an unclaimed one are held to the same rule; an unclaimed direction differs from its partner
    /// only by the differences it declares, never by "some" difference.
    /// </summary>
    private static List<string> ValueFailures(
        RiDirection direction, JsonNode partner, JsonNode produced, IReadOnlyList<ConversionIssue> issues, IReadOnlyList<RiExpectedDifference> declared)
    {
        var differences = RiJson.Differences(partner, produced).Where(d => !(direction == RiDirection.ToOpenEhr && IsImpliedTerminologyIdType(d))).ToList();
        List<string> failures = [];
        foreach (var expected in declared)
        {
            if (!differences.Any(expected.Matches))
            {
                failures.Add($"declared difference did not occur: {expected}");
            }

            if (expected.IssuePath is { } path && !issues.Any(i => i.Path == path))
            {
                failures.Add($"declared difference {expected.Path} needs an issue at {path}");
            }
        }

        failures.AddRange(differences.Where(d => !declared.Any(e => e.Matches(d))).Select(d => $"undeclared difference: {d}"));
        return failures;
    }

    /// <summary>
    /// The one representational equivalence the comparison admits: the canonical openEHR writer states
    /// <c>"_type": "TERMINOLOGY_ID"</c> on a <c>terminology_id</c>, where the RI fixtures leave it implied.
    /// TERMINOLOGY_ID has no subtypes, so the type is entailed by the attribute; only this exact addition is
    /// accepted, never a missing or different <c>_type</c>.
    /// </summary>
    private static bool IsImpliedTerminologyIdType(JsonDifference difference) =>
        difference.Kind == JsonDifferenceKind.Added
        && difference.Path.EndsWith(".terminology_id._type", StringComparison.Ordinal)
        && RiJson.SemanticEquals(difference.Actual, JsonValue.Create("TERMINOLOGY_ID"));

    [Theory]
    [MemberData(nameof(OutOfScopeCases))]
    public void GivenOutOfScopeRiFixture_WhenConverted_ThenTheConverterReportsItUnmapped(string mapping, string stem, RiDirection direction)
    {
        var (fhirType, rmType) = OutOfScopeTargets[mapping];

        var result = direction == RiDirection.ToFhir
            ? Summarise(_converter.ToFhir(RiFixtureFiles.ReadOpenEhr(mapping, rmType, RiFixtureFiles.Read(mapping, stem, RiFixtureFiles.OpenEhrSuffix)), fhirType, Options))
            : Summarise(_converter.ToOpenEhr(RiFixtureFiles.ReadFhir(fhirType, primitiveEnvelope: false, RiFixtureFiles.Read(mapping, stem, RiFixtureFiles.FhirSuffix)), rmType, Options));

        result.Fidelity.ShouldBe(Fidelity.Unmapped, RiCatalog.OutOfScope[mapping]);
        result.Produced.ShouldBeNull();
        result.Issues.ShouldContain(i => i.Severity == ConversionIssueSeverity.Fatal);
    }

    private static TheoryData<string, string, RiDirection> Cases(IEnumerable<string> mappings)
    {
        var data = new TheoryData<string, string, RiDirection>();
        foreach (var mapping in mappings.Order(StringComparer.Ordinal))
        {
            foreach (var stem in RiFixtureFiles.Stems(mapping))
            {
                data.Add(mapping, stem, RiDirection.ToFhir);
                data.Add(mapping, stem, RiDirection.ToOpenEhr);
            }
        }

        return data;
    }

    private static (string Mapping, string Stem) Split(string stem) =>
        stem.Split('/') is [var mapping, var name] ? (mapping, name) : throw new ArgumentException($"'{stem}' is not mapping/stem.", nameof(stem));

    private static (Fidelity Fidelity, IReadOnlyList<ConversionIssue> Issues, JsonNode? Produced) Summarise(ConversionResult<FhirValue> result) =>
        (result.Fidelity, result.Issues, result.Value?.Value);

    private static (Fidelity Fidelity, IReadOnlyList<ConversionIssue> Issues, JsonNode? Produced) Summarise(ConversionResult<object> result) =>
        (result.Fidelity, result.Issues, result.Value is { } value ? RiFixtureFiles.WriteOpenEhr(value) : null);

    private (Fidelity Fidelity, IReadOnlyList<ConversionIssue> Issues, JsonNode? Produced) ConvertCase(string mapping, string stem, RiDirection direction) =>
        Convert(RiCatalog.InScope[mapping], direction, RiFixtureFiles.Read(mapping, stem, RiFixtureFiles.OpenEhrSuffix), RiFixtureFiles.Read(mapping, stem, RiFixtureFiles.FhirSuffix));

    private (Fidelity Fidelity, IReadOnlyList<ConversionIssue> Issues, JsonNode? Produced) Convert(RiMapping mapping, RiDirection direction, JsonNode openEhr, JsonNode fhir)
    {
        if (direction == RiDirection.ToFhir)
        {
            var result = _converter.ToFhir(RiFixtureFiles.ReadOpenEhr(mapping.Id, mapping.RmType, openEhr), mapping.FhirType, Options);
            result.Value?.FhirType.ShouldBe(mapping.FhirType);
            return (result.Fidelity, result.Issues, result.Value is { } value ? RiFixtureFiles.WriteFhir(value, mapping.PrimitiveEnvelope) : null);
        }

        // A URI fixture names its own RM target (DV_URI or DV_EHR_URI); every other mapping has one.
        var target = mapping.Id == "dv-uri-to-uri" ? openEhr["_type"]!.GetValue<string>() : mapping.RmType;
        return Summarise(_converter.ToOpenEhr(RiFixtureFiles.ReadFhir(mapping.FhirType, mapping.PrimitiveEnvelope, fhir), target, Options));
    }
}
