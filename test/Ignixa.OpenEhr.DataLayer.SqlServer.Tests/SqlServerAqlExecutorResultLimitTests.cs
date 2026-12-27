// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The byte cap of <see cref="SqlServerAqlOptions"/> against stored text that is larger than the cap. This class runs
/// alone (a non-parallel collection) because one test measures the allocations of the whole process.
/// </summary>
[Collection(AqlResultLimitGroup.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerAqlExecutorResultLimitTests(SqlServerTestDatabases databases) : IClassFixture<SqlServerTestDatabases>
{
    private const string FromNote = " FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o[" + Note + "]";

    private static readonly TenantId Tenant = new(1);
    private static readonly string NoteValue = "o/" + ItemPath("at0004") + "/value/value";

    [SqlServerFact]
    public async Task GivenStoredTextFarAboveTheByteCap_WhenSelectingIt_ThenItIsRejectedWithoutBufferingTheValue()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, NoteComposition("huge", new string('h', 2_000_000)), NoteComposition("small", "ok"));
        string aql = "SELECT " + NoteValue + FromNote + " ORDER BY c/name/value";
        var options = new SqlServerAqlOptions { MaxResultBytes = 64 * 1024 };
        await ExecuteAsync(database, "SELECT c/name/value" + FromNote, options);
        GC.Collect();

        long before = GC.GetTotalAllocatedBytes(precise: true);
        AqlExecutionResult result = await ExecuteAsync(database, aql, options);
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        result.ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("65536");

        // The stored value is 4 MB as UTF-16; reading must stop at the cap, so nothing near that is allocated.
        allocated.ShouldBeLessThan(1_500_000);
    }

    [SqlServerFact]
    public async Task GivenTextAroundTheCapAndTheReadChunkSize_WhenSelectingIt_ThenTheCapIsExactAndTheTextIsIntact()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        string exact = new string('e', 5000) + "end";
        await NewEhrWithAsync(store, Tenant, NoteComposition("exact", exact));
        string aql = "SELECT " + NoteValue + FromNote;
        long exactBytes = 2L * exact.Length;

        Values(await ExecuteAsync(database, aql, new SqlServerAqlOptions { MaxResultBytes = (int)exactBytes })).ShouldBe([[exact]]);
        (await ExecuteAsync(database, aql, new SqlServerAqlOptions { MaxResultBytes = (int)exactBytes - 1 }))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain((exactBytes - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [SqlServerFact]
    public async Task GivenValuesFromSeveralColumnsAndRows_WhenTheirTotalReachesTheCap_ThenTheRemainingBudgetIsShared()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, NoteComposition("first", "abcd"), NoteComposition("second", "efgh"));
        string aql = "SELECT c/name/value, " + NoteValue + FromNote + " ORDER BY c/name/value";

        // first(5) + abcd(4) + second(6) + efgh(4) = 19 characters, 38 bytes.
        Values(await ExecuteAsync(database, aql, new SqlServerAqlOptions { MaxResultBytes = 38 })).ShouldBe([["first", "abcd"], ["second", "efgh"]]);
        (await ExecuteAsync(database, aql, new SqlServerAqlOptions { MaxResultBytes = 37 })).ShouldBeOfType<AqlExecutionResult.NotSupported>().IsResultLimit.ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenNullAggregateValue_WhenSelectingIt_ThenItUsesFourBytesOfBudget()
    {
        (string database, _) = await CreateStoreAsync(databases);
        string aql = "SELECT COUNT(*), MIN(" + NoteValue + ")" + FromNote;

        Values(await ExecuteAsync(database, aql, new SqlServerAqlOptions { MaxResultBytes = 12 })).ShouldBe([[0L, null]]);
        (await ExecuteAsync(database, aql, new SqlServerAqlOptions { MaxResultBytes = 11 }))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>().Reason.ShouldContain("11 bytes");
    }

    [SqlServerFact]
    public async Task GivenStoredObjectLargerThanTheCap_WhenSelectingItWhole_ThenItIsRejectedAndSmallObjectsStillParse()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, NoteComposition("big", new string('j', 3000)));
        string aql = "SELECT o/" + ItemPath("at0004") + "/value" + FromNote;

        Values(await ExecuteAsync(database, aql, new SqlServerAqlOptions { MaxResultBytes = 1024 * 1024 })).Count.ShouldBe(1);
        (await ExecuteAsync(database, aql, new SqlServerAqlOptions { MaxResultBytes = 4000 })).ShouldBeOfType<AqlExecutionResult.NotSupported>();
    }

    [SqlServerFact]
    public async Task GivenCancellationRequestedWhenTheConnectionIsResolved_WhenExecuting_ThenCancellationPropagatesRatherThanNotSupported()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, NoteComposition("c", "value"));
        using var cancellation = new CancellationTokenSource();
        var executor = new SqlServerAqlExecutor(_ =>
        {
            cancellation.Cancel();
            return database;
        });

        await Should.ThrowAsync<OperationCanceledException>(() =>
            executor.ExecuteAsync(Tenant, Parse("SELECT " + NoteValue + FromNote), new Dictionary<string, object?>(), null, null, cancellation.Token));
    }

    [SqlServerTheory]
    [InlineData("SELECT c", "SELECT v.DataJson FROM dbo.ObjectVersion v JOIN dbo.VersionedObject o ON o.ObjectUid = v.ObjectUid WHERE o.Kind = 1")]
    [InlineData("SELECT o", "SELECT JsonFragment FROM dbo.Node WHERE ArchetypeNodeId = N'" + Note + "'")]
    public async Task GivenAWholeObject_WhenSelectingItAtItsExactCharge_ThenItsStoredTextIsReturnedAndOneByteLessIsALimitRefusal(string select, string stored)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, NoteComposition("caf\u00e9 \ud83d\ude00", new string('v', 9000)));
        string text = await TestSql.ScalarAsync<string>(database, stored);
        int charge = Encoding.UTF8.GetByteCount(text) + 64;

        object? cell = Values(await ExecuteAsync(database, select + FromNote, new SqlServerAqlOptions { MaxResultBytes = charge }))
            .ShouldHaveSingleItem().ShouldHaveSingleItem();

        TextOf(cell).ShouldBe(text);
        (await ExecuteAsync(database, select + FromNote, new SqlServerAqlOptions { MaxResultBytes = charge - 1 }))
            .ShouldBeOfType<AqlExecutionResult.NotSupported>().IsResultLimit.ShouldBeTrue();
    }

    [SqlServerFact]
    public async Task GivenAHundredWholeCompositionsOf30Kilobytes_WhenSelectingThemAtTheDefaultCap_ThenAllAreReturned()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, [.. Enumerable.Range(0, 100).Select(i => NoteComposition("c" + i, new string('v', 30 * 1024)))]);

        IReadOnlyList<IReadOnlyList<object?>> rows = Values(await ExecuteAsync(database, "SELECT c" + FromNote, new SqlServerAqlOptions()));

        rows.Count.ShouldBe(100);
        rows.ShouldAllBe(row => ((AqlJsonObject)row[0]!).Utf8Length > 30 * 1024);
    }

    [SqlServerFact]
    public async Task GivenACompositionOf4Mebibytes_WhenSelectingItAtTheDefaultCap_ThenItIsReturned()
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, NoteComposition("large", new string('v', 4 * 1024 * 1024)));

        Values(await ExecuteAsync(database, "SELECT c" + FromNote, new SqlServerAqlOptions()))
            .ShouldHaveSingleItem().ShouldHaveSingleItem().ShouldBeOfType<AqlJsonObject>().Utf8Length.ShouldBeGreaterThan(4 * 1024 * 1024);
    }

    // Corruption is a server fault, not a refused query and not a missing value.
    [SqlServerTheory]
    [InlineData("[\"zq-secret\"]")]
    [InlineData("{\"a\":\"zq-secret\"")]
    public async Task GivenACorruptStoredFragment_WhenSelectingItWhole_ThenItIsInvalidDataWithoutTheText(string fragment)
    {
        (string database, SqlServerOpenEhrStore store) = await CreateStoreAsync(databases);
        await NewEhrWithAsync(store, Tenant, NoteComposition("corrupt", "value"));
        await TestSql.ExecuteAsync(
            database, "UPDATE dbo.Node SET JsonFragment = @fragment WHERE ArchetypeNodeId = @node", ("@fragment", fragment), ("@node", Note));

        InvalidDataException error = await Should.ThrowAsync<InvalidDataException>(
            () => ExecuteAsync(database, "SELECT o" + FromNote, new SqlServerAqlOptions()));

        error.ToString().ShouldNotContain("zq-secret");
    }

    private static string TextOf(object? cell)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            cell.ShouldBeOfType<AqlJsonObject>().WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static Composition NoteComposition(string name, string note) =>
        Composition(name, Observation(Note, Event(null, Text("at0004", "Note", note))));

    private static IReadOnlyList<IReadOnlyList<object?>> Values(AqlExecutionResult result) =>
        result.ShouldBeOfType<AqlExecutionResult.Rows>().Values;

    private static Task<AqlExecutionResult> ExecuteAsync(string database, string aql, SqlServerAqlOptions options) =>
        new SqlServerAqlExecutor(_ => database, options).ExecuteAsync(Tenant, Parse(aql), new Dictionary<string, object?>(), null, null, CancellationToken.None);
}
