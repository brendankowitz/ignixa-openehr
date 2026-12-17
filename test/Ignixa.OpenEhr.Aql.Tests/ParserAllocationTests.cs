// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Parsing;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.Aql.Tests;

public class ParserAllocationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("c")]
    [InlineData("1")]
    [InlineData(null)]
    public void GivenNearLimitFlatList_WhenParsed_ThenAllocationStaysWithinBudget(string? column)
    {
        const int Count = 32_700;
        string text = column is not null
            ? "SELECT " + string.Join(',', Enumerable.Repeat(column, Count)) + " FROM COMPOSITION c"
            : "SELECT c FROM COMPOSITION c WHERE c/a MATCHES {" + string.Join(',', Enumerable.Repeat("1", Count)) + "}";

        long oracle = Measure(AqlParser.Parse, text);
        long candidate = Measure(AqlGrammar.Parse, text);
        output.WriteLine($"Items: {Count}, characters: {text.Length}, oracle: {oracle} bytes, Superpower: {candidate} bytes");

        // Budget includes eager tokens, AST and semantic checks, but not a new parser graph per element.
        candidate.ShouldBeLessThan(32L * 1024 * 1024);

        long Measure(Func<string, AqlParseResult> parse, string query)
        {
            AqlQuery warm = parse(query).Query.ShouldNotBeNull();
            int items = column is not null ? warm.Select.Columns.Length : warm.Where.ShouldBeOfType<AqlMatches>().Values.Length;
            items.ShouldBe(Count);
            long before = GC.GetAllocatedBytesForCurrentThread();
            AqlParseResult result = parse(query);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            result.IsSuccess.ShouldBeTrue();
            return bytes;
        }
    }
}
