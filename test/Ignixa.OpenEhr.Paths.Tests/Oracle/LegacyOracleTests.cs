// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// Pins the legacy hand-written parser to <see cref="LegacyPathStructures"/>, and the fixtures to the vectors they
/// were generated from: the oracle any replacement parser is compared with.
/// </summary>
public sealed class LegacyOracleTests
{
    private static readonly Func<string, ArchetypePathParseResult> Legacy = ArchetypePathParser.Parse;

    [Fact]
    public void GivenFixtures_WhenKeysCompared_ThenTheyAreExactlyTheVectorsTheyWereGeneratedFrom()
    {
        var names = PathVectors.Named.Select(vector => vector.Name).ToList();
        names.Distinct(StringComparer.Ordinal).Count().ShouldBe(names.Count);
        LegacyPathStructures.Named.Keys.ShouldBe(names, ignoreOrder: true);
        LegacyPathStructures.Callers.Keys.ShouldBe(PathVectors.Callers, ignoreOrder: true);
        LegacyPathStructures.Templates.Keys.ShouldBe(
            TemplatePathCorpus.Load(OracleCheck.TemplateDirectory).Select(entry => entry.Template), ignoreOrder: true);
        LegacyPathStructures.Templates.Count.ShouldBe(32);
    }

    [Fact]
    public void GivenNamedVectors_WhenParsedByLegacy_ThenStructuresMatchFixtures() =>
        OracleCheck.NamedMismatches(Legacy).ShouldBeEmpty();

    [Fact]
    public void GivenCallerShapes_WhenParsedByLegacy_ThenStructuresMatchFixtures() =>
        OracleCheck.CallerMismatches(Legacy).ShouldBeEmpty();

    [Fact]
    public void GivenTemplateCorpus_WhenParsedByLegacy_ThenStructuresMatchFixtures() =>
        OracleCheck.TemplateMismatches(Legacy).ShouldBeEmpty();

    [Fact]
    public void GivenPublicEntry_WhenParsed_ThenItIsStillTheLegacyParser()
    {
        OracleCheck.NamedMismatches(ArchetypePath.Parse).ShouldBeEmpty();
        OracleCheck.CallerMismatches(ArchetypePath.Parse).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSuccessfulParse_WhenTextRead_ThenItIsTheInputInstance() =>
        OracleCheck.TextIdentityMismatches(PathVectors.Named.Select(vector => vector.Text).Concat(PathVectors.Callers), Legacy)
            .ShouldBeEmpty();

    [Fact]
    public void GivenTemplateCorpus_WhenLoaded_ThenEveryTemplateContributesPathsTheLegacyParserAccepts()
    {
        var corpus = TemplatePathCorpus.Load(OracleCheck.TemplateDirectory).ToList();
        corpus.ShouldAllBe(entry => entry.Paths.Count > 0);
        corpus.SelectMany(entry => entry.Paths).Where(path => !Legacy(path).IsSuccess).ShouldBeEmpty();
    }

    [Fact]
    public void GivenBoundVectors_WhenMeasured_ThenTheyStraddleTheLengthCap()
    {
        foreach (var (name, text) in PathVectors.Named.Where(vector => vector.Name.StartsWith("bounds/max", StringComparison.Ordinal)))
        {
            text.Length.ShouldBe(name.StartsWith("bounds/max+1-", StringComparison.Ordinal) ? ArchetypePath.MaxLength + 1 : ArchetypePath.MaxLength, name);
        }
    }

    // Issues compare as whole records (kind, ordinal message, span).
    // DiagnosticField.Excerpt keeps a field of at most 128 code units and cuts a longer one to its first 125 and "...".
    [Theory]
    [InlineData(127, 127, "")]
    [InlineData(128, 128, "")]
    [InlineData(129, 125, "...")]
    [InlineData(4089, 125, "...")]
    public void GivenLongWord_WhenParsedByLegacy_ThenExcerptIsClipped(int length, int kept, string ellipsis)
    {
        Legacy("/data[" + new string('x', length) + "]").Issues.ShouldHaveSingleItem().ShouldBe(new ArchetypePathIssue(
            ArchetypePathIssueKind.Syntax,
            $"'{new string('x', kept)}{ellipsis}' is not a node id, an archetype id, name/value='...' or a position.",
            new ArchetypePathSpan(6, length)));
    }

    [Theory]
    [InlineData(128, 128, "")]
    [InlineData(129, 125, "...")]
    public void GivenLongNameValueOperator_WhenParsedByLegacy_ThenExcerptIsClipped(int length, int kept, string ellipsis)
    {
        Legacy("/data[name/value" + new string('!', length) + "'x']").Issues.ShouldHaveSingleItem().ShouldBe(new ArchetypePathIssue(
            ArchetypePathIssueKind.Unsupported,
            $"'{new string('!', kept)}{ellipsis}' is not supported; name/value supports only '='.",
            new ArchetypePathSpan(16, length)));
    }

    // Words and operators are ASCII, so a surrogate pair never straddles an excerpt's cut: the word ends before it.
    [Theory]
    [InlineData(124)]
    [InlineData(125)]
    [InlineData(127)]
    public void GivenWordBeforeSurrogatePair_WhenParsedByLegacy_ThenExcerptHoldsOnlyTheWord(int length)
    {
        Legacy("/data[" + new string('x', length) + "\uD83D\uDE00]").Issues.ShouldHaveSingleItem().ShouldBe(new ArchetypePathIssue(
            ArchetypePathIssueKind.Syntax,
            $"'{new string('x', length)}' is not a node id, an archetype id, name/value='...' or a position.",
            new ArchetypePathSpan(6, length)));
    }

    // An unexpected character is quoted alone, so a lone or paired surrogate contributes exactly one code unit. Not a
    // theory: xUnit serializes theory data as UTF-8, which replaces lone surrogates.
    [Fact]
    public void GivenSurrogateWhereTokenExpected_WhenParsedByLegacy_ThenMessageQuotesOneCodeUnit()
    {
        (string Text, ArchetypePathIssue Issue)[] cases =
        [
            ("/a[\uD83D\uDE00]", new(ArchetypePathIssueKind.Syntax, "Expected a predicate but found '\uD83D'.", new(3, 1))),
            ("/a[\uDE00]", new(ArchetypePathIssueKind.Syntax, "Expected a predicate but found '\uDE00'.", new(3, 1))),
            ("/\uD83D", new(ArchetypePathIssueKind.Syntax, "Expected an attribute name but found '\uD83D'.", new(1, 1))),
        ];

        // Record equality compares the message ordinally, lone surrogates included.
        cases.Where(row => Legacy(row.Text).Issues.SingleOrDefault() != row.Issue)
            .Select(row => ArchetypePathStructure.Quote(row.Text)).ShouldBeEmpty();
    }
}