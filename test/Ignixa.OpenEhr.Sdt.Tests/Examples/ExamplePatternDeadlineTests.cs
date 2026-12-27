// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Examples;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using static Ignixa.OpenEhr.Sdt.Tests.Examples.ExampleOpt;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Examples;

/// <summary>
/// The shared matcher's cache lookup/construction and match are separately metered. These tests use only benign
/// patterns and deterministic clocks, regardless of whether another test has warmed the cache.
/// </summary>
public class ExamplePatternDeadlineTests
{
    [Theory]
    [InlineData(4096, true)]
    [InlineData(4097, false)]
    public void GivenAnOtherwiseMatchingPattern_WhenGenerated_ThenTextIsSynthesizedOnlyWithinTheUtf16Cap(int length, bool admitted)
    {
        const string prefix = "(?x)Example[ ]text";
        string pattern = prefix + new string(' ', length - prefix.Length - 4) + "(?:)";
        WebTemplate template = ExampleOpt.Template(Entry(Item("at0001", PatternText(pattern)), Term("at0000", "Entry") + Term("at0001", "Text")));

        SdtReadResult result = ExampleHarness.Generate(template);
        result.IsSuccess.ShouldBe(admitted);
        if (!admitted)
        {
            result.Refusal().Code.ShouldBe("unsatisfiable-constraint");
        }
    }

    [Fact]
    public void GivenTheMatcherSpendsItsAllowanceBeforeTheFormatDeadline_WhenGenerated_ThenTheFixedWorkRefusalIsReturned()
    {
        var clock = new ScriptedClock(read => read * TimeSpan.FromSeconds(5).Ticks);
        SdtFormatOptions options = ExampleHarness.Options(options: new SdtFormatOptions
        {
            WorkClock = clock,
            MaxElapsedTime = TimeSpan.FromHours(1),
        });

        ExampleHarness.Generate(Template, options).Refusal()
            .ShouldBe(new SdtIssue("/", "work-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
    }

    private static readonly WebTemplate Template =
        ExampleOpt.Template(Entry(Item("at0001", PatternText("Example text")), Term("at0000", "Entry") + Term("at0001", "Text")));

    private static WebTemplateNode TextNode =>
        Template.Tree.SelfAndDescendants().Single(node => node.Kind == WebTemplateNodeKind.ElementValue && node.RmType == "DV_TEXT");

    [Fact]
    public void GivenTheFormatDeadlineExpiresDuringCacheAccess_WhenChoosingText_ThenNoMatchStarts()
    {
        // Start, first charge, check entry, cache start, cache end. Only 2 ticks of the pattern allowance pass.
        var clock = new ScriptedClock(read => read switch { < 4 => 0, 4 => ScriptedClock.Limit - 2, _ => ScriptedClock.Limit });
        ExampleValues values = Values(clock);

        Should.Throw<SdtRefusalException>(() => values.Choose(TextNode, group: null)).Issue.Code.ShouldBe("work-limit");
        clock.Reads.ShouldBe(5);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenEitherTokenCanceledDuringTheMatch_WhenChoosingText_ThenTheOriginalTokenIsThrown(bool cancelOperation)
    {
        using var operation = new CancellationTokenSource();
        using var options = new CancellationTokenSource();
        CancellationTokenSource canceled = cancelOperation ? operation : options;
        var clock = new ScriptedClock(read =>
        {
            if (read == 7)
            {
                canceled.Cancel();
            }

            return read == 7 ? ScriptedClock.Limit : 0;
        });
        ExampleValues values = Values(clock, options.Token, operation.Token);

        Should.Throw<OperationCanceledException>(() => values.Choose(TextNode, group: null)).CancellationToken.ShouldBe(canceled.Token);
        clock.Reads.ShouldBe(7);
    }

    [Fact]
    public void GivenTheOperationExpiredBeforeACachedPatternIsUsedAgain_WhenItIsUsed_ThenItIsNeitherCompiledNorMatched()
    {
        var expired = false;
        var clock = new ScriptedClock(_ => expired ? ScriptedClock.Limit : 0);
        ExampleValues values = Values(clock);
        values.Choose(TextNode, group: null);
        int reads = clock.Reads;

        expired = true;
        Should.Throw<SdtRefusalException>(() => values.Choose(TextNode, group: null)).Issue.Code.ShouldBe("work-limit");

        clock.Reads.ShouldBe(reads + 1);
    }

    private static ExampleValues Values(ScriptedClock clock, CancellationToken optionsToken = default, CancellationToken operationToken = default)
    {
        var ledger = new SdtLedger(new SdtFormatOptions { WorkClock = clock, CancellationToken = optionsToken }, operationToken);
        return new ExampleValues(ledger, new ExampleTerms(ledger, "en", "en"), new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc));
    }
}
