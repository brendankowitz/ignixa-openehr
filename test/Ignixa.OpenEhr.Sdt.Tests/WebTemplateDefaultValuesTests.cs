// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Template-level default values mapped onto inputs (design C.3, last bullet).</summary>
public class WebTemplateDefaultValuesTests
{
    private const string PulseOximetry = "/content[openEHR-EHR-SECTION.vital_signs.v1]/items[openEHR-EHR-OBSERVATION.pulse_oximetry.v1]";
    private const string SpO2 = "/data[at0001]/events[at0002]/data[at0003]/items[at0006]/value";

    [Fact]
    public void GivenVitalSignsProportionDefault_WhenPathNormalised_ThenItIsTheCanonicalValuePath() =>
        WebTemplateDefaultValues.CanonicalPath(OptFixtures.Load(OptFixtures.VitalSigns).DefaultValues.Single())
            .ShouldBe(PulseOximetry + SpO2);

    [Theory]
    [InlineData("[openEHR-EHR-COMPOSITION.x.v1]", "category", "/category")]
    [InlineData("[openEHR-EHR-COMPOSITION.x.v1]/content[at0001]", "value", "/content[at0001]/value")]
    [InlineData("/content[at0001]", "value", "/content[at0001]/value")]
    [InlineData("/", "value", "/value")]
    public void GivenDifferentialPath_WhenNormalised_ThenTheRootPredicateIsDroppedAndTheAttributeAppended(string differentialPath, string attribute, string expected) =>
        WebTemplateDefaultValues.CanonicalPath(new TemplateDefaultValue(differentialPath, attribute, "DV_TEXT", "<default_value/>")).ShouldBe(expected);

    [Fact]
    public void GivenVitalSignsProportionDefault_WhenMappedAndApplied_ThenNumeratorAndDenominatorDefaultToZero()
    {
        var defaults = Map(OptFixtures.Load(OptFixtures.VitalSigns).DefaultValues.Single(), "DV_PROPORTION");
        var probe = InputProbe.Of(OptFixtures.VitalSigns, PulseOximetry, SpO2);

        defaults.ShouldBe([new WebTemplateInputDefault("numerator", WebTemplateScalar.FromDecimal(0.0)), new WebTemplateInputDefault("denominator", WebTemplateScalar.FromDecimal(0.0))]);
        OptFixtures.Json(WebTemplateDefaultValues.Apply(probe.Result.Inputs, defaults!, probe.Context, probe.Path)!).ShouldBe(
            "[{\"suffix\":\"numerator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0.0,\"maxOp\":\"<=\",\"max\":100.0}},\"defaultValue\":0.0},"
            + "{\"suffix\":\"denominator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":100.0,\"maxOp\":\"<=\",\"max\":100.0}},\"defaultValue\":0.0}]");
    }

    [Fact]
    public void GivenTextDefault_WhenMapped_ThenItIsTheValue() =>
        Map(Default("DV_TEXT", "<value>a &amp; b</value>"), "DV_TEXT")
            .ShouldBe([new WebTemplateInputDefault(null, WebTemplateScalar.FromText("a & b"))]);

    [Fact]
    public void GivenCodedTextDefault_WhenMapped_ThenItIsTheCode() =>
        Map(
                Default("DV_CODED_TEXT", "<value>Green</value><defining_code><terminology_id><value>local</value></terminology_id><code_string>at0011</code_string></defining_code>"),
                "DV_CODED_TEXT")
            .ShouldBe([new WebTemplateInputDefault("code", WebTemplateScalar.FromText("at0011"))]);

    [Fact]
    public void GivenOrdinalDefault_WhenMapped_ThenItIsTheSymbolCode() =>
        Map(
                Default("DV_ORDINAL", "<value>2</value><symbol><value>Two</value><defining_code><terminology_id><value>local</value></terminology_id><code_string>at0015</code_string></defining_code></symbol>"),
                "DV_ORDINAL")
            .ShouldBe([new WebTemplateInputDefault(null, WebTemplateScalar.FromText("at0015"))]);

    [Fact]
    public void GivenQuantityDefault_WhenMapped_ThenItIsMagnitudeAndUnit() =>
        Map(Default("DV_QUANTITY", "<magnitude> 37.5 </magnitude><units>Cel</units><precision>1</precision>"), "DV_QUANTITY")
            .ShouldBe([new WebTemplateInputDefault("magnitude", WebTemplateScalar.FromDecimal(37.5)), new WebTemplateInputDefault("unit", WebTemplateScalar.FromText("Cel"))]);

    [Fact]
    public void GivenCountDefault_WhenMapped_ThenItIsTheMagnitude() =>
        Map(Default("DV_COUNT", "<magnitude>3</magnitude>"), "DV_COUNT")
            .ShouldBe([new WebTemplateInputDefault(null, WebTemplateScalar.FromInteger(3))]);

    [Fact]
    public void GivenBooleanDefault_WhenMapped_ThenItIsTheValue() =>
        Map(Default("DV_BOOLEAN", "<value>true</value>"), "DV_BOOLEAN")
            .ShouldBe([new WebTemplateInputDefault(null, WebTemplateScalar.FromBoolean(true))]);

    [Theory]
    [InlineData("DV_DATE", "2024-02-29")]
    [InlineData("DV_TIME", "10:30:00")]
    [InlineData("DV_DATE_TIME", "2024-02-29T10:30:00Z")]
    public void GivenTemporalDefault_WhenMapped_ThenItIsTheValueText(string rmType, string value) =>
        Map(Default(rmType, "<value>" + value + "</value>"), rmType)
            .ShouldBe([new WebTemplateInputDefault(null, WebTemplateScalar.FromText(value))]);

    [Theory]
    [InlineData("DV_TEXT", "<value>x</value>", "DV_CODED_TEXT")]
    [InlineData("DV_INTERVAL<DV_COUNT>", "<lower><magnitude>1</magnitude></lower>", "DV_INTERVAL<DV_COUNT>")]
    [InlineData("DV_COUNT", "<magnitude>three</magnitude>", "DV_COUNT")]
    [InlineData("DV_COUNT", "<magnitude>1.5</magnitude>", "DV_COUNT")]
    [InlineData("DV_QUANTITY", "<magnitude>1e400</magnitude><units>m</units>", "DV_QUANTITY")]
    [InlineData("DV_BOOLEAN", "<value>yes</value>", "DV_BOOLEAN")]
    [InlineData("DV_TEXT", "<other>x</other>", "DV_TEXT")]
    [InlineData("DV_TEXT", "<value>x</value><value>y</value>", "DV_TEXT")]
    [InlineData("DV_TEXT", "<value>x</value", "DV_TEXT")]
    public void GivenDefaultThatCannotBeMapped_WhenMapped_ThenItIsReportedAsUnmappable(string rmType, string body, string target) =>
        Map(Default(rmType, body), target).ShouldBeNull();

    [Fact]
    public void GivenDefaultWithDocumentTypeDeclaration_WhenMapped_ThenItIsRefusedWithoutExpandingIt()
    {
        var xml = "<!DOCTYPE default_value [<!ENTITY x \"boom\">]><default_value><value>&x;</value></default_value>";

        Map(new TemplateDefaultValue("/", "value", "DV_TEXT", xml), "DV_TEXT").ShouldBeNull();
    }

    [Fact]
    public void GivenDefaultNestedBeyondTheDepthLimit_WhenMapped_ThenItIsUnmappable()
    {
        const int depth = WebTemplateDefaultValues.MaxXmlDepth;
        var deep = string.Concat(Enumerable.Repeat("<a>", depth)) + "x" + string.Concat(Enumerable.Repeat("</a>", depth));
        var shallow = string.Concat(Enumerable.Repeat("<a>", depth - 1)) + "x" + string.Concat(Enumerable.Repeat("</a>", depth - 1));

        // default_value is level 1, so depth - 1 nested elements below it reach the limit exactly.
        Map(Default("DV_TEXT", "<value>x</value>" + shallow), "DV_TEXT").ShouldNotBeNull();
        Map(Default("DV_TEXT", "<value>x</value>" + deep), "DV_TEXT").ShouldBeNull();
    }

    [Theory]
    [InlineData("\n", "")]
    [InlineData("", "\n")]
    [InlineData("\r\n  ", "\r\n")]
    public void GivenWhitespaceAroundTheRootElement_WhenMapped_ThenItIsIgnored(string before, string after) =>
        Map(new TemplateDefaultValue("/", "value", "DV_TEXT", before + "<default_value><value>x</value></default_value>" + after), "DV_TEXT")
            .ShouldBe([new WebTemplateInputDefault(null, WebTemplateScalar.FromText("x"))]);

    [Fact]
    public void GivenDefaultLongerThanOneMebiCharacters_WhenMapped_ThenItIsUnmappable()
    {
        var withinLimit = "<default_value><value>" + new string('x', (1024 * 1024) - 64) + "</value></default_value>";
        var oversized = "<default_value><value>" + new string('x', 1024 * 1024) + "</value></default_value>";

        Map(new TemplateDefaultValue("/", "value", "DV_TEXT", withinLimit), "DV_TEXT").ShouldNotBeNull();
        Map(new TemplateDefaultValue("/", "value", "DV_TEXT", oversized), "DV_TEXT").ShouldBeNull();
    }

    [Fact]
    public void GivenDefaultOfTheTargetType_WhenMapped_ThenParsingIsChargedOneWorkUnitPerKibiCharacterPlusOne()
    {
        var value = new TemplateDefaultValue("/", "value", "DV_TEXT", "<default_value><value>" + new string('x', 2048) + "</value></default_value>");
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure));

        WebTemplateDefaultValues.Map(value, "DV_TEXT", context, "/p").ShouldNotBeNull();

        // 2048 + 46 markup characters: two whole KiB, plus one.
        context.WorkUsed.ShouldBe(3);
        context.TextUsed.ShouldBe(0);
    }

    [Fact]
    public void GivenDefaultOfAnotherType_WhenMapped_ThenNothingIsParsedOrCharged()
    {
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure));

        WebTemplateDefaultValues.Map(Default("DV_TEXT", "<value>x</value>"), "DV_CODED_TEXT", context, "/p").ShouldBeNull();

        context.WorkUsed.ShouldBe(0);
    }

    [Fact]
    public void GivenWorkLimitBelowTheParsingCost_WhenMapped_ThenItIsRefusedAtThePathBeforeParsing()
    {
        var value = new TemplateDefaultValue("/", "value", "DV_TEXT", "<default_value><value>" + new string('x', 2048) + "</value></default_value>");
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure), new WebTemplateOptions { MaxWorkUnits = 2 });

        var refusal = Should.Throw<WebTemplateGenerationException>(() => WebTemplateDefaultValues.Map(value, "DV_TEXT", context, "/p"));

        refusal.Issue.ShouldBe(new WebTemplateIssue("/p", "work-limit", "The web template work limit was exceeded."));
    }

    [Fact]
    public void GivenDefaultForMissingSuffix_WhenApplied_ThenItIsUnmappable()
    {
        var probe = InputProbe.Unconstrained("DV_TEXT");

        WebTemplateDefaultValues.Apply(probe.Result.Inputs, [new WebTemplateInputDefault("code", WebTemplateScalar.FromText("x"))], probe.Context, probe.Path).ShouldBeNull();
    }

    [Fact]
    public void GivenDefaultOfTheWrongKind_WhenApplied_ThenItIsUnmappable()
    {
        var probe = InputProbe.Unconstrained("DV_COUNT");

        WebTemplateDefaultValues.Apply(probe.Result.Inputs, [new WebTemplateInputDefault(null, WebTemplateScalar.FromText("3"))], probe.Context, probe.Path).ShouldBeNull();
    }

    [Fact]
    public void GivenCodedDefault_WhenAppliedToAnOrdinal_ThenTheOrdinalInputDefaultsToTheCode()
    {
        var probe = InputProbe.Of(OptFixtures.AllTypes, "/content[openEHR-EHR-OBSERVATION.test_all_types.v1]", "/data[at0001]/events[at0002]/data[at0003]/items[at0013]/value");

        var applied = WebTemplateDefaultValues.Apply(probe.Result.Inputs, [new WebTemplateInputDefault(null, WebTemplateScalar.FromText("at0015"))], probe.Context, probe.Path)!;

        applied.Single().DefaultValue.ShouldBe(WebTemplateScalar.FromText("at0015"));
        applied.Single().List.Count.ShouldBe(3);
    }

    private static IReadOnlyList<WebTemplateInputDefault>? Map(TemplateDefaultValue value, string targetRmType) =>
        WebTemplateDefaultValues.Map(value, targetRmType, OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure)), "/p");

    private static TemplateDefaultValue Default(string rmType, string body) =>
        new(
            "[openEHR-EHR-COMPOSITION.x.v1]/content[openEHR-EHR-OBSERVATION.y.v1]/data[at0001]/items[at0002]",
            "value",
            rmType,
            "<default_value xsi:type=\"" + rmType.Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal)
            + "\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns=\"http://schemas.openehr.org/v1\">" + body + "</default_value>");
}
