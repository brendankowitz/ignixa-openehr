// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// M1-23 §1: a node's id is generated from its name, which has no length cap, and sibling ids are made unique by trying
/// <c>id_1</c>, <c>id_2</c>, ... past any id a sibling already carries. Generating an id, hashing it and building each
/// candidate are charged as work by their width before they happen, one unit per whole KiB beyond the unit the node or
/// its id assignment already costs, and each candidate tried costs a unit of its own. The ids are unchanged.
/// </summary>
public class WebTemplateGeneratedIdWorkTests
{
    private const int Kib = 8;

    private static readonly string Long = new('t', Kib * 1024);

    [Fact]
    public void GivenADuplicateIdWhoseSuffixesAreTaken_WhenTheIdsAreMadeUnique_ThenEachCandidateTriedIsChargedOneUnitAndItsWidth()
    {
        long Retries(string name) =>
            Work(Siblings([name, .. Suffixed(name, 16), name])) - Work(Siblings([name, .. Suffixed(name, 8), name]))
            - (Work(Siblings([name, .. Suffixed(name, 16), Other(name)])) - Work(Siblings([name, .. Suffixed(name, 8), Other(name)])));

        // Eight more taken suffixes mean eight more candidates tried before the duplicate gets one: a unit each, and for a
        // long name its width (8 KiB, the suffix adding less than one KiB).
        Retries("t").ShouldBe(8);
        Retries(Long).ShouldBe(8 * (1 + Kib));
    }

    [Fact]
    public void GivenSiblingsWithTheSameLongName_WhenTheirIdsAreGenerated_ThenEachIdIsChargedByItsWidthWhereverItIsBuiltOrHashed()
    {
        long Growth(string name) => Work(Siblings([.. Enumerable.Repeat(name, 16)])) - Work(Siblings([.. Enumerable.Repeat(name, 8)]));

        // Each more sibling generates its id from the name, hashes it among the ids taken and the ids seen, looks up and
        // stores its next suffix (two hashes), and builds and hashes one candidate: six widths of 8 KiB.
        (Growth(Long) - Growth("t")).ShouldBe(8 * 6 * Kib);
    }

    [Fact]
    public void GivenADuplicateIdWhoseSuffixesAreTaken_WhenTheBudgetIsOneUnitBelowTheNeed_ThenItIsRefusedWithWorkLimit()
    {
        var template = Siblings([Long, .. Suffixed(Long, 8), Long]);
        int need = WebTemplateGenerator.Generate(template).Usage.WorkUnits;

        Should.NotThrow(() => WebTemplateGenerator.Generate(template, new WebTemplateOptions { MaxWorkUnits = need }));
        WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = need - 1 }).Code.ShouldBe("work-limit");
    }

    [Fact]
    public void GivenADuplicateIdWhoseSuffixesAreTaken_WhenTheIdsAreMadeUnique_ThenTheDuplicateGetsTheFirstFreeSuffix()
    {
        var cluster = WebTemplateGenerator.Generate(Siblings(["a", "a_1", "a_2", "a", "a"])).Tree
            .SelfAndDescendants().Single(node => node.Id == "inline_cluster");

        cluster.Children.Select(child => child.Id).ShouldBe(["a", "a_1", "a_2", "a_3", "a_4"]);
    }

    private static string Other(string name) => new('u', name.Length);

    private static IEnumerable<string> Suffixed(string name, int count) =>
        Enumerable.Range(1, count).Select(suffix => name + "_" + suffix.ToString(CultureInfo.InvariantCulture));

    /// <summary>The inline cluster with one text element per name, in order, each named by its own term.</summary>
    private static Templates.OperationalTemplate Siblings(string[] names)
    {
        var codes = names.Select((_, index) => "at" + (1000 + index).ToString(CultureInfo.InvariantCulture)).ToArray();
        var items = string.Concat(codes.Select(code => Element(code)));
        var terms = Term("at0000", "Inline cluster") + string.Concat(codes.Zip(names, Term));
        return OptFixtures.Parse(OptXml.Template(items, terms));
    }

    private static long Work(Templates.OperationalTemplate template) => WebTemplateGenerator.Generate(template).Usage.WorkUnits;
}
