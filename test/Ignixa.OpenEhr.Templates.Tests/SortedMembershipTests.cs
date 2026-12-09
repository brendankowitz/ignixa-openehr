// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;
using static Ignixa.OpenEhr.Templates.Tests.WorkProbe;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// Parsed integer, real and ordinal lists are looked up by binary search over a private sorted copy.
/// The comparison counts are checked on ordinary small arrays with a counting comparer; the outward list
/// keeps document order and duplicates.
/// </summary>
public class SortedMembershipTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(64)]
    [InlineData(256)]
    public void GivenAnOrdering_WhenLookingUp_ThenEachLookupNeedsLogarithmicComparisons(int count)
    {
        var entries = Enumerable.Range(0, count).Select(i => (i * 37) % count * 2).ToList();
        var counting = new CountingComparer<int>(Comparer<int>.Default);
        var list = new IndexedList<int>(entries, counting);
        var bound = (int)Math.Floor(Math.Log2(count)) + 1;

        foreach (var probe in new[] { 0, 1, (count * 2) - 2, (count * 2) - 1, count, -1, int.MaxValue })
        {
            counting.Count = 0;
            list.ContainsMember(probe).ShouldBe(entries.Contains(probe));
            counting.Count.ShouldBeGreaterThan(0);
            counting.Count.ShouldBeLessThanOrEqualTo(bound);
        }
    }

    [Fact]
    public void GivenAnOrderingOverOrdinals_WhenLookingUp_ThenEachLookupNeedsLogarithmicComparisons()
    {
        var entries = Enumerable.Range(0, 32).Select(i => Row((i * 7) % 32, "local", "at" + i.ToString("0000", System.Globalization.CultureInfo.InvariantCulture))).ToList();
        var counting = new CountingComparer<Ordinal>(OrdinalRowComparer.Instance);
        var list = new IndexedList<Ordinal>(entries, counting);

        foreach (var probe in entries.Append(Row(1, "local", "missing")))
        {
            counting.Count = 0;
            list.ContainsMember(probe).ShouldBe(entries.Contains(probe));
            counting.Count.ShouldBeGreaterThan(0);
            counting.Count.ShouldBeLessThanOrEqualTo(6);
        }
    }

    [Fact]
    public void GivenAnOrdering_WhenConstructed_ThenTheOutwardListKeepsOrderAndDuplicatesAndTheSourceIsNotReordered()
    {
        var source = new List<int> { 9, -3, 9, 0, int.MaxValue, int.MinValue, -3 };
        var list = new IndexedList<int>(source, Comparer<int>.Default);

        list.ShouldBe([9, -3, 9, 0, int.MaxValue, int.MinValue, -3]);
        source.ShouldBe([9, -3, 9, 0, int.MaxValue, int.MinValue, -3]);
        Should.Throw<NotSupportedException>(() => ((IList<int>)list).Add(1));
        foreach (var member in source)
        {
            list.ContainsMember(member).ShouldBeTrue();
        }

        list.ContainsMember(1).ShouldBeFalse();
    }

    [Fact]
    public void GivenAnOrderingOverReals_WhenLookingUp_ThenSignedZeroIsOneMemberAndNaNIsOnlyItself()
    {
        var list = new IndexedList<double>([2.5, -0.0, 1e300, double.NegativeInfinity, double.NaN], Comparer<double>.Default);

        list.ContainsMember(0.0).ShouldBeTrue();
        list.ContainsMember(-0.0).ShouldBeTrue();
        list.ContainsMember(double.NaN).ShouldBeTrue();
        list.ContainsMember(double.NegativeInfinity).ShouldBeTrue();
        list.ContainsMember(double.PositiveInfinity).ShouldBeFalse();
        list.ContainsMember(2.5000000000000004).ShouldBeFalse();
        list.ContainsMember(-2.5).ShouldBeFalse();
    }

    [Fact]
    public void GivenOrdinalRows_WhenComparing_ThenZeroMeansValueTerminologyAndCodeAllEqual()
    {
        var comparer = OrdinalRowComparer.Instance;
        var row = Row(2, "local", "at0002");

        comparer.Compare(row, Row(2, "local", "at0002")).ShouldBe(0);
        comparer.Compare(row, Row(3, "local", "at0002")).ShouldBeLessThan(0);
        comparer.Compare(row, Row(1, "local", "at0002")).ShouldBeGreaterThan(0);
        comparer.Compare(row, Row(2, "other", "at0002")).ShouldBeLessThan(0);
        comparer.Compare(row, Row(2, "Local", "at0002")).ShouldBeGreaterThan(0);
        comparer.Compare(row, Row(2, "local", "at0003")).ShouldBeLessThan(0);
        comparer.Compare(row, Row(2, "local", "AT0002")).ShouldBeGreaterThan(0);
        comparer.Compare(row, null).ShouldBeGreaterThan(0);
        comparer.Compare(null, row).ShouldBeLessThan(0);
    }

    [Fact]
    public void GivenNumericListsInAnOpt_WhenParsed_ThenBothUseOrderedMembership()
    {
        var integer = ComplexObject("DV_COUNT", "", Attribute("magnitude",
            Primitive("INTEGER", "C_INTEGER", "<list>3</list><list>-5</list>")));
        var real = ComplexObject("DV_QUANTITY", "", Attribute("magnitude",
            Primitive("REAL", "C_REAL", "<list>1.5</list><list>-2.5</list>")));
        var element = ComplexObject("ELEMENT", "at0011", Attribute("value", integer + real));
        var context = ComplexObject("EVENT_CONTEXT", "", Attribute("other_context",
            ComplexObject("ITEM_SINGLE", "at0010", Attribute("item", element))));

        var template = Fixtures.ParseXml(Template(Attribute("context", context)));

        var primitives = Descendants(template.Definition).OfType<CPrimitiveObject>().Select(node => node.Item).ToArray();
        primitives.OfType<CInteger>().Single().List.ShouldBeOfType<IndexedList<int>>().IsOrdered.ShouldBeTrue("C_INTEGER");
        primitives.OfType<CReal>().Single().List.ShouldBeOfType<IndexedList<double>>().IsOrdered.ShouldBeTrue("C_REAL");
    }

    [Fact]
    public void GivenParsedUnsortedListsWithDuplicates_WhenValidating_ThenMembershipAndDocumentOrderAreExact()
    {
        const string Integers = "<list>3</list><list>-5</list><list>3</list><list>2147483647</list><list>-2147483648</list>";
        const string Reals = "<list>1.5</list><list>-0</list><list>-1e300</list><list>1.5</list>";
        var (integerTemplate, _) = Host("DV_COUNT", "magnitude", "INTEGER", "C_INTEGER", Integers, new DvCount());
        var (realTemplate, _) = Host("DV_QUANTITY", "magnitude", "REAL", "C_REAL", Reals, new DvQuantity());

        Descendants(integerTemplate.Definition).OfType<CPrimitiveObject>().Select(p => p.Item).OfType<CInteger>().Single()
            .List.ShouldBe([3, -5, 3, int.MaxValue, int.MinValue]);
        Descendants(realTemplate.Definition).OfType<CPrimitiveObject>().Select(p => p.Item).OfType<CReal>().Single()
            .List.ShouldBe([1.5, -0.0, -1e300, 1.5]);

        foreach (var (value, listed) in new (long, bool)[] { (3, true), (-5, true), (int.MaxValue, true), (int.MinValue, true), (4, false), (-3, false), (4294967299, false) })
        {
            var (template, composition) = Host("DV_COUNT", "magnitude", "INTEGER", "C_INTEGER", Integers, new DvCount { Magnitude = value });
            TemplateValidator.Validate(composition, template).Count.ShouldBe(listed ? 0 : 1, $"integer {value}");
        }

        foreach (var (value, listed) in new (double, bool)[] { (1.5, true), (0.0, true), (-0.0, true), (-1e300, true), (1.5000000000000002, false), (-1.5, false), (1e300, false) })
        {
            var (template, composition) = Host("DV_QUANTITY", "magnitude", "REAL", "C_REAL", Reals, new DvQuantity { Magnitude = value, Units = "u" });
            TemplateValidator.Validate(composition, template).Count.ShouldBe(listed ? 0 : 1, $"real {value}");
        }
    }

    [Fact]
    public void GivenParsedUnsortedOrdinalRows_WhenValidating_ThenOnlyAnExactRowIsAccepted()
    {
        var rows = RowXml(5, "local", "at0005") + RowXml(1, "snomed", "at0001") + RowXml(5, "local", "at0005") + RowXml(1, "local", "at0009");
        var (template, _) = Host("DV_ORDINAL", null, null, "C_DV_ORDINAL", rows, new DvOrdinal(), specialized: true);

        Descendants(template.Definition).OfType<CDvOrdinal>().Single().List.Select(r => (r.Value, r.Symbol.TerminologyId, r.Symbol.CodeString))
            .ShouldBe([(5, "local", "at0005"), (1, "snomed", "at0001"), (5, "local", "at0005"), (1, "local", "at0009")]);

        foreach (var (value, terminology, code, listed) in new (int, string, string, bool)[]
        {
            (5, "local", "at0005", true), (1, "snomed", "at0001", true), (1, "local", "at0009", true),
            (1, "local", "at0001", false), (5, "snomed", "at0005", false), (5, "local", "at0009", false), (6, "local", "at0005", false),
        })
        {
            var ordinal = new DvOrdinal
            {
                Value = value,
                Symbol = new DvCodedText { Value = "t", DefiningCode = new RmCodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code } },
            };
            var (parsed, composition) = Host("DV_ORDINAL", null, null, "C_DV_ORDINAL", rows, ordinal, specialized: true);
            TemplateValidator.Validate(composition, parsed).Count.ShouldBe(listed ? 0 : 1, $"{value}/{terminology}/{code}");
        }
    }

    private static Ordinal Row(int value, string terminology, string code) => new(value, new CodePhrase(terminology, code));

    private static string RowXml(int value, string terminology, string code) =>
        $"<list><value>{value}</value><symbol><terminology_id><value>{terminology}</value></terminology_id><code_string>{code}</code_string></symbol></list>";

    private static IEnumerable<CObject> Descendants(CObject node) =>
        node.Children.SelectMany(attribute => attribute.Children).SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static (OperationalTemplate Template, Composition Composition) Host(
        string rmType, string? attribute, string? primitiveType, string itemType, string list, DataValue value, bool specialized = false)
    {
        var constraint = specialized
            ? $"<children xsi:type=\"{itemType}\"><rm_type_name>{rmType}</rm_type_name>{Occurrences("1", "1")}<node_id />{list}</children>"
            : ComplexObject(rmType, "", Attribute(attribute!, Primitive(primitiveType!, itemType, list)));
        var element = ComplexObject("ELEMENT", "at0011", Attribute("value", constraint));
        var context = ComplexObject("EVENT_CONTEXT", "", Attribute("other_context", ComplexObject("ITEM_SINGLE", "at0010", Attribute("item", element))));
        var template = Fixtures.ParseXml(Template(Attribute("context", context)));
        var composition = new Composition
        {
            ArchetypeNodeId = RootArchetypeId,
            ArchetypeDetails = new Archetyped
            {
                ArchetypeId = new ArchetypeId { Value = RootArchetypeId },
                TemplateId = new TemplateId { Value = "synthetic.en.v1" },
                RmVersion = "1.1.0",
            },
            Context = new EventContext
            {
                OtherContext = new ItemSingle { ArchetypeNodeId = "at0010", Item = new Element { ArchetypeNodeId = "at0011", Value = value } },
            },
        };
        return (template, composition);
    }

    private sealed class CountingComparer<T>(IComparer<T> inner) : IComparer<T>
    {
        public int Count { get; set; }

        public int Compare(T? x, T? y)
        {
            Count++;
            return inner.Compare(x, y);
        }
    }
}
