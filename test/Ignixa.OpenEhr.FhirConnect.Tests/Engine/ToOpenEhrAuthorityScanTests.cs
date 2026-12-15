// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// R11-1: the identity of a supplied absolute URI is found in time linear in its length. An authority of many
/// unclosed <c>@[</c> host starts once made each one search the rest of the text for a <c>]</c>, so a few MiB of
/// fullUrl or reference cost minutes of CPU within the ingress caps. The scan is counted, so the bound is exact
/// rather than timed.
/// </summary>
public class ToOpenEhrAuthorityScanTests
{
    // 2 MiB of "@[": the whole source stays under the 4 MiB compact cap.
    private const int Repeats = 1024 * 1024;

    private const string Mappings = """
        - name: "comment"
          with: { fhir: "$resource.code.text", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAMultiMiBAuthorityOfUnclosedHostStarts_WhenConvertedFromUtf8_ThenTheScanIsLinearAndTheValueStillConverts(bool asFullUrl)
    {
        var uri = "http://" + string.Concat(Enumerable.Repeat("@[", Repeats));
        var json = asFullUrl
            ? $$"""{"resourceType":"Bundle","type":"collection","entry":[{"fullUrl":"{{uri}}","resource":{{ToOpenEhrWalkTests.Pressure("o1", 120, 80)}}}]}"""
            : ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: $$""","subject":{"reference":"{{uri}}"}""");
        var engine = new FhirConnectEngine(ToOpenEhrWalkTests.Repository(Mappings), null, [InboundTemplate.Template]);

        var before = UriIdentity.AuthorityScanSteps;
        var result = engine.ToOpenEhr(Encoding.UTF8.GetBytes(json), FhirVersion.R4, InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));
        var steps = UriIdentity.AuthorityScanSteps - before;

        if (asFullUrl)
        {
            steps.ShouldBeGreaterThan(uri.Length);
            steps.ShouldBeLessThanOrEqualTo(8L * uri.Length);
        }
        else
        {
            steps.ShouldBe(0); // Subject identity rejects this spelling before scanning it for a canonical key.
        }
        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Comment).ShouldBe(["bp"], InboundHarness.Describe(result));
    }
}
