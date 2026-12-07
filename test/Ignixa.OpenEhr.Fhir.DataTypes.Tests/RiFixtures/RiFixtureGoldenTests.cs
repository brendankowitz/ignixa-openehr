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
        var claimed = RiFixtureFiles.Claimed(mapping, stem).Contains(direction);
        var riFidelity = direction == RiDirection.ToFhir ? RiCatalog.RiFidelity[$"{mapping}/{stem}"].ToFhir : RiCatalog.RiFidelity[$"{mapping}/{stem}"].ToOpenEhr;
        var expectedFidelity = supersession?.Fidelity ?? riFidelity;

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
        var partner = supersession?.ExpectedJson is { } igJson
            ? JsonNode.Parse(igJson)!
            : direction == RiDirection.ToFhir ? fhir : openEhr;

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

        // A supersession that only changes fidelity leaves the RI pairing claim in force; one that states its own
        // expected value is compared against that value.
        var mustReproduce = claimed || supersession?.ExpectedJson is not null;
        ValueFailures(direction, mustReproduce, partner, produced, issues, declared)
            .ShouldBeEmpty($"{report}; partner {RiJson.Show(partner)}");
    }

    [Fact]
    public void GivenLosslessCaseOutputWithAnUnexpectedMember_WhenCompared_ThenTheAdditionIsAFailure()
    {
        var (_, issues, produced) = ConvertCase("code-phrase-to-coding", "01-snomed-concept", RiDirection.ToFhir);
        var partner = RiFixtureFiles.Read("code-phrase-to-coding", "01-snomed-concept", RiFixtureFiles.FhirSuffix);
        ValueFailures(RiDirection.ToFhir, mustReproduce: true, partner, produced!, issues, []).ShouldBeEmpty();

        produced!["userSelected"] = true;

        ValueFailures(RiDirection.ToFhir, mustReproduce: true, partner, produced, issues, [])
            .ShouldBe(["undeclared difference: $.userSelected added (true)"]);
    }

    [Fact]
    public void GivenLosslessCaseOutputWithAnAlteredMappedValue_WhenCompared_ThenTheChangeIsAFailure()
    {
        var (_, issues, produced) = ConvertCase("dv-quantity-to-quantity", "01-body-weight", RiDirection.ToOpenEhr);
        var partner = RiFixtureFiles.Read("dv-quantity-to-quantity", "01-body-weight", RiFixtureFiles.OpenEhrSuffix);
        ValueFailures(RiDirection.ToOpenEhr, mustReproduce: true, partner, produced!, issues, []).ShouldBeEmpty();
        var original = produced!["magnitude"]!.DeepClone();

        produced["magnitude"] = 1234.5;

        ValueFailures(RiDirection.ToOpenEhr, mustReproduce: true, partner, produced, issues, [])
            .ShouldBe([$"undeclared difference: $.magnitude changed (fixture {RiJson.Show(original)}, produced 1234.5)"]);
    }

    [Fact]
    public void GivenADeclaredDifferenceThatDoesNotOccur_WhenCompared_ThenTheStaleDeclarationIsAFailure()
    {
        var (_, issues, produced) = ConvertCase("code-phrase-to-coding", "01-snomed-concept", RiDirection.ToFhir);
        var partner = RiFixtureFiles.Read("code-phrase-to-coding", "01-snomed-concept", RiFixtureFiles.FhirSuffix);
        RiExpectedDifference stale = new("$.version", JsonDifferenceKind.Missing, "\"1\"", null, "Coding.version", "meta-test");

        var failures = ValueFailures(RiDirection.ToFhir, mustReproduce: true, partner, produced!, issues, [stale]);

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
        ValueFailures(RiDirection.ToFhir, mustReproduce: true, partner, produced, result.Issues, []).ShouldBeEmpty();
    }

    /// <summary>
    /// The value half of a case: every difference between <paramref name="partner"/> and <paramref name="produced"/>
    /// must match a declaration exactly (or, for an unclaimed direction, at least one must remain), and every
    /// declaration must occur and have its issue reported.
    /// </summary>
    private static List<string> ValueFailures(
        RiDirection direction, bool mustReproduce, JsonNode partner, JsonNode produced, IReadOnlyList<ConversionIssue> issues, IReadOnlyList<RiExpectedDifference> declared)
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

        var undeclared = differences.Where(d => !declared.Any(e => e.Matches(d))).ToList();
        if (mustReproduce)
        {
            failures.AddRange(undeclared.Select(d => $"undeclared difference: {d}"));
        }
        else if (undeclared.Count == 0)
        {
            // The RI pair gate asserts an unclaimed direction does not reproduce its partner; so do we.
            failures.Add("the pairing sidecar does not claim this direction, yet the output reproduces the partner");
        }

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
