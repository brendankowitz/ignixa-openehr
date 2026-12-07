// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Tests;

public class RmValidatorDataValueTests
{
    [Fact]
    public void GivenTextsWithContent_WhenValidate_ThenNoIssues()
    {
        RmValidator.Validate(RmSamples.Text("x")).ShouldBeEmpty();
        RmValidator.Validate(new DvCodedText { Value = "event", DefiningCode = RmSamples.Code("openehr", "433") }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\u00A0\t")]
    public void GivenBlankTextValue_WhenValidate_ThenReportsDvTextValue(string blank)
    {
        Issues(RmSamples.Text(blank)).ShouldBe(["/value|DV_TEXT|value|dv_text.value"]);
        Issues(new DvCodedText { Value = blank, DefiningCode = RmSamples.Code("openehr", "433") }).ShouldBe(["/value|DV_CODED_TEXT|value|dv_text.value"]);
    }

    [Fact]
    public void GivenBlankCodeString_WhenValidate_ThenReportsCodePhraseCodeString()
    {
        RmValidator.Validate(RmSamples.Code("openehr", "433")).ShouldBeEmpty();
        Issues(RmSamples.Code("openehr", "")).ShouldBe(["/code_string|CODE_PHRASE|code_string|code_phrase.code_string"]);
    }

    [Theory]
    [InlineData("https://cabolabs.com")]
    [InlineData("http://example.com/a%20b?q=1#frag")]
    [InlineData("urn:oid:1.2.840.113549")]
    [InlineData("urn:")]
    [InlineData("mailto:someone@example.org")]
    [InlineData("file:///tmp/report.pdf")]
    [InlineData("ehr:/target1")]
    [InlineData("http://192.168.0.1:8080/x")]
    [InlineData("http://999.1.1.1/")]
    [InlineData("http://[::1]:8080/x")]
    [InlineData("http://[2001:db8::7]/")]
    [InlineData("http://[::ffff:192.0.2.1]/")]
    [InlineData("http://[v1.fe80::a+en1]/")]
    [InlineData("https://user:p%40ss@example.com/")]
    [InlineData("https://example.com:/")]
    [InlineData("https://ex%41mple.com/")]
    public void GivenAbsoluteUri_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new DvUri { Value = value }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("https://example.org/a b")]
    [InlineData("https://example.org/report on 2026-12-07.pdf")]
    [InlineData("https://example.org/über?q=ä ö#frag ment")]
    [InlineData("https://example.org/search?q=50% off")]
    [InlineData("mailto:Dr Smith <smith@example.org>")]
    [InlineData("urn:local:free text")]
    [InlineData("https://例え.jp/report")]
    [InlineData("http://例え.jp/")]
    [InlineData("https://bücher.example:8443/x")]
    [InlineData("https://user@例え.jp/")]
    [InlineData("https://हिंदी.example/")]
    [InlineData("https://пример.рф")]
    [InlineData("https://\U00020000.example/")]
    [InlineData("https://paral\u00B7lel.cat/")]
    [InlineData("https://PARAL\u00B7LEL.cat/")]
    [InlineData("https://col\u00B7legi.cat:443/x")]
    [InlineData("https://例え\u3002jp/")]
    [InlineData("https://例え\uFF0Ejp/report")]
    [InlineData("https://例え\uFF61jp/")]
    public void GivenPlainTextUriAsTheBmmPermits_WhenValidate_ThenNoIssuesAndTheValueIsKept(string value)
    {
        var uri = new DvUri { Value = value };

        RmValidator.Validate(uri).ShouldBeEmpty();
        uri.Value.ShouldBe(value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("relative")]
    [InlineData("/relative/path")]
    [InlineData("//example.com/path")]
    [InlineData("?q=1")]
    [InlineData("#frag")]
    [InlineData("not a uri")]
    [InlineData(" https://example.org/")]
    [InlineData("1http://example.com")]
    [InlineData("ht tp://example.com")]
    [InlineData("https://[not-an-ip]/")]
    [InlineData("https://[::1/")]
    [InlineData("https://[::1]x/")]
    [InlineData("https://[1::2::3]/")]
    [InlineData("https://[192.168.0.1]/")]
    [InlineData("https://[::1/64]/")]
    [InlineData("https://[vz.x]/")]
    [InlineData("http://exa mple.com")]
    [InlineData("https://例え .jp/")]
    [InlineData("https://例え.jp:8o/")]
    [InlineData("https://[例え]/")]
    [InlineData("https://[::1]例え/")]
    [InlineData("https://a\u00B7b.cat/")]
    [InlineData("https://\u00B7l.cat/")]
    [InlineData("https://l\u00B7.cat/")]
    [InlineData("https://l\u00B7\u00B7l.cat/")]
    [InlineData("https://l\u00B7l\u00B7.cat/")]
    [InlineData("https://例え\u3002jp:8o/")]
    [InlineData("https://[例え\u3002jp]/")]
    [InlineData("https://例え.jp€/")]
    [InlineData("https://\U0001F600.example/")]
    [InlineData("https://bad\uD800.example/")]
    [InlineData("https://ü ser@例え.jp/")]
    [InlineData("http://ex<am>ple.com/")]
    [InlineData("http://exa%zzmple.com/")]
    [InlineData("http://example.com:80a/")]
    [InlineData("http://example.com:-1/")]
    [InlineData("http://us er@example.com/")]
    [InlineData("https://example.org/a\u0007b")]
    public void GivenValueThatIsNotAnAbsoluteUri_WhenValidate_ThenReportsDvUriValue(string value)
    {
        var issue = RmValidator.Validate(new DvUri { Value = value }).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/value", "DV_URI", "value", "Attribute 'value' of DV_URI is not an absolute RFC 3986 URI.") { Rule = "dv_uri.value" });
    }
    [Theory]
    [InlineData("ehr:/target1")]
    [InlineData("ehr://target2")]
    [InlineData("EHR://7d44b88c-4199-4bad-97dc-d78268e01398/compositions")]
    public void GivenEhrUri_WhenValidate_ThenNoIssues(string value)
    {
        RmValidator.Validate(new DvEhrUri { Value = value }).ShouldBeEmpty();
    }

    [Fact]
    public void GivenEhrUriWithAnotherScheme_WhenValidate_ThenReportsDvEhrUriScheme()
    {
        Issues(new DvEhrUri { Value = "https://example.com/ehr" }).ShouldBe(["/value|DV_EHR_URI|value|dv_ehr_uri.scheme"]);
    }

    [Fact]
    public void GivenEhrUriThatIsNotAUri_WhenValidate_ThenReportsOnlyTheUriRule()
    {
        Issues(new DvEhrUri { Value = "not a uri" }).ShouldBe(["/value|DV_EHR_URI|value|dv_uri.value"]);
    }

    [Fact]
    public void GivenBlankIdentifierId_WhenValidate_ThenReportsDvIdentifierId()
    {
        RmValidator.Validate(new DvIdentifier { Id = "1234" }).ShouldBeEmpty();
        Issues(new DvIdentifier { Id = "" }).ShouldBe(["/id|DV_IDENTIFIER|id|dv_identifier.id"]);
    }

    [Fact]
    public void GivenBlankParsableFormalism_WhenValidate_ThenReportsDvParsableFormalism()
    {
        RmValidator.Validate(new DvParsable { Value = "x", Formalism = "text/plain" }).ShouldBeEmpty();
        Issues(new DvParsable { Value = "x", Formalism = " " }).ShouldBe(["/formalism|DV_PARSABLE|formalism|dv_parsable.formalism"]);
    }

    [Fact]
    public void GivenRegistry_WhenLookingForDvParsableSize_ThenItIsNotAnAttributeInRm110()
    {
        // RM 1.1.0 moved DV_ENCAPSULATED.size to DV_MULTIMEDIA; DV_PARSABLE.size is a function of value, so it has no
        // stored value that could be negative.
        RmTypeRegistry.Get("DV_PARSABLE").FindAttribute("size").ShouldBeNull();
    }

    [Fact]
    public void GivenMultimediaWithNegativeSize_WhenValidate_ThenReportsDvMultimediaSize()
    {
        RmValidator.Validate(Multimedia(size: 0, data: [1])).ShouldBeEmpty();
        Issues(Multimedia(size: -1, data: [1])).ShouldBe(["/size|DV_MULTIMEDIA|size|dv_multimedia.size"]);
    }

    [Fact]
    public void GivenMultimediaWithOnlyAUri_WhenValidate_ThenNoIssues()
    {
        RmValidator.Validate(Multimedia(size: 10, uri: new DvUri { Value = "https://example.com/x.png" })).ShouldBeEmpty();
    }

    [Fact]
    public void GivenMultimediaWithNeitherDataNorUri_WhenValidate_ThenReportsAtTheObjectPath()
    {
        var tree = new ItemTree { Name = RmSamples.Text("t"), ArchetypeNodeId = "at0001", Items = [RmSamples.Element(Multimedia(size: 0))] };

        var issue = RmValidator.Validate(tree).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/items[0]/value", "DV_MULTIMEDIA", string.Empty, "DV_MULTIMEDIA must have data or a uri.") { Rule = "dv_multimedia.not_empty" });
    }

    [Theory]
    [InlineData(0, 1.5, 2.5, null)]
    [InlineData(1, 7, 1, null)]
    [InlineData(2, 37.5, 100, null)]
    [InlineData(3, 3, 4, null)]
    [InlineData(4, 7, 3, null)]
    [InlineData(0, 1, 3, 0)]
    [InlineData(0, 1.25, 3, 2)]
    public void GivenValidProportion_WhenValidate_ThenNoIssues(int type, double numerator, double denominator, int? precision)
    {
        RmValidator.Validate(Proportion(type, numerator, denominator, precision)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void GivenProportionWithUnknownKind_WhenValidate_ThenReportsType(int type)
    {
        Issues(Proportion(type, 1, 2)).ShouldBe(["/type|DV_PROPORTION|type|dv_proportion.type"]);
    }

    [Fact]
    public void GivenProportionWithZeroDenominator_WhenValidate_ThenReportsDenominator()
    {
        var issue = RmValidator.Validate(Proportion(0, 1, 0)).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/denominator", "DV_PROPORTION", "denominator", "Attribute 'denominator' of DV_PROPORTION must not be zero.") { Rule = "dv_proportion.denominator" });
    }

    [Fact]
    public void GivenUnitaryProportionWithDenominatorTwo_WhenValidate_ThenReportsUnitary()
    {
        Issues(Proportion(1, 1, 2)).ShouldBe(["/denominator|DV_PROPORTION|denominator|dv_proportion.unitary"]);
    }

    [Fact]
    public void GivenPercentProportionWithDenominatorTen_WhenValidate_ThenReportsPercent()
    {
        Issues(Proportion(2, 1, 10)).ShouldBe(["/denominator|DV_PROPORTION|denominator|dv_proportion.percent"]);
    }

    [Theory]
    [InlineData(3, 1.5, 2, "/numerator")]
    [InlineData(4, 1, 2.5, "/denominator")]
    public void GivenFractionProportionWithNonIntegralPart_WhenValidate_ThenReportsThatPart(int type, double numerator, double denominator, string path)
    {
        Issues(Proportion(type, numerator, denominator)).ShouldBe([$"{path}|DV_PROPORTION|{path[1..]}|dv_proportion.fraction_integral"]);
    }

    [Fact]
    public void GivenPrecisionZeroProportionWithNonIntegralParts_WhenValidate_ThenReportsBothParts()
    {
        Issues(Proportion(0, 1.5, 2.5, precision: 0)).ShouldBe(
        [
            "/numerator|DV_PROPORTION|numerator|dv_proportion.precision_integral",
            "/denominator|DV_PROPORTION|denominator|dv_proportion.precision_integral",
        ]);
    }

    [Fact]
    public void GivenUnitaryProportionWithZeroDenominator_WhenValidate_ThenReportsEachViolatedRuleInCatalogueOrder()
    {
        Issues(Proportion(1, 1, 0)).ShouldBe(
        [
            "/denominator|DV_PROPORTION|denominator|dv_proportion.denominator",
            "/denominator|DV_PROPORTION|denominator|dv_proportion.unitary",
        ]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(3)]
    public void GivenQuantityPrecisionOfAtLeastMinusOne_WhenValidate_ThenNoIssues(int precision)
    {
        RmValidator.Validate(Quantity(precision: precision)).ShouldBeEmpty();
    }

    [Fact]
    public void GivenQuantityPrecisionBelowMinusOne_WhenValidate_ThenReportsDvQuantityPrecision()
    {
        Issues(Quantity(precision: -2)).ShouldBe(["/precision|DV_QUANTITY|precision|dv_quantity.precision"]);
    }

    [Theory]
    [InlineData(5.0, true)]
    [InlineData(100.0, true)]
    [InlineData(150.0, false)]
    [InlineData(0.0, false)]
    public void GivenAmountWithValidAccuracy_WhenValidate_ThenNoIssues(double accuracy, bool isPercent)
    {
        RmValidator.Validate(Quantity(accuracy: accuracy, accuracyIsPercent: isPercent)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(150.0)]
    [InlineData(-1.0)]
    public void GivenPercentAccuracyOutsideZeroToHundred_WhenValidate_ThenReportsDvAmountAccuracy(double accuracy)
    {
        Issues(Quantity(accuracy: accuracy, accuracyIsPercent: true)).ShouldBe(["/accuracy|DV_QUANTITY|accuracy|dv_amount.accuracy"]);
    }

    // Exactly what the canonical JSON writer accepts for a Real in an object-typed slot.
    public static TheoryData<object, bool> WritableAccuracies => new()
    {
        { 5, true },
        { 5L, true },
        { 5.0, true },
        { 100, true },
        { 100L, true },
        { 100.0, true },
        { 0.0, false },
        { 150.0, false },
        { 9_007_199_254_740_992L, false },
        { long.MinValue, false },
        { double.MaxValue, false },
    };

    [Theory]
    [MemberData(nameof(WritableAccuracies))]
    public void GivenAccuracyTheCanonicalWriterAccepts_WhenValidate_ThenNoIssues(object accuracy, bool isPercent)
    {
        var quantity = Quantity();
        quantity.Accuracy = accuracy;
        quantity.AccuracyIsPercent = isPercent;

        RmValidator.Validate(quantity).ShouldBeEmpty();
    }

    // Rejected whatever the percent flag says: no JSON Real (NaN, infinities), not exactly a double (2^53 + 1), or a CLR
    // type the writer refuses in a Real slot (decimal, float, string).
    public static TheoryData<object, bool> UnwritableAccuracies => new()
    {
        { double.NaN, false },
        { double.NaN, true },
        { double.PositiveInfinity, false },
        { double.NegativeInfinity, false },
        { 9_007_199_254_740_993L, false },
        { long.MaxValue, false },
        { 5.0m, false },
        { 5.0m, true },
        { 100.0000000000000000000000001m, true },
        { 5.0f, false },
        { "5", false },
        { "101", true },
    };

    [Theory]
    [MemberData(nameof(UnwritableAccuracies))]
    public void GivenAccuracyTheCanonicalWriterRejects_WhenValidate_ThenReportsDvAmountAccuracy(object accuracy, bool isPercent)
    {
        var quantity = Quantity();
        quantity.Accuracy = accuracy;
        quantity.AccuracyIsPercent = isPercent;

        var issue = RmValidator.Validate(quantity).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/accuracy",
            "DV_QUANTITY",
            "accuracy",
            "Attribute 'accuracy' of DV_QUANTITY must be a finite Real (a double, an int, or a long a double holds exactly), between 0 and 100 when accuracy_is_percent is true.")
        { Rule = "dv_amount.accuracy" });
    }

    [Theory]
    [InlineData(100.00000000000001)]
    [InlineData(-0.000000000000001)]
    public void GivenPercentAccuracyJustOutsideTheRange_WhenValidate_ThenReportsDvAmountAccuracy(double accuracy)
    {
        Issues(Quantity(accuracy: accuracy, accuracyIsPercent: true)).ShouldBe(["/accuracy|DV_QUANTITY|accuracy|dv_amount.accuracy"]);
    }

    [Theory]
    [InlineData(101)]
    [InlineData(-1)]
    public void GivenPercentAccuracyHeldAsAnIntegerOutsideTheRange_WhenValidate_ThenReportsDvAmountAccuracy(int accuracy)
    {
        var quantity = Quantity();
        quantity.Accuracy = accuracy;
        quantity.AccuracyIsPercent = true;

        Issues(quantity).ShouldBe(["/accuracy|DV_QUANTITY|accuracy|dv_amount.accuracy"]);
    }
    [Fact]
    public void GivenZeroAccuracyMarkedAsPercent_WhenValidate_ThenReportsDvAmountAccuracyIsPercent()
    {
        Issues(Quantity(accuracy: 0.0, accuracyIsPercent: true)).ShouldBe(
            ["/accuracy_is_percent|DV_QUANTITY|accuracy_is_percent|dv_amount.accuracy_is_percent"]);
    }

    [Fact]
    public void GivenCountWithPercentAccuracyOverHundred_WhenValidate_ThenTheAmountRuleAppliesToEveryAmount()
    {
        Issues(new DvCount { Magnitude = 3, Accuracy = 101.0, AccuracyIsPercent = true }).ShouldBe(["/accuracy|DV_COUNT|accuracy|dv_amount.accuracy"]);
    }

    [Theory]
    [InlineData("HL7:PIVL")]
    [InlineData("HL7:EIVL")]
    public void GivenPeriodicTimeSpecificationWithAnHl7Formalism_WhenValidate_ThenNoIssues(string formalism)
    {
        RmValidator.Validate(Periodic(formalism)).ShouldBeEmpty();
    }

    [Fact]
    public void GivenPeriodicTimeSpecificationWithGtsFormalism_WhenValidate_ThenReportsTheNestedFormalism()
    {
        var issue = RmValidator.Validate(Periodic("HL7:GTS")).ShouldHaveSingleItem();

        issue.ShouldBe(new RmValidationIssue(
            "/value/formalism",
            "DV_PARSABLE",
            "formalism",
            "Attribute 'formalism' of DV_PARSABLE must be HL7:PIVL or HL7:EIVL in a DV_PERIODIC_TIME_SPECIFICATION.") { Rule = "dv_periodic_time_specification.formalism" });
    }

    [Fact]
    public void GivenPeriodicTimeSpecificationWithGtsFormalismAndMissingText_WhenValidate_ThenIssuesFollowTheParsablesAttributeOrder()
    {
        var periodic = new DvPeriodicTimeSpecification { Value = new DvParsable { Value = null, Formalism = "HL7:GTS" } };

        Issues(periodic).ShouldBe(
        [
            "/value/value|DV_PARSABLE|value|mandatory",
            "/value/formalism|DV_PARSABLE|formalism|dv_periodic_time_specification.formalism",
        ]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenParsableSharedByAPlainElementAndAPeriodicSpecification_WhenValidate_ThenTheFormalismIsReportedInEitherSiblingOrder(bool plainFirst)
    {
        var shared = new DvParsable { Value = "[200004181100;200004181110]/(7 d)@DAY", Formalism = "HL7:GTS" };
        var plain = RmSamples.Element(shared);
        var periodic = RmSamples.Element(new DvPeriodicTimeSpecification { Value = shared });
        var tree = new ItemTree { Name = RmSamples.Text("t"), ArchetypeNodeId = "at0001", Items = plainFirst ? [plain, periodic] : [periodic, plain] };

        var periodicIndex = plainFirst ? 1 : 0;
        Issues(tree).ShouldBe(
            [$"/items[{periodicIndex}]/value/value/formalism|DV_PARSABLE|formalism|dv_periodic_time_specification.formalism"]);
    }

    [Fact]
    public void GivenParsableSharedByTwoPeriodicSpecifications_WhenValidate_ThenEachReferenceIsCheckedAndOrdinaryRulesRunOnce()
    {
        var shared = new DvParsable { Value = null, Formalism = "HL7:GTS" };
        var tree = new ItemTree
        {
            Name = RmSamples.Text("t"),
            ArchetypeNodeId = "at0001",
            Items = [RmSamples.Element(new DvPeriodicTimeSpecification { Value = shared }), RmSamples.Element(new DvPeriodicTimeSpecification { Value = shared })],
        };

        Issues(tree).ShouldBe(
        [
            "/items[0]/value/value/value|DV_PARSABLE|value|mandatory",
            "/items[0]/value/value/formalism|DV_PARSABLE|formalism|dv_periodic_time_specification.formalism",
            "/items[1]/value/value/formalism|DV_PARSABLE|formalism|dv_periodic_time_specification.formalism",
        ]);
    }

    [Fact]
    public void GivenPeriodicTimeSpecificationWithBlankFormalism_WhenValidate_ThenReportsOnlyTheNotEmptyRule()
    {
        Issues(Periodic(" ")).ShouldBe(["/value/formalism|DV_PARSABLE|formalism|dv_parsable.formalism"]);
    }

    [Fact]
    public void GivenInvalidValuesDeepInAComposition_WhenValidate_ThenEachIsReportedAtItsInstancePath()
    {
        var composition = RmSamples.Composition();
        var observation = RmSamples.Observation();
        var tree = (ItemTree)observation.Data!.Events![0].Data!;
        tree.Items = [RmSamples.Element(Proportion(1, 1, 2)), RmSamples.Element(Quantity(precision: -5))];
        composition.Content = [observation];

        Issues(composition).ShouldBe(
        [
            "/content[0]/data/events[0]/data/items[0]/value/denominator|DV_PROPORTION|denominator|dv_proportion.unitary",
            "/content[0]/data/events[0]/data/items[1]/value/precision|DV_QUANTITY|precision|dv_quantity.precision",
        ]);
    }

    private static IEnumerable<string> Issues(object root) =>
        RmValidator.Validate(root).Select(i => $"{i.Path}|{i.RmTypeName}|{i.AttributeName}|{i.Rule}");

    private static DvMultimedia Multimedia(int size, byte[]? data = null, DvUri? uri = null) =>
        new() { MediaType = RmSamples.Code("IANA_media-types", "image/png"), Size = size, Data = data, Uri = uri };

    private static DvProportion Proportion(int type, double numerator, double denominator, int? precision = null) =>
        new() { Type = type, Numerator = numerator, Denominator = denominator, Precision = precision };

    private static DvQuantity Quantity(int? precision = null, double? accuracy = null, bool? accuracyIsPercent = null) =>
        new() { Magnitude = 1.5, Units = "mg", Precision = precision, Accuracy = accuracy, AccuracyIsPercent = accuracyIsPercent };

    private static DvPeriodicTimeSpecification Periodic(string formalism) =>
        new() { Value = new DvParsable { Value = "[200004181100;200004181110]/(7 d)@DAY", Formalism = formalism } };
}
