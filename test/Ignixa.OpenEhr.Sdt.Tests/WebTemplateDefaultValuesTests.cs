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
        var mapping = Map(OptFixtures.Load(OptFixtures.VitalSigns).DefaultValues.Single(), "DV_PROPORTION").ShouldNotBeNull();
        var probe = InputProbe.Of(OptFixtures.VitalSigns, PulseOximetry, SpO2);

        mapping.Defaults.ShouldBe([new WebTemplateInputDefault("numerator", WebTemplateScalar.FromDecimal(0.0)), new WebTemplateInputDefault("denominator", WebTemplateScalar.FromDecimal(0.0))]);
        mapping.Incomplete.ShouldBeFalse();
        OptFixtures.Json(WebTemplateDefaultValues.Apply(probe.Result.Inputs, mapping.Defaults, probe.Context, probe.Path)!).ShouldBe(
            "[{\"suffix\":\"numerator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0.0,\"maxOp\":\"<=\",\"max\":100.0}},\"defaultValue\":0.0},"
            + "{\"suffix\":\"denominator\",\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":100.0,\"maxOp\":\"<=\",\"max\":100.0}},\"defaultValue\":0.0}]");
    }

    [Fact]
    public void GivenTextDefault_WhenMapped_ThenItIsTheValue() =>
        ShouldMap(Default("DV_TEXT", "<value>a &amp; b</value>"), "DV_TEXT", false, new WebTemplateInputDefault(null, WebTemplateScalar.FromText("a & b")));

    [Fact]
    public void GivenTextDefaultWithMappings_WhenMapped_ThenItIsTheValueAndIncomplete() =>
        ShouldMap(
            Default("DV_TEXT", "<value>x</value><hyperlink><value>http://example.org</value></hyperlink><formatting>bold</formatting><mappings><match>=</match></mappings>"),
            "DV_TEXT",
            true,
            new WebTemplateInputDefault(null, WebTemplateScalar.FromText("x")));

    // The input presets only the code: the coded value's own text and terminology are not carried, so it is incomplete.
    [Fact]
    public void GivenCodedTextDefault_WhenMapped_ThenItIsTheCodeAndIncomplete() =>
        ShouldMap(
            Default("DV_CODED_TEXT", "<value>Green</value><defining_code><terminology_id><value>local</value></terminology_id><code_string>at0011</code_string></defining_code>"),
            "DV_CODED_TEXT",
            true,
            new WebTemplateInputDefault("code", WebTemplateScalar.FromText("at0011")));

    [Fact]
    public void GivenCodedTextDefaultWithOnlyTheCode_WhenMapped_ThenItIsComplete() =>
        ShouldMap(
            Default("DV_CODED_TEXT", "<defining_code><code_string>at0011</code_string></defining_code>"),
            "DV_CODED_TEXT",
            false,
            new WebTemplateInputDefault("code", WebTemplateScalar.FromText("at0011")));

    [Fact]
    public void GivenOrdinalDefault_WhenMapped_ThenItIsTheSymbolCodeAndIncomplete() =>
        ShouldMap(
            Default("DV_ORDINAL", "<value>2</value><symbol><value>Two</value><defining_code><terminology_id><value>local</value></terminology_id><code_string>at0015</code_string></defining_code></symbol>"),
            "DV_ORDINAL",
            true,
            new WebTemplateInputDefault(null, WebTemplateScalar.FromText("at0015")));

    [Fact]
    public void GivenQuantityDefaultWithPrecision_WhenMapped_ThenItIsMagnitudeAndUnitAndIncomplete() =>
        ShouldMap(
            Default("DV_QUANTITY", "<magnitude> 37.5 </magnitude><units>Cel</units><precision>1</precision>"),
            "DV_QUANTITY",
            true,
            new WebTemplateInputDefault("magnitude", WebTemplateScalar.FromDecimal(37.5)),
            new WebTemplateInputDefault("unit", WebTemplateScalar.FromText("Cel")));

    [Fact]
    public void GivenCountDefault_WhenMapped_ThenItIsTheMagnitude() =>
        ShouldMap(Default("DV_COUNT", "<magnitude>3</magnitude>"), "DV_COUNT", false, new WebTemplateInputDefault(null, WebTemplateScalar.FromInteger(3)));

    [Fact]
    public void GivenBooleanDefault_WhenMapped_ThenItIsTheValue() =>
        ShouldMap(Default("DV_BOOLEAN", "<value>true</value>"), "DV_BOOLEAN", false, new WebTemplateInputDefault(null, WebTemplateScalar.FromBoolean(true)));

    [Theory]
    [InlineData("DV_DATE", "2024-02-29")]
    [InlineData("DV_TIME", "10:30:00")]
    [InlineData("DV_DATE_TIME", "2024-02-29T10:30:00Z")]
    public void GivenTemporalDefault_WhenMapped_ThenItIsTheValueText(string rmType, string value) =>
        ShouldMap(Default(rmType, "<value>" + value + "</value>"), rmType, false, new WebTemplateInputDefault(null, WebTemplateScalar.FromText(value)));

    [Theory]
    [InlineData("DV_DATE", "\n  2024-02-29 ", "2024-02-29")]
    [InlineData("DV_TIME", " 10:30:00\t", "10:30:00")]
    [InlineData("DV_DATE_TIME", " 2024-02-29T10:30:00Z\r\n", "2024-02-29T10:30:00Z")]
    public void GivenTemporalDefaultWithSurroundingWhitespace_WhenMapped_ThenTheValueIsTrimmed(string rmType, string value, string expected) =>
        ShouldMap(Default(rmType, "<value>" + value + "</value>"), rmType, false, new WebTemplateInputDefault(null, WebTemplateScalar.FromText(expected)));

    [Theory]
    [InlineData("DV_DATE", "<value></value>")]
    [InlineData("DV_TIME", "<value> </value>")]
    [InlineData("DV_DATE_TIME", "<value/>")]
    public void GivenEmptyTemporalDefault_WhenMapped_ThenItIsUnmappable(string rmType, string body) =>
        Map(Default(rmType, body), rmType).ShouldBeNull();

    [Fact]
    public void GivenCompleteDefault_WhenPreset_ThenTheInputsCarryItWithoutWarning()
    {
        var probe = InputProbe.Unconstrained("DV_QUANTITY");

        var inputs = Preset(probe, Default("DV_QUANTITY", "<magnitude>37.5</magnitude><units>Cel</units>"), "DV_QUANTITY");

        OptFixtures.Json(inputs).ShouldBe("[{\"suffix\":\"magnitude\",\"type\":\"DECIMAL\",\"defaultValue\":37.5},{\"suffix\":\"unit\",\"type\":\"TEXT\",\"defaultValue\":\"Cel\"}]");
        probe.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenIncompleteDefault_WhenPreset_ThenWhatMapsIsAppliedAndTheRestIsReportedAtThePath()
    {
        var probe = InputProbe.Unconstrained("DV_QUANTITY");

        var inputs = Preset(probe, Default("DV_QUANTITY", "<magnitude>37.5</magnitude><units>Cel</units><precision>1</precision>"), "DV_QUANTITY");

        OptFixtures.Json(inputs).ShouldBe("[{\"suffix\":\"magnitude\",\"type\":\"DECIMAL\",\"defaultValue\":37.5},{\"suffix\":\"unit\",\"type\":\"TEXT\",\"defaultValue\":\"Cel\"}]");
        probe.Issues.ShouldBe([new WebTemplateIssue("/x", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

    [Fact]
    public void GivenUnmappableDefault_WhenPreset_ThenTheInputsAreUnchangedAndItIsReportedAtThePath()
    {
        var probe = InputProbe.Unconstrained("DV_COUNT");

        var inputs = Preset(probe, Default("DV_COUNT", "<magnitude>three</magnitude>"), "DV_COUNT");

        inputs.ShouldBeSameAs(probe.Result.Inputs);
        probe.Issues.ShouldBe([new WebTemplateIssue("/x", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

    [Fact]
    public void GivenDefaultThatDoesNotFitTheInputs_WhenPreset_ThenTheInputsAreUnchangedAndItIsReportedAtThePath()
    {
        var probe = InputProbe.Unconstrained("DV_TEXT");

        var inputs = Preset(probe, Default("DV_CODED_TEXT", "<defining_code><code_string>at0011</code_string></defining_code>"), "DV_CODED_TEXT");

        inputs.ShouldBeSameAs(probe.Result.Inputs);
        probe.Issues.ShouldBe([new WebTemplateIssue("/x", "unrepresented-constraint", "A template constraint is not represented in the web template.")]);
    }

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
        ShouldMap(
            new TemplateDefaultValue("/", "value", "DV_TEXT", before + "<default_value><value>x</value></default_value>" + after),
            "DV_TEXT",
            false,
            new WebTemplateInputDefault(null, WebTemplateScalar.FromText("x")));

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

    // Every leaf below an element whose name is longer than any field path is one field no input carries: its path is
    // never built, so reading the default stays linear in its length (building each leaf's 64 Ki-character path would
    // allocate gigabytes).
    [Fact]
    public void GivenDefaultWithManyLeavesBelowAVeryLongElementName_WhenMapped_ThenWhatMapsIsKeptAndTheReadStaysLinear()
    {
        var name = new string('n', 64 * 1024);
        var value = Default("DV_TEXT", "<value>x</value><" + name + ">" + string.Concat(Enumerable.Repeat("<b/>", 16 * 1024)) + "</" + name + ">");
        var context = OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure));

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var mapping = WebTemplateDefaultValues.Map(value, "DV_TEXT", context, "/p").ShouldNotBeNull();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        mapping.Defaults.ShouldBe([new WebTemplateInputDefault(null, WebTemplateScalar.FromText("x"))]);
        mapping.Incomplete.ShouldBeTrue();
        context.WorkUsed.ShouldBe(193);
        allocated.ShouldBeLessThan(16L * 1024 * 1024);
    }

    [Theory]
    [InlineData("<symbol><defining_code><code_string>at0015</code_string></defining_code></symbol>", false)]
    [InlineData("<symbol><defining_code><code_string>at0015</code_string><x/></defining_code></symbol>", true)]
    [InlineData("<symbol><defining_code><code_string>at0015</code_string><code_strings/></defining_code></symbol>", true)]
    public void GivenOrdinalDefaultAtTheLongestFieldPath_WhenMapped_ThenItMapsAndAnyLongerLeafIsAFieldNoInputCarries(string body, bool incomplete) =>
        ShouldMap(Default("DV_ORDINAL", body), "DV_ORDINAL", incomplete, new WebTemplateInputDefault(null, WebTemplateScalar.FromText("at0015")));

    [Fact]
    public void GivenNodeGeneratedUnderThreeNames_WhenItsDefaultIsApplied_ThenEveryNameTakesItAndItIsParsedOnce()
    {
        var oneWithout = Generated(withDefault: false, "only");
        var threeWithout = Generated(withDefault: false, "first", "second", "third");
        var one = Generated(withDefault: true, "only");
        var three = Generated(withDefault: true, "first", "second", "third");

        foreach (var name in new[] { "first", "second", "third" })
        {
            three.ByPath(OptXml.Cluster + "/items[at0001,'" + name + "']/value").InputsJson().ShouldBe("[{\"type\":\"INTEGER\",\"defaultValue\":7}]");
        }

        three.Warnings().ShouldBeEmpty();

        // Indexing the default by path costs 1 plus its path text; parsing it costs 9 units, once however many names the node
        // has; each node examining it costs 1, and applying it 1 more per node it presets.
        var value = one.Source!.DefaultValues.ShouldHaveSingleItem();
        var indexing = 1 + value.DifferentialPath.Length + value.RmAttributeName.Length;
        (oneWithout.Usage.WorkUnits, threeWithout.Usage.WorkUnits, one.Usage.WorkUnits, three.Usage.WorkUnits)
            .ShouldBe((32, 44, 32 + indexing + 9 + 1 + 1, 44 + indexing + 9 + 3 + 3));
    }

    // A default that cannot be mapped is not re-parsed, but every node on its path still examines it: names x defaults
    // examinations must cost work, or the cost grows without the work counter moving.
    [Fact]
    public void GivenManyNamesAndManyUnmappableDefaults_WhenGenerated_ThenEveryExaminationIsChargedAndTheWorkLimitRefuses()
    {
        const int names = 20;
        const int defaults = 20;
        var template = OptFixtures.Parse(UnmappableDefaults(names, defaults));

        var usage = WebTemplateGenerator.Generate(template).Usage.WorkUnits;
        usage.ShouldBeGreaterThanOrEqualTo(names * defaults);

        var issue = WebTemplateTrees.Refusal(template, new WebTemplateOptions { MaxWorkUnits = names * defaults });
        issue.Code.ShouldBe("work-limit");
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
    public void GivenDefaults_WhenApplied_ThenEachCostsOneWorkUnitAndTextDefaultsAreChargedAsText()
    {
        var probe = InputProbe.Unconstrained("DV_QUANTITY");
        var (work, text) = (probe.Context.WorkUsed, probe.Context.TextUsed);

        WebTemplateDefaultValues.Apply(
            probe.Result.Inputs,
            [new WebTemplateInputDefault("magnitude", WebTemplateScalar.FromDecimal(37.5)), new WebTemplateInputDefault("unit", WebTemplateScalar.FromText("Cel"))],
            probe.Context,
            probe.Path).ShouldNotBeNull();

        (probe.Context.WorkUsed - work, probe.Context.TextUsed - text).ShouldBe((2, 3L));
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

    private static WebTemplateDefaultMapping? Map(TemplateDefaultValue value, string targetRmType) =>
        WebTemplateDefaultValues.Map(value, targetRmType, OptFixtures.Context(OptFixtures.Load(OptFixtures.BloodPressure)), "/p");

    private static IReadOnlyList<WebTemplateInput> Preset(InputProbe probe, TemplateDefaultValue value, string targetRmType) =>
        WebTemplateDefaultValues.Preset(
            probe.Result.Inputs, WebTemplateDefaultValues.Map(value, targetRmType, probe.Context, probe.Path), probe.Context, probe.Path);

    /// <summary>
    /// Generates a cluster whose count element is named by <paramref name="names"/>, with a 9,000-space-padded default of 7
    /// on its value when <paramref name="withDefault"/>.
    /// </summary>
    private static WebTemplate Generated(bool withDefault, params string[] names)
    {
        var defaultValue =
            "<attributes><rm_attribute_name>value</rm_attribute_name>"
            + "<children><default_value xsi:type=\"DV_COUNT\"><magnitude>" + new string(' ', 9000) + "7</magnitude></default_value></children>"
            + "<differential_path>[openEHR-EHR-COMPOSITION.sdt_inline.v1]/content[openEHR-EHR-CLUSTER.sdt_inline.v1]/items[at0001]</differential_path></attributes>";
        var xml = OptXml.Template(
            OptXml.Element("at0001", "DV_COUNT", OptXml.NameList(false, names)),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Counted"),
            constraints: withDefault ? defaultValue : string.Empty);
        return WebTemplateGenerator.Generate(OptFixtures.Parse(xml));
    }

    /// <summary>A cluster whose count element has <paramref name="names"/> name alternatives and <paramref name="defaults"/> unparsable defaults on its value.</summary>
    private static string UnmappableDefaults(int names, int defaults)
    {
        const string Unmappable =
            "<attributes><rm_attribute_name>value</rm_attribute_name>"
            + "<children><default_value xsi:type=\"DV_COUNT\"><magnitude>three</magnitude></default_value></children>"
            + "<differential_path>[openEHR-EHR-COMPOSITION.sdt_inline.v1]/content[openEHR-EHR-CLUSTER.sdt_inline.v1]/items[at0001]</differential_path></attributes>";
        return OptXml.Template(
            OptXml.Element("at0001", "DV_COUNT", OptXml.NameList(false, [.. Enumerable.Range(0, names).Select(i => "name" + i)])),
            OptXml.Term("at0000", "Inline cluster") + OptXml.Term("at0001", "Counted"),
            constraints: string.Concat(Enumerable.Repeat(Unmappable, defaults)));
    }

    private static void ShouldMap(TemplateDefaultValue value, string targetRmType, bool incomplete, params WebTemplateInputDefault[] expected)
    {
        var mapping = Map(value, targetRmType).ShouldNotBeNull();
        mapping.Defaults.ShouldBe(expected);
        mapping.Incomplete.ShouldBe(incomplete);
    }

    private static TemplateDefaultValue Default(string rmType, string body) =>
        new(
            "[openEHR-EHR-COMPOSITION.x.v1]/content[openEHR-EHR-OBSERVATION.y.v1]/data[at0001]/items[at0002]",
            "value",
            rmType,
            "<default_value xsi:type=\"" + rmType.Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal)
            + "\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns=\"http://schemas.openehr.org/v1\">" + body + "</default_value>");
}
