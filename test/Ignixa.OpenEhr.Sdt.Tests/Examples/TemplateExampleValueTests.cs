// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;
using static Ignixa.OpenEhr.Sdt.Tests.Examples.ExampleOpt;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// The values an example chooses, each from the template alone: the frozen clock at the pattern's precision and inside the
/// range, the representable number nearest to zero inside a range (an exclusive end stepping inward), the first feasible
/// quantity row on its precision's grid, a listed code with its own label, and synthetic text only where the pattern admits it.
/// </summary>
public class TemplateExampleValueTests
{
    private static readonly string Terms = Term("at0000", "Cluster") + Term("at0001", "First") + Term("at0002", "Second");

    [Theory]
    [InlineData(null, "2026-12-19T02:43:17Z")]
    [InlineData("YYYY-MM-DDTHH:MM:XX", "2026-12-19T02:43Z")]
    [InlineData("yyyy-mm-ddTHH:??:??", "2026-12-19T02:43:17Z")]
    [InlineData("YYYY-MM-DD", "2026-12-19")]
    [InlineData("YYYY-MM-XX", "2026-12")]
    public void GivenADateTimePattern_WhenGenerated_ThenTheFrozenClockIsWrittenAtThePatternsPrecision(string? pattern, string expected)
    {
        SdtReadResult result = Generate(Item("at0001", DateTime(pattern)));

        Value(result).ShouldBe($$"""{"_type":"DV_DATE_TIME","value":"{{expected}}"}""");
    }

    [Theory]
    [InlineData("2020-01-01T00:00:00", true, "2025-01-01T00:00:00", false, "2024-12-31T23:59:59")]
    [InlineData("2020-01-01T00:00:00", true, "2025-01-01T00:00:00", true, "2025-01-01T00:00:00")]
    [InlineData("2030-06-01T10:00:00Z", false, null, false, "2030-06-01T10:00:01Z")]
    [InlineData("2020-01-01T00:00:00Z", true, "2030-01-01T00:00:00Z", true, "2026-12-19T02:43:17Z")]
    public void GivenADateTimeRangeTheClockIsOutside_WhenGenerated_ThenTheNearestEndInsideIsTaken(string? lower, bool lowerIncluded, string? upper, bool upperIncluded, string expected)
    {
        SdtReadResult result = Generate(Item("at0001", DateTime(null, Range("range", lower, lowerIncluded, upper, upperIncluded))));

        Value(result).ShouldBe($$"""{"_type":"DV_DATE_TIME","value":"{{expected}}"}""");
    }

    [Theory]
    [InlineData("-5", true, "5", true, 0)]
    [InlineData("0", false, "10", false, 1)]
    [InlineData("3", true, null, true, 3)]
    [InlineData("-10", true, "-2", false, -3)]
    [InlineData(null, true, "-7", true, -7)]
    public void GivenACountRange_WhenGenerated_ThenItIsTheWholeNumberNearestToZeroInside(string? lower, bool lowerIncluded, string? upper, bool upperIncluded, long expected)
    {
        SdtReadResult result = Generate(Item("at0001", Count(Range("range", lower, lowerIncluded, upper, upperIncluded))));

        Value(result).ShouldBe($$"""{"_type":"DV_COUNT","magnitude":{{expected}}}""");
    }

    [Fact]
    public void GivenAnEmptyCountRange_WhenGenerated_ThenUnsatisfiableConstraint()
    {
        SdtReadResult result = Generate(Item("at0001", Count(Range("range", "4", false, "5", false))));

        result.Refusal().ShouldBe(new SdtIssue("/", "unsatisfiable-constraint", "The template constraint cannot be satisfied.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenQuantityRowsTheFirstOfWhichIsEmpty_WhenGenerated_ThenTheNextRowsNearestValueOnItsPrecisionGridIsTaken()
    {
        string empty = Row("cm", Range("magnitude", "5.0", false, "5.0", false));
        string exclusive = Row("mm", Range("magnitude", "0.1", false, "10.0", true), Range("precision", "2", true, "2", true));

        SdtReadResult result = Generate(Item("at0001", Quantity(empty, exclusive)));

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":0.11,"precision":2,"units":"mm"}""");
        TemplateValid(result);
    }

    [Fact]
    public void GivenANegativeQuantityRangeWithAnExclusiveUpperEnd_WhenGenerated_ThenItStepsOneGridUnitInward()
    {
        SdtReadResult result = Generate(Item("at0001", Quantity(Row("kg", Range("magnitude", "-50.0", true, "-1.5", false), Range("precision", "1", true, "1", true)))));

        Value(result).ShouldBe("""{"_type":"DV_QUANTITY","magnitude":-1.6,"precision":1,"units":"kg"}""");
    }

    [Fact]
    public void GivenAQuantityWithoutUnitRows_WhenGenerated_ThenMissingEvidence()
    {
        SdtReadResult result = Generate(Item("at0001", UnitlessQuantity()));

        result.Refusal().ShouldBe(new SdtIssue("/", "missing-evidence", "No admissible example value is known.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenLocalCodes_WhenGenerated_ThenTheFirstCodeIsTakenWithItsOwnLabelAndTerminology()
    {
        string terms = Terms + Term("at0010", "Low") + Term("at0011", "High");

        SdtReadResult result = Generate(Item("at0001", CodedText("local", "at0010", "at0011")), terms);

        Value(result).ShouldBe("""{"_type":"DV_CODED_TEXT","defining_code":{"_type":"CODE_PHRASE","code_string":"at0010","terminology_id":{"_type":"TERMINOLOGY_ID","value":"local"}},"value":"Low"}""");
    }

    [Fact]
    public void GivenAnExternalCodeListWithoutLabels_WhenGenerated_ThenUnresolvedTermRatherThanAGuessedDisplay()
    {
        SdtReadResult result = Generate(Item("at0001", CodedText("SNOMED-CT", "271649006")));

        result.Refusal().ShouldBe(new SdtIssue("/", "unresolved-term", "Term cannot be resolved.", SdtIssueSeverity.Error));
    }

    [Fact]
    public void GivenAFreeText_WhenGenerated_ThenItIsTheFixedSyntheticText()
    {
        SdtReadResult result = Generate(Item("at0001", Complex("DV_TEXT", string.Empty, lower: 1)));

        Value(result).ShouldBe("""{"_type":"DV_TEXT","value":"Example text"}""");
    }

    [Theory]
    [InlineData("[A-Za-z ]+")]
    [InlineData("Example.*")]
    public void GivenATextPatternTheSyntheticTextMatches_WhenGenerated_ThenTheSyntheticTextIsUsed(string pattern) =>
        Value(Generate(Item("at0001", PatternText(pattern)))).ShouldBe("""{"_type":"DV_TEXT","value":"Example text"}""");

    [Theory]
    [InlineData("[0-9]+")]
    [InlineData("(unclosed")]
    public void GivenATextPatternTheSyntheticTextDoesNotMatch_WhenGenerated_ThenUnsatisfiableConstraint(string pattern) =>
        Generate(Item("at0001", PatternText(pattern))).Refusal().Code.ShouldBe("unsatisfiable-constraint");

    private static SdtReadResult Generate(string item, string? terms = null) =>
        ExampleHarness.Generate(ExampleOpt.Template(Entry(item, terms ?? Terms)));

    /// <summary>The canonical JSON of the first item's value of the content cluster.</summary>
    private static string Value(SdtReadResult result) =>
        Canonical(((Element)((ItemTree)((AdminEntry)result.Example().Content![0]).Data!).Items![0]).Value!);

    private static void TemplateValid(SdtReadResult result)
    {
        result.Example();
        RmValidator.Validate(result.Composition!).ShouldBeEmpty();
    }
}
