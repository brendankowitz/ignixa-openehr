// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using RmCodePhrase = Ignixa.OpenEhr.Rm.CodePhrase;
using static Ignixa.OpenEhr.Templates.Tests.SyntheticOpt;
using static Ignixa.OpenEhr.Templates.Tests.WorkProbe;

namespace Ignixa.OpenEhr.Templates.Tests;

public class TemplateValueValidationTests
{
    private const string ValuePath = "/context/other_context[at0010]/item[at0011]/value";

    [Theory]
    [InlineData("mm[Hg]", 120, 0, true)]
    [InlineData("mm[Hg]", 120, null, true)]
    [InlineData("mm[Hg]", 120, 1, false)]
    [InlineData("mm[Hg]", 200, 0, false)]
    [InlineData("kg", 120, 0, false)]
    [InlineData("mm[Hg]", double.NaN, 0, false)]
    public void GivenConstrainedQuantity_WhenValidating_ThenOneUnitRangeMustAdmitAllComponents(
        string units, double magnitude, int? precision, bool valid)
    {
        var opt = Specialized("C_DV_QUANTITY", "DV_QUANTITY",
            $"<list><units>mm[Hg]</units>{Range("magnitude", "0", "200", false)}{Range("precision", "0", "0")}</list>");

        Check(new DvQuantity { Units = units, Magnitude = magnitude, Precision = precision }, opt, valid, ValuePath, "quantity");
    }

    [Theory]
    [InlineData("mm[Hg]")]
    [InlineData("unmapped")]
    public void GivenQuantityPropertyWithoutRows_WhenValidating_ThenTheConstraintIsReportedAtTheValue(string units)
    {
        var opt = Specialized("C_DV_QUANTITY", "DV_QUANTITY",
            "<property><terminology_id><value>openehr</value></terminology_id><code_string>125</code_string></property>");

        Check(new DvQuantity { Units = units, Magnitude = 120 }, opt, false, ValuePath, "unsupported-constraint");
    }

    [Theory]
    [InlineData(1, "local", "at0042", true)]
    [InlineData(2, "local", "at0042", false)]
    [InlineData(1, "local", "at0043", false)]
    [InlineData(1, "other", "at0042", false)]
    public void GivenOrdinalValueAndSymbol_WhenValidating_ThenThePairMustBeListed(int value, string terminology, string code, bool valid)
    {
        var opt = Specialized("C_DV_ORDINAL", "DV_ORDINAL", """
            <list><value>1</value><symbol><terminology_id><value>local</value></terminology_id><code_string>at0042</code_string></symbol></list>
            """);
        var ordinal = new DvOrdinal
        {
            Value = value,
            Symbol = new DvCodedText
            {
                Value = "Translated label",
                DefiningCode = new RmCodePhrase { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code },
            },
        };

        Check(ordinal, opt, valid, ValuePath, "ordinal");
    }

    [Theory]
    [InlineData(4L, true)]
    [InlineData(5L, false)]
    [InlineData(2147483648L, false)]
    public void GivenIntegerRange_WhenValidatingRmLong_ThenBoundsAreCheckedWithoutTruncation(long value, bool valid) =>
        Check(new DvCount { Magnitude = value },
            ComplexObject("DV_COUNT", "", Attribute("magnitude", Primitive("INTEGER", "C_INTEGER", Range("range", "0", "5", false)))),
            valid, ValuePath + "/magnitude", "primitive");

    [Theory]
    [InlineData(4.5, true)]
    [InlineData(5.0, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void GivenRealRange_WhenValidating_ThenExclusiveUpperBoundAndFiniteValuesAreEnforced(double value, bool valid) =>
        Check(new DvQuantity { Magnitude = value }, ComplexObject("DV_QUANTITY", "", Attribute("magnitude",
            Primitive("REAL", "C_REAL", Range("range", "0", "5", false)))), valid, ValuePath + "/magnitude", "primitive");

    [Theory]
    [InlineData(4.5d, true)]
    [InlineData(4.5f, false)]
    public void GivenRealAccuracyConstraint_WhenValidatingBoxedNumber_ThenOnlyDoubleIsAccepted(object value, bool valid) =>
        Check(new DvQuantity { Accuracy = value }, ComplexObject("DV_QUANTITY", "", Attribute("accuracy",
            Primitive("REAL", "C_REAL", Range("range", "0", "5", false)))), valid, ValuePath + "/accuracy", "rm-type");

    [Fact]
    public void GivenBoxedFloat_WhenCheckingRealType_ThenItDoesNotConform()
    {
        var constraint = RealConstraint();

        ConstraintValue.IsScalarType(4.5d, "REAL", constraint).ShouldBeTrue();
        ConstraintValue.IsScalarType(4.5f, "REAL", constraint).ShouldBeFalse();
    }

    [Fact]
    public void GivenBoxedFloatWithinRealBounds_WhenCheckingTheConstraint_ThenItIsNotWidened()
    {
        var constraint = RealConstraint();

        ConstraintValue.Check(4.5d, constraint, NoWork).ShouldBeNull();
        var failure = ConstraintValue.Check(4.5f, constraint, NoWork);
        (failure?.Code).ShouldBe("primitive");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenOnlyTrueIsAllowed_WhenValidatingBoolean_ThenFalseIsRejected(bool value) =>
        Check(new DvBoolean { Value = value }, ComplexObject("DV_BOOLEAN", "", Attribute("value",
            Primitive("BOOLEAN", "C_BOOLEAN", "<true_valid>true</true_valid><false_valid>false</false_valid>"))),
            value, ValuePath + "/value", "primitive");

    [Theory]
    [InlineData("2024-02-29T13:30:00+01:00", true)]
    [InlineData("2024-02-29T12:30:00Z", true)]
    [InlineData("2024-02-29T12:30:00.000000001Z", false)]
    [InlineData("2024-02-29T12:30:00", false)]
    [InlineData("2024-02-29T12Z", false)]
    [InlineData("2023-02-29T12:30:00Z", false)]
    public void GivenDateTimePatternZoneAndRange_WhenValidating_ThenAllThreeApply(string value, bool valid)
    {
        var restriction = "<pattern>yyyy-mm-ddTHH:MM:SS</pattern><timezone_validity>mandatory</timezone_validity>"
            + Range("range", "2024-02-29T12:00:00Z", "2024-02-29T12:30:00Z");
        var opt = ComplexObject("DV_DATE_TIME", "", Attribute("value", Primitive("DATE_TIME", "C_DATE_TIME", restriction)));

        Check(new DvDateTime { Value = value }, opt, valid, ValuePath + "/value", "temporal");
    }

    [Theory]
    [InlineData("12:59:59Z", false)]
    [InlineData("12:59:60Z", true)]
    [InlineData("13:59:60.75+01:00", true)]
    [InlineData("13:00:00Z", false)]
    [InlineData("12:59:61Z", false)]
    [InlineData("24:00:00Z", false)]
    public void GivenTimeRangeSpanningALeapSecond_WhenValidating_ThenItSortsBeforeTheNextMinute(
        string value, bool valid)
    {
        var restriction = "<pattern>HH:MM:SS</pattern>" + Range("range", "12:59:59.9Z", "13:00:00Z", upperIncluded: false);
        Check(new DvTime { Value = value }, ComplexObject("DV_TIME", "", Attribute("value",
            Primitive("TIME", "C_TIME", restriction))), valid, ValuePath + "/value", "temporal");
    }

    [Theory]
    [InlineData("2016-12-31T23:59:60.75Z", true)]
    [InlineData("2017-01-01T00:59:60+01:00", true)]
    [InlineData("2017-01-01T00:00:00Z", false)]
    [InlineData("2016-12-31T23:59:59Z", false)]
    [InlineData("2016-12-31T23:59:61Z", false)]
    [InlineData("2016-12-31T24:00:00Z", false)]
    public void GivenDateTimeRangeAcrossMidnight_WhenValidating_ThenLeapSecondSortsBeforeTheNextDay(string value, bool valid)
    {
        var restriction = Range("range", "2016-12-31T23:59:59.9Z", "2017-01-01T00:00:00Z", upperIncluded: false);
        Check(new DvDateTime { Value = value }, ComplexObject("DV_DATE_TIME", "", Attribute("value",
            Primitive("DATE_TIME", "C_DATE_TIME", restriction))), valid, ValuePath + "/value", "temporal");
    }

    [Theory]
    [InlineData("23:59:60.2Z", false)]
    [InlineData("23:59:60.25Z", true)]
    [InlineData("23:59:60.75Z", false)]
    public void GivenFractionalLeapSecondBounds_WhenValidating_ThenFractionsAndInclusivityAreRespected(string value, bool valid)
    {
        var restriction = Range("range", "23:59:60.25Z", "23:59:60.75Z", upperIncluded: false);
        Check(new DvTime { Value = value }, ComplexObject("DV_TIME", "", Attribute("value",
            Primitive("TIME", "C_TIME", restriction))), valid, ValuePath + "/value", "temporal");
    }

    [Theory]
    [InlineData("00:30:00+01:00", "23:30:00Z", false)]
    [InlineData("00:00:00Z", "23:00:00-01:00", false)]
    [InlineData("12:30:00+01:00", "11:30:00Z", true)]
    [InlineData("00:59:60+01:00", "23:59:60Z", false)]
    public void GivenZonedTimeRange_WhenNormalizing_ThenNeitherOperandCanCrossMidnight(string value, string bound, bool valid)
    {
        var restriction = Range("range", bound, bound);
        Check(new DvTime { Value = value }, ComplexObject("DV_TIME", "", Attribute("value",
            Primitive("TIME", "C_TIME", restriction))), valid, ValuePath + "/value", "unsupported-constraint");
    }

    [Fact]
    public void GivenTimeBelowLowerBound_WhenUpperBoundCrossesMidnight_ThenTheRangeIsStillUnsupported()
    {
        var restriction = Range("range", "01:00:00Z", "23:00:00-01:00");
        Check(new DvTime { Value = "00:00:00Z" }, ComplexObject("DV_TIME", "", Attribute("value",
            Primitive("TIME", "C_TIME", restriction))), false, ValuePath + "/value", "unsupported-constraint");
    }

    [Theory]
    [InlineData("2024-02-29", "2024-02-28T00:00:00Z", "2024-03-01T00:00:00Z")]
    [InlineData("2024-02-29T12:00:00Z", "2024-02-28", "2024-03-01")]
    public void GivenDateTimeRangeWithMixedZonePresence_WhenValidating_ThenNoZoneIsAssumed(string value, string lower, string upper) =>
        Check(new DvDateTime { Value = value }, ComplexObject("DV_DATE_TIME", "", Attribute("value",
            Primitive("DATE_TIME", "C_DATE_TIME", Range("range", lower, upper)))), false, ValuePath + "/value", "unsupported-constraint");

    // Year 0000 is valid ISO 8601 and openEHR (BASE valid_year is y >= 0), so such a template uploads; but a range
    // comparison has no instant before year 1, so a bound or a value in year 0000 makes the range unsupported (M1-F85).
    [Theory]
    [InlineData("DATE", "2024-02-29", "0000-01-01", "2024-12-31")]
    [InlineData("DATE", "2024-02-29", "2020-01-01", "0000-12-31")]
    [InlineData("DATE", "0000-06-01", "0000-01-01", "0000-12-31")]
    [InlineData("DATE", "0000-06-01", "2020-01-01", "2024-12-31")]
    [InlineData("DATE", "0000", "0000", "2024")]
    [InlineData("DATE_TIME", "2024-02-29T12:00:00Z", "0000-01-01T00:00:00Z", "2024-12-31T00:00:00Z")]
    [InlineData("DATE_TIME", "2024-02-29T12:00:00Z", "2020-01-01T00:00:00Z", "0000-12-31T23:59:59Z")]
    [InlineData("DATE_TIME", "0000-12-31T23:00:00-01:00", "2020-01-01T00:00:00Z", "2024-12-31T00:00:00Z")]
    public void GivenTemporalRangeComparisonInYearZero_WhenValidating_ThenTheRangeIsUnsupported(
        string type, string value, string lower, string upper)
    {
        DataValue data = type == "DATE" ? new DvDate { Value = value } : new DvDateTime { Value = value };
        Check(data, ComplexObject($"DV_{type}", "", Attribute("value",
            Primitive(type, $"C_{type}", Range("range", lower, upper)))), false, ValuePath + "/value", "unsupported-constraint");
    }

    [Theory]
    [InlineData("2024", true)]
    [InlineData("2024-02", true)]
    [InlineData("2024-02-29", false)]
    public void GivenOptionalMonthAndProhibitedDay_WhenValidating_ThenOnlyAllowedPrecisionsPass(string value, bool valid) =>
        Check(new DvDate { Value = value }, ComplexObject("DV_DATE", "", Attribute("value",
            Primitive("DATE", "C_DATE", "<pattern>yyyy-??-XX</pattern>"))), valid, ValuePath + "/value", "temporal");

    [Theory]
    [InlineData("PT24H", true)]
    [InlineData("P1D", true)]
    [InlineData("P1DT1H", false)]
    [InlineData("PT1M", false)]
    public void GivenDurationUnitsAndRange_WhenValidating_ThenOnlyPermittedComponentsAndLengthsPass(string value, bool valid) =>
        Check(new DvDuration { Value = value }, ComplexObject("DV_DURATION", "", Attribute("value",
            Primitive("DURATION", "C_DURATION", "<pattern>PDTH</pattern>" + Range("range", "PT1H", "P1D")))),
            valid, ValuePath + "/value", "temporal");

    [Fact]
    public void GivenGenericInterval_WhenValidating_ThenItsArgumentMustConform()
    {
        const string opt = "DV_INTERVAL&lt;DV_QUANTITY&gt;";
        Check(new DvInterval<DvQuantity>(), ComplexObject("DV_INTERVAL&lt;DV_ORDERED&gt;", ""), true, ValuePath, "rm-type");
        Check(new DvInterval<DvCount>(), ComplexObject(opt, ""), false, ValuePath, "rm-type");
    }

    [Fact]
    public void GivenOrdinaryTextEqualToThePatternSource_WhenValidating_ThenRegexMatchingIsStillRequired() =>
        Check(new DvText { Value = @"example\.v1" }, ComplexObject("DV_TEXT", "", Attribute("value",
            Primitive("STRING", "C_STRING", @"<pattern>example\.v1</pattern>"))), false, ValuePath + "/value", "primitive");

    [Fact]
    public void GivenUnsupportedStringPattern_WhenValidating_ThenItDoesNotPassAsUnconstrained() =>
        Check(new DvText { Value = "x" }, ComplexObject("DV_TEXT", "", Attribute("value",
            Primitive("STRING", "C_STRING", "<pattern>[</pattern>"))), false, ValuePath + "/value", "unsupported-constraint");

    private static void Check(DataValue value, string constraint, bool valid, string path, string code)
    {
        var item = ComplexObject("ELEMENT", "at0011", Attribute("value", constraint));
        var context = ComplexObject("EVENT_CONTEXT", "", Attribute("other_context",
            ComplexObject("ITEM_SINGLE", "at0010", Attribute("item", item))));
        var template = Fixtures.ParseXml(Template(Attribute("context", context)));
        var composition = new Composition
        {
            ArchetypeNodeId = RootArchetypeId,
            ArchetypeDetails = new Archetyped
            {
                ArchetypeId = new ArchetypeId { Value = RootArchetypeId },
                TemplateId = new TemplateId { Value = template.TemplateId },
                RmVersion = "1.1.0",
            },
            Context = new EventContext
            {
                OtherContext = new ItemSingle { ArchetypeNodeId = "at0010", Item = new Element { ArchetypeNodeId = "at0011", Value = value } },
            },
        };

        var issues = TemplateValidator.Validate(composition, template);
        if (valid)
        {
            issues.ShouldBeEmpty();
        }
        else
        {
            issues.Select(issue => (issue.Path, issue.Code)).ShouldBe([(path, code)]);
        }
    }

    private static string Range(string tag, string lower, string upper, bool upperIncluded = true) =>
        $"""
        <{tag}><lower_included>true</lower_included><upper_included>{(upperIncluded ? "true" : "false")}</upper_included>
          <lower_unbounded>false</lower_unbounded><upper_unbounded>false</upper_unbounded><lower>{lower}</lower><upper>{upper}</upper>
        </{tag}>
        """;

    private static string Specialized(string kind, string type, string body) =>
        $"<children xsi:type=\"{kind}\"><rm_type_name>{type}</rm_type_name>{Occurrences("1", "1")}<node_id />{body}</children>";

    private static CPrimitiveObject RealConstraint() =>
        new("REAL", null, new(1, true, 1, true), new CReal([], new(0, true, 5, false), null));
}
