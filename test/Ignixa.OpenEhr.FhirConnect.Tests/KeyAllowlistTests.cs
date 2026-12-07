// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>Sections the pinned schema leaves open still reject keys the typed model would silently drop.</summary>
public class KeyAllowlistTests
{
    private const string Model = """
        grammar: FHIRConnect/v1.0.0
        type: model
        metadata:
          name: x
          version: 1.0.0
        spec:
          system: FHIR
          version: R4
          openEhrConfig:
            archetype: openEHR-EHR-OBSERVATION.x.v1
            revision: 1.0.0
          fhirConfig:
            structureDefinition: http://hl7.org/fhir/StructureDefinition/Observation
        preprocessor:
          hierarchy:
            with:
              fhir: $resource
            split:
              fhir:
                create: resource
        """;

    private const string Context = """
        grammar: FHIRConnect/v1.0.0
        type: context
        metadata:
          name: c
          version: 1.0.0
        spec:
          system: FHIR
          version: R4
        context:
          profile:
            url: Bundle
          template:
            id: t
          archetypes:
            - a
          start: a
        """;

    [Fact]
    public void GivenBaseDocuments_WhenReading_ThenAccepted()
    {
        DocumentReading.Read(Model).Issues.ShouldBeEmpty();
        DocumentReading.Read(Context).Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("  version: R4", "  version: R4\n  unidirectionl: openehr->fhir", "/spec/unidirectionl")]
    [InlineData("    revision: 1.0.0", "    revison: 1.0.0", "/spec/openEhrConfig/revison")]
    [InlineData("    structureDefinition: http", "    profile: x\n    structureDefinition: http", "/spec/fhirConfig/profile")]
    [InlineData("  version: 1.0.0", "  version: 1.0.0\n  author: me", "/metadata/author")]
    [InlineData("preprocessor:", "mapings:\npreprocessor:", "/mapings")]
    [InlineData("  hierarchy:", "  fhirCondtion: {}\n  hierarchy:", "/preprocessor/fhirCondtion")]
    [InlineData("      fhir: $resource", "      fhri: $resource", "/preprocessor/hierarchy/with/fhri")]
    [InlineData("    split:", "    split:\n      fhirr: {}", "/preprocessor/hierarchy/split/fhirr")]
    [InlineData("        create: resource", "        creat: resource", "/preprocessor/hierarchy/split/fhir/creat")]
    public void GivenUnknownKeyInAnOpenModelSection_WhenReading_ThenFatalUnknownKeyAtIt(string find, string replace, string expectedPointer)
    {
        var issue = DocumentReading.Read(Model.Replace(find, replace, StringComparison.Ordinal)).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.UnknownKey, expectedPointer));
    }

    [Theory]
    [InlineData("  start: a", "  start: a\n  extension:\n    - e", "/context/extension")]
    [InlineData("    url: Bundle", "    uri: Bundle", "/context/profile/uri")]
    [InlineData("    id: t", "    id: t\n    semver: 1.0.0", "/context/template/semver")]
    [InlineData("context:", "contxt: {}\ncontext:", "/contxt")]
    public void GivenUnknownKeyInAnOpenContextSection_WhenReading_ThenFatalUnknownKeyAtIt(string find, string replace, string expectedPointer)
    {
        var issue = DocumentReading.Read(Context.Replace(find, replace, StringComparison.Ordinal)).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.UnknownKey, expectedPointer));
    }

    [Fact]
    public void GivenMisspelledSpecKey_WhenReading_ThenPositionedAtTheKey()
    {
        var issue = DocumentReading.Read(Model.Replace("  version: R4", "  version: R4\n  unidirectionl: openehr->fhir", StringComparison.Ordinal)).SingleIssue();

        (issue.Line, issue.Column, issue.Message).ShouldBe((9, 3, "unknown key 'unidirectionl'"));
    }
}
