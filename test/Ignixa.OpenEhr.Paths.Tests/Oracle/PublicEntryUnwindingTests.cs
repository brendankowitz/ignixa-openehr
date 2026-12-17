// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.ExceptionServices;

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// <see cref="ArchetypePath.Parse"/> runs the grammar, which unwinds to its first issue with a private exception. Its
/// message is fixed, so first-chance observers never see the input excerpt that the returned issue keeps, as the
/// legacy parser's does. The observer also tells the two parity targets apart: the legacy parser unwinds nothing.
/// </summary>
public sealed class PublicEntryUnwindingTests
{
    private const string Excerpt = "synthetic_word";
    private const string Text = $"/data[{Excerpt}]";

    [Fact]
    public void GivenIssueWithExcerpt_WhenPublicEntryUnwinds_ThenExceptionTextIsFixedAndResultKeepsExcerpt()
    {
        var (result, observed) = Observe(() => ArchetypePath.Parse(Text));

        var issue = result.Issues.ShouldHaveSingleItem();
        issue.ShouldBe(ArchetypePathParser.Parse(Text).Issues.ShouldHaveSingleItem());
        issue.Message.ShouldContain(Excerpt);
        observed.ShouldHaveSingleItem().ShouldBe("The archetype path grammar stopped at its first issue.");
    }

    [Fact]
    public void GivenIssue_WhenLegacyParsesDirectly_ThenTheGrammarIsNotInvolved()
    {
        var (result, observed) = Observe(() => ArchetypePathParser.Parse(Text));

        result.Issues.ShouldHaveSingleItem().Message.ShouldContain(Excerpt);
        observed.ShouldBeEmpty();
    }

    private static (ArchetypePathParseResult Result, List<string> Observed) Observe(Func<ArchetypePathParseResult> parse)
    {
        var thread = Environment.CurrentManagedThreadId;
        var observed = new List<string>();
        void Record(object? sender, FirstChanceExceptionEventArgs args)
        {
            // Only this test's thread, and only the grammar's own unwinding exception.
            if (Environment.CurrentManagedThreadId == thread && args.Exception.GetType().DeclaringType == typeof(ArchetypePathGrammar))
            {
                observed.Add(args.Exception.Message);
            }
        }

        AppDomain.CurrentDomain.FirstChanceException += Record;
        try
        {
            return (parse(), observed);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Record;
        }
    }
}
