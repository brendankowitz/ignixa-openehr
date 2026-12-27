// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Reflection;
using Ignixa.FhirPath.Parser;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Superpower.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// The candidate tokenizes its text once and, when the tokenizer refuses it, once more up to the reported offset; a
/// tokenizer result that cannot happen fails loudly instead of silently dropping the completed prefix.
/// </summary>
public class PublishedFhirPathTokenizationTests
{
    private const string Text = "meta.security.code";

    [Theory]
    [InlineData("$", "resource./* gap */\"meta\".tag", "")]
    [InlineData("$", " \t resource.meta.tag", "")]
    [InlineData("$", "/* gap */FHIRROOT.meta.tag", "")]
    [InlineData(" /* lead */ $", "resource./* gap */\"meta\".tag", " /* lead */ ")]
    [InlineData("", " /* gap */ meta.tag", " /* gap */ meta.tag")]
    public void GivenARefusedTargetWithABadTail_WhenResolving_ThenItTokenizesOnceWithOneRecoveryAndOnceToClassifyTheRefusal(string lead, string prefix, string recovered)
    {
        var path = lead + prefix + "#bad";
        var session = new WriterSession();
        var writer = session.Create("Observation");
        session.Write(writer, writer.Root, "status", "final");
        List<string> inputs = [];

        // Wrap the actual per-thread published tokenizer caches, without exposing a writer configuration hook.
        var dialect = typeof(PublishedFhirPathParser).GetField("_publishedTokenizer", BindingFlags.Static | BindingFlags.NonPublic)!;
        var significant = typeof(PublishedFhirPathParser).GetField("_significantTokenizer", BindingFlags.Static | BindingFlags.NonPublic)!;
        var previousDialect = dialect.GetValue(null);
        var previousSignificant = significant.GetValue(null);
        try
        {
            dialect.SetValue(null, Count(FhirPathTokenizer.CreateWithTrivia().TryTokenize));
            significant.SetValue(null, Count(FhirPathTokenizer.Create().TryTokenize));

            writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();
        }
        finally
        {
            dialect.SetValue(null, previousDialect);
            significant.SetValue(null, previousSignificant);
        }

        session.Issues.Select(issue => (issue.Code, issue.FhirPath)).ShouldBe(
        [
            (FhirConnectIssueCodes.FhirPath, "Observation." + path),
            (FhirConnectIssueCodes.ResourceWithheld, "Observation." + path),
        ]);
        session.Issues[0].Message.ShouldBe("mapping 'test': unsupported construct at position 0");
        writer.Build().ShouldBeNull();
        inputs.ShouldBe([path, recovered, path]);

        Func<string, Result<TokenList<FhirPathTokenKind>>> Count(Func<string, Result<TokenList<FhirPathTokenKind>>> tokenize) => source =>
        {
            inputs.Add(source);
            return tokenize(source);
        };
    }

    [Fact]
    public void GivenTokenizerThatRefusesEveryText_WhenParsing_ThenItStopsAfterOneRecoveryWithAFixedFailure()
    {
        var calls = 0;

        var thrown = Should.Throw<UnreachableException>(() => Parse(Text, source =>
        {
            calls++;
            return Refused(source, source.Length - 1);
        }));

        calls.ShouldBe(2);
        thrown.Message.ShouldBe("The published tokenizer refused the text before the offset it reported.");
        thrown.Message.ShouldNotContain(Text);
    }

    [Fact]
    public void GivenTokenizerFailureWithoutAPosition_WhenParsing_ThenItFailsWithoutRetrying()
    {
        var calls = 0;

        var thrown = Should.Throw<UnreachableException>(() => Parse(Text, _ =>
        {
            calls++;
            return Result.Empty<TokenList<FhirPathTokenKind>>(TextSpan.None, "upstream diagnostic: " + Text);
        }));

        calls.ShouldBe(1);
        thrown.Message.ShouldBe("The published tokenizer refused the text without an offset inside it.");
        thrown.InnerException.ShouldBeNull();
    }

    [Fact]
    public void GivenTokenizerFailureAtTheEnd_WhenParsing_ThenItFailsWithoutRetrying()
    {
        var calls = 0;

        var thrown = Should.Throw<UnreachableException>(() => Parse(Text, source =>
        {
            calls++;
            return Refused(source, source.Length);
        }));

        calls.ShouldBe(1);
        thrown.Message.ShouldBe("The published tokenizer refused the text without an offset inside it.");
        thrown.Message.ShouldNotContain(Text);
    }

    [Theory]
    [InlineData("meta.security.code#x", 0)]
    [InlineData("meta.security.where(code='\\q')", 0)]
    [InlineData("meta.security.where(code='x\\u12')", 0)]
    [InlineData("$fhirRoot.meta.security.code#x", 10)]
    public void GivenRecoverableBadTail_WhenParsing_ThenItTokenizesAtMostTwiceAndKeepsTheCompletedSecuritySteps(string text, int start)
    {
        var calls = 0;
        var tokenizer = FhirPathTokenizer.CreateWithTrivia();
        var legacy = FhirPathOutcome.Recorded(text, start);

        var chunks = Parse(text, source =>
        {
            calls++;
            return tokenizer.TryTokenize(source);
        }, start, out var steps, out var error);

        calls.ShouldBe(2);
        chunks.ShouldBeNull();
        error.ShouldBe(legacy.Error);
        FhirPathOutcome.Describe(steps).ShouldBe(legacy.Steps);
        FhirPathOutcome.Describe(steps).Take(2).ShouldBe(["meta", "security"]);
    }

    [Fact]
    public void GivenAcceptedPath_WhenParsing_ThenItTokenizesOnce()
    {
        var calls = 0;
        var tokenizer = FhirPathTokenizer.CreateWithTrivia();

        Parse(Text, source =>
        {
            calls++;
            return tokenizer.TryTokenize(source);
        }).ShouldNotBeNull();

        calls.ShouldBe(1);
    }

    [Theory]
    [InlineData("a.ofType(FHIR.string)", 6)] // string -> strin
    [InlineData("a.where(code.value=7)", 4)] // code -> cod
    [InlineData("a.where(code=12)", 6)] // 12 -> 1
    [InlineData("a.where(code=  -12)", 6)] // The minus token starts one space too early.
    public void GivenTokensThatDisagreeWithThePublishedAst_WhenParsing_ThenTheAdapterFailsWithoutExposingTheStep(string text, int tokenIndex)
    {
        var tokenizer = FhirPathTokenizer.CreateWithTrivia();

        var thrown = Should.Throw<UnreachableException>(() => Parse(text, source =>
        {
            var original = tokenizer.TryTokenize(source);
            var tokens = original.Value.ToArray();
            var left = tokens[tokenIndex];
            var right = tokens[tokenIndex + 1];
            var offset = right.Span.Position.Absolute - 1;
            var earlier = new Position(offset, 1, offset + 1);
            tokens[tokenIndex] = new Token<FhirPathTokenKind>(left.Kind, new TextSpan(source, left.Span.Position, left.Span.Length - 1));
            tokens[tokenIndex + 1] = new Token<FhirPathTokenKind>(right.Kind, new TextSpan(source, earlier, right.Span.Length + 1));
            return Result.Value(new TokenList<FhirPathTokenKind>(tokens), original.Location, original.Remainder);
        }));

        thrown.Message.ShouldBe("the published FHIRPath parser does not read the matched step at position 2 as its shape");
        thrown.InnerException.ShouldBeNull();
    }

    private static IReadOnlyList<FhirPathChunk>? Parse(string text, Func<string, Result<TokenList<FhirPathTokenKind>>> tokenize) =>
        Parse(text, tokenize, 0, out _, out _);

    private static IReadOnlyList<FhirPathChunk>? Parse(
        string text,
        Func<string, Result<TokenList<FhirPathTokenKind>>> tokenize,
        int start,
        out IReadOnlyList<PathStep> steps,
        out string? error) =>
        PublishedFhirPathParser.ParseChunks(text, start, tokenize, out steps, out error);

    private static Result<TokenList<FhirPathTokenKind>> Refused(string source, int offset) =>
        Result.Empty<TokenList<FhirPathTokenKind>>(new TextSpan(source, new Position(offset, 1, offset + 1), source.Length - offset));
}
