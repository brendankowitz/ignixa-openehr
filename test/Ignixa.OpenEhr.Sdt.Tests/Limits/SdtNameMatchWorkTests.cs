// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Sdt.Formats.Emission;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Tests.Compositions;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Limits;

/// <summary>
/// What telling same-id siblings apart by name costs when a composition is written: each element whose node id and type
/// several nodes fit is compared with every such node's name, and each comparison of names of equal length is charged one
/// unit per whole KiB of the name before it is made.
/// </summary>
public class SdtNameMatchWorkTests
{
    private const int Elements = 8;

    [Fact]
    public void GivenManySameIdSiblingsWithLongNamesOfOneLength_WhenAnElementIsMatchedToOne_ThenComparingItsNameWithEachIsChargedByItsLength()
    {
        // Doubling the siblings doubles the names each element's name is compared with: eight more comparisons per element of
        // a 3,000-character name (two whole KiB each) against none for short names.
        long PerLength(int siblings) => Work(siblings, 3000) - Work(siblings, 10);

        (PerLength(16) - PerLength(8)).ShouldBe(Elements * 8 * 2);
    }

    /// <summary>
    /// The work of writing, as FLAT, a composition of <see cref="Elements"/> elements named after <paramref name="siblings"/>
    /// names of <paramref name="length"/> characters. A name's generated id is a wire key, bounded at 256 characters, so the
    /// composition is read with short names of the same order and its elements renamed: emission matches by name.
    /// </summary>
    private static long Work(int siblings, int length)
    {
        string[] names = Names(siblings, length);
        string[] shortNames = Names(siblings, 10);
        WebTemplate template = Template(names);
        WebTemplate readable = Template(shortNames);
        Rm.Composition composition = CompositionHarness.ReadFlat(readable, Document(readable, shortNames)).Accepted();
        foreach (Rm.Element element in ((Rm.ItemTree)((Rm.Observation)composition.Content![0]).Data!.Events![0].Data!).Items!.Cast<Rm.Element>())
        {
            element.Name!.Value = names[Array.IndexOf(shortNames, element.Name.Value)];
        }

        var ledger = new SdtLedger(CompositionHarness.Options());
        SdtEmitter.Emit(composition, template, ledger);
        return ledger.Work;
    }

    /// <summary><paramref name="count"/> names of <paramref name="length"/> characters that differ only in their last two.</summary>
    private static string[] Names(int count, int length) =>
        [.. Enumerable.Range(0, count).Select(index => new string('n', length - 2) + index.ToString("D2", CultureInfo.InvariantCulture))];

    /// <summary>An observation whose one repeatable element is constrained to <paramref name="names"/>, so it is that many same-id nodes.</summary>
    private static WebTemplate Template(string[] names) => WebTemplateGenerator.Generate(OptFixtures.Parse(Composition(
        Root(
            "OBSERVATION",
            "openEHR-EHR-OBSERVATION.sdt_named.v1",
            Single("data", Complex("HISTORY", "at0001", Multiple("events", Complex("POINT_EVENT", "at0002", Single("data", Complex("ITEM_TREE", "at0003", Multiple("items", Element("at0004", attributes: NameList(false, names), upper: null)), lower: 1), 1, 1), lower: 0, upper: 1)), lower: 1), 1, 1),
            Term("at0000", "Obs") + Term("at0001", "History") + Term("at0002", "Event") + Term("at0003", "Tree") + Term("at0004", "Item")),
        Single("category", CodedText("openehr", "431"), 1, 1))));

    /// <summary>A FLAT document with <see cref="Elements"/> elements, the <c>i</c>th named after <c>names[i mod names.Length]</c>.</summary>
    private static string Document(WebTemplate template, string[] names)
    {
        WebTemplateNode observation = template.Tree.Children.Single(node => node.RmType == "OBSERVATION");
        string prefix = template.Tree.Id + "/" + observation.Id + "/";
        string[] ids = [.. names.Select(name => observation.Children.Single(node => node.LocalizedNames.Values.Contains(name)).Id)];
        var flat = new StringBuilder("""{ "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "A", "ctx/time": "2021-04-01T12:40:31Z", """);
        flat.Append("\"" + template.Tree.Id + "/category|code\": \"431\", \"" + template.Tree.Id + "/category|terminology\": \"openehr\", \"" + template.Tree.Id + "/category|value\": \"persistent\"");
        for (int element = 0; element < Elements; element++)
        {
            flat.Append(CultureInfo.InvariantCulture, $", \"{prefix}{ids[element % ids.Length]}:{element / ids.Length}\": \"a\"");
        }

        return flat.Append('}').ToString();
    }
}
