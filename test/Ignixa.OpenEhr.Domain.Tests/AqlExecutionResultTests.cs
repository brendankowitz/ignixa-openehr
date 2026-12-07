// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class AqlExecutionResultTests
{
    private static readonly AqlResultColumn Column = new("uid", "/uid/value");

    [Fact]
    public void GivenTheColumnsAndRowsChangedAfterConstruction_WhenReadingThem_ThenTheResultIsUnaffected()
    {
        AqlResultColumn[] columns = [Column];
        object?[] row = ["a"];
        IReadOnlyList<object?>[] values = [row];
        var rows = new AqlExecutionResult.Rows(columns, values);

        columns[0] = new AqlResultColumn("other", null);
        row[0] = "changed";
        values[0] = ["replaced"];

        rows.Columns.ShouldBe([Column]);
        rows.Values.ShouldHaveSingleItem().ShouldBe(["a"]);
    }

    [Fact]
    public void GivenAResultBuiltFromArrays_WhenItsListsAreCastToMutableListsAndChanged_ThenTheChangesAreRejected()
    {
        AqlResultColumn[] columns = [Column];
        object?[] row = ["a"];
        IReadOnlyList<object?>[] values = [row];
        var rows = new AqlExecutionResult.Rows(columns, values);

        Should.Throw<NotSupportedException>(() => ((IList<AqlResultColumn>)rows.Columns)[0] = new AqlResultColumn("other", null));
        Should.Throw<NotSupportedException>(() => ((IList<IReadOnlyList<object?>>)rows.Values)[0] = ["replaced"]);
        Should.Throw<NotSupportedException>(() => ((IList<object?>)rows.Values[0])[0] = "changed");

        rows.Columns.ShouldBe([Column]);
        rows.Values.ShouldHaveSingleItem().ShouldBe(["a"]);
    }

    [Fact]
    public void GivenAResult_WhenItsListsAreReachedThroughTheNonGenericSyncRoot_ThenNoMutableStorageIsExposed()
    {
        var rows = new AqlExecutionResult.Rows([Column], [["a"]]);

        Should.Throw<NotSupportedException>(() => ((ICollection)rows.Columns).SyncRoot);
        Should.Throw<NotSupportedException>(() => ((ICollection)rows.Values).SyncRoot);
        Should.Throw<NotSupportedException>(() => ((ICollection)rows.Values[0]).SyncRoot);

        rows.Columns.ShouldBe([Column]);
        rows.Values.ShouldHaveSingleItem().ShouldBe(["a"]);
    }
}
