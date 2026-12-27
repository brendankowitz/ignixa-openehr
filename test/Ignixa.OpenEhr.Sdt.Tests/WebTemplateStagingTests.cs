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
/// Each case with an unbounded template string uses one of <see cref="Huge"/> characters, whose copy would take twice as
/// many bytes, and allows less than half of one copy; identifiers, at most 256 characters, reach the path limit by depth.
/// </summary>
public class WebTemplateStagingTests
{
    /// <summary>The longest identifier the OPT parser accepts, in UTF-16 code units.</summary>
    private const int IdentifierLimit = 256;

    private const int Huge = 4 * 1024 * 1024;

    [Theory]
    [InlineData("node id")]
    [InlineData("archetype id")]
    public void GivenIdentifiersAtTheLimitNestedPastThePathLimit_WhenGenerated_ThenTheDeepestThatFitsPassesAndOneLevelMoreIsRefused(string kind)
    {
        // An identifier is at most 256 characters (the parser's limit), so a path reaches the archetype path limit by depth.
        var fits = 1;
        while (Nested(kind, fits + 1) is var deeper && TryGenerate(deeper) is not null)
        {
            fits++;
        }

        WebTemplateGenerator.Generate(Nested(kind, fits)).Tree.SelfAndDescendants().Max(node => node.AqlPath.Length).ShouldBeLessThanOrEqualTo(ArchetypePath.MaxLength);
        var issue = Should.Throw<WebTemplateGenerationException>(() => WebTemplateGenerator.Generate(Nested(kind, fits + 1))).Issue;
        issue.Code.ShouldBe("path-limit");
        issue.Path.Length.ShouldBe(WebTemplateIssue.MaxPathLength);
        issue.Path.ShouldStartWith(OptXml.Cluster + "/items[" + (kind == "node id" ? "at0000" : "openEHR-EHR-CLUSTER.xxxx"));
        Should.Throw<OperationalTemplateParseException>(() => Nested(kind, 1, IdentifierLimit + 1))
            .Reason.ShouldBe($"'{(kind == "node id" ? "node_id" : "archetype_id")}' exceeds the maximum length of 256 characters");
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
    public void GivenATermTextPastTheTextLimit_WhenGenerated_ThenItIsRefusedWithoutBuildingIt()
    {
        // A term binding's code is an identifier of at most 256 characters; a display (the term's text) is not bounded.
        static OperationalTemplate Template(int length) => OptFixtures.Parse(OptXml.Composition(OptXml.Root(
            "CLUSTER",
            OptXml.ClusterId,
            OptXml.Multiple("items", OptXml.Element("at0001")),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", new string('7', length)))));
        var options = new WebTemplateOptions { MaxTextCharacters = Huge / 4 };

        var (issue, allocated) = Refused(Template, options.MaxTextCharacters + 1, options);

        issue.Code.ShouldBe("text-limit");
        allocated.ShouldBeLessThan(Huge);
    }

    /// <summary>
    /// The inline cluster holding <paramref name="depth"/> nested clusters, each an object with a node id, or an archetype
    /// root with an archetype id, of <paramref name="length"/> characters, the innermost holding a text element.
    /// </summary>
    private static OperationalTemplate Nested(string kind, int depth, int length = 256)
    {
        var items = OptXml.Element("at0001");
        for (var level = 0; level < depth; level++)
        {
            items = kind == "node id"
                ? OptXml.Complex("CLUSTER", "at" + new string('0', length - 2), OptXml.Multiple("items", items))
                : OptXml.Root("CLUSTER", "openEHR-EHR-CLUSTER." + new string('x', length - 23) + ".v1", OptXml.Multiple("items", items));
        }

        return OptFixtures.Parse(OptXml.Template(items, OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Text")));
    }

    private static WebTemplate? TryGenerate(OperationalTemplate template)
    {
        try
        {
            return WebTemplateGenerator.Generate(template);
        }
        catch (WebTemplateGenerationException)
        {
            return null;
        }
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
