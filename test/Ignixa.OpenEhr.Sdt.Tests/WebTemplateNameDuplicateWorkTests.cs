// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// R40e C009: a node's explicit names are kept once each, so every listed text is hashed against the names kept so far,
/// once per alternative that lists it: alternatives sharing one closed list (directly or through internal references to it)
/// rehash its text per alternative. Each attempt is now
/// charged by the text's width before it is hashed, one unit per whole KiB beyond the unit every entry costs, whether it
/// is kept or a duplicate; the names, their order and the generated text are unchanged.
/// </summary>
public class WebTemplateNameDuplicateWorkTests
{
    private const int Kib = 8;

    private static readonly string Long = new('t', Kib * 1024);

    [Fact]
    public void GivenAlternativesSharingALongClosedListText_WhenTheNamesAreCollected_ThenEachAttemptIsChargedByTheTextsWidth()
    {
        long Growth(string text) => Work(SharedList(16, text)) - Work(SharedList(8, text));

        // Eight more alternatives each hash the text once more, a duplicate: eight more units per whole KiB of it.
        (Growth(Long) - Growth("short")).ShouldBe(8 * Kib);
    }

    [Fact]
    public void GivenAlternativesSharingALongClosedListText_WhenTheBudgetIsOneUnitBelowTheNeed_ThenItIsRefusedWithWorkLimit()
    {
        var template = SharedList(16, Long);
        int need = WebTemplateGenerator.Generate(template).Usage.WorkUnits;

        Should.NotThrow(() => WebTemplateGenerator.Generate(template, new WebTemplateOptions { MaxWorkUnits = need }));
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = need - 1 }).Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenDuplicatesOfListedTexts_WhenTheNamesAreCollected_ThenTheFirstSpellingsAreKeptInOrderAndChargedAsTextOnce()
    {
        WebTemplate once = WebTemplateGenerator.Generate(SharedList(1, "first", "second"));
        WebTemplate many = WebTemplateGenerator.Generate(SharedList(16, "first", "second"));

        string[] Names(WebTemplate template) =>
            [.. template.Tree.SelfAndDescendants().Where(node => node.Kind == WebTemplateNodeKind.ElementValue).Select(node => node.Name ?? string.Empty)];

        Names(many).ShouldBe(["first", "second"]);
        Names(once).ShouldBe(Names(many));
        many.Usage.TextCharacters.ShouldBe(once.Usage.TextCharacters);
    }

    private static long Work(Templates.OperationalTemplate template) => WebTemplateGenerator.Generate(template).Usage.WorkUnits;

    /// <summary>
    /// The inline cluster's element whose name constraint lists <paramref name="texts"/> in its first alternative and has
    /// <paramref name="alternatives"/> - 1 more alternatives that list the same texts.
    /// </summary>
    private static Templates.OperationalTemplate SharedList(int alternatives, params string[] texts)
    {
        string list = $"""<children xsi:type="C_PRIMITIVE_OBJECT"><rm_type_name>STRING</rm_type_name>{Occurrences(1, 1)}<node_id />"""
            + $"""<item xsi:type="C_STRING">{string.Concat(texts.Select(text => $"<list>{text}</list>"))}</item></children>""";
        string alternative = Complex("DV_TEXT", string.Empty, Single("value", list, 1, 1), lower: 1);
        string element = Element("at0001", attributes: Single("name", string.Concat(Enumerable.Repeat(alternative, alternatives)), 1, 1));
        return OptFixtures.Parse(OptXml.Template(element, Term("at0000", "Inline cluster") + Term("at0001", "Named")));
    }
}
