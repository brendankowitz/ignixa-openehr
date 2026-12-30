// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Diagnostics;
using System.Reflection;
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

    [Fact]
    public void GivenTwoBusyResults_WhenCompared_ThenTheyAreEqualAndDistinctFromTheOtherKinds()
    {
        var first = new AqlExecutionResult.Busy();
        var second = new AqlExecutionResult.Busy();

        first.ShouldBe(second);
        first.GetHashCode().ShouldBe(second.GetHashCode());
        first.ShouldNotBe<AqlExecutionResult>(new AqlExecutionResult.NotSupported("x"));
        first.ShouldNotBe<AqlExecutionResult>(new AqlExecutionResult.Rows([], []));
    }

    [Fact]
    public void GivenTheBusyResult_WhenItsPublicStateIsInspected_ThenItCarriesNoCallerData()
    {
        typeof(AqlExecutionResult.Busy)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ShouldBeEmpty();
    }

    [Fact]
    public void GivenANotSupportedResultBuiltWithOnlyAReason_WhenItsScopeIsRead_ThenItIsQuery()
    {
        var notSupported = new AqlExecutionResult.NotSupported("x");

        notSupported.Scope.ShouldBe(AqlNotSupportedScope.Query);
    }

    [Fact]
    public void GivenANotSupportedResultBuiltWithOnlyAFeature_WhenItsFlagsAreRead_ThenTheFeatureIsNotPublicAndItIsNotAResultLimit()
    {
        var notSupported = new AqlExecutionResult.NotSupported("x") { Feature = Ignixa.OpenEhr.Aql.Ast.AqlFeature.OrderBy };

        notSupported.IsFeaturePublic.ShouldBeFalse();
        notSupported.ReasonCode.ShouldBe(AqlUnsupportedReason.Unspecified);
        notSupported.IsResultLimit.ShouldBeFalse();
    }

    [Fact]
    public void GivenTwoNotSupportedResultsWithTheSameReasonAndDifferentScopes_WhenCompared_ThenTheyAreNotEqual()
    {
        var query = new AqlExecutionResult.NotSupported("x");
        var store = new AqlExecutionResult.NotSupported("x") { Scope = AqlNotSupportedScope.Store };

        query.ShouldNotBe(store);
        store.ShouldBe(new AqlExecutionResult.NotSupported("x") { Scope = AqlNotSupportedScope.Store });
    }

    [Fact]
    public void GivenTheResultHierarchy_WhenItsKindsAreListed_ThenThereAreExactlyRowsNotSupportedBusyAndTimedOut()
    {
        // Pins the closed hierarchy so adding a kind is a deliberate contract change that callers' switches must handle.
        Type[] resultKinds = typeof(AqlExecutionResult)
            .GetNestedTypes()
            .Where(type => typeof(AqlExecutionResult).IsAssignableFrom(type))
            .ToArray();

        resultKinds
            .Select(type => type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ShouldBe(["Busy", "NotSupported", "Rows", "TimedOut"]);
        resultKinds.ShouldAllBe(type => type.IsSealed);
    }

    [Fact]
    public void GivenEachResultKind_WhenSwitchedOnExhaustively_ThenEveryKindIsHandled()
    {
        static string Describe(AqlExecutionResult result) =>
            result switch
            {
                AqlExecutionResult.Rows => "rows",
                AqlExecutionResult.NotSupported => "not-supported",
                AqlExecutionResult.Busy => "busy",
                AqlExecutionResult.TimedOut => "timed-out",
                _ => throw new UnreachableException(),
            };

        Describe(new AqlExecutionResult.Rows([], [])).ShouldBe("rows");
        Describe(new AqlExecutionResult.NotSupported("x")).ShouldBe("not-supported");
        Describe(new AqlExecutionResult.Busy()).ShouldBe("busy");
        Describe(new AqlExecutionResult.TimedOut()).ShouldBe("timed-out");
    }
}
