// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Sdt.Formats.Construction;
using Ignixa.OpenEhr.Sdt.Formats.Emission;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// R40e C001: a level the web template collapses takes its name from its own name constraint, scanning the local codes
/// it lists for the one with a term. That scan runs once per occurrence of the level, so each attribute, child and listed
/// code is charged before it is visited and each term lookup (the composition's language, then the default language)
/// one unit, a miss included: the work grows with occurrences times listed codes, as many misses then one label do.
/// </summary>
public class SdtCollapsedLevelNameWorkTests
{
    private const int Events = 8;

    [Fact]
    public void GivenACollapsedTreeListingManyUnlabelledCodesThenOneLabel_WhenItsNameIsDerived_ThenEveryCodeAndEveryTermProbeIsCharged()
    {
        // Eight more unlabelled codes: each is visited (one unit) and misses in the composition language and in the default
        // language (one unit per probe).
        long PerLevel(int codes) => LevelWork(Template(codes, labelled: 1));

        (PerLevel(16) - PerLevel(8)).ShouldBe(8 * 3);
    }

    [Fact]
    public void GivenACollapsedTreeListingTwoLabelledCodes_WhenItsNameIsDerived_ThenNoneIsChosen()
    {
        WebTemplate template = Template(8, labelled: 2);
        var ledger = new SdtLedger(new SdtFormatOptions());

        SdtLocatableIdentity.LevelName(template.Source!, Tree(template), "en", template.DefaultLanguage, ledger).ShouldBeNull();
        LevelName(Template(8, labelled: 1)).ShouldBe("Labelled");
    }

    [Fact]
    public void GivenRepeatedEventsOfACollapsedTreeListingManyCodes_WhenReadAndWritten_ThenTheWorkGrowsPerEventAndCodeAndIsRefusedOneUnitBelowItsNeed()
    {
        WebTemplate few = Template(8, labelled: 1);
        WebTemplate many = Template(16, labelled: 1);
        string flat = Document(many, Events);

        int Need(WebTemplate template, string json) => LimitHarness.SmallestAccepted(
            work => CompositionHarness.ReadFlat(template, json, new SdtFormatOptions { MaxWorkUnits = work }), 1, 4_000_000, "work-limit");

        int need = Need(many, flat);
        (need - Need(few, Document(few, Events))).ShouldBeGreaterThanOrEqualTo(Events * 8 * 3);
        CompositionHarness.ReadFlat(many, flat, new SdtFormatOptions { MaxWorkUnits = need - 1 }).Refused().Code.ShouldBe("work-limit");
        Rm.Composition read = CompositionHarness.ReadFlat(many, flat).Accepted();
        (EmitWork(many, read) - EmitWork(few, CompositionHarness.ReadFlat(few, Document(few, Events)).Accepted())).ShouldBeGreaterThanOrEqualTo(Events * 8 * 3);
    }

    private static long LevelWork(WebTemplate template)
    {
        var ledger = new SdtLedger(new SdtFormatOptions());
        SdtLocatableIdentity.LevelName(template.Source!, Tree(template), "en", template.DefaultLanguage, ledger).ShouldNotBeNull();
        return ledger.Work;
    }

    private static string? LevelName(WebTemplate template) =>
        SdtLocatableIdentity.LevelName(template.Source!, Tree(template), "en", template.DefaultLanguage, new SdtLedger(new SdtFormatOptions()))?.Value;

    private static long EmitWork(WebTemplate template, Rm.Composition composition)
    {
        var ledger = new SdtLedger(CompositionHarness.Options());
        SdtEmitter.Emit(composition, template, ledger);
        return ledger.Work;
    }

    /// <summary>The route step of the collapsed item tree, which carries its name constraint.</summary>
    private static WebTemplateRouteStep Tree(WebTemplate template) =>
        template.Tree.SelfAndDescendants().SelectMany(node => node.Route).First(step => step.Effective?.RmTypeName == "ITEM_TREE");

    /// <summary>
    /// An observation whose repeatable event holds an item tree named by a local code list of <paramref name="codes"/>
    /// codes; only the last <paramref name="labelled"/> have terms, so the scan misses on every other code first.
    /// </summary>
    private static WebTemplate Template(int codes, int labelled)
    {
        string[] list = [.. Enumerable.Range(0, codes).Select(index => "at" + (1000 + index).ToString(CultureInfo.InvariantCulture))];
        string name = Single("name", Complex("DV_CODED_TEXT", string.Empty, Single("defining_code", CodePhrase("local", list), 1, 1), lower: 1), 1, 1);
        string tree = Complex("ITEM_TREE", "at0003", name + Multiple("items", Element("at0004")), lower: 1);
        string terms = Term("at0000", "Obs") + Term("at0001", "History") + Term("at0002", "Event") + Term("at0003", "Tree") + Term("at0004", "Item")
            + string.Concat(list.TakeLast(labelled).Select(code => Term(code, "Labelled")));
        return WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(
            Root(
                "OBSERVATION",
                "openEHR-EHR-OBSERVATION.sdt_level.v1",
                Single("data", Complex("HISTORY", "at0001", Multiple("events", Complex("POINT_EVENT", "at0002", Single("data", tree, 1, 1), lower: 0, upper: null)), lower: 1), 1, 1),
                terms),
            Single("category", CodedText("openehr", "431"), 1, 1))));
    }

    /// <summary>A FLAT document with <paramref name="events"/> events, each holding its tree's one element.</summary>
    private static string Document(WebTemplate template, int events)
    {
        WebTemplateNode element = template.Tree.SelfAndDescendants().Single(node => node.RmType == "ELEMENT" || node.Kind == WebTemplateNodeKind.ElementValue);
        WebTemplateNode @event = template.Tree.SelfAndDescendants().Single(node => node.RmType == "POINT_EVENT");
        string key = NestedClusters.Key(template, element);
        var flat = new StringBuilder("""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "2021-04-01T12:40:31Z", """);
        flat.Append(CultureInfo.InvariantCulture, $"\"{template.Tree.Id}/category|code\": \"431\", \"{template.Tree.Id}/category|terminology\": \"openehr\", \"{template.Tree.Id}/category|value\": \"persistent\"");
        for (int index = 0; index < events; index++)
        {
            flat.Append(CultureInfo.InvariantCulture, $", \"{key.Replace(@event.Id + ":0", @event.Id + ":" + index.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)}\": \"a\"");
        }

        return flat.Append('}').ToString();
    }
}
