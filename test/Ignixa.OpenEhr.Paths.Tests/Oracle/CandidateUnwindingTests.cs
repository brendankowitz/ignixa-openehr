// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.ExceptionServices;

namespace Ignixa.OpenEhr.Paths.Tests.Oracle;

/// <summary>
/// The candidate unwinds to its first issue with a private exception. Its message is fixed, so first-chance
/// observers never see the input excerpt that the returned issue keeps, as the legacy parser's does.
/// </summary>
public sealed class CandidateUnwindingTests
{
    [Fact]
    public void GivenIssueWithExcerpt_WhenCandidateUnwinds_ThenExceptionTextIsFixedAndResultKeepsExcerpt()
    {
        const string excerpt = "synthetic_word";
        var text = $"/data[{excerpt}]";
        var thread = Environment.CurrentManagedThreadId;
        var observed = new List<string>();
        void Observe(object? sender, FirstChanceExceptionEventArgs args)
        {
            // Only this test's thread, and only the grammar's own unwinding exception.
            if (Environment.CurrentManagedThreadId == thread && args.Exception.GetType().DeclaringType == typeof(ArchetypePathGrammar))
            {
                observed.Add(args.Exception.Message);
            }
        }

        ArchetypePathParseResult result;
        AppDomain.CurrentDomain.FirstChanceException += Observe;
        try
        {
            result = ArchetypePathGrammar.Parse(text);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Observe;
        }

        var issue = result.Issues.ShouldHaveSingleItem();
        issue.ShouldBe(ArchetypePathParser.Parse(text).Issues.ShouldHaveSingleItem());
        issue.Message.ShouldContain(excerpt);
        observed.ShouldHaveSingleItem().ShouldBe("The archetype path grammar stopped at its first issue.");
    }
}
