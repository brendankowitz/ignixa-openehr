// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.Paths.Tests;

public sealed class ArchetypePathGrammarTests(ITestOutputHelper output)
{
    [Fact]
    public void GivenWarmParser_WhenParsingShortPaths_ThenAllocationsStayWithinBudget()
    {
        const string text = "/data";
        const int iterations = 1024;
        ArchetypePathParseResult result = ArchetypePath.Parse(text);
        for (var i = 0; i < iterations; i++)
        {
            result = ArchetypePath.Parse(text);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < iterations; i++)
        {
            result = ArchetypePath.Parse(text);
        }

        var bytesPerParse = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)iterations;
        result.IsSuccess.ShouldBeTrue();
        output.WriteLine($"Warm allocation: {bytesPerParse:F1} bytes/parse");
        // Release x64: 4,376 B before caching, 1,664 B after. Leave headroom for runtime variation.
        bytesPerParse.ShouldBeLessThan(2500);
    }

    [Fact]
    public void GivenDistinctSources_WhenParsingInParallel_ThenPathsAndIssuesUseTheirOwnInput()
    {
        Parallel.For(0, 256, new ParallelOptions { MaxDegreeOfParallelism = 8 }, index =>
        {
            var suffix = index.ToString(CultureInfo.InvariantCulture);
            var attribute = "items" + suffix;
            var nodeId = "at" + suffix;
            var valid = $"/{attribute}[{nodeId},'name\\'{suffix}'][2]";
            var path = ArchetypePath.Parse(valid).Path.ShouldNotBeNull();
            path.Text.ShouldBeSameAs(valid);
            var segment = path.Segments.ShouldHaveSingleItem();
            segment.Attribute.ShouldBe(attribute);
            segment.NodeId.ShouldNotBeNull().Value.ShouldBe(nodeId);
            segment.Name.ShouldNotBeNull().Value.ShouldBe("name'" + suffix);
            segment.Position.ShouldNotBeNull().Value.ShouldBe(2);

            var root = new string('/', 1);
            ArchetypePath.Parse(root).Path.ShouldNotBeNull().Text.ShouldBeSameAs(root);

            var word = "unknown" + suffix;
            AssertSyntaxIssue($"/{attribute}[{word}]", new ArchetypePathSpan(attribute.Length + 2, word.Length),
                $"'{word}' is not a node id, an archetype id, name/value='...' or a position.");

            var padding = new string(' ', index % 17) + "\r\n\t";
            var missingEqual = $"/{attribute}[name/value{padding}";
            AssertSyntaxIssue(missingEqual, new ArchetypePathSpan(missingEqual.Length, 0), "Expected '=' after name/value.");

            var missingQuote = $"/{attribute}[name/value={padding}";
            AssertSyntaxIssue(missingQuote, new ArchetypePathSpan(missingQuote.Length, 0), "Expected a quoted name after '='.");

            var trailingSlash = $"/{attribute}/";
            AssertSyntaxIssue(trailingSlash, new ArchetypePathSpan(trailingSlash.Length - 1, 1), "A path cannot end with '/'.");
        });
    }

    private static void AssertSyntaxIssue(string text, ArchetypePathSpan span, string message)
    {
        var result = ArchetypePath.Parse(text);
        result.Path.ShouldBeNull();
        result.Issues.ShouldHaveSingleItem().ShouldBe(new ArchetypePathIssue(ArchetypePathIssueKind.Syntax, message, span));
    }
}
