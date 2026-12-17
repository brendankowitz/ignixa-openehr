// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

internal static class Aql
{
    public static AqlQuery Parse(string text)
    {
        AqlParseResult result = AqlParser.Parse(text);
        result.Issues.ShouldBeEmpty(string.Join("; ", result.Issues));
        return result.Query.ShouldNotBeNull();
    }

    public static AqlIssue SingleIssue(string text)
    {
        AqlParseResult result = AqlParser.Parse(text);
        result.Query.ShouldBeNull();
        return result.Issues.ShouldHaveSingleItem();
    }

    public static AqlCondition Where(string condition) => Parse(WhereText(condition)).Where.ShouldNotBeNull();

    public static string WhereText(string condition) =>
        $"SELECT c FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o WHERE {condition}";

    public static AqlIdentifiedPath Column(string column) =>
        Parse($"SELECT {column} FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o").Select.Columns.ShouldHaveSingleItem()
            .Expression.ShouldBeOfType<AqlIdentifiedPath>();
}
