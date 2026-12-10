// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Text orders by UTF-16 code unit with a shorter text before any longer text it prefixes, so ORDER BY, MIN, MAX and
/// DISTINCT agree with the relational comparisons even for trailing spaces and control characters.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorTextOrderingTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromNote = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + Note + "]";

    private static readonly string NoteValue = "o/" + ItemPath("at0004") + "/value/value";

    private static readonly string[] Ascending = ["ab", "abc", "abc\u0000", "abc\u0001", "abc\u0001\u0001", "abc ", "abd"];

    [SqlServerFact]
    public async Task GivenTextsThatPrefixOneAnotherWithSpacesAndControlCharacters_WhenOrdering_ThenCodeUnitOrderIsUsedInBothDirections()
    {
        string database = await SeedAsync(Ascending);

        RowsOf(await QueryAsync(database, "SELECT " + NoteValue + FromNote + " ORDER BY " + NoteValue))
            .Select(r => r[0]).ShouldBe(Ascending);
        RowsOf(await QueryAsync(database, "SELECT " + NoteValue + FromNote + " ORDER BY " + NoteValue + " DESC"))
            .Select(r => r[0]).ShouldBe([.. Ascending.Reverse()]);
        RowsOf(await QueryAsync(database, "SELECT DISTINCT " + NoteValue + FromNote + " ORDER BY " + NoteValue))
            .Select(r => r[0]).ShouldBe(Ascending);
    }

    [SqlServerFact]
    public async Task GivenTextsThatPrefixOneAnother_WhenTakingExtrema_ThenTheyAgreeWithTheOrdering()
    {
        string database = await SeedAsync(Ascending);

        RowsOf(await QueryAsync(database, "SELECT MIN(" + NoteValue + "), MAX(" + NoteValue + ")" + FromNote))
            .ShouldBe([["ab", "abd"]]);

        string pair = await SeedAsync("abc", "abc\u0001");
        RowsOf(await QueryAsync(pair, "SELECT MIN(" + NoteValue + "), MAX(" + NoteValue + ")" + FromNote))
            .ShouldBe([["abc", "abc\u0001"]]);

        string spaced = await SeedAsync("abc", "abc ");
        RowsOf(await QueryAsync(spaced, "SELECT MIN(" + NoteValue + "), MAX(" + NoteValue + ")" + FromNote))
            .ShouldBe([["abc", "abc "]]);

        string controls = await SeedAsync("a\u0000b", "a\u0001\u0001b");
        RowsOf(await QueryAsync(controls, "SELECT MIN(" + NoteValue + "), MAX(" + NoteValue + ")" + FromNote))
            .ShouldBe([["a\u0000b", "a\u0001\u0001b"]]);
    }

    [SqlServerFact]
    public async Task GivenTextsThatPrefixOneAnother_WhenComparingRelationally_ThenTheSameOrderingDecidesEachComparison()
    {
        string database = await SeedAsync(Ascending);

        async Task<object?[]> ValuesAsync(string comparison, string argument) =>
            [.. RowsOf(await QueryAsync(database, "SELECT " + NoteValue + FromNote + " WHERE " + NoteValue + " " + comparison + " $p ORDER BY " + NoteValue, new() { ["p"] = argument })).Select(r => r[0])];

        (await ValuesAsync("<", "abc\u0001")).ShouldBe(["ab", "abc", "abc\u0000"]);
        (await ValuesAsync("<=", "abc\u0001")).ShouldBe(["ab", "abc", "abc\u0000", "abc\u0001"]);
        (await ValuesAsync(">", "abc\u0001")).ShouldBe(["abc\u0001\u0001", "abc ", "abd"]);
        (await ValuesAsync(">=", "abc")).ShouldBe(["abc", "abc\u0000", "abc\u0001", "abc\u0001\u0001", "abc ", "abd"]);
        (await ValuesAsync("<", "abc ")).ShouldBe(["ab", "abc", "abc\u0000", "abc\u0001", "abc\u0001\u0001"]);
    }

    private async Task<string> SeedAsync(params string[] values)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(
            store,
            new TenantId(1),
            [.. values.Select((v, i) => Composition("n" + i, Observation(Note, Event(null, Text("at0004", "Note", v)))))]);
        return database;
    }
}
