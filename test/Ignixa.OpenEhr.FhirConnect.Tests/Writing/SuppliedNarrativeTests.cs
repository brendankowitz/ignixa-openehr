// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Reference integrity does not read XHTML, so a link in supplied narrative could survive the omission of its target.
/// Narrative that contains a link is omitted as a unit and reported; narrative without links is published unchanged.
/// </summary>
public class SuppliedNarrativeTests
{
    private const string Xhtml = "http://www.w3.org/1999/xhtml";

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("""<a href=\"#p\">patient</a>""")]
    [InlineData("""<a HREF = \"urn:uuid:6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b\">patient</a>""")]
    [InlineData("""<img src=\"Binary/b\" alt=\"scan\"/>""")]
    [InlineData("""<q cite=\"https://example.org/fhir/Patient/p\">quote</q>""")]
    [InlineData("""<a xlink:href=\"#p\">patient</a>""")]
    [InlineData("""<p style=\"background:URL(Binary/b)\">styled</p>""")]
    [InlineData("""<p style=\"background-image:&#117;rl(urn:oid:1.2.3)\">Example</p>""")]
    [InlineData("""<p style=\"background:\\75 rl(Binary/b)\">escaped CSS</p>""")]
    [InlineData("""<p data-target=\"Patient/p\">unknown attribute</p>""")]
    [InlineData("""<p xmlns:x=\"urn:x\" x:link=\"Patient/p\">foreign attribute</p>""")]
    [InlineData("""<?xml-stylesheet href=\"Binary/b\"?><p>styled</p>""")]
    [InlineData("""<a href=\"#p\">unclosed""")]
    [InlineData("""<style>p { background-image: url(https://example.test/Patient/p) }</style><p>Example</p>""")]
    [InlineData("""<script>location = \"Patient/p\"</script>""")]
    [InlineData("""<svg xmlns=\"http://www.w3.org/2000/svg\"><circle r=\"1\"/></svg>""")]
    [InlineData("""<object>Patient/p</object>""")]
    public void GivenSuppliedNarrativeWithALink_WhenBuilding_ThenTheNarrativeIsOmittedAndReported(string content)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource($$"""{"resourceType":"Patient","id":"p","text":{"status":"generated","div":"<div xmlns=\"{{Xhtml}}\">{{content}}</div>"},"active":true}"""), WriterSession.Origin);

        bundle.Build()["entry"]![0]!["resource"].ShouldBeJson("""{"resourceType":"Patient","id":"p","active":true}""");
        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath, issue.Line).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirSchema, "Patient.text", 3));
        issue.Message.ShouldNotContain("Binary");
        issue.Message.ShouldNotContain("#p");
    }

    [Theory]
    [InlineData("<p>no root div</p>")]
    [InlineData("<div>not XHTML</div>")]
    [InlineData("<div xmlns=\\\"http://www.w3.org/1999/xhtml\\\">a</div><div xmlns=\\\"http://www.w3.org/1999/xhtml\\\">b</div>")]
    [InlineData("text <div xmlns=\\\"http://www.w3.org/1999/xhtml\\\">a</div>")]
    [InlineData("<p xmlns=\\\"http://www.w3.org/1999/xhtml\\\">wrong root</p>")]
    public void GivenNarrativeThatIsNotASingleXhtmlDiv_WhenBuilding_ThenItIsOmitted(string div)
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource($$"""{"resourceType":"Patient","id":"p","text":{"status":"generated","div":"{{div}}"},"active":true}"""), WriterSession.Origin);

        bundle.Build()["entry"]![0]!["resource"].ShouldBeJson("""{"resourceType":"Patient","id":"p","active":true}""");
        _session.SingleIssue().FhirPath.ShouldBe("Patient.text");
    }

    [Theory]
    [InlineData("<p>Blood pressure <b>120/80</b>, see source &amp; href=nothing url(none)</p>")]
    [InlineData("<table class=\\\"grid\\\" border=\\\"1\\\"><tr><td colspan=\\\"2\\\" style=\\\"color:red; font-weight:bold\\\">x</td></tr></table>")]
    [InlineData("<p xml:lang=\\\"en\\\" title=\\\"t\\\">a<!-- comment --></p>")]
    public void GivenNarrativeWithoutLinks_WhenBuilding_ThenItIsPublishedUnchanged(string content)
    {
        var text = $$"""{"status":"generated","div":"<div xmlns=\"{{Xhtml}}\">{{content}}</div>"}""";
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource($$"""{"resourceType":"Observation","text":{{text}},"status":"final"}"""), WriterSession.Origin);

        bundle.Build()["entry"]![0]!["resource"]!["text"].ShouldBeJson(text);
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("contained")]
    [InlineData("bundle-member")]
    [InlineData("section")]
    public void GivenANestedNarrativeWithALink_WhenBuilding_ThenOnlyThatNarrativeIsOmitted(string position)
    {
        const string Linked = """{"status":"generated","div":"<div xmlns=\"http://www.w3.org/1999/xhtml\"><a href=\"#p\">p</a></div>"}""";
        var resource = position switch
        {
            "contained" => $$$"""{"resourceType":"Observation","status":"final","subject":{"reference":"#p"},"contained":[{"resourceType":"Patient","id":"p","text":{{{Linked}}},"active":true}]}""",
            "bundle-member" => $$$"""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{"resourceType":"Patient","text":{{{Linked}}},"active":true}}]}""",
            _ => $$$"""{"resourceType":"Composition","status":"final","type":{"text":"t"},"date":"2024-01-01","author":[{"display":"a"}],"title":"t","section":[{"title":"s","text":{{{Linked}}}}]}""",
        };
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource(resource), WriterSession.Origin);

        var published = bundle.Build()["entry"]![0]!["resource"]!.ToJsonString();
        published.ShouldNotContain("href");
        published.ShouldContain(position == "section" ? "\"title\":\"s\"" : "\"active\":true");
        _session.SingleIssue().FhirPath.ShouldBe(position == "section" ? "Composition.section.text" : "Patient.text");
    }

    [Fact]
    public void GivenARepeatedNarrativeWithALink_WhenBuilding_ThenTheDuplicateStillRejectsTheMember()
    {
        var bundle = new FhirBundleBuilder(_session.Issues);
        bundle.AddEntry(Resource("""
            {"resourceType":"Patient","active":true,
             "text":{"status":"generated","div":"<div xmlns=\"http://www.w3.org/1999/xhtml\"><a href=\"#p\">p</a></div>"},
             "text":{"status":"generated","div":"<div xmlns=\"http://www.w3.org/1999/xhtml\">plain</div>"}}
            """), WriterSession.Origin);

        bundle.Build().ShouldBeJson("""{"resourceType":"Bundle","type":"collection"}""");
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.FhirSchema && i.FhirPath == "Bundle.entry.resource");
    }

    private static JsonObject Resource(string json) => JsonNode.Parse(json)!.AsObject();
}
