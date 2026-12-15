// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.SecurityLabelHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A selector's matches are evidence too (fix round 2): the matches a mapping or a hierarchy selects are used to create
/// frames, dispatch and establish presence or absence, so when any of them is withheld under the policy the selector is
/// refused as a whole, with a positioned, value-free <c>resource-withheld</c> issue. The Bundle carries an allowed label,
/// so the outer <c>$resource</c> the mappings read is never withheld.
/// </summary>
public class ToOpenEhrSecurityLabelDispatchTests
{
    // A frame's mapping reads the outer $resource, so what it writes does not depend on the hierarchy match's content.
    private const string FrameConstant = """
        - name: "frame"
          unidirectional: "fhir->openehr"
          with: { fhir: "$resource", openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "frame ran" }
        """;

    private const string EntryHierarchy = """
        preprocessor:
          hierarchy:
            with: { fhir: "$resource.entry.resource", openehr: "$composition/context/other_context[at0001]" }
        """;

    private const string EntryConstant = """
        - name: "each"
          unidirectional: "fhir->openehr"
          with: { fhir: "$resource.entry.resource", openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "dispatched" }
        """;

    private static FhirConnectResult<Composition> Hierarchy(params string[] entries) =>
        Convert(Build("Bundle", FrameConstant, HtestSettings, preprocessor: EntryHierarchy), AllowedBundle(entries), SourceIngress.Node);

    private static FhirConnectResult<Composition> Selector(params string[] entries) =>
        Convert(Build("Bundle", EntryConstant, HtestSettings), AllowedBundle(entries), SourceIngress.Node);

    [Fact]
    public void GivenAHierarchyMatchThatIsWithheld_WhenAFrameWouldRunOverTheAllowedBundle_ThenNoFrameIsCreated()
    {
        ShouldWriteNothingAndWithhold(Hierarchy(Observation("a", HtestJson, ConfidentialityRJson)), "Bundle.entry[0].resource");
    }

    [Fact]
    public void GivenAHierarchyMatchThatIsAllowed_WhenConverted_ThenItsFrameRuns()
    {
        ShouldWrite(Hierarchy(Observation("a", HtestJson)), "frame ran");
    }

    [Fact]
    public void GivenASelectorWithAnAllowedAndAWithheldMatch_WhenDispatched_ThenTheWholeSelectorIsRefused()
    {
        ShouldWriteNothingAndWithhold(Selector(Observation("a", HtestJson), Observation("b", ConfidentialityRJson)), "Bundle.entry[1].resource");
    }

    [Fact]
    public void GivenASelectorWhoseMatchesAreAllAllowed_WhenDispatched_ThenItIsWritten()
    {
        ShouldWrite(Selector(Observation("a", HtestJson)), "dispatched");
    }
}
