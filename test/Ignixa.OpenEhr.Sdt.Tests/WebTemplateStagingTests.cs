// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// Text staged from template strings is sized before it is built (design E): a path past
/// <see cref="ArchetypePath.MaxLength"/> is refused with <c>path-limit</c> before any of it is built, a path that only
/// locates an issue is built no further than the issue keeps it, and generated text is charged before it is built.
/// Each case uses a template string of <see cref="Huge"/> characters, whose copy would take twice as many bytes, and
/// allows less than half of one copy.
/// </summary>
public class WebTemplateStagingTests
{
    private const int Huge = 4 * 1024 * 1024;

    private const int PastThePathLimit = ArchetypePath.MaxLength + 1;

    [Fact]
    public void GivenAnAttributeNameFarPastThePathLimit_WhenGenerated_ThenItIsRefusedWithoutBuildingThePath()
    {
        var (issue, allocated) = Refused(length => ClusterAttribute(new string('a', length)), PastThePathLimit);

        issue.Code.ShouldBe("path-limit");
        issue.Path.Length.ShouldBe(WebTemplateIssue.MaxPathLength);
        issue.Path.ShouldStartWith("/content[" + OptXml.ClusterId + "]/aaaa");
        allocated.ShouldBeLessThan(Huge);
    }

    [Fact]
    public void GivenANodeIdFarPastThePathLimit_WhenGenerated_ThenItIsRefusedWithoutBuildingThePath()
    {
        var (issue, allocated) = Refused(length => OptFixtures.Parse(OptXml.Template(OptXml.Element("at" + new string('0', length)), OptXml.Term("at0000", "Inline cluster"))), PastThePathLimit);

        issue.Code.ShouldBe("path-limit");
        issue.Path.Length.ShouldBe(WebTemplateIssue.MaxPathLength);
        issue.Path.ShouldStartWith(OptXml.Cluster + "/items[at0000");
        allocated.ShouldBeLessThan(Huge);
    }

    [Fact]
    public void GivenAnArchetypeIdFarPastThePathLimit_WhenGenerated_ThenItIsRefusedWithoutBuildingThePath()
    {
        var (issue, allocated) = Refused(length => OptFixtures.Parse(OptXml.Composition(
            OptXml.Root("CLUSTER", "openEHR-EHR-CLUSTER." + new string('x', length) + ".v1", OptXml.Multiple("items", OptXml.Element("at0001"))))), PastThePathLimit);

        issue.Code.ShouldBe("path-limit");
        issue.Path.Length.ShouldBe(WebTemplateIssue.MaxPathLength);
        issue.Path.ShouldStartWith("/content[openEHR-EHR-CLUSTER.xxxx");
        allocated.ShouldBeLessThan(Huge);
    }

    [Fact]
    public void GivenAnElementAttributeNameFarPastThePathLimit_WhenGenerated_ThenItIsWarnedAtAClippedPathWithoutBuildingThePath()
    {
        static OperationalTemplate Template(int length) => OptFixtures.Parse(OptXml.Template(
            OptXml.Element("at0001", attributes: OptXml.Single(new string('a', length), string.Empty)),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text")));

        var (template, allocated) = Generated(Template, new WebTemplateOptions());

        var warning = template.Issues.ShouldHaveSingleItem();
        warning.Code.ShouldBe("unrepresented-constraint");
        warning.Path.Length.ShouldBe(WebTemplateIssue.MaxPathLength);
        warning.Path.ShouldStartWith(OptXml.Cluster + "/items[at0001]/aaaa");
        allocated.ShouldBeLessThan(Huge);
    }

    [Fact]
    public void GivenADefaultWhosePathIsFarPastThePathLimit_WhenGenerated_ThenItIsReportedAtAClippedPathWithoutBuildingThePath()
    {
        // The default's differential path is charged one work unit per character before it is read, so the limit is raised to admit it.
        static OperationalTemplate Template(int length) => OptFixtures.Parse(OptXml.Template(
            OptXml.Element("at0001"),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text"),
            constraints: "<attributes><rm_attribute_name>value</rm_attribute_name>"
                + "<children><default_value xsi:type=\"DV_TEXT\"><value>x</value></default_value></children>"
                + $"<differential_path>[openEHR-EHR-COMPOSITION.sdt_inline.v1]/{new string('d', length)}</differential_path></attributes>"));

        var (template, allocated) = Generated(Template, new WebTemplateOptions { MaxWorkUnits = 2 * Huge });

        var warning = template.Issues.ShouldHaveSingleItem();
        warning.Code.ShouldBe("unrepresented-constraint");
        warning.Path.Length.ShouldBe(WebTemplateIssue.MaxPathLength);
        warning.Path.ShouldStartWith("/dddd");
        allocated.ShouldBeLessThan(Huge);
    }

    [Fact]
    public void GivenATermBindingValuePastTheTextLimit_WhenGenerated_ThenItIsRefusedWithoutBuildingTheValue()
    {
        static OperationalTemplate Template(int length) => OptFixtures.Parse(OptXml.Composition(OptXml.Root(
            "CLUSTER",
            OptXml.ClusterId,
            OptXml.Multiple("items", OptXml.Element("at0001")),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text") + OptXml.TermBindings("SNOMED-CT", ("at0001", new string('7', length))))));
        var options = new WebTemplateOptions { MaxTextCharacters = Huge / 4 };

        var (issue, allocated) = Refused(Template, options.MaxTextCharacters + 1, options);

        issue.ShouldBe(new WebTemplateIssue(OptXml.Cluster + "/items[at0001]", "text-limit", "The web template text limit was exceeded."));
        allocated.ShouldBeLessThan(Huge);
    }

    /// <summary>The inline cluster with one element under the attribute <paramref name="attribute"/> instead of <c>items</c>.</summary>
    private static OperationalTemplate ClusterAttribute(string attribute) =>
        OptFixtures.Parse(OptXml.Composition(
            OptXml.Root("CLUSTER", OptXml.ClusterId, OptXml.Multiple(attribute, OptXml.Element("at0001")), OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text"))));

    /// <summary>
    /// Refuses <paramref name="template"/> with a string of <paramref name="warmUp"/> characters to warm up, then with a
    /// <see cref="Huge"/> one, and returns that refusal with the bytes generating it allocated on this thread.
    /// </summary>
    private static (WebTemplateIssue Issue, long Allocated) Refused(Func<int, OperationalTemplate> template, long warmUp, WebTemplateOptions? options = null)
    {
        options ??= new WebTemplateOptions();
        Should.Throw<WebTemplateGenerationException>(() => WebTemplateGenerator.Generate(template((int)warmUp), options));
        var huge = template(Huge);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var refusal = Should.Throw<WebTemplateGenerationException>(() => WebTemplateGenerator.Generate(huge, options));
        return (refusal.Issue, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>Generates <paramref name="template"/> with a string just past the issue path length to warm up, then with a <see cref="Huge"/> one.</summary>
    private static (WebTemplate Template, long Allocated) Generated(Func<int, OperationalTemplate> template, WebTemplateOptions options)
    {
        WebTemplateGenerator.Generate(template(WebTemplateIssue.MaxPathLength + 1), options);
        var huge = template(Huge);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var generated = WebTemplateGenerator.Generate(huge, options);
        return (generated, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
