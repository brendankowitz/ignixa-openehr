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

    [Theory]
    [InlineData("e\u0301t\u00e9", "e\u0301t\u00e9")] // Mn: a combining acute accent is kept
    [InlineData("a\u0903b", "a\u0903b")] // Mc: a spacing combining mark is kept
    [InlineData("a\u2167b", "a\u2177b")] // Nl: a letter number (Roman numeral eight) is kept and lowercased
    [InlineData("a\u20DDb", "a_b")] // Me: an enclosing mark is replaced
    [InlineData("a\u00A9b", "a_b")] // So: a symbol (copyright sign) is replaced
    [InlineData("a\u20AC1", "a_1")] // Sc: a currency sign is replaced
    public void GivenMarksNumbersAndSymbols_WhenIdGenerated_ThenAlphabeticApproximationKeepsLettersNumbersAndCombiningMarksOnly(string name, string expected) =>
        WebTemplateIds.FromName(name).ShouldBe(expected);

    [Theory]
    [InlineData("\u01C5x", "\u01C6x")] // Lt: a titlecase letter is kept and lowercased
    [InlineData("\u00C4rzte \u00D6l \u03A3", "\u00E4rzte_\u00F6l_\u03C3")] // uppercase non-ASCII letters are lowercased
    public void GivenTitlecaseAndUppercaseNonAsciiLetters_WhenIdGenerated_ThenTheyAreLowercasedInvariantly(string name, string expected) =>
        WebTemplateIds.FromName(name).ShouldBe(expected);

    [Theory]
    [InlineData(".hidden", ".hidden")]
    [InlineData("-negative", "-negative")]
    [InlineData("_.x", ".x")]
    [InlineData("-", "-")]
    public void GivenIdStartingWithDotOrDash_WhenIdGenerated_ThenItIsKeptAndGetsNoPrefix(string name, string expected) =>
        WebTemplateIds.FromName(name).ShouldBe(expected);

    [Fact]
    public void GivenLeadingDigitAfterTrimming_WhenIdGenerated_ThenPrefixIsAdded() =>
        WebTemplateIds.FromName("  7 days").ShouldBe("a7_days");

    [Fact]
    public void GivenDuplicateIds_WhenMadeUnique_ThenLaterOnesGetNumberedSuffixes() =>
        MakeUnique(["blood_pressure", "blood_pressure", "blood_pressure"])
            .ShouldBe(["blood_pressure", "blood_pressure_1", "blood_pressure_2"]);

    [Fact]
    public void GivenCandidateCollidingWithLaterSibling_WhenMadeUnique_ThenSuffixKeepsIncrementing() =>
        MakeUnique(["a", "a", "a_1", "a"]).ShouldBe(["a", "a_2", "a_1", "a_3"]);

    [Fact]
    public void GivenCandidateCollidingWithEarlierSibling_WhenMadeUnique_ThenSuffixKeepsIncrementing() =>
        MakeUnique(["a_1", "a", "a"]).ShouldBe(["a_1", "a", "a_2"]);

    [Fact]
    public void GivenDistinctIds_WhenMadeUnique_ThenTheyAreUnchanged() =>
        MakeUnique(["a", "b"]).ShouldBe(["a", "b"]);

    [Fact]
    public void GivenNoIds_WhenMadeUnique_ThenResultIsEmpty() =>
        MakeUnique([]).ShouldBeEmpty();

    private static string[] MakeUnique(string[] ids) =>
        WebTemplateIds.MakeUnique(ids, OptFixtures.Context(OptFixtures.Parse(OptXml.Template(OptXml.Element("at0001")))), string.Empty);
}
