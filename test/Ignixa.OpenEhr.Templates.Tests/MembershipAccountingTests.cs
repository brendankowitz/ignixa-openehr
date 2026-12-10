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
/// Exact-membership lists, slot assertions, quantity rows and the finding scan are accounted against the
/// walk's work budget. Each test compares the smallest budget two small, ordinary inputs need, so the
/// assertions are relations between inputs rather than absolute unit counts.
/// </summary>
public class MembershipAccountingTests
{
    private const int Entries = 12;

    public static TheoryData<string> Kinds => ["string", "integer", "real", "code", "ordinal"];

    [Theory]
    [InlineData("PTS", null)]
    [InlineData("PTM", "temporal")]
    public void GivenLongNegativeDuration_WhenCheckingAComponentPattern_ThenOnlyParsingReadsTheText(string pattern, string? issueCode)
    {
        var text = "-PT0." + new string('0', 4096) + "S";
        var constraint = new CPrimitiveObject("DURATION", null, new(1, true, 1, true), new CDuration(pattern, null, null));
        long spent = 0;

        var issue = ConstraintValue.Check(text, constraint, units => spent += units);

        (issue?.Code).ShouldBe(issueCode);
        spent.ShouldBe(65);
    }

    [Fact]
    public void GivenLongFractionalTime_WhenParsingFitsButComparisonDoesNot_ThenTheBudgetStopsTheCheck()
    {
        var text = "12:00:00." + new string('0', 4096);
        var interval = new Iso8601Interval("12:00:00.0", true, "12:00:00.1", true);
        var constraint = new CPrimitiveObject("TIME", null, new(1, true, 1, true), new CTime(null, null, interval, null));
        long remaining = 65; // Enough to parse, not enough to compare the fraction with either bound.

        Should.Throw<InvalidOperationException>(() => ConstraintValue.Check(text, constraint, units =>
        {
            if ((remaining -= units) < 0)
            {
                throw new InvalidOperationException("Test budget exhausted.");
            }
        })).Message.ShouldBe("Test budget exhausted.");
        ConstraintValue.Check(text, constraint, NoWork).ShouldBeNull();
    }

    [Theory]
    [InlineData("string", false)]
    [InlineData("string", true)]
    [InlineData("code", false)]
    [InlineData("code", true)]
    [InlineData("terminology", false)]
    [InlineData("ordinal", false)]
    [InlineData("ordinal", true)]
    public void GivenLongTextWithASmallBudget_WhenCheckingMembership_ThenValidationReportsWorkExhaustion(string kind, bool supplied)
    {
        var text = new string('a', 4096);
        var (constraint, value) = kind switch
        {
            "code" => Fixed(kind, "local|" + text),
            "terminology" => Fixed("code", text + "|at0001"),
            "ordinal" => Fixed(kind, "1|local|" + text),
            _ => Fixed(kind, text),
        };
        var (template, composition) = Host(constraint, value);
        if (supplied)
        {
            template = WithSuppliedLists(template);
        }

        var issue = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = 64 }).ShouldHaveSingleItem();

        issue.Path.ShouldBe("/context/other_context[at0010]/item[at0011]/value" + (kind switch
        {
            "code" or "terminology" => "/defining_code",
            "ordinal" => "",
            _ => "/value",
        }));
        issue.Message.ShouldBe(WorkLimitMessage);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void GivenACallerSuppliedList_WhenTheLastEntryIsTheMatch_ThenEveryEntryExaminedIsDebited(string kind)
    {
        var scanned = Need(kind, Entries, matchIndex: Entries - 1, supplied: true);
        var immediate = Need(kind, Entries, matchIndex: 0, supplied: true);

        (scanned - immediate).ShouldBeGreaterThanOrEqualTo(Entries - 1);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void GivenACallerSuppliedList_WhenItGrows_ThenTheWorkGrowsWithIt(string kind)
    {
        var long_ = Need(kind, Entries, matchIndex: Entries - 1, supplied: true);
        var short_ = Need(kind, 1, matchIndex: 0, supplied: true);

        (long_ - short_).ShouldBeGreaterThanOrEqualTo(Entries - 1);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void GivenAParsedList_WhenItGrows_ThenTheIndexAvoidsChargingAScan(string kind)
    {
        var long_ = Need(kind, Entries, matchIndex: Entries - 1, supplied: false);
        var short_ = Need(kind, 1, matchIndex: 0, supplied: false);

        // An ordinal probe compares two text fields; twelve rows allow three more probes than one row.
        (long_ - short_).ShouldBe(kind == "ordinal" ? 6 : 0);
    }

    [Theory]
    [InlineData("string", "Alpha", true)]
    [InlineData("string", "", true)]
    [InlineData("string", "alpha", false)]
    [InlineData("string", "Alpha ", false)]
    [InlineData("code", "local|at0001", true)]
    [InlineData("code", "local|AT0001", false)]
    [InlineData("code", "other|at0001", false)]
    [InlineData("code", "local|at0003", false)]
    [InlineData("ordinal", "1|local|at0001", true)]
    [InlineData("ordinal", "2|local|at0002", true)]
    [InlineData("ordinal", "1|local|at0002", false)]
    [InlineData("ordinal", "2|other|at0002", false)]
    [InlineData("ordinal", "1|local|AT0001", false)]
    [InlineData("integer", "3", true)]
    [InlineData("integer", "2", false)]
    [InlineData("integer", "4294967297", false)]
    [InlineData("real", "0", true)]
    [InlineData("real", "-0", true)]
    [InlineData("real", "1.5", true)]
    [InlineData("real", "1", false)]
    [InlineData("real", "NaN", false)]
    public void GivenListsWithDuplicatesAndEmptyEntries_WhenMatching_ThenMembershipIsExactWhetherParsedOrSupplied(
        string kind, string probe, bool listed)
    {
        var (constraint, value) = Fixed(kind, probe);
        var (template, composition) = Host(constraint, value);

        TemplateValidator.Validate(composition, template).Count.ShouldBe(listed ? 0 : 1);
        TemplateValidator.Validate(composition, WithSuppliedLists(template)).Count.ShouldBe(listed ? 0 : 1);
    }

    [Fact]
    public void GivenParsedLists_WhenInspected_ThenTheyAreReadOnlyAndKeepOrderDuplicatesAndEmptyEntries()
    {
        var (template, _) = Host(Fixed("integer", "3").Constraint, new DvCount());
        var integers = PrimitiveItem<CInteger>(template).List;
        integers.ShouldBe([1, 1, 3]);
        Should.Throw<NotSupportedException>(() => ((IList<int>)integers).Add(4));

        (template, _) = Host(Fixed("real", "0").Constraint, new DvQuantity());
        var reals = PrimitiveItem<CReal>(template).List;
        reals.ShouldBe([0, 1.5, 0]);
        Should.Throw<NotSupportedException>(() => ((IList<double>)reals).Add(2));

        (template, _) = Host(Fixed("string", "Alpha").Constraint, new DvText());
        var strings = PrimitiveItem<CString>(template).List;
        strings.ShouldBe(["Alpha", string.Empty, "Alpha"]);

        (template, _) = Host(Fixed("code", "local|at0001").Constraint, new DvCodedText());
        var code = Descendants(template.Definition).OfType<CCodePhrase>().Single();
        code.CodeList.ShouldBe(["at0001", "at0002", "at0001"]);
        Should.Throw<NotSupportedException>(() => ((IList<string>)code.CodeList).Add("x"));

        (template, _) = Host(Fixed("ordinal", "1|local|at0001").Constraint, new DvOrdinal());
        var ordinal = Descendants(template.Definition).OfType<CDvOrdinal>().Single();
        ordinal.List.Select(item => item.Value).ShouldBe([1, 2, 1]);
        Should.Throw<NotSupportedException>(() => ((IList<Ordinal>)ordinal.List).Add(ordinal.List[0]));
    }

    [Fact]
    public void GivenPublicConstraintRecords_WhenCopiedOrDeconstructed_ThenSuppliedCollectionsAndEqualityAreUnchanged()
    {
        var integers = new List<int> { 1, 2 };
        var reals = new List<double> { 0.5 };
        var integer = new CInteger(integers, null, 2);
        var real = new CReal(reals, null, 0.5);

        integer.List.ShouldBeSameAs(integers);
        real.List.ShouldBeSameAs(reals);
        (integer with { }).ShouldBe(integer);
        (real with { }).ShouldBe(real);
        var (list, range, assumed) = integer;
        (list, range, assumed).ShouldBe((integers, null, 2));
        integer.ShouldNotBe(new CInteger([1, 2], null, 2));
    }

    [Theory]
    [InlineData("includes")]
    [InlineData("excludes")]
    public void GivenSlotAssertions_WhenEvaluatingAnId_ThenEachAssertionIsDebited(string tag)
    {
        var many = SlotNeed(tag, 12);
        var one = SlotNeed(tag, 1);

        (many - one).ShouldBeGreaterThanOrEqualTo(11);
    }

    [Fact]
    public void GivenASlotWithManyAssertions_WhenTheBudgetIsOneUnitShort_ThenOneWorkFindingIsReported()
    {
        var (template, composition) = SlotHost("excludes", 12);
        var need = SmallestSufficientBudget(composition, template);

        var issue = TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need - 1 }).ShouldHaveSingleItem();

        issue.Code.ShouldBe("unsupported-constraint");
        issue.Message.ShouldBe(WorkLimitMessage);
        TemplateValidator.Validate(composition, template, new() { MaxWorkUnits = need }).ShouldBeEmpty();
    }

    [Fact]
    public void GivenQuantityRows_WhenTheMatchingRowIsLast_ThenEveryRowExaminedIsDebited()
    {
        var last = QuantityNeed(Entries, matchRow: Entries - 1);
        var first = QuantityNeed(Entries, matchRow: 0);
        var single = QuantityNeed(1, matchRow: 0);

        (last - first).ShouldBeGreaterThanOrEqualTo(Entries - 1);
        (last - single).ShouldBeGreaterThanOrEqualTo(Entries - 1);
    }

    [Fact]
    public void GivenQuantityRows_WhenNoRowMatches_ThenTheOutcomeIsStillOneQuantityFinding()
    {
        var (template, composition) = QuantityHost(Entries, "none");

        TemplateValidator.Validate(composition, template).Select(issue => issue.Code).ShouldBe(["quantity"]);
    }

    [Fact]
    public void GivenAnInvalidTemporalValueWithManyFindings_WhenScanningForADuplicateFinding_ThenTheScanIsDebited()
    {
        const int ranges = 16;
        var (invalid, invalidComposition) = DateHost("2024-13-45", ranges);
        var (valid, validComposition) = DateHost("2024-01-15", ranges);

        TemplateValidator.Validate(invalidComposition, invalid).Select(issue => issue.Code).ShouldContain("temporal");
        TemplateValidator.Validate(validComposition, valid).Select(issue => issue.Code).ShouldNotContain("temporal");

        var extra = SmallestSufficientBudget(invalidComposition, invalid) - SmallestSufficientBudget(validComposition, valid);

        extra.ShouldBeGreaterThanOrEqualTo(ranges);
    }

    private static int Need(string kind, int entries, int matchIndex, bool supplied)
    {
        var (constraint, value) = Generated(kind, entries, matchIndex);
        var (template, composition) = Host(constraint, value);
        return SmallestSufficientBudget(composition, supplied ? WithSuppliedLists(template) : template);
    }

    private static (string Constraint, DataValue Value) Generated(string kind, int entries, int matchIndex)
    {
        var indexes = Enumerable.Range(0, entries).ToList();
        string Lists(Func<int, string> entry) => string.Concat(indexes.Select(i => $"<list>{entry(i)}</list>"));
        return kind switch
        {
            "string" => (
                ComplexObject("DV_TEXT", "", Attribute("value", Primitive("STRING", "C_STRING", Lists(i => "s" + i)))),
                new DvText { Value = "s" + matchIndex }),
            "integer" => (
                ComplexObject("DV_COUNT", "", Attribute("magnitude", Primitive("INTEGER", "C_INTEGER", Lists(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))))),
                new DvCount { Magnitude = matchIndex }),
            "real" => (
                ComplexObject("DV_QUANTITY", "", Attribute("magnitude", Primitive("REAL", "C_REAL", Lists(i => i + ".5")))),
                new DvQuantity { Magnitude = matchIndex + 0.5, Units = "u" }),
            "code" => (
                ComplexObject("DV_CODED_TEXT", "", Attribute("defining_code", Specialized(
                    "C_CODE_PHRASE", "CODE_PHRASE", "<terminology_id><value>local</value></terminology_id>"
                    + string.Concat(indexes.Select(i => $"<code_list>at{i:0000}</code_list>"))))),
                new DvCodedText { Value = "t", DefiningCode = Code("local", $"at{matchIndex:0000}") }),
            "ordinal" => (
                Specialized("C_DV_ORDINAL", "DV_ORDINAL", string.Concat(indexes.Select(i => OrdinalRow(i, "local", $"at{i:0000}")))),
                new DvOrdinal { Value = matchIndex, Symbol = new DvCodedText { Value = "t", DefiningCode = Code("local", $"at{matchIndex:0000}") } }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static (string Constraint, DataValue Value) Fixed(string kind, string probe)
    {
        var parts = probe.Split('|');
        return kind switch
        {
            "string" => (
                ComplexObject("DV_TEXT", "", Attribute("value", Primitive("STRING", "C_STRING", "<list>Alpha</list><list></list><list>Alpha</list>"))),
                new DvText { Value = probe }),
            "integer" => (
                ComplexObject("DV_COUNT", "", Attribute("magnitude", Primitive("INTEGER", "C_INTEGER", "<list>1</list><list>1</list><list>3</list>"))),
                new DvCount { Magnitude = long.Parse(probe, System.Globalization.CultureInfo.InvariantCulture) }),
            "real" => (
                ComplexObject("DV_QUANTITY", "", Attribute("magnitude", Primitive("REAL", "C_REAL", "<list>0</list><list>1.5</list><list>0</list>"))),
                new DvQuantity { Magnitude = double.Parse(probe, System.Globalization.CultureInfo.InvariantCulture), Units = "u" }),
            "code" => (
                ComplexObject("DV_CODED_TEXT", "", Attribute("defining_code", Specialized(
                    "C_CODE_PHRASE", "CODE_PHRASE",
                    "<terminology_id><value>local</value></terminology_id><code_list>at0001</code_list><code_list>at0002</code_list><code_list>at0001</code_list>"))),
                new DvCodedText { Value = "t", DefiningCode = Code(parts[0], parts[1]) }),
            "ordinal" => (
                Specialized("C_DV_ORDINAL", "DV_ORDINAL", OrdinalRow(1, "local", "at0001") + OrdinalRow(2, "local", "at0002") + OrdinalRow(1, "local", "at0001")),
                new DvOrdinal
                {
                    Value = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
                    Symbol = new DvCodedText { Value = "t", DefiningCode = Code(parts[1], parts[2]) },
                }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static string OrdinalRow(int value, string terminology, string code) =>
        $"<list><value>{value}</value><symbol><terminology_id><value>{terminology}</value></terminology_id><code_string>{code}</code_string></symbol></list>";

    private static RmCodePhrase Code(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };

    private static int SlotNeed(string tag, int assertions)
    {
        var (template, composition) = SlotHost(tag, assertions);
        return SmallestSufficientBudget(composition, template);
    }

    private static (OperationalTemplate Template, Composition Composition) SlotHost(string tag, int assertions)
    {
        var slot = $"""
            <children xsi:type="ARCHETYPE_SLOT"><rm_type_name>SECTION</rm_type_name>{Occurrences("1", "1")}<node_id>at0001</node_id>
              {string.Concat(Enumerable.Range(0, assertions).Select(i => SlotAssertion(tag, $@"openEHR-EHR-SECTION\.other{i}\.v1")))}
            </children>
            """;
        const string id = "openEHR-EHR-SECTION.allowed.v1";
        var composition = Root();
        composition.Content =
        [
            new Section
            {
                ArchetypeNodeId = id,
                ArchetypeDetails = new Archetyped { ArchetypeId = new ArchetypeId { Value = id }, RmVersion = "1.1.0" },
            },
        ];
        return (Fixtures.ParseXml(Template(MultipleAttribute("content", 2, slot))), composition);
    }

    private static int QuantityNeed(int rows, int matchRow)
    {
        var (template, composition) = QuantityHost(rows, "u" + matchRow);
        return SmallestSufficientBudget(composition, template);
    }

    private static (OperationalTemplate Template, Composition Composition) QuantityHost(int rows, string units) =>
        Host(
            Specialized("C_DV_QUANTITY", "DV_QUANTITY", string.Concat(Enumerable.Range(0, rows).Select(i => $"<list><units>u{i}</units></list>"))),
            new DvQuantity { Magnitude = 1, Units = units });

    private static (OperationalTemplate Template, Composition Composition) DateHost(string date, int ranges)
    {
        var meaning = ComplexObject("DV_TEXT", "", Attribute("value", Primitive("STRING", "C_STRING", "<list>expected</list>")));
        var constraint = ComplexObject("DV_DATE", "", MultipleAttribute(
            "other_reference_ranges", 64, ComplexObject("REFERENCE_RANGE", "", Attribute("meaning", meaning))));
        return Host(constraint, new DvDate
        {
            Value = date,
            OtherReferenceRanges = [.. Enumerable.Range(0, ranges).Select(_ => new ReferenceRange<DvOrdered> { Meaning = new DvText { Value = "other" } })],
        });
    }

    private static string MultipleAttribute(string name, int upper, string children) =>
        $"""
        <attributes xsi:type="C_MULTIPLE_ATTRIBUTE"><rm_attribute_name>{name}</rm_attribute_name>
          {Existence("0", "1")}
          <cardinality><is_ordered>true</is_ordered><is_unique>false</is_unique>
            {Occurrences("0", upper.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("occurrences>", "interval>", StringComparison.Ordinal)}
          </cardinality>{children}
        </attributes>
        """;

    private static string SlotAssertion(string tag, string pattern) =>
        $"""
        <{tag}><expression xsi:type="EXPR_BINARY_OPERATOR"><type>Boolean</type><operator>2007</operator>
          <precedence_overridden>false</precedence_overridden>
          <left_operand xsi:type="EXPR_LEAF"><type>String</type><item xsi:type="xs:string" xmlns:xs="http://www.w3.org/2001/XMLSchema">archetype_id/value</item>
            <reference_type>attribute</reference_type></left_operand>
          <right_operand xsi:type="EXPR_LEAF"><type>String</type><item xsi:type="C_STRING"><pattern>{pattern}</pattern></item>
            <reference_type>constraint</reference_type></right_operand>
        </expression></{tag}>
        """;

    private static string Specialized(string kind, string type, string body) =>
        $"<children xsi:type=\"{kind}\"><rm_type_name>{type}</rm_type_name>{Occurrences("1", "1")}<node_id />{body}</children>";

    private static T PrimitiveItem<T>(OperationalTemplate template)
        where T : CPrimitive =>
        Descendants(template.Definition).OfType<CPrimitiveObject>().Select(p => p.Item).OfType<T>().Single();

    private static IEnumerable<CObject> Descendants(CObject node) =>
        node.Children.SelectMany(attribute => attribute.Children).SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static Composition Root() => new()
    {
        ArchetypeNodeId = RootArchetypeId,
        ArchetypeDetails = new Archetyped
        {
            ArchetypeId = new ArchetypeId { Value = RootArchetypeId },
            TemplateId = new TemplateId { Value = "synthetic.en.v1" },
            RmVersion = "1.1.0",
        },
    };

    private static (OperationalTemplate Template, Composition Composition) Host(string valueConstraint, DataValue value)
    {
        var item = ComplexObject("ELEMENT", "at0011", Attribute("value", valueConstraint));
        var context = ComplexObject("EVENT_CONTEXT", "", Attribute("other_context",
            ComplexObject("ITEM_SINGLE", "at0010", Attribute("item", item))));
        var template = Fixtures.ParseXml(Template(Attribute("context", context)));
        var composition = Root();
        composition.Context = new EventContext
        {
            OtherContext = new ItemSingle { ArchetypeNodeId = "at0010", Item = new Element { ArchetypeNodeId = "at0011", Value = value } },
        };
        return (template, composition);
    }
}
