// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.SecurityLabelHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A condition's roots are evidence too (fix round 2): a <c>targetRoot</c> that selects a withheld resource refuses the
/// condition as a whole, with a positioned, value-free <c>resource-withheld</c> issue, before the root is used to align
/// the match or to read an attribute, even when the attribute reads the allowed Bundle through <c>$resource</c>.
/// </summary>
public class ToOpenEhrSecurityLabelConditionTests
{
    // The root is a resource child of the allowed Bundle; its attribute reads the Bundle through $resource.
    private const string GatedByRoot = """
        - name: "gated"
          unidirectional: "fhir->openehr"
          with: { fhir: "$resource", openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "gated" }
          fhirCondition: { targetRoot: "$resource.entry.resource", targetAttribute: "$resource.type", operator: "not empty" }
        """;

    private static FhirConnectResult<Composition> Run(params string[] entries) =>
        Convert(Build("Bundle", GatedByRoot, HtestSettings), AllowedBundle(entries), SourceIngress.Node);

    [Fact]
    public void GivenAConditionWhoseRootIsAWithheldResource_WhenItsAttributeReadsTheAllowedBundle_ThenTheConditionIsRefused()
    {
        ShouldWriteNothingAndWithhold(Run(Observation("a", HtestJson, ConfidentialityRJson)), "Bundle.entry[0].resource");
    }

    [Fact]
    public void GivenAConditionWhoseRootsMixAnAllowedAndAWithheldResource_WhenEvaluated_ThenTheConditionIsRefusedAsAWhole()
    {
        ShouldWriteNothingAndWithhold(Run(Observation("a", HtestJson), Observation("b", ConfidentialityRJson)), "Bundle.entry[1].resource");
    }

    [Fact]
    public void GivenAConditionWhoseRootsAreAllAllowed_WhenItsAttributeReadsTheBundle_ThenTheConstantIsWritten()
    {
        ShouldWrite(Run(Observation("a", HtestJson)), "gated");
    }
}
