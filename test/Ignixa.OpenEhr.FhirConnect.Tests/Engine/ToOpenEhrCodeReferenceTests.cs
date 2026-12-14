// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanTemplate;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A bare FHIR <c>code</c> written to a DV_CODED_TEXT whose defining code is a <c>C_CODE_REFERENCE</c>: the reference
/// is the template's coding context for the code (design §2), not proof of its membership. A value-set reference is
/// written as the template spells it (KDS report status); a <c>terminology:{id}</c> reference names the terminology.
/// </summary>
public class ToOpenEhrCodeReferenceTests
{
    private const string TemplateId = "fhirconnect.code_reference.en.v1";
    private const string CompositionArchetype = "openEHR-EHR-COMPOSITION.code_reference.v1";
    private const string ValueSetReference = "ValueSet/$expand?url=http://example.org/ValueSet/report-status";
    private const string Status = "/context/other_context[at0001]/items[at0002]";
    private const string Kind = "/context/other_context[at0001]/items[at0003]";
    private const string Unrecognized = "/context/other_context[at0001]/items[at0004]";

    private static readonly Lazy<OperationalTemplate> Parsed = new(Parse);

    private static FhirConnectResult<Composition> Run(string openEhr, string fhir = "$resource.status") =>
        InboundHarness.Run(
            InboundHarness.Repository(TemplateId, CompositionArchetype, "Observation", $"- name: \"code\"\n  with: {{ fhir: \"{fhir}\", openehr: \"$composition{openEhr}\" }}"),
            Parsed.Value,
            """{"resourceType":"Observation","id":"o1","status":"final","code":{"text":"report"}}""");

    [Fact]
    public void GivenAValueSetCodeReference_WhenABareCodeIsConverted_ThenTheReferenceAsTheTemplateWritesItIsTheTerminology()
    {
        var result = Run(Status);

        var status = InboundHarness.Select(InboundHarness.Value(result), Status + "/value").ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldBeOfType<DvCodedText>();
        status.DefiningCode!.TerminologyId!.Value.ShouldBe(ValueSetReference);
        status.DefiningCode.CodeString.ShouldBe("final");
        status.Value.ShouldBe("final");
        result.Issues.ShouldNotContain(issue => issue.DataTypeIssue != null && issue.DataTypeIssue.Severity == Fhir.DataTypes.ConversionIssueSeverity.Fatal, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenATerminologyCodeReference_WhenABareCodeIsConverted_ThenTheNamedTerminologyIsTheTerminology()
    {
        var result = Run(Kind);

        var kind = InboundHarness.Select(InboundHarness.Value(result), Kind + "/value").ShouldHaveSingleItem(InboundHarness.Describe(result)).ShouldBeOfType<DvCodedText>();
        kind.DefiningCode!.TerminologyId!.Value.ShouldBe("SNOMED-CT");
        kind.DefiningCode.CodeString.ShouldBe("final");
    }

    [Fact]
    public void GivenACodeReferenceOfNoRecognizedForm_WhenABareCodeIsConverted_ThenNoTerminologyIsGuessedAndTheValueIsOmitted()
    {
        var result = Run(Unrecognized);

        InboundHarness.Select(InboundHarness.Value(result), Unrecognized).ShouldBeEmpty();
        var issue = InboundHarness.Mapped(result).ShouldHaveSingleItem(InboundHarness.Describe(result));
        issue.Code.ShouldBe(FhirConnectIssueCodes.DataType);
        issue.DataTypeIssue.ShouldNotBeNull().Severity.ShouldBe(Fhir.DataTypes.ConversionIssueSeverity.Fatal);
        result.Fidelity.ShouldBe(Fhir.DataTypes.Fidelity.Unmapped);
    }

    private static string Coded(string reference) =>
        Complex("DV_CODED_TEXT", string.Empty, Occurrences(1, 1),
            Required("defining_code",
                $"<children xsi:type=\"C_CODE_REFERENCE\"><rm_type_name>CODE_PHRASE</rm_type_name>{Occurrences(1, 1)}<node_id></node_id>"
                + $"<referenceSetUri>{reference}</referenceSetUri></children>"));

    private static OperationalTemplate Parse()
    {
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <template xmlns="http://schemas.openehr.org/v1" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language>
              <template_id><value>{TemplateId}</value></template_id>
              <concept>Code reference</concept>
              <definition>
                <rm_type_name>COMPOSITION</rm_type_name>{Occurrences(1, 1)}<node_id>at0000</node_id>
                {Single("context",
                    Complex("EVENT_CONTEXT", string.Empty, Occurrences(0, 1),
                        Single("other_context",
                            Complex("ITEM_TREE", "at0001", Occurrences(0, 1),
                                Multiple("items", 0, null,
                                    Complex("ELEMENT", "at0002", Occurrences(0, 1), Single("value", Coded(ValueSetReference.Replace("&", "&amp;", StringComparison.Ordinal)))),
                                    Complex("ELEMENT", "at0003", Occurrences(0, 1), Single("value", Coded("terminology:SNOMED-CT"))),
                                    Complex("ELEMENT", "at0004", Occurrences(0, 1), Single("value", Coded("urn:example:not-a-reference"))))))))}
                <archetype_id><value>{CompositionArchetype}</value></archetype_id>
                {Terms(("at0000", "Code reference"), ("at0001", "Tree"), ("at0002", "Status"), ("at0003", "Kind"), ("at0004", "Other"))}
              </definition>
            </template>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var template = OperationalTemplateParser.Parse(stream);
        template.Issues.ShouldBeEmpty();
        return template;
    }
}
