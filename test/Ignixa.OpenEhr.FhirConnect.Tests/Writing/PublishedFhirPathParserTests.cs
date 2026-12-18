// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.FhirPath.Expressions;
using Ignixa.OpenEhr.FhirConnect.Writing;
using IgnixaFhirPathParser = Ignixa.FhirPath.Parser.FhirPathParser;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The contract of the write-path candidate built on the published Ignixa.FhirPath parser: the legacy parser's three
/// entry shapes and positions, fixed positioned wording, no lexical widening, and exactly the approved narrowings.
/// </summary>
public class PublishedFhirPathParserTests
{
    private const string Int32MinimumAt10 =
        "where() compares with the 32-bit minimum integer, whose unsigned magnitude is not a FHIRPath integer literal, at position 10";

    [Fact]
    public void GivenDottedPathWithCastAndFilter_WhenParsing_ThenStepsComeFromTheSourceSpellings()
    {
        var outcome = FhirPathOutcome.Candidate("component.value.ofType(FHIR.Quantity).coding.where(system = 'a\\'b\\u0041').code");

        outcome.Error.ShouldBeNull();
        outcome.Steps.ShouldBe(["component", "value", "ofType(Quantity)", "coding", "where(system='a\\'bA')", "code"]);
    }

    [Fact]
    public void GivenAnchoredSuffixWithLeadingCast_WhenParsingChunks_ThenChunksKeepTheOriginalTextAndOffsets()
    {
        const string Text = "$fhirRoot.as(Reference).identifier.where(system='urn:x').where(use=-01.50).value";

        var outcome = FhirPathOutcome.Candidate(Text, start: 10);

        outcome.Error.ShouldBeNull();
        outcome.Steps.ShouldBe(["ofType(Reference)", "identifier", "where(system='urn:x')", "where(use='-01.50')", "value"]);
        outcome.Chunks.ShouldBe(["<anchor>:as(Reference)", "identifier:identifier.where(system=\\'urn:x\\').where(use=-01.50)", "value:value"]);
        outcome.ShouldBe(FhirPathOutcome.Recorded(Text, start: 10));
    }

    [Fact]
    public void GivenEmptyText_WhenParsing_ThenEveryEntryShapeAcceptsNoSteps()
    {
        PublishedFhirPathParser.TryParse(string.Empty, out var steps, out var error).ShouldBeTrue();
        steps.ShouldBeEmpty();
        error.ShouldBeNull();
        PublishedFhirPathParser.ParseChunks(string.Empty, 0, out var chunkSteps, out var chunkError).ShouldBeEmpty();
        chunkSteps.ShouldBeEmpty();
        chunkError.ShouldBeNull();
        PublishedFhirPathParser.ParsedPrefix(string.Empty).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a.ofType(X).as(Y).b", "an occurrence has more than one ofType()/as() step at position 12", "a", "ofType(X)", "ofType(Y)")]
    [InlineData("where(b='x').c", "where() must follow an element name at position 0", "where(b='x')")]
    [InlineData("a.b.$c", "unsupported construct at position 4", "a", "b")]
    [InlineData("a.b.where(c=1)d", "unsupported construct at position 14", "a", "b", "where(c='1')")]
    public void GivenRefusedPath_WhenTakingTheParsedPrefix_ThenItKeepsTheLegacyCompletedSteps(string text, string error, params string[] prefix)
    {
        var outcome = FhirPathOutcome.Candidate(text);

        outcome.Error.ShouldBe(error);
        outcome.Steps.ShouldBe(prefix);
        outcome.ShouldBe(FhirPathOutcome.Recorded(text) with { Error = error });
    }

    [Theory]
    [InlineData("a.", null, "the path ends with '.' at position 1")]
    [InlineData("a.foo(x)", null, "the function at position 2 is not supported (only ofType, as and where are)")]
    [InlineData("a.where(b='x", null, "the string literal is not terminated at position 10")]
    [InlineData("a.where(b='x\\", null, "the string literal ends inside an escape at position 12")]
    [InlineData("a", 1, "the path ends unexpectedly at position 1")]
    [InlineData("$resource.a.secret(x)", 10, "the function at position 12 is not supported (only ofType, as and where are)")]
    public void GivenLegacyUnpositionedOrEchoingRefusal_WhenParsing_ThenTheFixedWordingCarriesOnlyThePosition(string text, int? start, string error)
    {
        var outcome = FhirPathOutcome.Candidate(text, start);

        outcome.Error.ShouldBe(error);
        outcome.Error!.ShouldNotContain("foo");
        outcome.Error!.ShouldNotContain("secret");
        outcome.ShouldBe(FhirPathOutcome.Recorded(text, start) with { Error = error });
    }

    [Theory]
    [InlineData("a..b")]
    [InlineData("a.where(b='\\q')")]
    [InlineData("a.where(b='\\u12')")]
    [InlineData("a.ofType()")]
    [InlineData("a.as(X Y)")]
    [InlineData("a.where( = 'x')")]
    [InlineData("a.where(b 'x')")]
    [InlineData("a.where(b='x' c)")]
    [InlineData("a.where(b=1.)")]
    [InlineData("a.where(b=1.5.3)")]
    [InlineData("a.ofType(FHIR.)")]
    [InlineData("a.ofType(FHIRx.Quantity)")]
    [InlineData("a.where(b=1\u0663)")]
    [InlineData("a.where(b=1\u066300000000000000000000000000.5)")]
    [InlineData("a.where(b=1.\u0663)")]
    [InlineData("a.where(b=1.5\u0663)")]
    [InlineData("a.where(b=-\u0663)")]
    [InlineData("a.where(b='it''')")]
    [InlineData("a.where(b='''x')")]
    [InlineData("a.where(b.true\u0663='x')")]
    [InlineData("a.as(in\u0663)")]
    [InlineData("a.ofType(FHIR.and\u0663)")]
    public void GivenLegacyPositionedRefusal_WhenParsing_ThenTheCandidateRefusesIdentically(string text)
    {
        var legacy = FhirPathOutcome.Recorded(text);

        legacy.Error.ShouldNotBeNull();
        FhirPathOutcome.Candidate(text).ShouldBe(legacy);
    }

    // Spellings the published grammar reads but the writer dialect must not: each must refuse exactly as the legacy parser.
    [Theory]
    [InlineData("a.`b`")]
    [InlineData("`a`.b")]
    [InlineData("a.ofType(`Quantity`)")]
    [InlineData("a.ofType(FHIR.`Quantity`)")]
    [InlineData("a.where(`b`='x')")]
    [InlineData("a .b")]
    [InlineData("a. b")]
    [InlineData("a.where(b\t='x')")]
    [InlineData("a.where(b=\u00a0'x')")]
    [InlineData("a.where(b='x')\n")]
    [InlineData("a.ofType( Quantity)")]
    [InlineData("a.ofType(FHIR .Quantity)")]
    [InlineData("a.ofType(FHIR. Quantity)")]
    [InlineData("a.where(b . c='x')")]
    [InlineData("_a.b")]
    [InlineData("a._b")]
    [InlineData("a\u00e9.b")]
    [InlineData("\u00e9.b")]
    [InlineData("a.where(b=1L)")]
    [InlineData("a.where(b=+1)")]
    [InlineData("a.where(b=- 1)")]
    [InlineData("a.where(b=--1)")]
    [InlineData("a.where(b=1e5)")]
    [InlineData("a.where(b=.5)")]
    [InlineData("a.where(b=1 'mg')")]
    [InlineData("a.where(b=1 day)")]
    [InlineData("a.where(b=@2020)")]
    [InlineData("a.where(b=true)")]
    [InlineData("a.where(b=\"x\")")]
    [InlineData("a.where(b!=1)")]
    [InlineData("a.where(b=='x')")]
    [InlineData("a.where(b~'x')")]
    [InlineData("a.where(b='x' and c='y')")]
    [InlineData("a.where(b.c()='x')")]
    [InlineData("a.where(%b='x')")]
    [InlineData("a.where($this='x')")]
    [InlineData("a/*c*/.b")]
    [InlineData("a//c")]
    [InlineData("$this.a")]
    [InlineData("%resource.a")]
    [InlineData("a[0]")]
    [InlineData("a | b")]
    [InlineData("a.where(b='x')(")]
    [InlineData("a.ofType(X)(")]
    [InlineData("a.where(b='x').ofType(Y)garbage")]
    [InlineData("a.where(b=\u0663)")]
    [InlineData("a.\u0663")]
    [InlineData("a.b#c")]
    [InlineData("a.where(b='it''s')")]
    [InlineData("a.ofType(X.Y)")]
    [InlineData("a.ofType(FHIR.X.Y)")]
    [InlineData("a.ofType(X())")]
    [InlineData("a.ofType('X')")]
    [InlineData("a.as(FHIR.X.Y)")]
    public void GivenSpellingThePublishedGrammarWidens_WhenParsing_ThenTheCandidateRefusesItAsTheLegacyParserDoes(string text)
    {
        var legacy = FhirPathOutcome.Recorded(text);

        legacy.Error.ShouldNotBeNull();
        FhirPathOutcome.Candidate(text).ShouldBe(legacy);
    }

    [Theory]
    [InlineData("in.is.as.contains")]
    [InlineData("a.where(in.contains='x').where(is=1).as")]
    [InlineData("a.where.ofType.as(FHIR)")]
    [InlineData("a.as(FHIR.FHIR).FHIR")]
    [InlineData("a.where(b='\\'\\\"\\`\\\\\\/\\f\\n\\r\\t\\uABCD\\u00e9')")]
    [InlineData("a.where(b='\U0001F600 raw \u00e9 \n x \u0001 \" `')")]
    [InlineData("a.where(  b.c  =  'x'  )")]
    [InlineData("a.where(b=2147483647).where(c=-2147483647).where(d=007)")]
    [InlineData("a.where(b=79228162514264337593543950335.0).where(c=0.00000000000000000000000000000001)")]
    [InlineData("andx.orx.true_x.div1.modulo.falsey.FHIRx")]
    [InlineData("a.where(b='').where(c=0).where(d=-0.0)")]
    public void GivenSpellingBothDialectsAccept_WhenParsing_ThenTheCandidateMatchesTheLegacyParser(string text)
    {
        var legacy = FhirPathOutcome.Recorded(text);

        legacy.Error.ShouldBeNull();
        FhirPathOutcome.Candidate(text).ShouldBe(legacy);
    }

    // The candidate relies on the published tokenizer to validate string escapes, which holds only because its escape
    // set is exactly the legacy one; this pins that for every printable ASCII escape and the \u forms.
    [Fact]
    public void GivenEveryEscapeSpelling_WhenParsing_ThenTheCandidateMatchesTheLegacyParser()
    {
        var escapes = Enumerable.Range(' ', '~' - ' ' + 1).Select(code => $"\\{(char)code}")
            .Concat(["\\u", "\\u0", "\\u00", "\\u004", "\\u0041", "\\u00e9", "\\uABCD", "\\u12G4", "\\U0041", "\\u+041", "\\u 041"]);

        foreach (var escape in escapes)
        {
            foreach (var text in new[] { $"a.where(b='{escape}')", $"a.where(b='x{escape}y').c" })
            {
                FhirPathOutcome.Candidate(text).ShouldBe(FhirPathOutcome.Recorded(text), text);
            }
        }
    }

    // Names are checked left to right, so a reserved name before the 65th where() name is refused at its own position.
    [Fact]
    public void GivenReservedNameBeforeTheWhereBound_WhenParsing_ThenTheReservedNameIsRefusedFirst()
    {
        var text = $"a.where(b.and.{string.Join(".", Enumerable.Repeat("b", 70))}='x')";

        var outcome = FhirPathOutcome.Candidate(text);

        outcome.Error.ShouldBe("the name at position 10 is a reserved FHIRPath keyword");
        outcome.Steps.ShouldBe(["a"]);
    }

    // The approved narrowings: the legacy parser accepts each, the published parser refuses (or misreads) it, and the
    // candidate refuses it with a fixed, positioned message before calling upstream.
    [Theory]
    [InlineData("a.where(b=2147483648)", "where() compares with an integer outside the 32-bit range at position 10")]
    [InlineData("a.where(b=-2147483649)", "where() compares with an integer outside the 32-bit range at position 10")]
    [InlineData("a.where(b=-02147483649)", "where() compares with an integer outside the 32-bit range at position 10")]
    [InlineData("a.where(b=02147483648)", "where() compares with an integer outside the 32-bit range at position 10")]
    [InlineData("a.where(b=-2147483648)", Int32MinimumAt10)]
    [InlineData("a.where(b=-02147483648)", Int32MinimumAt10)]
    [InlineData("a.where(b=-0002147483648)", Int32MinimumAt10)]
    [InlineData("a.where(b=99999999999999999999999999999999)", "where() compares with an integer outside the 32-bit range at position 10")]
    [InlineData("a.where(b=100000000000000000000000000000.5)", "where() compares with a decimal outside the supported range at position 10")]
    [InlineData("a.where(b=-100000000000000000000000000000.5)", "where() compares with a decimal outside the supported range at position 10")]
    [InlineData("a.and.b", "the name at position 2 is a reserved FHIRPath keyword")]
    [InlineData("a.or", "the name at position 2 is a reserved FHIRPath keyword")]
    [InlineData("xor.a", "the name at position 0 is a reserved FHIRPath keyword")]
    [InlineData("a.implies", "the name at position 2 is a reserved FHIRPath keyword")]
    [InlineData("a.div", "the name at position 2 is a reserved FHIRPath keyword")]
    [InlineData("a.mod", "the name at position 2 is a reserved FHIRPath keyword")]
    [InlineData("true", "the name at position 0 is a reserved FHIRPath keyword")]
    [InlineData("true.a", "the name at position 0 is a reserved FHIRPath keyword")]
    [InlineData("a.false", "the name at position 2 is a reserved FHIRPath keyword")]
    [InlineData("a.where(b.div='x')", "the name at position 10 is a reserved FHIRPath keyword")]
    [InlineData("a.where(true='x')", "the name at position 8 is a reserved FHIRPath keyword")]
    [InlineData("a.ofType(as)", "the name at position 9 is a reserved FHIRPath keyword")]
    [InlineData("a.as(in)", "the name at position 5 is a reserved FHIRPath keyword")]
    [InlineData("a.ofType(contains)", "the name at position 9 is a reserved FHIRPath keyword")]
    [InlineData("a.ofType(is)", "the name at position 9 is a reserved FHIRPath keyword")]
    [InlineData("a.ofType(and)", "the name at position 9 is a reserved FHIRPath keyword")]
    [InlineData("a.ofType(FHIR.true)", "the name at position 14 is a reserved FHIRPath keyword")]
    [InlineData("a.ofType(FHIR.as)", "the name at position 14 is a reserved FHIRPath keyword")]
    [InlineData("a.where(b='\\uD83D\\uDE00')", "where() compares with a string that escapes a UTF-16 surrogate pair at position 11")]
    [InlineData("a.where(b='x\\uDBFF\\uDFFF\\uD800')", "where() compares with a string that escapes a UTF-16 surrogate pair at position 12")]
    [InlineData("a.where(b='x\\udc00')", "where() compares with a string that escapes a lone UTF-16 surrogate at position 12")]
    [InlineData("a.where(b='\\uD800')", "where() compares with a string that escapes a lone UTF-16 surrogate at position 11")]
    [InlineData("a.where(b='\\uD83Dx\\uDE00')", "where() compares with a string that escapes a lone UTF-16 surrogate at position 11")]
    [InlineData("a.where(b='\\uDE00\\uD83D')", "where() compares with a string that escapes a lone UTF-16 surrogate at position 11")]
    [InlineData("a.where(b='\\uD83D\\uD83D\\uDE00')", "where() compares with a string that escapes a lone UTF-16 surrogate at position 11")]
    public void GivenApprovedNarrowing_WhenParsing_ThenTheCandidateRefusesWithThePinnedMessage(string text, string error)
    {
        var legacy = FhirPathOutcome.Recorded(text);
        var candidate = FhirPathOutcome.Candidate(text);

        legacy.Error.ShouldBeNull();
        candidate.Error.ShouldBe(error);
        candidate.Steps.Count.ShouldBeLessThan(legacy.Steps.Count);
        legacy.Steps.Take(candidate.Steps.Count).ShouldBe(candidate.Steps);
    }

    // A token the published tokenizer reads past the dialect (here a name running into an Arabic-Indic digit) is cut to
    // the dialect's name; the cut spelling, not the longer token's kind, decides that the element name is reserved.
    [Theory]
    [InlineData("or\u0663", 0, 2)]
    [InlineData("a.div\u0663.b", 2, 5)]
    public void GivenReservedElementNameCutFromALongerToken_WhenParsing_ThenItIsRefusedBeforeTheLegacyRefusal(string text, int reserved, int legacyPosition)
    {
        var legacy = FhirPathOutcome.Recorded(text);
        var candidate = FhirPathOutcome.Candidate(text);

        legacy.Error.ShouldBe($"unsupported construct at position {legacyPosition}");
        candidate.Error.ShouldBe($"the name at position {reserved} is a reserved FHIRPath keyword");
        legacy.Steps.Take(candidate.Steps.Count).ShouldBe(candidate.Steps);
        candidate.Steps.Count.ShouldBe(legacy.Steps.Count - 1);
    }

    // S5: every reserved spelling in every position the dialect reads a name. The operator keywords and the boolean
    // literals are refused everywhere; as/is/in/contains only as a type name, because the published grammar reads them
    // as ordinary names in element and where() positions.
    public static TheoryData<string, string?> ReservedNameMatrix()
    {
        var data = new TheoryData<string, string?>();
        foreach (var name in new[] { "and", "or", "xor", "implies", "div", "mod", "true", "false", "as", "is", "in", "contains" })
        {
            var operatorOrLiteral = name is not ("as" or "is" or "in" or "contains");
            data.Add(name, operatorOrLiteral ? Reserved(0) : null);
            data.Add($"a.{name}", operatorOrLiteral ? Reserved(2) : null);
            data.Add($"{name}.a", operatorOrLiteral ? Reserved(0) : null);
            data.Add($"a.where({name}='x')", operatorOrLiteral ? Reserved(8) : null);
            data.Add($"a.where(b.{name}='x')", operatorOrLiteral ? Reserved(10) : null);
            data.Add($"a.where(b.c.{name}=1)", operatorOrLiteral ? Reserved(12) : null);
            data.Add($"a.ofType({name})", Reserved(9));
            data.Add($"a.ofType(FHIR.{name})", Reserved(14));
            data.Add($"a.as({name})", Reserved(5));
            data.Add($"a.as(FHIR.{name})", Reserved(10));
        }

        return data;

        static string Reserved(int position) => $"the name at position {position} is a reserved FHIRPath keyword";
    }

    [Theory]
    [MemberData(nameof(ReservedNameMatrix))]
    public void GivenReservedSpellingInEveryNamePosition_WhenParsing_ThenOnlyTheGrammarReservedPositionsAreRefused(string text, string? error)
    {
        var legacy = FhirPathOutcome.Recorded(text);
        var candidate = FhirPathOutcome.Candidate(text);

        legacy.Error.ShouldBeNull();
        if (error is null)
        {
            candidate.ShouldBe(legacy);
            return;
        }

        candidate.Error.ShouldBe(error);
        candidate.Steps.ShouldBe(legacy.Steps.Take(candidate.Steps.Count));
        candidate.Steps.Count.ShouldBeLessThan(legacy.Steps.Count);
    }

    [Fact]
    public void GivenReservedNameAfterCompletedSteps_WhenTakingTheParsedPrefix_ThenOnlyTheStepsBeforeItRemain()
    {
        PublishedFhirPathParser.ParsedPrefix("meta.security.and.code").Select(FhirPathOutcome.Describe).ShouldBe(["meta", "security"]);
        FhirPathOutcome.Recorded("meta.security.and.code").Steps.ShouldBe(["meta", "security", "and", "code"]);
    }

    // Oracle facts: the published parser itself refuses (or does not read as a name) each approved narrowing's step.
    [Theory]
    [InlineData("where(b=2147483648)")]
    [InlineData("where(b=-2147483648)")]
    [InlineData("where(b=-02147483648)")]
    [InlineData("where(b=100000000000000000000000000000.5)")]
    [InlineData("and")]
    [InlineData("a.and")]
    [InlineData("where(b.div='x')")]
    [InlineData("ofType(as)")]
    [InlineData("ofType(in)")]
    [InlineData("ofType(FHIR.true)")]
    [InlineData("where(b='\\uD83D\\uDE00')")]
    [InlineData("where(b='x\\udc00')")]
    [InlineData("where(b='\\uD800')")]
    [InlineData("ofType(FHIR.contains)")]
    [InlineData("as(FHIR.is)")]
    [InlineData("where(b.true='x')")]
    public void GivenApprovedNarrowingStep_WhenThePublishedParserReadsIt_ThenItRefuses(string step)
    {
        Invariant(() => new IgnixaFhirPathParser(preserveTrivia: false).TryParse(step, out _, out _)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void GivenRootBoolean_WhenThePublishedParserReadsIt_ThenItIsAConstantNotAName(string step)
    {
        Invariant(() => new IgnixaFhirPathParser(preserveTrivia: false).TryParse(step, out var tree, out _) ? tree : null)
            .ShouldBeOfType<ConstantExpression>();
    }

    [Theory]
    [InlineData("as")]
    [InlineData("is")]
    [InlineData("in")]
    [InlineData("contains")]
    public void GivenContextualKeyword_WhenThePublishedParserReadsItAsAStep_ThenItIsAPropertyName(string step)
    {
        var tree = Invariant(() => new IgnixaFhirPathParser(preserveTrivia: false).TryParse(step, out var parsed, out _) ? parsed : null);

        tree.ShouldBeOfType<PropertyAccessExpression>().PropertyName.ShouldBe(step);
    }

    // Parse-time rule (e): a where() path is capped at 64 names, refused at the 65th, independent of the writer. The cap
    // bounds the one published parse of the step (a dotted path is a nested Child chain upstream); the writer's
    // remaining depth budget is a separate, later rule and governs paths within the cap.
    [Fact]
    public void GivenWherePathAtTheBound_WhenParsing_ThenTheCandidateMatchesTheLegacyParser()
    {
        var text = $"a.where({string.Join('.', Enumerable.Repeat("n", PublishedFhirPathParser.MaxWherePathNames))}='x')";

        FhirPathOutcome.Candidate(text).ShouldBe(FhirPathOutcome.Recorded(text));
        FhirPathOutcome.Candidate(text).Error.ShouldBeNull();
    }

    [Theory]
    [InlineData(65)]
    [InlineData(100_000)]
    public void GivenWherePathPastTheBound_WhenParsing_ThenItIsRefusedAtTheFirstExcessName(int names)
    {
        var text = $"a.where({string.Join('.', Enumerable.Repeat("n", names))}='x').b";

        var outcome = FhirPathOutcome.Candidate(text);

        outcome.Error.ShouldBe("where() has more than 64 names in its path at position 136");
        outcome.Steps.ShouldBe(["a"]);
    }

    [Fact]
    public void GivenFiveThousandElementPath_WhenParsing_ThenEveryStepAndChunkMatchesTheLegacyParser()
    {
        var names = Enumerable.Range(0, 5000).Select(index => $"e{index}").ToArray();
        var text = $"$resource.{string.Join('.', names)}";

        var outcome = FhirPathOutcome.Candidate(text, start: 10);

        outcome.Error.ShouldBeNull();
        outcome.Steps.ShouldBe(names);
        outcome.Chunks!.Count.ShouldBe(5000);
        outcome.ShouldBe(new FhirPathOutcome(10, null, names, [.. names.Select(name => $"{name}:{name}")]), "the legacy outcome: one step and one chunk per name");
        FhirPathOutcome.Candidate(text[10..] + ".").ShouldBe(new FhirPathOutcome(null, $"the path ends with '.' at position {text.Length - 10}", names, null), "the legacy steps, with the message positioned");
    }

    [Fact]
    public void GivenGermanCulture_WhenParsingNumericFilters_ThenLexemesAreExactAndTheCultureIsRestored()
    {
        var german = CultureInfo.GetCultureInfo("de-DE");
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = german;
        try
        {
            var accepted = FhirPathOutcome.Candidate("a.where(b=1.50).where(c=-0.250).where(d=-01).where(e=1000)");
            CultureInfo.CurrentCulture.ShouldBeSameAs(german);
            var refused = FhirPathOutcome.Candidate("a.where(b=1.5).where(c=100000000000000000000000000000.5)");
            CultureInfo.CurrentCulture.ShouldBeSameAs(german);

            accepted.Error.ShouldBeNull();
            accepted.Steps.ShouldBe(["a", "where(b='1.50')", "where(c='-0.250')", "where(d='-01')", "where(e='1000')"]);
            refused.Error.ShouldBe("where() compares with a decimal outside the supported range at position 23");
            refused.Steps.ShouldBe(["a", "where(b='1.5')"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void GivenAWarmedThread_WhenParsingSingleSteps_ThenGrammarConstructionDoesNotDominateAllocations()
    {
        const int iterations = 256;
        // On published 0.6.108 this is ~10 KiB warmed versus ~224 KiB when rebuilding the grammars.
        const int bytesPerParse = 16 * 1024;
        const string text = "active";
        for (var index = 0; index < iterations; index++)
        {
            PublishedFhirPathParser.TryParse(text, out _, out _).ShouldBeTrue();
        }

        var accepted = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < iterations; index++)
        {
            if (PublishedFhirPathParser.TryParse(text, out _, out _))
            {
                accepted++;
            }
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        accepted.ShouldBe(iterations);
        allocated.ShouldBeLessThan((long)iterations * bytesPerParse, $"{allocated / iterations} bytes per warmed parse");
    }

    [Fact]
    public void GivenConcurrentCalls_WhenParsing_ThenEachMatchesTheLegacyParser()
    {
        var texts = Enumerable.Range(0, 64)
            .Select(index => $"a{index}.where(b='{index}').ofType(T{index}).c.where(d={index}.5){(index % 3 == 0 ? ".and" : string.Empty)}")
            .ToArray();
        var outcomes = new FhirPathOutcome[texts.Length];

        Parallel.For(0, texts.Length, index => outcomes[index] = FhirPathOutcome.Candidate(texts[index]));

        for (var index = 0; index < texts.Length; index++)
        {
            var legacy = FhirPathOutcome.Recorded(texts[index]);
            if (index % 3 == 0)
            {
                outcomes[index].Error.ShouldBe($"the name at position {texts[index].Length - 3} is a reserved FHIRPath keyword");
            }
            else
            {
                outcomes[index].ShouldBe(legacy);
            }
        }
    }

    private static T Invariant<T>(Func<T> work)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            return work();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
