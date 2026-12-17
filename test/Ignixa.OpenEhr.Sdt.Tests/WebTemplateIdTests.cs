// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

public class WebTemplateIdTests
{
    [Theory]
    [InlineData("Body temperature", "body_temperature")]
    [InlineData("Problem/diagnosis", "problem_diagnosis")]
    [InlineData("Tests (1, 2, 3)", "tests_1_2_3")]
    [InlineData("1st visit", "a1st_visit")]
    [InlineData("Blood Pressure", "blood_pressure")]
    public void GivenSpecTableName_WhenIdGenerated_ThenSpecIdIsReturned(string name, string expected) =>
        WebTemplateIds.FromName(name).ShouldBe(expected);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("(/)")]
    [InlineData("___")]
    public void GivenEmptyOrPunctuationOnlyName_WhenIdGenerated_ThenIdIsReturned(string name) =>
        WebTemplateIds.FromName(name).ShouldBe("id");

    [Theory]
    [InlineData("Größe", "größe")]
    [InlineData("Température du corps", "température_du_corps")]
    [InlineData("体温", "体温")]
    public void GivenNonAsciiLetters_WhenIdGenerated_ThenLettersAreKeptAndLowercased(string name, string expected) =>
        WebTemplateIds.FromName(name).ShouldBe(expected);

    [Fact]
    public void GivenSurrogatePairLetter_WhenIdGenerated_ThenPairIsKeptWhole() =>
        WebTemplateIds.FromName("\U00010400 Deseret").ShouldBe("\U00010428_deseret");

    [Fact]
    public void GivenSurrogatePairSymbol_WhenIdGenerated_ThenSinglePlaceholderIsWritten() =>
        WebTemplateIds.FromName("a\U0001F600b").ShouldBe("a_b");

    [Fact]
    public void GivenLoneSurrogate_WhenIdGenerated_ThenItIsReplaced() =>
        WebTemplateIds.FromName("a\uD800b").ShouldBe("a_b");

    [Fact]
    public void GivenDotsDashesAndUnderscores_WhenIdGenerated_ThenTheyAreKept() =>
        WebTemplateIds.FromName("Systolic-pressure.v1 _x").ShouldBe("systolic-pressure.v1_x");

    [Fact]
    public void GivenNonAsciiDigit_WhenIdGenerated_ThenItIsReplaced() =>
        WebTemplateIds.FromName("a\u0663b").ShouldBe("a_b");

    [Fact]
    public void GivenLeadingDigitAfterTrimming_WhenIdGenerated_ThenPrefixIsAdded() =>
        WebTemplateIds.FromName("  7 days").ShouldBe("a7_days");

    [Fact]
    public void GivenDuplicateIds_WhenMadeUnique_ThenLaterOnesGetNumberedSuffixes() =>
        WebTemplateIds.MakeUnique(["blood_pressure", "blood_pressure", "blood_pressure"])
            .ShouldBe(["blood_pressure", "blood_pressure_1", "blood_pressure_2"]);

    [Fact]
    public void GivenCandidateCollidingWithLaterSibling_WhenMadeUnique_ThenSuffixKeepsIncrementing() =>
        WebTemplateIds.MakeUnique(["a", "a", "a_1", "a"]).ShouldBe(["a", "a_2", "a_1", "a_3"]);

    [Fact]
    public void GivenCandidateCollidingWithEarlierSibling_WhenMadeUnique_ThenSuffixKeepsIncrementing() =>
        WebTemplateIds.MakeUnique(["a_1", "a", "a"]).ShouldBe(["a_1", "a", "a_2"]);

    [Fact]
    public void GivenDistinctIds_WhenMadeUnique_ThenTheyAreUnchanged() =>
        WebTemplateIds.MakeUnique(["a", "b"]).ShouldBe(["a", "b"]);

    [Fact]
    public void GivenNoIds_WhenMadeUnique_ThenResultIsEmpty() =>
        WebTemplateIds.MakeUnique([]).ShouldBeEmpty();
}
