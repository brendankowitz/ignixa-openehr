// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Sdt;

/// <summary>
/// M1-F29: <see cref="SdtSettings"/> is the validated, immutable snapshot of the operator's
/// <see cref="SdtOptions.TerminologyRows"/>; every refusal names the row index and the rule, never a configured value.
/// </summary>
public sealed class SdtSettingsTests
{
    private const string Marker = "Zq7Secret";

    [Fact]
    public void GivenNoOptionsSet_WhenSnapshotted_ThenThereAreNoRows()
    {
        var settings = new SdtSettings(new SdtOptions());

        settings.TerminologyRows.IsDefault.ShouldBeFalse();
        settings.TerminologyRows.ShouldBeEmpty();
    }

    [Fact]
    public void GivenRowsOfEveryGroup_WhenSnapshotted_ThenTheyAreKeptInConfigurationOrder()
    {
        SdtOptions options = Options(
            Row("participation mode", "en", "193", "not specified"),
            Row("setting", "en", "238", "other care"),
            Row("composition category", "en", "433", "event"),
            Row("instruction states", "en", "245", "active"),
            Row("participation mode", "de", "193", "nicht angegeben"));

        ImmutableArray<SdtTerminologyRow> rows = new SdtSettings(options).TerminologyRows;

        rows.ShouldBe(
        [
            new SdtTerminologyRow("participation mode", "en", "193", "not specified"),
            new SdtTerminologyRow("setting", "en", "238", "other care"),
            new SdtTerminologyRow("composition category", "en", "433", "event"),
            new SdtTerminologyRow("instruction states", "en", "245", "active"),
            new SdtTerminologyRow("participation mode", "de", "193", "nicht angegeben"),
        ]);
    }

    [Fact]
    public void GivenASnapshot_WhenTheOptionsChangeAfterwards_ThenTheSnapshotKeepsTheRowsItWasTakenWith()
    {
        SdtOptions options = Options(Row("setting", "en", "238", "other care"));
        var settings = new SdtSettings(options);

        options.TerminologyRows[0].Display = "changed";
        options.TerminologyRows.Add(Row("setting", "en", "227", "emergency care"));

        settings.TerminologyRows.ShouldBe([new SdtTerminologyRow("setting", "en", "238", "other care")]);
    }

    [Fact]
    public void GivenTheSameDisplayAndCodeInDifferentLanguagesAndGroups_WhenSnapshotted_ThenItIsAccepted()
    {
        SdtOptions options = Options(
            Row("participation mode", "en", "193", "not specified"),
            Row("participation mode", "de", "193", "not specified"),
            Row("setting", "en", "238", "not specified"));

        new SdtSettings(options).TerminologyRows.Length.ShouldBe(3);
    }

    [Fact]
    public void GivenRowsAtEveryLimit_WhenSnapshotted_ThenTheyAreAccepted()
    {
        SdtOptions options = Options(
            Row("setting", new string('l', 16), new string('c', 64), new string('d', 512)));

        new SdtSettings(options).TerminologyRows.Length.ShouldBe(1);
    }

    [Fact]
    public void GivenExactlyTheMostRows_WhenSnapshotted_ThenTheyAreAccepted()
    {
        SdtOptions options = new();
        for (int i = 0; i < 4096; i++)
        {
            options.TerminologyRows.Add(Row("setting", "en", $"c{i}", $"d{i}"));
        }

        new SdtSettings(options).TerminologyRows.Length.ShouldBe(4096);
    }

    [Fact]
    public void GivenOneRowTooMany_WhenSnapshotted_ThenOnlyTheCountIsRefused()
    {
        SdtOptions options = new();
        for (int i = 0; i < 4097; i++)
        {
            options.TerminologyRows.Add(Row("bad group", "en", $"c{i}", $"d{i}"));
        }

        Failures(options).ShouldBe(["TerminologyRows: more than 4096 rows are configured."]);
    }

    [Fact]
    public void GivenRowsTotallingExactlyOneMebibyte_WhenValidated_ThenTheyAreAccepted()
    {
        SdtOptions options = TotalOf(SdtOptionsValidator.MaxTotalUtf8Bytes);

        Failures(options).ShouldBeEmpty();
    }

    [Fact]
    public void GivenRowsTotallingOneByteOverOneMebibyte_WhenValidated_ThenTheTotalIsRefused()
    {
        SdtOptions options = TotalOf(SdtOptionsValidator.MaxTotalUtf8Bytes + 1);

        Failures(options).ShouldBe(["TerminologyRows: the rows total more than 1048576 bytes of UTF-8."]);
    }

    [Fact]
    public void GivenAnOverBudgetListWhoseRowsAreAlsoInvalid_WhenValidated_ThenOnlyTheByteRuleIsReportedAndNoRowIsChecked()
    {
        // Every row is invalid on its own (unknown group, blank code, control character in the language) and repeats the
        // one before; were rows validated before the byte total, each would add failures of its own.
        SdtOptions options = new();
        for (int i = 0; i < 3000; i++)
        {
            options.TerminologyRows.Add(Row("bad group", "e\tn", " ", new string('d', 400)));
        }

        options.TerminologyRows.Add(null!);

        Failures(options).ShouldBe(["TerminologyRows: the rows total more than 1048576 bytes of UTF-8."]);
    }

    [Fact]
    public void GivenMultibyteTextWithinTheCharacterLimits_WhenTotalled_ThenBytesNotCharactersCount()
    {
        // 700 rows of 512 characters each, 509 of them three bytes: 358,400 display characters, about 1.08 million bytes.
        SdtOptions options = new();
        for (int i = 0; i < 700; i++)
        {
            options.TerminologyRows.Add(Row("setting", "en", $"c{i:D3}", $"{i:D3}" + new string('€', 509)));
        }

        Failures(options).ShouldBe(["TerminologyRows: the rows total more than 1048576 bytes of UTF-8."]);
    }

    [Theory]
    [InlineData(nameof(SdtTerminologyRowOptions.Display))]
    [InlineData(nameof(SdtTerminologyRowOptions.Code))]
    [InlineData(nameof(SdtTerminologyRowOptions.Language))]
    [InlineData(nameof(SdtTerminologyRowOptions.Group))]
    public void GivenOneHugeFieldOnTheFirstRow_WhenValidated_ThenItIsRefusedOnTheByteRuleAlone(string field)
    {
        // 50 million characters: a field this size exceeds the whole budget on its length alone, so it is refused as soon as
        // it is met, whichever field it is and whatever rows follow.
        SdtTerminologyRowOptions huge = Row("setting", "en", "c0", "d0");
        string text = new('h', 50_000_000);
        typeof(SdtTerminologyRowOptions).GetProperty(field)!.SetValue(huge, text);
        SdtOptions options = Options(huge, Row("setting", "en", "c1", "d1"), Row("bad group", "en", "c2", "d2"));

        Failures(options).ShouldBe(["TerminologyRows: the rows total more than 1048576 bytes of UTF-8."]);
    }

    [Fact]
    public void GivenAFieldLongerThanTheRemainingBudget_WhenItsBytesAreCounted_ThenTheCountStopsJustOverTheBudgetWithoutScanningIt()
    {
        // Ten euro signs are 30 bytes; with 5 left the answer is only "over", one past the budget, not the true 30.
        SdtOptionsValidator.Utf8BytesWithin(new string('€', 10), remaining: 5).ShouldBe(6);
        SdtOptionsValidator.Utf8BytesWithin(new string('x', 50_000_000), remaining: 1024).ShouldBe(1025);
    }

    [Theory]
    [InlineData(null, 100, 0)]
    [InlineData("", 100, 0)]
    [InlineData("abc", 3, 3)]
    [InlineData("a€", 100, 4)]
    [InlineData("€€€", 3, 9)]
    [InlineData("😀", 2, 4)]
    public void GivenAFieldNoLongerThanTheRemainingBudget_WhenItsBytesAreCounted_ThenTheExactUtf8CountIsReturned(string? text, long remaining, long expected)
    {
        SdtOptionsValidator.Utf8BytesWithin(text, remaining).ShouldBe(expected);
    }

    [Fact]
    public void GivenARemainingBudgetOfNothing_WhenAnyTextIsCounted_ThenItIsOverTheBudget()
    {
        SdtOptionsValidator.Utf8BytesWithin("a", remaining: 0).ShouldBe(1);
        SdtOptionsValidator.Utf8BytesWithin(string.Empty, remaining: 0).ShouldBe(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("participation")]
    [InlineData("Setting")]
    [InlineData("setting ")]
    [InlineData("composition  category")]
    public void GivenAGroupOutsideTheFourAllowed_WhenValidated_ThenItIsRefusedWithoutQuotingIt(string? group)
    {
        SdtOptions options = Options(Row(group, "en", "238", "other care"));

        IReadOnlyList<string> failures = Failures(options);

        failures.ShouldBe(
        [
            group is null
                ? "TerminologyRows[0].Group: the group is not set."
                : "TerminologyRows[0].Group: the group is not one of participation mode, setting, composition category, instruction states.",
        ]);
    }

    [Theory]
    [InlineData(nameof(SdtTerminologyRowOptions.Language), null, "language is blank")]
    [InlineData(nameof(SdtTerminologyRowOptions.Language), "", "language is blank")]
    [InlineData(nameof(SdtTerminologyRowOptions.Language), "  ", "language is blank")]
    [InlineData(nameof(SdtTerminologyRowOptions.Language), "abcdefghijklmnopq", "language is longer than 16 characters")]
    [InlineData(nameof(SdtTerminologyRowOptions.Language), " en", "language has leading or trailing whitespace")]
    [InlineData(nameof(SdtTerminologyRowOptions.Language), "en\u00A0", "language has leading or trailing whitespace")]
    [InlineData(nameof(SdtTerminologyRowOptions.Language), "e\nn", "language has a control character")]
    [InlineData(nameof(SdtTerminologyRowOptions.Code), null, "code is blank")]
    [InlineData(nameof(SdtTerminologyRowOptions.Code), "\t", "code is blank")]
    [InlineData(nameof(SdtTerminologyRowOptions.Code), "0123456789012345678901234567890123456789012345678901234567890123x", "code is longer than 64 characters")]
    [InlineData(nameof(SdtTerminologyRowOptions.Code), "238\n", "code has leading or trailing whitespace")]
    [InlineData(nameof(SdtTerminologyRowOptions.Code), "2\u00003", "code has a control character")]
    [InlineData(nameof(SdtTerminologyRowOptions.Display), null, "display is blank")]
    [InlineData(nameof(SdtTerminologyRowOptions.Display), "", "display is blank")]
    [InlineData(nameof(SdtTerminologyRowOptions.Display), " other care", "display has leading or trailing whitespace")]
    [InlineData(nameof(SdtTerminologyRowOptions.Display), "other care ", "display has leading or trailing whitespace")]
    [InlineData(nameof(SdtTerminologyRowOptions.Display), "other\u007Fcare", "display has a control character")]
    [InlineData(nameof(SdtTerminologyRowOptions.Display), "other\u0085care", "display has a control character")]
    public void GivenAFieldThatBreaksARule_WhenValidated_ThenOnlyThatFieldIsRefusedWithoutQuotingIt(string field, string? value, string rule)
    {
        SdtTerminologyRowOptions row = Row("setting", "en", "238", "other care");
        switch (field)
        {
            case nameof(SdtTerminologyRowOptions.Language):
                row.Language = value;
                break;
            case nameof(SdtTerminologyRowOptions.Code):
                row.Code = value;
                break;
            default:
                row.Display = value;
                break;
        }

        IReadOnlyList<string> failures = Failures(Options(Row("setting", "en", "227", "emergency care"), row));

        failures.ShouldBe([$"TerminologyRows[1].{field}: the {rule}."]);
    }

    [Fact]
    public void GivenADisplayOfFiveHundredAndTwelveCharactersAndOneMore_WhenValidated_ThenOnlyTheLongerIsRefused()
    {
        IReadOnlyList<string> failures = Failures(Options(
            Row("setting", "en", "238", new string('d', 512)),
            Row("setting", "en", "227", new string('d', 513))));

        failures.ShouldBe(["TerminologyRows[1].Display: the display is longer than 512 characters."]);
    }

    [Fact]
    public void GivenARowThatIsNotSet_WhenValidated_ThenItIsRefusedByItsIndex()
    {
        SdtOptions options = new();
        options.TerminologyRows.Add(Row("setting", "en", "238", "other care"));
        options.TerminologyRows.Add(null!);

        Failures(options).ShouldBe(["TerminologyRows[1]: the row is not set."]);
    }

    [Fact]
    public void GivenARowRepeatedExactly_WhenValidated_ThenTheRepeatIsRefusedAsADuplicate()
    {
        IReadOnlyList<string> failures = Failures(Options(
            Row("setting", "en", "238", "other care"),
            Row("setting", "en", "227", "emergency care"),
            Row("setting", "en", "238", "other care")));

        failures.ShouldBe(["TerminologyRows[2]: the row repeats TerminologyRows[0]."]);
    }

    [Fact]
    public void GivenTwoCodesWithOneDisplayInAGroupAndLanguage_WhenValidated_ThenTheSecondIsRefusedAsAmbiguous()
    {
        IReadOnlyList<string> failures = Failures(Options(
            Row("setting", "en", "238", "other care"),
            Row("setting", "en", "227", "other care")));

        failures.ShouldBe(
        [
            "TerminologyRows[1].Display: the display is already used for another code in the same group and language by TerminologyRows[0] (ambiguous display lookup).",
        ]);
    }

    [Fact]
    public void GivenTwoDisplaysForOneCodeInAGroupAndLanguage_WhenValidated_ThenTheSecondIsRefusedAsAConflictingRubric()
    {
        IReadOnlyList<string> failures = Failures(Options(
            Row("setting", "en", "238", "other care"),
            Row("setting", "en", "238", "another care")));

        failures.ShouldBe(
        [
            "TerminologyRows[1].Display: the group, code and language already have another display in TerminologyRows[0] (conflicting rubric).",
        ]);
    }

    [Fact]
    public void GivenOneCodeInTwoGroups_WhenValidated_ThenTheSecondIsRefusedEvenInAnotherLanguage()
    {
        IReadOnlyList<string> failures = Failures(Options(
            Row("setting", "en", "238", "other care"),
            Row("composition category", "de", "238", "anderes")));

        failures.ShouldBe(["TerminologyRows[1].Code: the code is already used in another group by TerminologyRows[0]."]);
    }

    [Fact]
    public void GivenSeveralFailuresAcrossRows_WhenValidated_ThenEveryOneIsReportedInRowOrderWithoutQuotingAValue()
    {
        SdtOptions options = Options(
            Row("setting", "en", "238", Marker),
            Row(Marker, "en", "227", "emergency care"),
            Row("setting", Marker + " ", "228", "primary medical care"),
            Row("setting", "en", "238", Marker),
            Row("setting", "en", "229", Marker),
            Row("composition category", "en", "238", "event"));

        IReadOnlyList<string> failures = Failures(options);

        failures.ShouldBe(
        [
            "TerminologyRows[1].Group: the group is not one of participation mode, setting, composition category, instruction states.",
            "TerminologyRows[2].Language: the language has leading or trailing whitespace.",
            "TerminologyRows[3]: the row repeats TerminologyRows[0].",
            "TerminologyRows[4].Display: the display is already used for another code in the same group and language by TerminologyRows[0] (ambiguous display lookup).",
            "TerminologyRows[5].Code: the code is already used in another group by TerminologyRows[0].",
        ]);
        string.Concat(failures).ShouldNotContain(Marker);
    }

    [Fact]
    public void GivenARowThatIsInvalid_WhenOthersAreChecked_ThenItDoesNotCauseConsistencyFailures()
    {
        IReadOnlyList<string> failures = Failures(Options(
            Row("setting", "en", "238", "other care"),
            Row("setting", "en", "238", " padded")));

        failures.ShouldBe(["TerminologyRows[1].Display: the display has leading or trailing whitespace."]);
    }

    [Fact]
    public void GivenInvalidOptions_WhenSnapshotted_ThenItThrowsListingEveryFailureWithoutQuotingAValue()
    {
        SdtOptions options = Options(Row("bad " + Marker, "en", "238", "other care"), Row("setting", "en", "227", ""));

        InvalidOperationException error = Should.Throw<InvalidOperationException>(() => new SdtSettings(options));

        error.Message.ShouldBe(
            "The Sdt options are invalid:" + Environment.NewLine
            + "TerminologyRows[0].Group: the group is not one of participation mode, setting, composition category, instruction states."
            + Environment.NewLine
            + "TerminologyRows[1].Display: the display is blank.");
        error.Message.ShouldNotContain(Marker);
    }

    [Fact]
    public void GivenNoOptions_WhenValidated_ThenItIsAProgrammerError()
    {
        Should.Throw<ArgumentNullException>(() => SdtOptionsValidator.Validate(null!));
        Should.Throw<ArgumentNullException>(() => new SdtSettings(null!));
    }

    private static IReadOnlyList<string> Failures(SdtOptions options) => SdtOptionsValidator.Validate(options);

    private static SdtOptions Options(params SdtTerminologyRowOptions[] rows)
    {
        SdtOptions options = new();
        foreach (SdtTerminologyRowOptions row in rows)
        {
            options.TerminologyRows.Add(row);
        }

        return options;
    }

    private static SdtTerminologyRowOptions Row(string? group, string? language, string? code, string? display) =>
        new() { Group = group, Language = language, Code = code, Display = display };

    // Valid, consistent ASCII rows that total exactly `bytes` UTF-8 bytes: full rows of 526 bytes (group 7, language 2,
    // code 5, display 512), then one row (code of 5, so 14 fixed bytes) for the rest.
    private static SdtOptions TotalOf(int bytes)
    {
        const int fullRow = 526;
        const int fixedBytes = 14;
        SdtOptions options = new();
        int full = bytes / fullRow;
        for (int i = 0; i < full; i++)
        {
            options.TerminologyRows.Add(Row("setting", "en", $"c{i:D4}", $"{i:D4}" + new string('d', 508)));
        }

        int rest = bytes % fullRow;
        rest.ShouldBeGreaterThan(fixedBytes);
        options.TerminologyRows.Add(Row("setting", "en", "clast", new string('x', rest - fixedBytes)));
        return options;
    }
}
