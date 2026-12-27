// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// R40e C003: discovery stages each locatable sibling's identity path (its prefix) before any final path is admitted,
/// copying the shared ancestor path once per sibling. Each prefix copy is now paid before it is built, one unit and one
/// per whole KiB of it, so siblings below a long multi-step prefix cost work by its length and a budget too small for
/// them is refused during discovery; the path limit, issue clipping and generated text are unchanged.
/// </summary>
public class WebTemplatePrefixWorkTests
{
    /// <summary>Fifteen levels of clusters whose node ids are 256 characters: a shared prefix of about 4,000 characters.</summary>
    private const int DeepLevels = 15;

    [Fact]
    public void GivenSiblingsBelowALongMultiStepPrefix_WhenGenerated_ThenEachSiblingsPrefixCopyIsPaidByItsLength()
    {
        // Doubling the siblings below the deep prefix adds as many prefix copies; each costs three more units (three whole
        // KiB) than the same sibling below a short prefix.
        long PerSibling(int levels, int siblings) => Work(Deep(levels, siblings));
        long longGrowth = PerSibling(DeepLevels, 64) - PerSibling(DeepLevels, 32);
        long shortGrowth = PerSibling(1, 64) - PerSibling(1, 32);
        string prefix = Deep(DeepLevels, 1).Tree.SelfAndDescendants().Select(node => node.AqlPath).MaxBy(path => path.Length)!;

        prefix.Length.ShouldBeGreaterThan(3 * 1024);
        (longGrowth - shortGrowth).ShouldBe(32 * 3);
    }

    [Fact]
    public void GivenManySiblingsBelowALongPrefix_WhenTheBudgetIsOneUnitBelowTheNeed_ThenItIsRefusedWithWorkLimit()
    {
        var template = DeepOpt(DeepLevels, 64);
        int need = WebTemplateGenerator.Generate(template).Usage.WorkUnits;

        Should.NotThrow(() => WebTemplateGenerator.Generate(template, new WebTemplateOptions { MaxWorkUnits = need }));
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = need - 1 }).Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenSiblingsBelowALongPrefix_WhenGenerated_ThenTheirPathsAndTheGeneratedTextAreThoseOfTheTemplate()
    {
        WebTemplate template = Deep(DeepLevels, 4);

        string[] leaves = [.. template.Tree.SelfAndDescendants().Where(node => node.Kind == WebTemplateNodeKind.ElementValue).Select(node => node.AqlPath)];
        leaves.Length.ShouldBe(4);
        leaves.ShouldAllBe(path => path.Length <= ArchetypePath.MaxLength);
        template.Usage.TextCharacters.ShouldBeGreaterThanOrEqualTo(leaves.Sum(path => (long)path.Length));
    }

    private static long Work(WebTemplate template) => template.Usage.WorkUnits;

    private static WebTemplate Deep(int levels, int siblings) => WebTemplateGenerator.Generate(DeepOpt(levels, siblings));

    /// <summary>
    /// The inline cluster holding <paramref name="levels"/> nested clusters with 256-character node ids, the innermost
    /// holding <paramref name="siblings"/> text elements with short node ids.
    /// </summary>
    private static Templates.OperationalTemplate DeepOpt(int levels, int siblings)
    {
        string items = string.Concat(Enumerable.Range(0, siblings).Select(index => OptXml.Element("at" + (1000 + index).ToString(CultureInfo.InvariantCulture))));
        string terms = OptXml.Term("at0000", "Inline cluster")
            + string.Concat(Enumerable.Range(0, siblings).Select(index => OptXml.Term("at" + (1000 + index).ToString(CultureInfo.InvariantCulture), "Leaf " + index.ToString(CultureInfo.InvariantCulture))));
        for (int level = 0; level < levels; level++)
        {
            string nodeId = "at" + level.ToString("D2", CultureInfo.InvariantCulture) + new string('0', 252);
            items = OptXml.Complex("CLUSTER", nodeId, OptXml.Multiple("items", items));
            terms += OptXml.Term(nodeId, "Level " + level.ToString(CultureInfo.InvariantCulture));
        }

        return OptFixtures.Parse(OptXml.Template(items, terms));
    }
}
