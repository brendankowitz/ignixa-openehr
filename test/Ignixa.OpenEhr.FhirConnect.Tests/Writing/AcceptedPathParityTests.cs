// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// What the write path does with every recorded path and every path-like scalar in the vendored mappings: classifying
/// refusals must not move what is accepted. Every count and hash was computed from commit 25ac8571, before the
/// classification changed, so a mismatch is a change of behaviour or of the vendored files, never a number to adjust.
/// </summary>
public sealed class AcceptedPathParityTests(ITestOutputHelper output)
{
    // Where the vendored paths start: a resource root for "$resource", the element a mapping is nested in for "$fhirRoot".
    private static readonly (string Resource, string Receiver)[] Receivers =
    [
        ("AllergyIntolerance", ""), ("Bundle", ""), ("Composition", ""), ("Condition", ""), ("Consent", ""), ("Device", ""),
        ("DeviceUseStatement", ""), ("DiagnosticReport", ""), ("DocumentReference", ""), ("Encounter", ""), ("Immunization", ""),
        ("Medication", ""), ("MedicationAdministration", ""), ("MedicationRequest", ""), ("MedicationStatement", ""), ("Observation", ""),
        ("Organization", ""), ("Parameters", ""), ("Patient", ""), ("Practitioner", ""), ("PractitionerRole", ""), ("Procedure", ""),
        ("QuestionnaireResponse", ""), ("ServiceRequest", ""), ("Specimen", ""),
        ("Observation", "code"), ("Observation", "code.coding"), ("Observation", "identifier"), ("Observation", "subject"), ("Observation", "note"),
        ("Observation", "extension"), ("Observation", "component"), ("Observation", "referenceRange"), ("Observation", "value"),
        ("Observation", "value.ofType(Quantity)"), ("Observation", "value.ofType(Range)"), ("Observation", "value.ofType(Ratio)"),
        ("Observation", "value.ofType(Period)"), ("Observation", "value.ofType(SampledData)"), ("Observation", "meta"),
        ("Patient", "name"), ("Patient", "address"), ("Patient", "telecom"), ("Patient", "contact"), ("Patient", "communication"),
        ("MedicationStatement", "dosage"), ("MedicationStatement", "dosage.doseAndRate"), ("MedicationStatement", "dosage.timing"),
        ("MedicationStatement", "dosage.timing.repeat"), ("MedicationAdministration", "dosage"), ("Medication", "ingredient"),
        ("AllergyIntolerance", "reaction"), ("Consent", "provision"), ("Encounter", "location"), ("Encounter", "participant"), ("Specimen", "collection"),
        ("Condition", "stage"), ("Condition", "evidence"), ("Composition", "section"), ("DiagnosticReport", "media"), ("DocumentReference", "content"),
        // The receivers that accept the remaining recorded paths, found by trying every R4 definition.
        ("AdverseEvent", ""), ("Claim", ""), ("EffectEvidenceSynthesis", ""), ("Location", ""), ("OperationDefinition", ""), ("StructureDefinition", ""),
        ("Substance", ""), ("TestScript", ""), ("Account", "guarantor"), ("CarePlan", "activity.detail"), ("ChargeItem", "performer"),
        ("CodeSystem", "filter"), ("Consent", "provision.data"), ("ExampleScenario", "instance"), ("GraphDefinition", "link"),
        ("ImplementationGuide", "definition"), ("ImplementationGuide", "manifest"), ("Measure", "group.population"), ("MessageHeader", "response"),
        ("SpecimenDefinition", "typeTested.container"), ("StructureMap", "group"), ("SubstanceSpecification", "name"),
        ("ValueSet", "expansion.contains"), ("VisionPrescription", "lensSpecification"),
    ];

    [Fact]
    public void GivenEveryVendoredAndRecordedPath_WhenParsed_ThenOutcomesAreUnchanged()
    {
        var vendored = FhirPathCorpus.Inputs(FhirPathCorpus.Scalars()).ToList();
        var suffixes = vendored.Where(input => input.Start is not null).Select(input => input.Text[input.Start!.Value..]).Distinct(StringComparer.Ordinal).ToList();

        // Each input as recorded, and each path below its anchor as the writer reads it.
        var rows = Inputs().Concat(Paths().Select(path => (Text: path, Start: (int?)null))).Distinct().ToList();
        var accepted = 0;
        var builder = new StringBuilder();
        foreach (var (text, start) in rows)
        {
            var outcome = FhirPathOutcome.Production(text, start);
            accepted += outcome.Error is null ? 1 : 0;
            builder.Append(CultureInfo.InvariantCulture, $"{start?.ToString(CultureInfo.InvariantCulture) ?? "-"}\t{FhirPathOutcome.Printable(text)}\t{outcome}\n");
        }

        var actual = (vendored.Count, suffixes.Count, suffixes.Count(IsParsed), rows.Count, accepted, Hash(builder));
        output.WriteLine($"{actual}");
        actual.ShouldBe((2250, 973, 687, 2866, 1574, "2f316f1d6f90021e996482f80e89c77fc1c992a565ebcaf66beccbbd8c8537bd"));
    }

    [Fact]
    public void GivenEveryVendoredAndRecordedPath_WhenTheWriterAcceptsThem_ThenTargetsWritesAndDiagnosticsAreUnchanged()
    {
        // The writer refuses every path that does not parse, and the test above pins which those are.
        var paths = Paths().Where(IsParsed).ToList();
        var accepted = 0;
        var builder = new StringBuilder();
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (type, receiver) in Receivers)
        {
            foreach (var path in paths)
            {
                var session = new WriterSession();
                var writer = session.Create(type);
                if (writer.Resolve(session.Resolve(writer, writer.Root, receiver), path, false, WriterSession.Origin) is not { } target)
                {
                    continue;
                }

                accepted++;
                covered.Add(path);
                session.Issues.ShouldBeEmpty();
                builder.Append(type).Append('\t').Append(receiver).Append('\t').Append(FhirPathOutcome.Printable(path)).Append('\t')
                    .Append(FhirPathOutcome.Printable(target.Path)).Append('\t')
                    .AppendJoin(',', writer.ElementTypes(target).Select(element => element.Code)).Append('\t')
                    .Append(writer.SetPrimitive(target, "1")).Append('\t')
                    .Append(FhirPathOutcome.Printable(writer.Build()?.ToJsonString() ?? "<withheld>")).Append('\t')
                    .AppendJoin('|', session.Issues.Select(issue => $"{issue.Code}:{FhirPathOutcome.Printable(issue.Message)}:{FhirPathOutcome.Printable(issue.FhirPath ?? "-")}")).Append('\n');
            }
        }

        var actual = (paths.Count, covered.Count, accepted, Hash(builder));
        output.WriteLine($"{actual}");
        actual.ShouldBe((803, 229, 1157, "159a7709c6d1d1a4e7327936df0bb4a05f481e5d49f9e76314480d9c518af308"));
    }

    // The vendored files are read live, so the recorded fixture is not trusted to still describe them.
    private static IEnumerable<(string Text, int? Start)> Inputs() =>
        FhirPathCorpus.Inputs(FhirPathCorpus.Scalars()).Concat(LegacyFhirPathFixture.Load().Cases.Select(@case => (@case.Input, @case.Start))).Distinct();

    private static IEnumerable<string> Paths() => Inputs().Select(input => input.Text[(input.Start ?? 0)..]).Distinct(StringComparer.Ordinal);

    private static bool IsParsed(string path) => FhirPathOutcome.Production(path).Error is null;

    private static string Hash(StringBuilder builder) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
}
