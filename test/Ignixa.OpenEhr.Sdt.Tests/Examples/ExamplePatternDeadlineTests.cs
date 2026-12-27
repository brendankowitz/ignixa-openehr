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
/// M1-23 §3, blind intervals: a text pattern is compiled twice (alone, then wrapped as a whole-string match) and then
/// matched, three opaque calls a poll cannot interrupt. Each is polled immediately before it starts, on the first use of
/// a pattern and on every later use of its cached matcher, so an operation that expires during one never starts the next.
/// The scripted clock reads the generator's counts of the steps started, so it expires exactly as a step has run.
/// </summary>
public class ExamplePatternDeadlineTests
{
    private static readonly WebTemplate Template =
        ExampleOpt.Template(Entry(Item("at0001", PatternText("Example text")), Term("at0000", "Entry") + Term("at0001", "Text")));

    private static WebTemplateNode TextNode =>
        Template.Tree.SelfAndDescendants().Single(node => node.Kind == WebTemplateNodeKind.ElementValue && node.RmType == "DV_TEXT");

    [Fact]
    public void GivenTheOperationExpiringDuringTheFirstCompilation_WhenThePatternIsFirstUsed_ThenNeitherTheSecondCompilationNorTheMatchStarts()
    {
        ExampleValues? values = null;
        values = Values(new ScriptedClock(_ => values?.PatternCompilations >= 1 ? ScriptedClock.Limit : 0));

        Should.Throw<SdtRefusalException>(() => values.Choose(TextNode, group: null)).Issue.Code.ShouldBe("work-limit");

        (values.PatternCompilations, values.PatternMatches).ShouldBe((1, 0));
    }

    [Fact]
    public void GivenTheOperationExpiringDuringTheSecondCompilation_WhenThePatternIsFirstUsed_ThenTheMatchDoesNotStart()
    {
        ExampleValues? values = null;
        values = Values(new ScriptedClock(_ => values?.PatternCompilations >= 2 ? ScriptedClock.Limit : 0));

        Should.Throw<SdtRefusalException>(() => values.Choose(TextNode, group: null)).Issue.Code.ShouldBe("work-limit");

        (values.PatternCompilations, values.PatternMatches).ShouldBe((2, 0));
    }

    [Fact]
    public void GivenTheOperationExpiredBeforeACachedPatternIsUsedAgain_WhenItIsUsed_ThenItIsNeitherCompiledNorMatched()
    {
        var expired = false;
        ExampleValues values = Values(new ScriptedClock(_ => expired ? ScriptedClock.Limit : 0));
        values.Choose(TextNode, group: null);
        (values.PatternCompilations, values.PatternMatches).ShouldBe((2, 1));

        expired = true;
        Should.Throw<SdtRefusalException>(() => values.Choose(TextNode, group: null)).Issue.Code.ShouldBe("work-limit");

        (values.PatternCompilations, values.PatternMatches).ShouldBe((2, 1));
    }

    private static ExampleValues Values(ScriptedClock clock)
    {
        var ledger = new SdtLedger(new SdtFormatOptions { WorkClock = clock });
        return new ExampleValues(ledger, new ExampleTerms(ledger, "en", "en"), new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc));
    }
}
