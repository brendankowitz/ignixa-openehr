// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>
/// The optional restrictions and assumed values of primitive and domain constraints that the CNF corpus
/// does not exercise, read from one compact synthetic template with one attribute per constraint.
/// </summary>
public class PrimitiveRestrictionTests
{
    [Theory]
    [InlineData("<code_list/>")]
    [InlineData("<code_list>  </code_list>")]
    public void GivenBlankListedCode_WhenParsing_ThenTheCodeElementIsRejected(string list)
    {
        var code = "<children xsi:type=\"C_CODE_PHRASE\"><rm_type_name>CODE_PHRASE</rm_type_name>" +
            Occurrences("1", "1") + "<node_id />" + list + "</children>";
        var xml = Template(definitionContent: Attribute("code", code));

        var error = Should.Throw<OperationalTemplateParseException>(() => Fixtures.ParseXml(xml));

        error.Message.ShouldContain("code_list");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf("<code_list", StringComparison.Ordinal)));
    }

    internal static readonly OperationalTemplate Restrictions = Fixtures.ParseXml(Template(definitionContent: string.Concat(
        Attribute("string", Primitive("STRING", "C_STRING", "<list>a</list><list>b</list><list_open>true</list_open><assumed_value>b</assumed_value>")),
        Attribute("integer", Primitive("INTEGER", "C_INTEGER", "<list>1</list><list>3</list><assumed_value>3</assumed_value>")),
        Attribute("real", Primitive("REAL", "C_REAL", $"<list>0.5</list><list>1.25</list>{Range("range", "0", "1.5", upperIncluded: false)}<assumed_value>0.5</assumed_value>")),
        Attribute("boolean", Primitive("BOOLEAN", "C_BOOLEAN", "<true_valid>true</true_valid><false_valid>false</false_valid><assumed_value>true</assumed_value>")),
        Attribute("date", Primitive("DATE", "C_DATE", $"{Range("range", "2020-01-01", upper: null)}<assumed_value>2020-06-15</assumed_value>")),
        Attribute("date_time", Primitive(
            "DATE_TIME",
            "C_DATE_TIME",
            $"<timezone_validity>mandatory</timezone_validity>{Range("range", lower: null, "2030-01-01T00:00:00Z")}<assumed_value>2024-02-29T12:30:00Z</assumed_value>")),
        Attribute("duration", Primitive("DURATION", "C_DURATION", "<pattern>PYMWD</pattern><assumed_value>P1D</assumed_value>")),
        Attribute(
            "code",
            "<children xsi:type=\"C_CODE_PHRASE\"><rm_type_name>CODE_PHRASE</rm_type_name>" + Occurrences("1", "1") + "<node_id />" +
            "<assumed_value>" + Code("local", "at0002") + "</assumed_value><terminology_id><value>local</value></terminology_id>" +
            "<code_list>at0001</code_list><code_list>at0002</code_list></children>"),
        Attribute(
            "quantity",
            "<children xsi:type=\"C_DV_QUANTITY\"><rm_type_name>DV_QUANTITY</rm_type_name>" + Occurrences("1", "1") + "<node_id />" +
            "<property>" + Code("openehr", "125") + "</property>" +
            $"<list>{Range("magnitude", "0", "1000")}{Range("precision", "1", "1")}<units>mmol/l</units>" +
            "<units_system>http://unitsofmeasure.org</units_system><units_display_name>mmol/L</units_display_name></list>" +
            "<assumed_value><magnitude>5.5</magnitude><units>mmol/l</units><precision>1</precision></assumed_value></children>"),
        Attribute(
            "ordinal",
            "<children xsi:type=\"C_DV_ORDINAL\"><rm_type_name>DV_ORDINAL</rm_type_name>" + Occurrences("1", "1") + "<node_id />" +
            "<list><value>1</value><symbol><value>Mild</value><defining_code>" + Code("local", "at0010") + "</defining_code></symbol></list>" +
            "<assumed_value><value>1</value><symbol>" + Code("local", "at0010") + "</symbol></assumed_value></children>"))));

    [Fact]
    public void GivenStringListOpenAndAssumedValue_WhenParsing_ThenTheyAreRead()
    {
        var item = Item<CString>("string");

        item.Pattern.ShouldBeNull();
        item.List.ShouldBe(["a", "b"]);
        item.ListOpen.ShouldBe(true);
        item.AssumedValue.ShouldBe("b");
    }

    [Fact]
    public void GivenIntegerListAndAssumedValue_WhenParsing_ThenTheyAreRead()
    {
        var item = Item<CInteger>("integer");

        item.List.ShouldBe([1, 3]);
        item.Range.ShouldBeNull();
        item.AssumedValue.ShouldBe(3);
    }

    [Fact]
    public void GivenRealListRangeAndAssumedValue_WhenParsing_ThenTheyAreRead()
    {
        var item = Item<CReal>("real");

        item.List.ShouldBe([0.5, 1.25]);
        item.Range.ShouldBe(new Interval<double>(0, true, 1.5, false));
        item.AssumedValue.ShouldBe(0.5);
    }

    [Fact]
    public void GivenBooleanValidityAndAssumedValue_WhenParsing_ThenTheyAreRead()
    {
        Item<CBoolean>("boolean").ShouldBe(new CBoolean(TrueValid: true, FalseValid: false, AssumedValue: true));
    }

    [Fact]
    public void GivenDateRangeAndAssumedValue_WhenParsing_ThenTheyAreRead()
    {
        Item<CDate>("date").ShouldBe(new CDate(null, null, new Iso8601Interval("2020-01-01", true, null, false), "2020-06-15"));
    }

    [Fact]
    public void GivenDateTimeTimezoneValidityRangeAndAssumedValue_WhenParsing_ThenTheyAreRead()
    {
        Item<CDateTime>("date_time").ShouldBe(new CDateTime(
            null,
            TimezoneValidity.Mandatory,
            new Iso8601Interval(null, false, "2030-01-01T00:00:00Z", true),
            "2024-02-29T12:30:00Z"));
    }

    [Fact]
    public void GivenDurationPatternAndAssumedValue_WhenParsing_ThenTheyAreRead()
    {
        Item<CDuration>("duration").ShouldBe(new CDuration("PYMWD", null, "P1D"));
    }

    [Theory]
    [InlineData("DATE", "2024-02-29", "2024-02-30")]
    [InlineData("DATE_TIME", "2024-02-29T12:00:00Z", "2024-02-30T12:00:00Z")]
    [InlineData("TIME", "12:00:00Z", "12:00:00+14:30")]
    [InlineData("DURATION", "P1D", "P")]
    public void GivenAnOptRange_WhenParsed_ThenBothBoundsArePreparedBeforeValidation(
        string type, string valid, string invalid)
    {
        var validRange = ParseRange(valid);
        var invalidRange = ParseRange(invalid);

        TemporalConstraint.HasPreparedRange(validRange.Item).ShouldBeTrue();
        TemporalConstraint.HasPreparedRange(invalidRange.Item).ShouldBeTrue();
        ConstraintValue.Check(valid, validRange, static _ => { }).ShouldBeNull();
        ConstraintValue.Check(valid, invalidRange, static _ => { }).ShouldBe(("unsupported-constraint",
            type == "DURATION" ? "The OPT has an invalid ISO 8601 duration range bound." : "The OPT has an invalid ISO 8601 range bound."));
        (ConstraintValue.Check("invalid", invalidRange, static _ => { })?.Code).ShouldBe("temporal");

        CPrimitiveObject ParseRange(string upper) => TemplateWalker.Single<CPrimitiveObject>(
            Fixtures.ParseXml(Template(Attribute("test", Primitive(type, $"C_{type}", Range("range", valid, upper))))), "/test");
    }

    [Theory]
    [InlineData("DATE", "2024-02-28", "2024-02-29", "2024-03-01")]
    [InlineData("DATE_TIME", "2024-02-29T11:00:00Z", "2024-02-29T12:00:00Z", "2024-02-29T13:00:00Z")]
    [InlineData("TIME", "11:00:00Z", "12:00:00Z", "13:00:00Z")]
    [InlineData("DURATION", "P1D", "P2D", "P3D")]
    public void GivenAnOptRange_WhenValidating_ThenNeitherBoundIsParsedAgain(
        string type, string lower, string value, string upper)
    {
        var xml = Template(Attribute("test", Primitive(type, $"C_{type}", Range("range", lower, upper))));
        var parsed = TemplateWalker.Single<CPrimitiveObject>(Fixtures.ParseXml(xml), "/test").Item;
        var lexicalReads = new List<string>();

        TemporalConstraint.Check(value, parsed, static _ => { }, lexicalReads.Add).ShouldBeNull();
        lexicalReads.ShouldBeEmpty();

        var lexicalOnly = parsed switch
        {
            CTemporal temporal => (CPrimitive)(temporal with { }),
            CDuration duration => duration with { },
            _ => throw new InvalidOperationException($"Unexpected constraint: {parsed.GetType().Name}"),
        };
        TemporalConstraint.Check(value, lexicalOnly, static _ => { }, lexicalReads.Add).ShouldBeNull();
        lexicalReads.ShouldBe([lower, upper]);
    }

    [Fact]
    public void GivenACopyWithADifferentRange_WhenValidating_ThenTheReplacementBoundsAreUsed()
    {
        var date = Item<CDate>("date");
        var altered = date with { Range = new Iso8601Interval("2025-01-01", true, null, false) };

        TemporalConstraint.Check("2024-06-15", date, static _ => { }).ShouldBeNull();
        TemporalConstraint.Check("2024-06-15", altered, static _ => { })
            .ShouldBe(("temporal", "The ISO 8601 value is outside the required range."));
    }

    [Theory]
    [InlineData("DATE", "yyyy-mm-dd", "2024-02-29", null)]
    [InlineData("DATE_TIME", "yyyy-mm-ddtHH:MM:SS", "2024-02-29T12:00:00", null)]
    [InlineData("TIME", "HH:MM:SS", "12:00:00", null)]
    [InlineData("DURATION", "PYMWDTHMS", "PT1H", null)]
    [InlineData("DURATION", "pymwdthms", "PT1H", "unsupported-constraint")]
    [InlineData("DURATION", "PD", "PT1H", "temporal")]
    [InlineData("TIME", "*", "12", null)]
    [InlineData("TIME", "HH:MM:SS:XX", "12:00:00", "unsupported-constraint")]
    public void GivenAnOptComponentPattern_WhenValidating_ThenThePreparedRulesAreUsed(
        string type, string pattern, string value, string? issue)
    {
        var xml = Template(Attribute("test", Primitive(type, $"C_{type}", $"<pattern>{pattern}</pattern>")));
        var constraint = TemplateWalker.Single<CPrimitiveObject>(Fixtures.ParseXml(xml), "/test").Item;
        var reads = new List<string>();

        (TemporalConstraint.Check(value, constraint, static _ => { }, reads.Add)?.Code).ShouldBe(issue);
        reads.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("TIME", "23:59:60.5Z", true)]
    [InlineData("TIME", "235960Z", true)]
    [InlineData("DATE_TIME", "2016-12-31T23:59:60Z", true)]
    [InlineData("DATE_TIME", "20161231T235960Z", true)]
    [InlineData("TIME", "23:59:61Z", false)]
    [InlineData("TIME", "24:00:00Z", false)]
    [InlineData("DATE_TIME", "2016-12-31T23:59:61Z", false)]
    [InlineData("DATE_TIME", "2016-12-31T24:00:00Z", false)]
    public void GivenTimeLexicalValue_WhenParsingTemporalConstraint_ThenLeapSecondsAreSupported(string type, string value, bool valid)
    {
        var rangeXml = Template(Attribute("test", Primitive(type, $"C_{type}", Range("range", value, value))));
        var assumedXml = Template(Attribute("test", Primitive(type, $"C_{type}", $"<assumed_value>{value}</assumed_value>")));
        if (!valid)
        {
            Should.Throw<OperationalTemplateParseException>(() => Fixtures.ParseXml(rangeXml));
            Should.Throw<OperationalTemplateParseException>(() => Fixtures.ParseXml(assumedXml));
            return;
        }

        var range = TemplateWalker.Single<CPrimitiveObject>(Fixtures.ParseXml(rangeXml), "/test").Item.ShouldBeAssignableTo<CTemporal>();
        range.Range.ShouldBe(new Iso8601Interval(value, true, value, true));
        var assumed = TemplateWalker.Single<CPrimitiveObject>(Fixtures.ParseXml(assumedXml), "/test").Item.ShouldBeAssignableTo<CTemporal>();
        assumed.AssumedValue.ShouldBe(value);
    }

    [Fact]
    public void GivenCodePhraseAssumedValue_WhenParsing_ThenItIsRead()
    {
        var code = Node<CCodePhrase>("code");

        code.TerminologyId.ShouldBe("local");
        code.CodeList.ShouldBe(["at0001", "at0002"]);
        code.AssumedValue.ShouldBe(new CodePhrase("local", "at0002"));
        code.ReferenceSetUri.ShouldBeNull();
    }

    [Fact]
    public void GivenQuantityPropertyItemAndAssumedValue_WhenParsing_ThenTheyAreRead()
    {
        var quantity = Node<CDvQuantity>("quantity");

        quantity.Property.ShouldBe(new CodePhrase("openehr", "125"));
        quantity.List.ShouldHaveSingleItem().ShouldBe(new CQuantityItem(
            "mmol/l",
            new Interval<double>(0, true, 1000, true),
            new Interval<int>(1, true, 1, true),
            "http://unitsofmeasure.org",
            "mmol/L"));
        quantity.AssumedValue.ShouldBe(new QuantityValue(5.5, "mmol/l", 1));
    }

    [Fact]
    public void GivenOrdinalAssumedValueWithABareCodePhraseSymbol_WhenParsing_ThenItIsRead()
    {
        var ordinal = Node<CDvOrdinal>("ordinal");

        ordinal.List.ShouldHaveSingleItem().ShouldBe(new Ordinal(1, new CodePhrase("local", "at0010")));
        ordinal.AssumedValue.ShouldBe(new Ordinal(1, new CodePhrase("local", "at0010")));
    }

    [Theory]
    [InlineData("INF")]
    [InlineData("-INF")]
    [InlineData("NaN")]
    [InlineData("1e400")]
    [InlineData("-1e400")]
    public void GivenNonFiniteRealInAList_WhenParsing_ThenItIsRejectedAtTheValue(string value)
    {
        ShouldRejectNonFinite(RealTemplate($"<list>0.5</list><list>{value}</list>"), "list", value);
    }

    [Theory]
    [InlineData("lower", "-INF")]
    [InlineData("upper", "INF")]
    public void GivenInfiniteRealRangeBound_WhenParsing_ThenItIsRejectedAtTheBound(string side, string value)
    {
        var range = side == "lower" ? Range("range", value, "1") : Range("range", "0", value);

        ShouldRejectNonFinite(RealTemplate(range), side, value);
    }

    [Fact]
    public void GivenNaNRealAssumedValue_WhenParsing_ThenItIsRejectedAtTheValue()
    {
        ShouldRejectNonFinite(RealTemplate("<assumed_value>NaN</assumed_value>"), "assumed_value", "NaN");
    }

    [Theory]
    [InlineData("upper", "1e400")]
    [InlineData("magnitude", "NaN")]
    public void GivenNonFiniteQuantityMagnitude_WhenParsing_ThenItIsRejectedAtTheValue(string element, string value)
    {
        var (upper, assumed) = element == "upper" ? (value, "5.5") : ("1000", value);
        var xml = Template(definitionContent: Attribute(
            "quantity",
            "<children xsi:type=\"C_DV_QUANTITY\"><rm_type_name>DV_QUANTITY</rm_type_name>" + Occurrences("1", "1") + "<node_id />" +
            $"<list>{Range("magnitude", "0", upper)}<units>mmol/l</units></list>" +
            $"<assumed_value><magnitude>{assumed}</magnitude><units>mmol/l</units></assumed_value></children>"));

        ShouldRejectNonFinite(xml, element, value);
    }

    [Fact]
    public void GivenFiniteExtremeReals_WhenParsing_ThenTheyAreRead()
    {
        var xml = RealTemplate("<list>1.7976931348623157E308</list><list>-1.7976931348623157E308</list><list>4.9E-324</list>");

        var item = TemplateWalker.Single<CPrimitiveObject>(Fixtures.ParseXml(xml), "/real").Item.ShouldBeOfType<CReal>();

        item.List.ShouldBe([double.MaxValue, double.MinValue, double.Epsilon]);
    }

    private static TNode Node<TNode>(string attribute)
        where TNode : CObject => TemplateWalker.Single<TNode>(Restrictions, "/" + attribute);

    private static TItem Item<TItem>(string attribute)
        where TItem : CPrimitive => Node<CPrimitiveObject>(attribute).Item.ShouldBeOfType<TItem>();

    private static string RealTemplate(string content) =>
        Template(definitionContent: Attribute("real", Primitive("REAL", "C_REAL", content)));

    private static void ShouldRejectNonFinite(string xml, string element, string value)
    {
        var error = Fixtures.ParseXmlFails(xml);

        error.Reason.ShouldBe($"non-finite real value '{value}' in '{element}'");
        (error.LineNumber, error.LinePosition).ShouldBe(ElementPosition(xml, xml.IndexOf($"<{element}>{value}<", StringComparison.Ordinal)));
    }

    private static string Code(string terminology, string code) =>
        $"<terminology_id><value>{terminology}</value></terminology_id><code_string>{code}</code_string>";

    private static string Range(string name, string? lower, string? upper, bool upperIncluded = true) =>
        $"<{name}><lower_included>{Xml(lower is not null)}</lower_included>" +
        $"<upper_included>{Xml(upper is not null && upperIncluded)}</upper_included>" +
        $"<lower_unbounded>{Xml(lower is null)}</lower_unbounded>" +
        $"<upper_unbounded>{Xml(upper is null)}</upper_unbounded>" +
        (lower is null ? string.Empty : $"<lower>{lower}</lower>") +
        (upper is null ? string.Empty : $"<upper>{upper}</upper>") +
        $"</{name}>";

    private static string Xml(bool value) => value ? "true" : "false";
}
