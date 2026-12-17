// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// The work of an explicit name constraint (design E): the <c>value</c> of a <c>DV_TEXT</c> name and the
/// <c>defining_code</c> of a <c>DV_CODED_TEXT</c> name are read only until their shape is decided, each attribute and
/// object read costing one unit before it is inspected, and each listed name or code costs one unit before it is looked
/// up or compared with the names already kept. All of it is charged at the name's path.
/// </summary>
public class WebTemplateGeneratorNameBudgetTests
{
    private const string NamePath = OptXml.Cluster + "/items[at0001]/name";

    /// <summary>Reading the <c>name</c> attribute and its one object, charged by the template resolver.</summary>
    private const int ResolverUnits = 2;

    [Fact]
    public void GivenATextNameWithManyStringListAlternatives_WhenGenerated_ThenItIsWarnedWithoutStagingTheAlternatives()
    {
        const int wide = 50_000;
        var narrow = Named(TextName(OptXml.Single("value", Strings(2, "x"), 1, 1)));
        var widened = Named(TextName(OptXml.Single("value", Strings(wide, "x"), 1, 1)));

        var (template, allocated) = ExtraAllocation(narrow, widened);

        template.Warnings().ShouldBe(["unrepresented-constraint@" + NamePath]);
        Work(widened).ShouldBe(Work(narrow));

        // Staging the alternatives would take a reference (8 bytes) each; reading the shape allocates less than a byte per alternative.
        allocated.ShouldBeLessThan(wide);
    }

    [Fact]
    public void GivenACodedNameWithManyCodePhraseAlternatives_WhenGenerated_ThenItIsWarnedWithoutStagingTheAlternatives()
    {
        const int wide = 50_000;
        var narrow = Named(CodedName(CodePhrases(2, "at0002")));
        var widened = Named(CodedName(CodePhrases(wide, "at0002")));

        var (template, allocated) = ExtraAllocation(narrow, widened);

        template.Warnings().ShouldBe(["unrepresented-constraint@" + NamePath]);
        Work(widened).ShouldBe(Work(narrow));

        // Staging the alternatives would take a reference (8 bytes) each; reading the shape allocates less than a byte per alternative.
        allocated.ShouldBeLessThan(wide);
    }

    [Fact]
    public void GivenATextNameWithManyStringListAlternatives_WhenTheWorkLimitRunsOutAtTheName_ThenOnlyTheObjectsUpToTheSecondAreCharged()
    {
        var template = Named(TextName(OptXml.Single("value", Strings(1_000, "x"), 1, 1)));

        // The value attribute and its first two objects, the second showing the shape is not represented.
        NameWindow(template).ShouldBe(ResolverUnits + 1 + 2);
    }

    [Fact]
    public void GivenACodedNameWithManyCodePhraseAlternatives_WhenTheWorkLimitRunsOutAtTheName_ThenOnlyTheObjectsUpToTheSecondAreCharged()
    {
        var template = Named(CodedName(CodePhrases(1_000, "at0002")));

        // The defining_code attribute and its first two objects, the second showing the shape is not represented.
        NameWindow(template).ShouldBe(ResolverUnits + 1 + 2);
    }

    [Fact]
    public void GivenATextNameWithManyEmptyValueAttributes_WhenGenerated_ThenEachAttributeIsChargedAndTheNodeKeepsItsTermName()
    {
        const int attributes = 500;
        var template = Named(TextName(string.Concat(Enumerable.Repeat(OptXml.Single("value", string.Empty), attributes))));

        var generated = WebTemplateGenerator.Generate(template);

        generated.ByPath(OptXml.Cluster + "/items[at0001]/value").Name.ShouldBe("Reading");
        generated.Issues.ShouldBeEmpty();
        NameWindow(template).ShouldBe(ResolverUnits + attributes);
        AssertWorkBoundary(template, Work(template));
    }

    [Fact]
    public void GivenATextNameListingOneNameManyTimes_WhenGenerated_ThenEveryListedNameIsChargedBeforeItIsCompared()
    {
        const int listed = 1_000;
        var single = Named(TextName(OptXml.Single("value", Strings(1, "Same"), 1, 1)));
        var repeated = Named(TextName(OptXml.Single("value", Strings(1, Enumerable.Repeat("Same", listed).ToArray()), 1, 1)));

        var need = Work(repeated);

        WebTemplateGenerator.Generate(repeated).ByPath(OptXml.Cluster + "/items[at0001]/value").Name.ShouldBe("Same");
        (need - Work(single)).ShouldBe(listed - 1);

        // The value attribute, its object, then one unit per listed name.
        NameWindow(repeated).ShouldBe(ResolverUnits + 1 + 1 + listed);
        AssertWorkBoundary(repeated, need);
    }

    [Fact]
    public void GivenACodedNameListingOneCodeManyTimes_WhenGenerated_ThenEveryListedCodeIsChargedBeforeItIsLookedUp()
    {
        const int listed = 1_000;
        var single = Named(CodedName(CodePhrases(1, "at0002")));
        var repeated = Named(CodedName(CodePhrases(1, Enumerable.Repeat("at0002", listed).ToArray())));

        var need = Work(repeated);

        WebTemplateGenerator.Generate(repeated).ByPath(OptXml.Cluster + "/items[at0001]/value").Name.ShouldBe("Coded");

        // One unit per listed code and one per term lookup in the template's one language.
        (need - Work(single)).ShouldBe(2 * (listed - 1));

        // The defining_code attribute, its object, then the code and its lookup per listed code.
        NameWindow(repeated).ShouldBe(ResolverUnits + 1 + 1 + (2 * listed));
        AssertWorkBoundary(repeated, need);
    }

    /// <summary>An element of the inline cluster whose name is constrained by <paramref name="nameObject"/>.</summary>
    private static OperationalTemplate Named(string nameObject) =>
        OptFixtures.Parse(OptXml.Template(
            OptXml.Element("at0001", attributes: OptXml.Single("name", nameObject, 1, 1)),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Reading") + OptXml.Term("at0002", "Coded")));

    private static string TextName(string valueAttributes) => OptXml.Complex("DV_TEXT", string.Empty, valueAttributes, lower: 1);

    private static string CodedName(string definingCodes) =>
        OptXml.Complex("DV_CODED_TEXT", string.Empty, OptXml.Single("defining_code", definingCodes, 1, 1), lower: 1);

    /// <summary><paramref name="count"/> alternative closed string lists, each of <paramref name="list"/>.</summary>
    private static string Strings(int count, params string[] list)
    {
        var item = $"""<children xsi:type="C_PRIMITIVE_OBJECT"><rm_type_name>STRING</rm_type_name>{OptXml.Occurrences(1, 1)}<node_id />"""
            + $"""<item xsi:type="C_STRING">{string.Concat(list.Select(entry => $"<list>{entry}</list>"))}</item></children>""";
        return string.Concat(Enumerable.Repeat(item, count));
    }

    /// <summary><paramref name="count"/> alternative local code phrases, each listing <paramref name="codes"/>.</summary>
    private static string CodePhrases(int count, params string[] codes) => string.Concat(Enumerable.Repeat(OptXml.CodePhrase("local", codes), count));

    private static int Work(OperationalTemplate template) => WebTemplateGenerator.Generate(template).Usage.WorkUnits;

    /// <summary>
    /// Returns how many work limits are refused with <c>work-limit</c> at the name's path: the units charged there, which
    /// are charged one after another before the name is used.
    /// </summary>
    private static int NameWindow(OperationalTemplate template)
    {
        var need = Work(template);
        var atName = new List<int>();
        for (var limit = 1; limit < need; limit++)
        {
            var issue = WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = limit });
            issue.Code.ShouldBe("work-limit");
            if (issue.Path == NamePath)
            {
                atName.Add(limit);
            }
        }

        atName.ShouldNotBeEmpty();
        atName.ShouldBe(Enumerable.Range(atName[0], atName.Count), "the units charged at the name are not contiguous");
        return atName.Count;
    }

    /// <summary>Generates within a work limit of exactly <paramref name="need"/>, and refuses one unit less with <c>work-limit</c>.</summary>
    private static void AssertWorkBoundary(OperationalTemplate template, int need)
    {
        Should.NotThrow(() => WebTemplateGenerator.Generate(template, new WebTemplateOptions { MaxWorkUnits = need }));
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = need - 1 }).Code.ShouldBe("work-limit");
    }

    /// <summary>
    /// Generates <paramref name="narrow"/> to warm up and again to measure it, then <paramref name="wide"/>; returns the wide
    /// web template with the bytes it allocated on this thread beyond the narrow one. Both are parsed before either is measured.
    /// </summary>
    private static (WebTemplate Template, long Allocated) ExtraAllocation(OperationalTemplate narrow, OperationalTemplate wide)
    {
        WebTemplateGenerator.Generate(narrow);

        var before = GC.GetAllocatedBytesForCurrentThread();
        WebTemplateGenerator.Generate(narrow);
        var narrowBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        var generated = WebTemplateGenerator.Generate(wide);
        var wideBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        return (generated, wideBytes - narrowBytes);
    }
}
