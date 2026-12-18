// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Parsing;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// Drives the per-nesting-level stack check through the grammar's injected check. The real runtime check is never
/// exhausted or probed: the injected check only throws the exception the runtime check would throw.
/// </summary>
public class StackLimitTests
{
    private const string Prefix = "SELECT c FROM COMPOSITION c WHERE ";

    [Fact]
    public void GivenStackCheckRefusesTheFirstNestingLevel_WhenParsed_ThenOneFixedLimitExceededAtThatToken()
    {
        const string Text = Prefix + "(c/a = 1)";
        int calls = 0;

        AqlParseResult result = AqlGrammar.Parse(Text, () =>
        {
            calls++;
            throw new InsufficientExecutionStackException();
        });

        result.Query.ShouldBeNull();
        AqlIssue issue = result.Issues.ShouldHaveSingleItem();
        issue.Kind.ShouldBe(AqlIssueKind.LimitExceeded);
        issue.Message.ShouldBe("Nesting exceeds the available stack.");
        issue.Position.ShouldBe(new AqlPosition(1, Prefix.Length + 1));
        calls.ShouldBe(1);
    }

    [Fact]
    public void GivenStackCheckAllowsEveryLevel_WhenParsed_ThenItIsCalledOncePerNestingLevel()
    {
        int calls = 0;

        AqlParseResult result = AqlGrammar.Parse(Prefix + "((c/a = 1))", () => calls++);

        result.IsSuccess.ShouldBeTrue();
        calls.ShouldBe(2);
    }
}
